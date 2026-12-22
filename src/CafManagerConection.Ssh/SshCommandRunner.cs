using System.Diagnostics;
using System.Text;
using CafManagerConection.Domain.Connections;
using CafManagerConection.Domain.Credentials;
using CafManagerConection.UseCases.Abstractions;
using Renci.SshNet;

namespace CafManagerConection.Ssh;

public sealed record CommandResult(int ExitCode, string Output, string Error)
{
    public bool Success => ExitCode == 0;

    // supervisorctl escribe su fallo de permisos en la salida estándar (error: <class 'PermissionError'>, [Errno 13]), no en la de error.
    public bool LooksLikePermissionDenied => MencionaFaltaDePermiso(Error)
                                             || MencionaFaltaDePermiso(Output);

    // supervisorctl status termina con estado 3 cuando hay procesos caídos, y eso no es un fallo de permisos.
    public bool NeedsSudoPassword =>
        Error.Contains("a password is required", StringComparison.OrdinalIgnoreCase) ||
        Error.Contains("no tty present", StringComparison.OrdinalIgnoreCase) ||
        Error.Contains("a terminal is required", StringComparison.OrdinalIgnoreCase) ||
        Error.Contains("askpass", StringComparison.OrdinalIgnoreCase);

    private static bool MencionaFaltaDePermiso(string texto) =>
        texto.Contains("permission denied", StringComparison.OrdinalIgnoreCase) ||

        texto.Contains("PermissionError", StringComparison.Ordinal) ||
        texto.Contains("[Errno 13]", StringComparison.Ordinal) ||
        texto.Contains("operation not permitted", StringComparison.OrdinalIgnoreCase) ||
        texto.Contains("must be root", StringComparison.OrdinalIgnoreCase) ||
        texto.Contains("dial unix /var/run/docker.sock", StringComparison.OrdinalIgnoreCase);
}

public sealed class SshCommandRunner : IAsyncDisposable, ISeguidorDeRegistro
{
    private readonly SshSessionRequest _request;
    private readonly IHostKeyVerifier _verifier;
    private readonly StoredCredential? _credential;
    private readonly IAppLogger? _logger;
    private readonly IRegistroDeTrazas? _trazas;
    private readonly string _servidor;

    private readonly ContrasenaDeSudoDeSesion? _contrasenaDeSudo;
    private readonly OrdenDelReintentoDeSudo? _ordenDelReintento;

    private SshClient? _client;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private int _cerrado;

    public SshCommandRunner(
        SshSessionRequest request,
        IHostKeyVerifier verifier,
        StoredCredential? credential,
        IAppLogger? logger = null,
        IRegistroDeTrazas? trazas = null,
        string? servidor = null,
        ContrasenaDeSudoDeSesion? contrasenaDeSudo = null,
        IPedidoDeContrasenaDeSudo? pedidoDeContrasenaDeSudo = null)
    {
        _request = request;
        _verifier = verifier;
        _credential = credential;
        _logger = logger;
        _trazas = trazas;
        _servidor = servidor is { Length: > 0 }
            ? servidor
            : $"{request.UserName}@{request.Host}";

        _contrasenaDeSudo = contrasenaDeSudo;

        _ordenDelReintento = new OrdenDelReintentoDeSudo(
            ConLaContrasenaDeLaConexionAsync,
            ConUnaContrasenaAsync,
            () => _credential is { HasSecret: true },
            contrasenaDeSudo,
            pedidoDeContrasenaDeSudo,
            _servidor,
            request.UserName);
    }

    public bool IsConnected => _client is { IsConnected: true };

    public Exception? LastError { get; private set; }

    /// <summary>El texto del resultado de un comando pedido a un ejecutor ya cerrado.</summary>
    internal const string TextoDeSesionCerrada = "La sesión se cerró.";

    /// <summary>El texto del resultado de un comando cuya llamada se canceló.</summary>
    internal const string TextoDeCancelado = "Cancelado.";

    /// <summary>Indica si el ejecutor ya se cerró.</summary>
    private bool EstaCerrado => Volatile.Read(ref _cerrado) != 0;

