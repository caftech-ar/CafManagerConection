using System.Net;
using System.Net.Sockets;
using CafManagerConection.Domain.Connections;
using CafManagerConection.Domain.Credentials;
using Renci.SshNet;

namespace CafManagerConection.Ssh;

public sealed record TunnelStatus(
    Guid TunnelId,
    string Name,
    int LocalPort,
    string RemoteHost,
    int RemotePort,
    bool IsActive,
    string? FailureMessage);

/// <summary>Levanta y detiene los reenvíos de puerto local de una conexión.</summary>
public sealed class TunnelHost : IAsyncDisposable
{
    private readonly SshSessionRequest _request;
    private readonly IHostKeyVerifier _verifier;
    private readonly StoredCredential? _credential;

    private readonly Func<SshClient> _crearCliente;

    private readonly SemaphoreSlim _puerta = new(1, 1);

    private readonly object _candado = new();

    private readonly Dictionary<Guid, ForwardedPortLocal> _activos = [];

    private readonly System.Collections.Concurrent.ConcurrentDictionary<Guid, string> _fallos = [];

    private SshClient? _client;

    /// <summary>Anfitrión de los túneles de una conexión, con el cliente SSH que arma la propia conexión.</summary>
    /// <param name="request">El pedido de la conexión.</param>
    /// <param name="verifier">Decide si se acepta la huella del servidor.</param>
    /// <param name="credential">La credencial de la conexión, si hay.</param>
    public TunnelHost(
        SshSessionRequest request, IHostKeyVerifier verifier, StoredCredential? credential)
        : this(request, verifier, credential, null)
    {
    }

    /// <summary>Anfitrión que arma sus clientes con la fábrica dada.</summary>
    /// <param name="request">El pedido de la conexión.</param>
    /// <param name="verifier">Decide si se acepta la huella del servidor.</param>
    /// <param name="credential">La credencial de la conexión, si hay.</param>
    /// <param name="crearCliente">Crea un cliente sin conectar; <c>null</c> usa el de la conexión con su keep-alive.</param>
    internal TunnelHost(
        SshSessionRequest request,
        IHostKeyVerifier verifier,
        StoredCredential? credential,
        Func<SshClient>? crearCliente)
    {
        _request = request;
        _verifier = verifier;
        _credential = credential;
        _crearCliente = crearCliente ?? CrearClienteDeTuneles;
    }

    public event EventHandler<TunnelStatus>? StatusChanged;

    /// <summary>Indica si el túnel tiene un reenvío arrancado.</summary>
    /// <param name="tunnelId">El identificador del túnel.</param>
    /// <returns><c>true</c> si el reenvío está arrancado.</returns>
    public bool IsActive(Guid tunnelId)
    {
        lock (_candado)
        {
            return _activos.TryGetValue(tunnelId, out var p) && p.IsStarted;
        }
    }

    /// <summary>Crea el cliente de los túneles con el keep-alive que trae el pedido de la conexión.</summary>
    /// <returns>Un cliente sin conectar.</returns>
    internal SshClient CrearClienteDeTuneles()
    {
        var cliente = new SshSession(_request, _verifier).CreateClientForCommands(_credential);
        SshSession.FijarKeepAlive(cliente, _request.KeepAliveSeconds);

        return cliente;
    }

    public TunnelStatus StatusOf(SshTunnel tunnel) => new(
        tunnel.Id,
        tunnel.Name,
        tunnel.LocalPort,
        tunnel.RemoteHost,
        tunnel.RemotePort,
        IsActive(tunnel.Id),
        _fallos.GetValueOrDefault(tunnel.Id));

    /// <summary>Levanta un túnel; dos arranques simultáneos comparten un único cliente SSH.</summary>
    /// <param name="tunnel">El túnel a levantar.</param>
    /// <param name="ct">Cancela el arranque.</param>
    /// <returns>El mensaje de error, o <c>null</c> si quedó activo.</returns>
    public async Task<string?> StartAsync(SshTunnel tunnel, CancellationToken ct = default)
    {
        if (IsActive(tunnel.Id))
        {
            return null;
        }

        _fallos.TryRemove(tunnel.Id, out _);

        if (PuertoOcupado(tunnel.LocalPort))
        {
            return Fallar(tunnel,
                $"El puerto local {tunnel.LocalPort} ya está en uso por otro programa.");
        }

        var obtenida = false;

        try
        {
            await _puerta.WaitAsync(ct).ConfigureAwait(false);
            obtenida = true;

            if (IsActive(tunnel.Id))
            {
                return null;
            }

            var cliente = await ClienteConectadoAsync(ct).ConfigureAwait(false);

            var puerto = new ForwardedPortLocal(
                "127.0.0.1",
                (uint)tunnel.LocalPort,
                tunnel.RemoteHost,
                (uint)tunnel.RemotePort);

            puerto.Exception += (_, e) => AlFallarElReenvio(tunnel, e.Exception.Message);

            cliente.AddForwardedPort(puerto);

            try
            {
                puerto.Start();
            }
            catch (Exception)
            {
                LiberarPuerto(cliente, puerto);
                throw;
            }

            lock (_candado)
            {
                _activos[tunnel.Id] = puerto;
            }

            StatusChanged?.Invoke(this, StatusOf(tunnel));

            return null;
        }
        catch (Exception ex)
        {
            return Fallar(tunnel, TraducirFallo(ex, tunnel.LocalPort));
        }
        finally
        {
            if (obtenida)
            {
                _puerta.Release();
            }
        }
    }