    /// <summary>Toma la puerta de la conexión sin lanzar.</summary>
    /// <param name="ct">Cancela la espera.</param>
    /// <returns><c>null</c> si la puerta quedó tomada y hay que liberarla; si no, la excepción que explica por qué no se tomó.</returns>
    private async Task<Exception?> TomarLaPuertaAsync(CancellationToken ct)
    {
        if (EstaCerrado)
        {
            return new ObjectDisposedException(nameof(SshCommandRunner));
        }

        try
        {
            await _gate.WaitAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException ex)
        {
            return ex;
        }

        if (!EstaCerrado)
        {
            return null;
        }

        _gate.Release();
        return new ObjectDisposedException(nameof(SshCommandRunner));
    }

    /// <summary>El resultado de un comando que no llegó a ejecutarse porque no se pudo tomar la puerta.</summary>
    /// <param name="motivo">La excepción devuelta por <see cref="TomarLaPuertaAsync"/>.</param>
    /// <returns>Un resultado de cancelación si la llamada se canceló, o de sesión cerrada.</returns>
    private static CommandResult SinEjecutar(Exception motivo) =>
        new(
            -1,
            string.Empty,
            motivo is OperationCanceledException ? TextoDeCancelado : TextoDeSesionCerrada);

    /// <summary>El resultado de un comando que no pudo ejecutarse porque no hay conexión.</summary>
    /// <param name="ct">El token de la llamada.</param>
    /// <returns>Sesión cerrada si el ejecutor se cerró, cancelado si la llamada se canceló, y sin conexión en otro caso.</returns>
    private CommandResult ResultadoSinConexion(CancellationToken ct) =>
        EstaCerrado
            ? new CommandResult(-1, string.Empty, TextoDeSesionCerrada)
            : ct.IsCancellationRequested
                ? new CommandResult(-1, string.Empty, TextoDeCancelado)
                : new CommandResult(-1, string.Empty, "No hay conexión con el servidor.");

    /// <summary>El resultado de un comando que se cortó por una excepción de cancelación.</summary>
    /// <param name="ct">El token de la llamada.</param>
    /// <param name="timeoutSeconds">El tiempo límite del comando.</param>
    /// <returns>Cancelado si lo canceló quien llamó, o tiempo agotado si fue el límite.</returns>
    internal static CommandResult ResultadoDeCorte(CancellationToken ct, int timeoutSeconds) =>
        ct.IsCancellationRequested
            ? new CommandResult(-1, string.Empty, TextoDeCancelado)
            : new CommandResult(
                -1, string.Empty, $"El comando excedió los {timeoutSeconds} segundos.");

    /// <summary>Abre la conexión de comandos, liberando antes el cliente anterior si había uno caído o fallido.</summary>
    /// <param name="ct">Cancela la conexión.</param>
    /// <returns><c>true</c> si quedó conectada; <c>false</c> si falló, se canceló o el ejecutor ya se cerró, con el motivo en <see cref="LastError"/>. Nunca lanza.</returns>
    public async Task<bool> ConnectAsync(CancellationToken ct = default)
    {
        if (await TomarLaPuertaAsync(ct).ConfigureAwait(false) is { } noTomada)
        {
            LastError = noTomada;
            return false;
        }

        try
        {
            if (IsConnected)
            {
                return true;
            }

            LastError = null;

            var anterior = _client;
            _client = null;
            SshSession.Liberar(anterior);

            var sesion = new SshSession(_request, _verifier);
            var cliente = sesion.CreateClientForCommands(_credential);

            var reloj = Stopwatch.StartNew();

            try
            {
                await Task.Run(() => cliente.Connect(), ct).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                SshSession.Liberar(cliente);
                Anotar(TipoDeTraza.Conexion, Apertura(), -1, reloj.Elapsed, string.Empty, ex.Message);
                throw;
            }

            _client = cliente;

            _logger?.WorkCompleted(
                _request.ConnectionId, RemoteWork.AuxiliaryHandshake, reloj.Elapsed);

            Anotar(
                TipoDeTraza.Conexion,
                Apertura(),
                0,
                reloj.Elapsed,
                $"autenticado por {_request.AuthMethod}",
                string.Empty);

            return cliente.IsConnected;
        }
        catch (Exception ex)
        {
            LastError = ex;
            return false;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Ejecuta un comando con tiempo límite. Nunca lanza: devuelve el resultado con el error.</summary>
    /// <param name="command">El comando.</param>
    /// <param name="timeoutSeconds">Tiempo límite.</param>
    /// <param name="ct">Cancela la espera y la ejecución.</param>
    /// <returns>El resultado; con sesión cerrada, cancelado o tiempo agotado distinguibles en <see cref="CommandResult.Error"/>.</returns>
    public async Task<CommandResult> RunAsync(
        string command, int timeoutSeconds, CancellationToken ct = default)
    {
        command = command.ReplaceLineEndings("\n");

        if (!IsConnected && !await ConnectAsync(ct).ConfigureAwait(false))
        {
            var sinConexion = ResultadoSinConexion(ct);

            Anotar(
                TipoDeTraza.Comando,
                command,
                -1,
                TimeSpan.Zero,
                string.Empty,
                LastError?.Message ?? sinConexion.Error);

            return sinConexion;
        }

        if (await TomarLaPuertaAsync(ct).ConfigureAwait(false) is { } noTomada)
        {
            return Anotado(command, TimeSpan.Zero, SinEjecutar(noTomada));
        }

        var reloj = Stopwatch.StartNew();

        try
        {
            using var cmd = _client!.CreateCommand(command);
            cmd.CommandTimeout = TimeSpan.FromSeconds(timeoutSeconds);

            using var limite = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limite.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));

            var salida = await Task.Run(() => cmd.Execute(), limite.Token).ConfigureAwait(false);

            var salidaNormalizada = salida.ReplaceLineEndings("\n");

            return Anotado(
                command,
                reloj.Elapsed,
                new CommandResult(cmd.ExitStatus ?? 0, salidaNormalizada, cmd.Error ?? string.Empty));
        }
        catch (OperationCanceledException)
        {
            return Anotado(command, reloj.Elapsed, ResultadoDeCorte(ct, timeoutSeconds));
        }
        catch (Exception ex)
        {
            return Anotado(
                command, reloj.Elapsed, new CommandResult(-1, string.Empty, ex.Message));
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Ejecuta un comando y, si falló por falta de permiso, lo repite con <c>sudo -n</c> y después con contraseña.</summary>
    /// <param name="command">El comando.</param>
    /// <param name="timeoutSeconds">Tiempo límite de cada intento.</param>
    /// <param name="ct">Cancela la ejecución.</param>
    /// <returns>El resultado del último intento. Nunca lanza.</returns>
    public Task<CommandResult> RunWithSudoFallbackAsync(
        string command, int timeoutSeconds, CancellationToken ct = default) =>
        ConEscaladaAsync(
            command,
            c => RunAsync(c, timeoutSeconds, ct),
            c => ConContrasenaAsync(c, timeoutSeconds, ct),
            escalarSi: null);

    /// <summary>Ejecuta un comando largo en una conexión SSH propia con keepalive, entrega cada línea de la salida mientras corre y escala como <see cref="RunWithSudoFallbackAsync"/>.</summary>
    /// <param name="command">El comando.</param>
    /// <param name="timeoutSeconds">Tiempo límite de cada intento.</param>
    /// <param name="alRecibir">Recibe cada línea de la salida de cada intento, desde otro hilo.</param>
    /// <param name="escalarSi">Recibe la salida del intento que falló por permiso y decide si se repite con sudo; null repite siempre.</param>
    /// <param name="ct">Cancela la ejecución y corta la conexión.</param>
    /// <returns>El resultado del último intento; si se cortó, con la salida que alcanzó a llegar. Nunca lanza.</returns>
    public Task<CommandResult> EjecutarEnVivoAsync(
        string command,
        int timeoutSeconds,
        Action<string> alRecibir,
        Func<string, bool>? escalarSi = null,
        CancellationToken ct = default) =>
        ConEscaladaAsync(
            command.ReplaceLineEndings("\n"),
            c => UnIntentoEnVivoAsync(c, timeoutSeconds, alRecibir, ct),
            async c =>
            {
                var r = await ConContrasenaAsync(c, timeoutSeconds, ct).ConfigureAwait(false);

                foreach (var linea in Lineas(r?.Output))
                {
                    alRecibir(linea);
                }

                return r;
            },
            escalarSi);

    /// <summary>Si un intento que falló se repite con sudo.</summary>
    /// <param name="resultado">El intento sin privilegios.</param>
    /// <param name="escalarSi">La condición de quien pidió el comando, sobre la salida; null no agrega ninguna.</param>
    /// <returns>True si falló por permiso y la condición lo permite.</returns>
    internal static bool DebeEscalar(CommandResult resultado, Func<string, bool>? escalarSi) =>
        !resultado.Success
        && resultado.LooksLikePermissionDenied
        && (escalarSi?.Invoke(resultado.Output) ?? true);

    /// <summary>El orden de la escalada: sin privilegios, con <c>sudo -n</c> y con contraseña.</summary>
    /// <param name="command">El comando sin <c>sudo</c>.</param>
    /// <param name="intento">Ejecuta una línea y devuelve su resultado.</param>
    /// <param name="conContrasena">El reintento con contraseña; null si no quedaba nada por probar.</param>
    /// <param name="escalarSi">Ver <see cref="DebeEscalar"/>.</param>
    /// <returns>El resultado del último intento.</returns>
    private async Task<CommandResult> ConEscaladaAsync(
        string command,
        Func<string, Task<CommandResult>> intento,
        Func<string, Task<CommandResult?>> conContrasena,
        Func<string, bool>? escalarSi)
    {
        var primero = await intento(command).ConfigureAwait(false);

        if (!DebeEscalar(primero, escalarSi))
        {
            return primero;
        }

        var sinPreguntar = await intento($"sudo -n {Envuelto(command)}").ConfigureAwait(false);

        if (sinPreguntar.Success || !sinPreguntar.NeedsSudoPassword)
        {
            return sinPreguntar;
        }

        var conLaContrasena = await conContrasena(command).ConfigureAwait(false);

        if (conLaContrasena is null)
        {
            return sinPreguntar;
        }

        return conLaContrasena.Success
            ? conLaContrasena
            : Anotado(VerboDeEscalada(command), TimeSpan.Zero, conLaContrasena, TipoDeTraza.Escalada);
    }

    /// <summary>El reintento con contraseña, en el canal compartido.</summary>
    /// <param name="command">El comando sin <c>sudo</c>.</param>
    /// <param name="timeoutSeconds">Tiempo límite.</param>
    /// <param name="ct">Cancela la ejecución.</param>
    /// <returns>El resultado, o null si no había contraseña que probar; un resultado cancelado si se canceló mientras se esperaba la contraseña. Nunca lanza.</returns>
    private async Task<CommandResult?> ConContrasenaAsync(
        string command, int timeoutSeconds, CancellationToken ct)
    {
        if (_ordenDelReintento is null)
        {
            return null;
        }

        try
        {
            return await _ordenDelReintento.IntentarAsync(command, timeoutSeconds, ct)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return new CommandResult(-1, string.Empty, TextoDeCancelado);
        }
    }

    /// <summary>Un intento en una conexión propia que se abre y se cierra con él.</summary>
    /// <param name="command">La línea a ejecutar.</param>
    /// <param name="timeoutSeconds">Tiempo límite.</param>
    /// <param name="alRecibir">Recibe cada línea de la salida estándar.</param>
    /// <param name="ct">Cancela el intento y corta la conexión.</param>
    /// <returns>El resultado, con la salida que llegó aunque se haya cortado. Nunca lanza.</returns>
    private async Task<CommandResult> UnIntentoEnVivoAsync(
        string command, int timeoutSeconds, Action<string> alRecibir, CancellationToken ct)
    {
        var reloj = Stopwatch.StartNew();
        var salida = new StringBuilder();

        using var limite = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limite.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));

        using var cliente = new SshSession(_request, _verifier).CreateClientForCommands(_credential);
        cliente.KeepAliveInterval = TimeSpan.FromSeconds(20);

        CommandResult Cortado(string motivo) =>
            Anotado(command, reloj.Elapsed, new CommandResult(-1, salida.ToString(), motivo));

        string MotivoDelCorte() => ct.IsCancellationRequested
            ? "Se canceló el comando."
            : $"El comando excedió los {timeoutSeconds} segundos.";

        try
        {
            await Task.Run(() => cliente.Connect(), limite.Token).ConfigureAwait(false);

            using var comando = cliente.CreateCommand(command);
            var ejecucion = comando.BeginExecute();

            // Leer la salida no se puede cancelar: cortar la conexión es lo que la destraba.
            using (limite.Token.Register(() => Task.Run(() => Desconectar(cliente))))
            {
                using var lector = new StreamReader(
                    comando.OutputStream, Encoding.UTF8, false, 4096, leaveOpen: true);

                while (await lector.ReadLineAsync(CancellationToken.None).ConfigureAwait(false)
                       is { } linea)
                {
                    salida.Append(linea).Append('\n');
                    alRecibir(linea);
                }
            }

            if (limite.IsCancellationRequested)
            {
                return Cortado(MotivoDelCorte());
            }

            comando.EndExecute(ejecucion);

            return Anotado(
                command,
                reloj.Elapsed,
                new CommandResult(comando.ExitStatus ?? 0, salida.ToString(), comando.Error ?? string.Empty));
        }
        catch (Exception) when (limite.IsCancellationRequested)
        {
            return Cortado(MotivoDelCorte());
        }
        catch (Exception ex)
        {
            return Cortado(ex.Message);
        }
    }