    /// <summary>Devuelve el cliente conectado, liberando uno caído y sus reenvíos antes de crear otro.</summary>
    /// <param name="ct">Cancela la conexión.</param>
    /// <returns>El cliente conectado, ya asignado al anfitrión.</returns>
    /// <exception cref="Exception">Si la conexión falla; el cliente no conectado se libera y no queda asignado.</exception>
    private async Task<SshClient> ClienteConectadoAsync(CancellationToken ct)
    {
        if (_client is { IsConnected: true } vivo)
        {
            return vivo;
        }

        SoltarClienteCaido();

        var cliente = _crearCliente();

        try
        {
            await Task.Run(() => cliente.Connect(), ct).ConfigureAwait(false);
        }
        catch (Exception)
        {
            SshSession.Liberar(cliente);
            throw;
        }

        lock (_candado)
        {
            _client = cliente;
        }

        return cliente;
    }

    /// <summary>Libera el cliente anterior y los reenvíos que dependían de él.</summary>
    private void SoltarClienteCaido()
    {
        List<ForwardedPortLocal> huerfanos;

        lock (_candado)
        {
            huerfanos = [.. _activos.Values];
            _activos.Clear();
        }

        foreach (var puerto in huerfanos)
        {
            LiberarPuerto(null, puerto);
        }

        SshClient? anterior;

        lock (_candado)
        {
            anterior = _client;
            _client = null;
        }

        SshSession.Liberar(anterior);
    }

    /// <summary>Anota el fallo de un reenvío y avisa del cambio de estado.</summary>
    /// <param name="tunnel">El túnel cuyo reenvío falló.</param>
    /// <param name="mensaje">El mensaje del fallo.</param>
    private void AlFallarElReenvio(SshTunnel tunnel, string mensaje)
    {
        _fallos[tunnel.Id] = mensaje;
        StatusChanged?.Invoke(this, StatusOf(tunnel));
    }

    /// <summary>Detiene, quita del cliente y libera un reenvío sin lanzar.</summary>
    /// <param name="cliente">El cliente al que se agregó el reenvío; <c>null</c> si ya no hay.</param>
    /// <param name="puerto">El reenvío.</param>
    private static void LiberarPuerto(SshClient? cliente, ForwardedPortLocal puerto)
    {
        Action[] pasos =
        [
            () =>
            {
                if (puerto.IsStarted)
                {
                    puerto.Stop();
                }
            },
            () => cliente?.RemoveForwardedPort(puerto),
            puerto.Dispose,
        ];

        foreach (var paso in pasos)
        {
            try
            {
                paso();
            }
            catch (Exception)
            {
            }
        }
    }

    /// <summary>Baja un túnel activo y borra su último fallo; si no está activo no hace nada.</summary>
    /// <param name="tunnel">El túnel a bajar.</param>
    public void Stop(SshTunnel tunnel)
    {
        ForwardedPortLocal? puerto;
        SshClient? cliente;

        lock (_candado)
        {
            if (!_activos.Remove(tunnel.Id, out puerto))
            {
                return;
            }

            cliente = _client;
        }

        LiberarPuerto(cliente, puerto);
        _fallos.TryRemove(tunnel.Id, out _);
        StatusChanged?.Invoke(this, StatusOf(tunnel));
    }

    /// <summary>Levanta los túneles marcados para arrancar solos; si uno falla, los demás se levantan igual.</summary>
    public async Task<IReadOnlyList<string>> StartAutoAsync(
        IEnumerable<SshTunnel> tunnels, CancellationToken ct = default)
    {
        var errores = new List<string>();

        foreach (var t in tunnels.Where(t => t.AutoStart))
        {
            if (await StartAsync(t, ct).ConfigureAwait(false) is { } error)
            {
                errores.Add($"{t.Name}: {error}");
            }
        }

        return errores;
    }

    private static bool PuertoOcupado(int puerto)
    {
        try
        {
            using var listener = new TcpListener(IPAddress.Loopback, puerto);
            listener.Start();
            listener.Stop();
            return false;
        }
        catch (SocketException)
        {
            return true;
        }
    }

    private static string TraducirFallo(Exception ex, int puertoLocal) => ex switch
    {
        SocketException { SocketErrorCode: SocketError.AddressAlreadyInUse } =>
            $"El puerto local {puertoLocal} ya está en uso por otro programa.",

        SocketException =>
            "No se pudo alcanzar el servidor para establecer el túnel.",

        Renci.SshNet.Common.SshAuthenticationException =>
            "El servidor rechazó las credenciales al abrir el túnel.",

        _ => $"No se pudo levantar el túnel: {ex.Message}",
    };

    private string Fallar(SshTunnel tunnel, string mensaje)
    {
        _fallos[tunnel.Id] = mensaje;
        StatusChanged?.Invoke(this, StatusOf(tunnel));
        return mensaje;
    }

    /// <summary>Baja todos los reenvíos y libera el cliente, esperando a que termine un arranque en curso.</summary>
    public async ValueTask DisposeAsync()
    {
        await _puerta.WaitAsync().ConfigureAwait(false);

        try
        {
            List<ForwardedPortLocal> puertos;
            SshClient? cliente;

            lock (_candado)
            {
                puertos = [.. _activos.Values];
                _activos.Clear();
                cliente = _client;
                _client = null;
            }

            foreach (var puerto in puertos)
            {
                LiberarPuerto(cliente, puerto);
            }

            try
            {
                if (cliente is { IsConnected: true })
                {
                    await Task.Run(() => cliente.Disconnect()).ConfigureAwait(false);
                }
            }
            catch (Exception)
            {
            }

            SshSession.Liberar(cliente);
        }
        finally
        {
            _puerta.Release();
        }
    }
}