    /// <summary>Corta una conexión sin lanzar, aunque ya esté cerrada.</summary>
    /// <param name="cliente">La conexión.</param>
    private static void Desconectar(SshClient cliente)
    {
        try
        {
            if (cliente.IsConnected)
            {
                cliente.Disconnect();
            }
        }
        catch (Exception)
        {
        }
    }

    /// <summary>Las líneas de una salida, sin la vacía que deja el salto final.</summary>
    /// <param name="salida">La salida, o null.</param>
    /// <returns>Las líneas; ninguna si la salida está vacía.</returns>
    private static IEnumerable<string> Lineas(string? salida)
    {
        var texto = (salida ?? string.Empty).ReplaceLineEndings("\n").TrimEnd('\n');

        return texto.Length == 0 ? [] : texto.Split('\n');
    }

    /// <summary>Prepara un comando para que <c>sudo</c> lo alcance entero y no sólo al primer tramo.</summary>
    private static string Envuelto(string command) => ShellPosix.ComoUnSoloComando(command);

    /// <summary>Lo que se anota de una escalada: el verbo y el resultado, nunca el secreto que fue por la entrada estándar.</summary>
    private static string VerboDeEscalada(string command) =>
        $"sudo -S -k -p '' {Envuelto(command)}"
        + "\n« contraseña por la entrada estándar — no se registra »";

    private async Task<IntentoDeEscalada> ConLaContrasenaDeLaConexionAsync(
        string command, int timeoutSeconds, CancellationToken ct)
    {
        if (_credential is not { HasSecret: true } credencial)
        {
            return new IntentoDeEscalada(
                new CommandResult(-1, string.Empty, "La conexión no tiene contraseña."), false);
        }

        var copia = credencial.Secret.ToArray();

        try
        {
            return await ConUnaContrasenaAsync(command, timeoutSeconds, copia, ct)
                .ConfigureAwait(false);
        }
        finally
        {
            Array.Clear(copia);
        }
    }

    // La contraseña va por la entrada estándar y nunca en la línea de comando: ahí queda visible en el ps del servidor.
    /// <summary>Ejecuta el comando con <c>sudo</c> pasándole la contraseña por la entrada estándar, en el canal compartido.</summary>
    /// <param name="command">El comando sin <c>sudo</c>.</param>
    /// <param name="timeoutSeconds">Tiempo límite.</param>
    /// <param name="contrasena">La contraseña de <c>sudo</c>.</param>
    /// <param name="ct">Cancela la ejecución.</param>
    /// <returns>El resultado del intento y si <c>sudo</c> rechazó la contraseña. Nunca lanza.</returns>
    private async Task<IntentoDeEscalada> ConUnaContrasenaAsync(
        string command, int timeoutSeconds, ReadOnlyMemory<char> contrasena, CancellationToken ct)
    {
        var elevado = $"sudo -S -k -p '' {Envuelto(command)}";
        var enviado = VerboDeEscalada(command);

        if (await TomarLaPuertaAsync(ct).ConfigureAwait(false) is { } noTomada)
        {
            return new IntentoDeEscalada(
                Anotado(enviado, TimeSpan.Zero, SinEjecutar(noTomada), TipoDeTraza.Escalada),
                false);
        }

        var reloj = Stopwatch.StartNew();

        try
        {
            using var cmd = _client!.CreateCommand(elevado);
            cmd.CommandTimeout = TimeSpan.FromSeconds(timeoutSeconds);

            using var limite = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limite.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));

            // BeginExecute abre el canal en este hilo. Con Execute() en un hilo del pool,
            // CreateInputStream corría antes y moría con «The input stream can be used only
            // during execution» (SshCommand.cs de SSH.NET 2026.0.0 lo tira si el canal es null).
            var ejecucion = cmd.BeginExecute();

            using (var entrada = cmd.CreateInputStream())
            using (var escritor = new StreamWriter(entrada, new UTF8Encoding(false)))
            {
                await escritor.WriteLineAsync(contrasena, ct).ConfigureAwait(false);
                await escritor.FlushAsync(ct).ConfigureAwait(false);
            }

            var salida = await Task.Run(() => cmd.EndExecute(ejecucion), limite.Token)
                .ConfigureAwait(false);
            var crudo = cmd.Error ?? string.Empty;

            var resultado = SinElSecreto.En(
                new CommandResult(cmd.ExitStatus ?? 0, salida, LimpiarSudo(crudo)),
                contrasena.Span);

            return new IntentoDeEscalada(
                Anotado(enviado, reloj.Elapsed, resultado, TipoDeTraza.Escalada),
                SudoRechazoLaContrasena(crudo));
        }
        catch (OperationCanceledException)
        {
            return new IntentoDeEscalada(
                Anotado(
                    enviado,
                    reloj.Elapsed,
                    ResultadoDeCorte(ct, timeoutSeconds),
                    TipoDeTraza.Escalada),
                false);
        }
        catch (Exception ex)
        {
            return new IntentoDeEscalada(
                Anotado(
                    enviado,
                    reloj.Elapsed,
                    new CommandResult(
                        -1, string.Empty, SinElSecreto.En(ex.Message, contrasena.Span)),
                    TipoDeTraza.Escalada),
                false);
        }
        finally
        {
            _gate.Release();
        }
    }

    internal static bool SudoRechazoLaContrasena(string? error)
    {
        var texto = error ?? string.Empty;

        return texto.Contains("try again", StringComparison.OrdinalIgnoreCase)
               || texto.Contains("incorrect password", StringComparison.OrdinalIgnoreCase)
               || texto.Contains("authentication failure", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Texto con el que se describe la apertura del canal en la traza.</summary>
    private string Apertura() =>
        $"abrir canal de comandos → {_request.UserName}@{_request.Host}:{_request.Port}";

    /// <summary>Anota el resultado en la traza y lo devuelve, para poder envolver los <c>return</c>.</summary>
    private CommandResult Anotado(
        string enviado, TimeSpan tardo, CommandResult resultado, TipoDeTraza? tipo = null)
    {
        Anotar(
            tipo ?? (enviado.StartsWith("sudo ", StringComparison.Ordinal)
                ? TipoDeTraza.Escalada
                : TipoDeTraza.Comando),
            enviado,
            resultado.ExitCode,
            tardo,
            resultado.Output,
            resultado.Error);

        return resultado;
    }

    private void Anotar(
        TipoDeTraza tipo,
        string enviado,
        int? codigo,
        TimeSpan tardo,
        string salida,
        string error)
    {
        if (_trazas is not { Activo: true })
        {
            return;
        }

        _trazas.Anotar(new EntradaDeTraza(
            DateTimeOffset.Now,
            _request.ConnectionId,
            _servidor,
            tipo,
            enviado,
            codigo,
            tardo,
            salida,
            error));
    }

    private static string LimpiarSudo(string? error)
    {
        var texto = (error ?? string.Empty).Trim();

        if (SudoRechazoLaContrasena(texto))
        {
            return "sudo rechazó la contraseña en este servidor.";
        }

        if (texto.Contains("is not in the sudoers", StringComparison.OrdinalIgnoreCase))
        {
            return "El usuario no tiene permiso de sudo en este servidor.";
        }

        return texto;
    }

    /// <summary>Abre <paramref name="command"/> en una conexión SSH propia y va entregando líneas mientras corre: sirve igual a <c>docker logs -f</c> y a <c>tail -F</c>; si falla antes de arrancar, libera el cliente y el comando.</summary>
    public async Task<IAsyncDisposable> SeguirAsync(
        string command,
        Action<string> onLinea,
        Action<string?> onCerrado,
        CancellationToken ct = default)
    {
        command = command.ReplaceLineEndings("\n");

        var sesion = new SshSession(_request, _verifier);
        var cliente = sesion.CreateClientForCommands(_credential);
        cliente.KeepAliveInterval = TimeSpan.FromSeconds(20);

        var reloj = Stopwatch.StartNew();

        try
        {
            await Task.Run(() => cliente.Connect(), ct).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            cliente.Dispose();

            Anotar(
                TipoDeTraza.Conexion,
                "abrir canal de registro en vivo",
                -1,
                reloj.Elapsed,
                string.Empty,
                ex.Message);

            throw new InvalidOperationException(
                "No se pudo abrir el canal de registro en vivo.", ex);
        }

        Anotar(
            TipoDeTraza.Conexion,
            $"abrir canal de registro en vivo → {command}",
            0,
            reloj.Elapsed,
            string.Empty,
            string.Empty);

        SshCommand comando;

        try
        {
            comando = cliente.CreateCommand(command);
        }
        catch (Exception)
        {
            SshSession.Liberar(cliente);
            throw;
        }

        try
        {
            comando.BeginExecute();
        }
        catch (Exception)
        {
            comando.Dispose();
            SshSession.Liberar(cliente);
            throw;
        }

        var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var lector = Task.Run(
            () => LeerRegistroAsync(comando, onLinea, onCerrado, cts.Token), CancellationToken.None);

        return new CanalDeRegistro(cliente, comando, cts, lector, this);
    }

    private static async Task LeerRegistroAsync(
        SshCommand comando, Action<string> onLinea, Action<string?> onCerrado, CancellationToken ct)
    {
        string? motivo = null;
        var pidieronCerrar = false;

        try
        {
            using var lector = new StreamReader(
                comando.OutputStream, Encoding.UTF8, false, 4096, leaveOpen: true);

            while (true)
            {
                var linea = await lector.ReadLineAsync(ct).ConfigureAwait(false);

                if (linea is null)
                {
                    motivo = "El servidor cerró el canal: dejó de llegar el registro.";
                    break;
                }

                onLinea(linea);
            }
        }
        catch (OperationCanceledException)
        {
            pidieronCerrar = true;
        }
        catch (ObjectDisposedException)
        {
            pidieronCerrar = true;
        }
        catch (IOException ex)
        {
            motivo = ct.IsCancellationRequested
                ? null
                : $"El canal de registro se cortó: {ex.Message}";
            pidieronCerrar = ct.IsCancellationRequested;
        }
        catch (Exception ex)
        {
            motivo = $"El canal de registro se cortó: {ex.Message}";
        }

        if (!pidieronCerrar)
        {
            onCerrado(motivo);
        }
    }

    /// <summary>Manija de un canal de registro en vivo: desecharla es lo único que corta el <c>docker logs -f</c> o el <c>tail -F</c> del lado del servidor.</summary>
    private sealed class CanalDeRegistro(
        SshClient cliente,
        SshCommand comando,
        CancellationTokenSource cts,
        Task lector,
        SshCommandRunner dueno) : IAsyncDisposable
    {
        private int _cerrado;

        public async ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref _cerrado, 1) != 0)
            {
                return;
            }

            await cts.CancelAsync().ConfigureAwait(false);

            try
            {
                if (cliente.IsConnected)
                {
                    cliente.Disconnect();
                }
            }
            catch (Exception)
            {
            }

            try
            {
                await lector.ConfigureAwait(false);
            }
            catch (Exception)
            {
            }

            dueno.Anotar(
                TipoDeTraza.Cierre, "cerrar canal de registro en vivo", 0, TimeSpan.Zero,
                string.Empty, string.Empty);

            comando.Dispose();
            cliente.Dispose();
            cts.Dispose();
        }
    }

    /// <summary>Cierra el ejecutor tras esperar el comando en curso; las llamadas posteriores devuelven un resultado de sesión cerrada.</summary>
    public async ValueTask DisposeAsync()
    {
        Interlocked.Exchange(ref _cerrado, 1);

        await _gate.WaitAsync().ConfigureAwait(false);

        try
        {
            if (_client is { IsConnected: true })
            {
                _client.Disconnect();

                Anotar(
                    TipoDeTraza.Cierre,
                    "cerrar canal de comandos",
                    0,
                    TimeSpan.Zero,
                    string.Empty,
                    string.Empty);
            }

            _client?.Dispose();
            _client = null;
        }
        catch (Exception)
        {
        }
        finally
        {
            _contrasenaDeSudo?.Cerrar();
            _gate.Release();
        }
    }
}

/// <summary>Quita de un texto la contraseña que se le pasó a <c>sudo</c>, antes de que llegue a la traza, al registro o a un mensaje de error.</summary>
internal static class SinElSecreto
{
    public const string Omitido = "«contraseña omitida»";

    public static CommandResult En(CommandResult resultado, ReadOnlySpan<char> secreto) =>
        secreto.IsEmpty
            ? resultado
            : resultado with
            {
                Output = En(resultado.Output, secreto),
                Error = En(resultado.Error, secreto),
            };

    // Se recorre por spans y no con string.Replace(new string(secreto), ...): materializar el secreto en una cadena lo deja en el montón sin poder pisarlo.
    public static string En(string texto, ReadOnlySpan<char> secreto)
    {
        if (secreto.IsEmpty || texto.Length < secreto.Length)
        {
            return texto;
        }

        var resto = texto.AsSpan();

        if (resto.IndexOf(secreto, StringComparison.Ordinal) < 0)
        {
            return texto;
        }

        var limpio = new StringBuilder(texto.Length);

        while (true)
        {
            var donde = resto.IndexOf(secreto, StringComparison.Ordinal);

            if (donde < 0)
            {
                limpio.Append(resto);
                return limpio.ToString();
            }

            limpio.Append(resto[..donde]).Append(Omitido);
            resto = resto[(donde + secreto.Length)..];
        }
    }
}

internal readonly record struct IntentoDeEscalada(
    CommandResult Resultado, bool ContrasenaRechazada);

/// <summary>El orden de la escalada: primero la contraseña de la conexión, después —una sola vez por sesión— la que escriba el usuario, y si ninguna sirve la escalada queda imposible.</summary>
internal sealed class OrdenDelReintentoDeSudo(
    Func<string, int, CancellationToken, Task<IntentoDeEscalada>> conLaDeLaConexion,
    Func<string, int, ReadOnlyMemory<char>, CancellationToken, Task<IntentoDeEscalada>>
        conUnaContrasena,
    Func<bool> hayContrasenaDeLaConexion,
    ContrasenaDeSudoDeSesion? deSesion,
    IPedidoDeContrasenaDeSudo? pedido,
    string servidor,
    string usuario)
{
    public const string SudoLaRechazo =
        "sudo rechazó la contraseña: la escalada queda imposible y no se vuelve a pedir en esta "
        + "sesión, porque repetir una contraseña equivocada bloquea la cuenta.";

    public const string SeCancelo =
        "Sin la contraseña de sudo la escalada queda imposible. No se vuelve a pedir en esta "
        + "sesión: cerrá y volvé a abrir la conexión para que se pida de nuevo.";

    private readonly SemaphoreSlim _puertaDelPedido = new(1, 1);

    private bool _laDeLaConexionYaFallo;
    private string? _motivo;

    /// <returns><c>null</c> cuando no quedaba nada por probar, y el resultado —o el motivo de que la escalada sea imposible— cuando sí.</returns>
    public async Task<CommandResult?> IntentarAsync(
        string command, int timeoutSeconds, CancellationToken ct)
    {
        if (_motivo is { } yaSabido)
        {
            return new CommandResult(-1, string.Empty, yaSabido);
        }

        for (var vuelta = 0; vuelta < 3; vuelta++)
        {
            if (deSesion is { Tiene: true } guardada)
            {
                var prestada = guardada.Prestada();

                var intento = await conUnaContrasena(command, timeoutSeconds, prestada, ct)
                    .ConfigureAwait(false);

                if (intento.Resultado.Success || !intento.ContrasenaRechazada)
                {
                    return SinElSecreto.En(intento.Resultado, prestada.Span);
                }

                guardada.Descartar();

                return NoSePudo(SudoLaRechazo);
            }

            if (hayContrasenaDeLaConexion() && !_laDeLaConexionYaFallo)
            {
                var intento = await conLaDeLaConexion(command, timeoutSeconds, ct)
                    .ConfigureAwait(false);

                if (intento.Resultado.Success || !intento.ContrasenaRechazada)
                {
                    return intento.Resultado;
                }

                _laDeLaConexionYaFallo = true;
                continue;
            }

            if (deSesion is null || pedido is null)
            {
                return null;
            }

            await PedirUnaSolaVezAsync(ct).ConfigureAwait(false);

            if (!deSesion.Tiene)
            {
                return NoSePudo(SeCancelo);
            }
        }

        return null;
    }

    // La puerta es lo que hace que dos paneles escalando a la vez no abran dos ventanas ni gasten dos intentos de sudo.
    private async Task PedirUnaSolaVezAsync(CancellationToken ct)
    {
        await _puertaDelPedido.WaitAsync(ct).ConfigureAwait(false);

        try
        {
            if (deSesion is not { } destino || pedido is null || destino.Tiene || destino.YaSePidio)
            {
                return;
            }

            destino.MarcarPedida();

            if (!await pedido.PedirAsync(servidor, usuario, destino, ct).ConfigureAwait(false))
            {
                destino.Descartar();
            }
        }
        finally
        {
            _puertaDelPedido.Release();
        }
    }

    private CommandResult NoSePudo(string porque)
    {
        _motivo = porque;

        return new CommandResult(-1, string.Empty, porque);
    }
}
