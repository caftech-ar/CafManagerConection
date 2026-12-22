using System.Linq;
using System.Runtime.Versioning;
using System.Text;
using System.Windows.Controls.Primitives;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using System.Windows;
using CafManagerConection.App.Bootstrap;
using CafManagerConection.App.Panels;
using CafManagerConection.App.Services;
using CafManagerConection.Domain.Connections;
using CafManagerConection.Domain.Credentials;
using CafManagerConection.Domain.Sessions;
using CafManagerConection.Platform;
using CafManagerConection.Rdp;
using CafManagerConection.Ssh;
using CafManagerConection.Terminal;
using CafManagerConection.UseCases.Abstractions;
using CafManagerConection.UseCases.Connections;
using CafManagerConection.UseCases.Credentials;
using CafManagerConection.UseCases.Inheritance;
using CafManagerConection.App.Themes;

namespace CafManagerConection.App.Views;

/// <summary>Una sesión abierta: el terminal o el cliente RDP, con los paneles del servidor al costado.</summary>
[SupportedOSPlatform("windows")]
public partial class SessionView : UserControl, IHostKeyVerifier, IDisposable
{
    private const double AnchoPanel = 460;

    private readonly CompositionRoot _root;
    private readonly ConnectionRecord _registro;
    private readonly Dictionary<TipoPanel, FrameworkElement> _paneles = [];

    /// <summary>Ancho recordado de cada panel, en memoria para no consultar la base al abrirlo.</summary>
    private Dictionary<string, double> _anchosDePanel = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<TipoPanel, ToggleButton> _accesos = [];

    private SshSession? _ssh;
    private RdpSession? _rdp;
    private TerminalControl? _terminal;
    private SshCommandRunner? _comandos;
    private TunnelHost? _tuneles;
    private PlatformInventory? _inventario;
    private SshSessionRequest? _peticionSsh;
    private RdpSessionRequest? _peticionRdp;
    private Infrastructure.Bitacora.BitacoraDeSesion? _bitacora;
    private StoredCredential? _credencial;

    private readonly DispatcherTimer _volcadoDeBitacora =
        new() { Interval = TimeSpan.FromSeconds(5) };

    /// <summary>Que en este equipo mover la sesión de ventana corta la conexión, aprendido en un intento anterior.</summary>
    private bool _elTrasladoCortaLaSesion;

    private Monitoring.ColectorDeFranja? _colectorDeFranja;
    private readonly DispatcherTimer _relojDeFranja = new();
    private CancellationTokenSource? _corteDeFranja;
    private StatusPanel? _panelEstado;

    /// <summary>Lo que se está tipeando ahora mismo para el pedido de contraseña, o null cuando no hay ningún pedido en curso.</summary>
    private EntradaDeContrasenaInteractiva? _entradaDeContraseña;

    /// <summary>A quién avisarle cuando el pedido de contraseña en curso termine.</summary>
    private TaskCompletionSource<string?>? _tcsContraseña;

    /// <summary>La contraseña que se acaba de escribir a mano, a la espera de saber si la conexión funcionó para poder ofrecer guardarla. Se borra de memoria apenas se usa, sea cual sea el desenlace.</summary>
    private char[]? _contraseñaInteractivaPendiente;

    private string? _usuarioInteractivoPendiente;

    /// <summary>Conexión SFTP del panel de Archivos, cuando se abrió alguna vez.</summary>
    private RemoteFileSession? _archivos;
    private TipoPanel? _abierto;

    /// <summary>Si hay un panel armándose. Cierra la puerta al doble clic.</summary>
    private bool _abriendo;

    /// <summary>Si hay una reconexión en curso. Un segundo clic no arranca otra.</summary>
    private bool _reconectando;
    private bool _dispuesto;

    /// <summary>Si la sesión llegó a Conectada en el intento actual; vuelve a falso al empezar cada intento.</summary>
    private bool _conectoEnEsteIntento;

    /// <summary>Si el terminal quedó a la vista, sin entrada, porque la sesión se cortó después de conectar.</summary>
    private bool _terminalConservado;

    /// <summary>El contenedor de WinForms que aloja el control de RDP; es lo que se mueve entre la pestaña y la ventana propia.</summary>
    private System.Windows.Forms.Control? _contenedorRdp;

    /// <summary>Tapa el control de RDP con el fondo del tema hasta que conecta.</summary>
    private System.Windows.Forms.Control? _cortinaRdp;

    private VentanaDeSesion? _ventanaPropia;
    private RecorteDeLaVentana? _recorte;

    /// <summary>La identidad de Windows ya falló en esta pestaña: el próximo intento pide credenciales.</summary>
    private bool _identidadDeWindowsDescartada;

    /// <summary>Espera a que el tamaño se asiente antes de pedirle al servidor la resolución nueva.</summary>
    private readonly DispatcherTimer _demoraDeResolucion =
        new() { Interval = TimeSpan.FromMilliseconds(400) };

    /// <summary>Demora antes de aplicar lo que se escribió en la barra de búsqueda.</summary>
    private readonly DispatcherTimer _demoraBusqueda = new() { Interval = TimeSpan.FromMilliseconds(150) };

    /// <summary>Arma la vista de una sesión; la conexión no se abre hasta <see cref="ConnectAsync"/>.</summary>
    /// <param name="root">La raíz de composición de la aplicación.</param>
    /// <param name="registro">La conexión a abrir, con sus ajustes.</param>
    public SessionView(CompositionRoot root, ConnectionRecord registro)
    {
        _root = root;
        _registro = registro;

        InitializeComponent();
        PrepararBarraFlotante();
        IsVisibleChanged += AlCambiarLaVisibilidadDeLaPestana;

        _demoraBusqueda.Tick += (_, _) =>
        {
            _demoraBusqueda.Stop();
            EjecutarBusqueda();
        };

        _demoraDeResolucion.Tick += (_, _) =>
        {
            _demoraDeResolucion.Stop();
            AjustarResolucionRemota();
        };
    }

    public Guid ConnectionId => _registro.Connection.Id;

    /// <summary>Nombre con el que se abrió esta sesión, el mismo que muestra su pestaña.</summary>
    public string Nombre => _registro.Connection.Name;

    public SessionState State { get; private set; } = SessionState.Disconnected;

    /// <summary>El motivo con el que la sesión pasó a su estado actual, o null si no hubo fallo.</summary>
    public SessionFailure? UltimoFallo { get; private set; }

    /// <summary>Lo que tardó el saludo en abrir esta sesión. <c>null</c> mientras no haya conectado.</summary>
    public TimeSpan? TardoEnAbrir { get; private set; }

    /// <summary>Hora local en la que quedó conectada, para poder decir hace cuánto.</summary>
    public DateTimeOffset? AbiertaA { get; private set; }

    /// <summary>Bytes recibidos y enviados en esta sesión, o null si no aplica.</summary>
    public (long Recibidos, long Enviados)? Transferencia =>
        _ssh is { } ssh ? (ssh.BytesReceived, ssh.BytesSent) : null;

    /// <summary>Cuántos túneles de esta sesión están activos ahora mismo.</summary>
    public async Task<int> ContarTunelesActivosAsync()
    {
        if (_tuneles is not { } tuneles)
        {
            return 0;
        }

        var definidos = await _root.Tunnels
            .GetForConnectionAsync(ConnectionId).ConfigureAwait(true);

        return definidos.Count(t => tuneles.IsActive(t.Id));
    }

    public event EventHandler<SessionStateChanged>? StateChanged;

    /// <summary>Se apretó F12 con el foco dentro de la sesión.</summary>
    public event EventHandler? PidioConsola;

    /// <summary>Se apretó Ctrl+Tab (1) o Ctrl+Shift+Tab (-1) con el foco dentro de la sesión.</summary>
    public event EventHandler<int>? PidioCambiarDePestana;

    /// <summary>Algo que contar en la barra de estado de la ventana.</summary>
    public event EventHandler<string>? Informo;

    public async Task ConnectAsync()
    {
        _conectoEnEsteIntento = false;

        if (_terminal is not null)
        {
            SoltarElTerminalYElMarco();
        }

        _reintentar.Visibility = Visibility.Collapsed;
        _aviso.Visibility = Visibility.Visible;
        _mensaje.Text = "Conectando…";
        CambiarEstado(SessionState.Connecting, null);

        _anchosDePanel = new Dictionary<string, double>(
            await _root.AppSettings.GetPanelWidthsAsync().ConfigureAwait(true),
            StringComparer.OrdinalIgnoreCase);

        var resolver = await _root.ConnectionService.CreateResolverAsync().ConfigureAwait(true);
        var efectivo = resolver.Resolve(_registro.Connection, _registro.Rdp, _registro.Ssh);

        var conIdentidadDeWindows =
            efectivo.ResolvedUseWindowsIdentity && !_identidadDeWindowsDescartada;

        _credencial?.Dispose();
        _credencial = null;

        if (!conIdentidadDeWindows)
        {
            _credencial = _registro.Connection.Protocol == Protocol.Ssh
                          && efectivo.ResolvedAuthMethod == SshAuthMethod.Password
                ? await ObtenerCredencialGuardadaSinPedirAsync(efectivo).ConfigureAwait(true)
                : await _root.CredentialProvider
                    .GetForConnectionAsync(ConnectionId).ConfigureAwait(true);
        }

        var inicio = DateTimeOffset.UtcNow;

        _root.Logger.ConnectionOpening(
            ConnectionId,
            _registro.Connection.Protocol.ToString(),
            _registro.Connection.Host,
            efectivo.ResolvedPort);

        if (_registro.Connection.Protocol == Protocol.Rdp)
        {
            _elTrasladoCortaLaSesion = await _root.AppSettings
                .GetWindowMoveBreaksSessionAsync().ConfigureAwait(true);

            ConectarRdp(efectivo, inicio, conIdentidadDeWindows);
        }
        else
        {
            await ConectarSshAsync(efectivo, inicio).ConfigureAwait(true);
        }
    }

    /// <summary>Busca la credencial ya guardada para una conexión SSH por contraseña, sin preguntar nada si no está.</summary>
    private async Task<StoredCredential?> ObtenerCredencialGuardadaSinPedirAsync(
        EffectiveSettings efectivo)
    {
        if (!efectivo.Secreto.IsDefined)
        {
            return null;
        }

        try
        {
            var secreto = await _root.Credentials.ReadAsync(efectivo.Secreto.Value)
                .ConfigureAwait(true);

            if (secreto is null)
            {
                return null;
            }

            try
            {
                return new StoredCredential(
                    efectivo.UserName.Value ?? string.Empty, efectivo.Domain.Value, secreto);
            }
            finally
            {
                Array.Clear(secreto);
            }
        }
        catch (CredencialIlegibleException ex)
        {
            _root.Logger.TechnicalError("leer la contraseña guardada de la conexión", ex);
            _mensaje.Text = ex.Message;

            return null;
        }
        catch (VaultCerradoException)
        {
            _mensaje.Text = "El vault está cerrado: la contraseña se pide para esta sesión y no "
                            + "se guarda.";

            return null;
        }
    }

    /// <summary>Vuelve a abrir la conexión desarmando antes la anterior.</summary>
    /// <param name="sender">El botón de reintentar.</param>
    /// <param name="e">Datos del clic, que acá no se usan.</param>
    private void AlReintentar(object sender, RoutedEventArgs e) => _ = ReconectarAsync();

    /// <summary>Cierra la conexión y la vuelve a abrir, sin cerrar la pestaña.</summary>
    public async Task ReconectarAsync()
    {
        if (_dispuesto || _reconectando)
        {
            return;
        }

        _reconectando = true;

        try
        {
            Informar("Cerrando la conexión…");

            DesarmarParaReconectar();

            await ConnectAsync().ConfigureAwait(true);
        }
        finally
        {
            _reconectando = false;
        }
    }

    /// <summary>Deja la sesión como si nunca se hubiera conectado, salvo la credencial y la huella.</summary>
    private void DesarmarParaReconectar()
    {
        SoltarLaConexion();
        SoltarElTerminalYElMarco();
    }

    /// <summary>Suelta lo que depende de la conexión —ssh, rdp, paneles, túneles, archivos, bitácora y franja de métricas— y deja el terminal, su marco y la barra de acciones como están.</summary>
    private void SoltarLaConexion()
    {
        CerrarPanel();

        _marcoSesion.SizeChanged -= AlCambiarElTamanoDeLaSesion;
        _demoraDeResolucion.Stop();

        Aislar(() => _ventanaPropia?.SoltarYCerrar());
        _ventanaPropia = null;

        Aislar(() => _panelEstado?.Detener());
        _panelEstado = null;

        Aislar(() =>
        {
            if (_tuneles is { } tuneles)
            {
                _ = tuneles.DisposeAsync();
            }
        });

        _tuneles = null;

        Aislar(() =>
        {
            if (_comandos is { } comandos)
            {
                _ = comandos.DisposeAsync();
            }
        });

        _comandos = null;
        _inventario = null;
        DescartarLoArmadoSobreElEjecutor();

        _tunelesDefinidos = [];

        Aislar(() =>
        {
            if (_ssh is { } ssh)
            {
                _ = ssh.DisposeAsync();
            }
        });

        _ssh = null;

        Aislar(() => _rdp?.Dispose());
        _rdp = null;

        Aislar(() => _contenedorRdp?.Dispose());
        _contenedorRdp = null;
        _cortinaRdp = null;

        Aislar(CerrarBitacora);
        Aislar(DetenerLaFranja);

        Aislar(() =>
        {
            if (_archivos is { } archivos)
            {
                _ = archivos.DisposeAsync();
            }
        });

        _archivos = null;
        _paneles.Clear();
        _accesos.Clear();
        _barra.Children.Clear();
        _marcoBarra.Visibility = Visibility.Collapsed;
    }

    /// <summary>Dispone el terminal y esconde su marco, la barra de acciones, la búsqueda y la franja de caída.</summary>
    private void SoltarElTerminalYElMarco()
    {
        _terminalConservado = false;
        _franjaDeCaida.Visibility = Visibility.Collapsed;

        Aislar(() => _terminal?.Dispose());
        _terminal = null;

        _barraSesion.Visibility = Visibility.Collapsed;
        _barraFlotante.IsOpen = false;
        _marcoSesion.Visibility = Visibility.Collapsed;
        _host.Child = null;

        _demoraBusqueda.Stop();
        _barraBusqueda.Visibility = Visibility.Collapsed;
    }

    /// <summary>Abre el terminal de la sesión SSH y lo deja conectado a la conexión.</summary>
    /// <param name="efectivo">Los ajustes efectivos de la conexión.</param>
    /// <param name="inicio">El instante en que empezó a conectarse.</param>
    /// <returns>Una tarea que termina cuando la sesión quedó abierta.</returns>
    private async Task ConectarSshAsync(EffectiveSettings efectivo, DateTimeOffset inicio)
    {
        _terminal = new TerminalControl { Dock = System.Windows.Forms.DockStyle.Fill };

        var negro = TerminalPalette.Dark.Background;

        _marcoSesion.Background = new System.Windows.Media.SolidColorBrush(
            System.Windows.Media.Color.FromRgb(negro.R, negro.G, negro.B));

        _host.Margin = new Thickness(14, 6, 0, 10);
        _host.Child = _terminal;

        ArmarBarraDeAcciones();

        var prefs = await _root.AppSettings.GetTerminalPreferencesAsync().ConfigureAwait(true);

        _terminal.ApplyTheme(dark: true, prefs.FontFamily, prefs.FontSize, prefs.ScrollbackLines);

        MedirElTerminal();

        await PrepararBitacoraAsync().ConfigureAwait(true);

        var peticion = new SshSessionRequest(
            ConnectionId,
            _registro.Connection.Host,
            efectivo.ResolvedPort,
            efectivo.UserName.Value ?? string.Empty,
            efectivo.ResolvedAuthMethod,
            efectivo.PrivateKeyPath.Value,
            _registro.Ssh?.KnownHostFingerprint,
            efectivo.ResolvedKeepAliveSeconds,
            _terminal.Columns,
            _terminal.Rows,
            Domain.Settings.Defaults.ConnectionTimeoutSeconds,

            CertificatePath: efectivo.CertificatePath.Value);

        _peticionSsh = peticion;
        _ssh = new SshSession(
            peticion,
            this,
            _root.Logger,
            new PedidoDeContraseñaEnConsola(this),
            _root.Trazas,
            _registro.Connection.Name);

        _ssh.DataReceived += (_, datos) => _terminal?.Write(datos);

        _terminal.UserInput += (_, bytes) =>
        {
            if (_entradaDeContraseña is { } entrada)
            {
                AlTipearEnPedidoDeContraseña(entrada, bytes);
                return;
            }

            if (!_terminalConservado)
            {
                _ssh?.Send(bytes);
            }
        };
        _terminal.PidioDiagnostico += (_, _) => PidioConsola?.Invoke(this, EventArgs.Empty);
        _terminal.PidioPaleta += (_, _) => Dispatcher.BeginInvoke(AbrirPaleta);
        _terminal.PidioBusqueda += (_, _) => Dispatcher.BeginInvoke(AbrirBusqueda);
        _terminal.PidioCambiarDePestana += (_, desplazamiento) =>
            Dispatcher.BeginInvoke(() => PidioCambiarDePestana?.Invoke(this, desplazamiento));
        _terminal.BusquedaActualizada += (_, _) => Dispatcher.BeginInvoke(ActualizarContadorBusqueda);
        _terminal.PidioConfirmarPegado += AlPedirConfirmacionDePegado;
        EnlazarElTituloRemoto(_terminal);

        _terminal.CambioElZoom += (_, puntos) => Dispatcher.BeginInvoke(() =>
        {
            Informar($"Letra en {puntos:0} pt");
            _ = GuardarTamanoDeLetraAsync(puntos);
        });

        _terminal.PidioZoomDeOrigen += (_, _) => Dispatcher.BeginInvoke(
            () => _ = VolverAlTamanoGuardadoAsync());
        _terminal.SizeChangedInCells += (_, tam) => _ssh?.Resize(tam.Columns, tam.Rows);

        var sesion = _ssh;

        sesion.StateChanged += (_, cambio) => Dispatcher.Invoke(() =>
        {
            if (!ReferenceEquals(sesion, _ssh))
            {
                return;
            }

            AlCambiarEstadoSsh(cambio, inicio);
        });

        await _ssh.ConnectAsync(_credencial).ConfigureAwait(true);
    }

    /// <summary>Abre la bitácora de esta sesión, si está activa para esta conexión.</summary>
    private async Task PrepararBitacoraAsync()
    {
        var ajustes = await _root.AppSettings.GetSessionLogSettingsAsync().ConfigureAwait(true);

        var activa = AjustesReservados.Activo(
            _registro.Connection, AjustesReservados.BitacoraDeSesion, ajustes.Activa);

        if (!activa || _terminal is not { } terminal)
        {
            return;
        }

        _bitacora = Infrastructure.Bitacora.BitacoraDeSesion.Abrir(
            CarpetaDeBitacoras(ajustes.Carpeta),
            _registro.Connection.Name,
            DateTimeOffset.Now,
            _root.Logger,
            _registro.Connection.Host);

        if (_bitacora is null)
        {
            return;
        }

        terminal.LineaArchivada += AlArchivarLinea;

        _volcadoDeBitacora.Tick += AlTocarElVolcado;
        _volcadoDeBitacora.Start();
    }

    private void AlTocarElVolcado(object? remitente, EventArgs e) => _bitacora?.Volcar();

    /// <summary>Dónde van las bitácoras: lo configurado, o una subcarpeta junto a los datos de la aplicación.</summary>
    /// <param name="configurada">Carpeta elegida en Preferencias, que puede venir vacía.</param>
    private string CarpetaDeBitacoras(string configurada) =>
        string.IsNullOrWhiteSpace(configurada)
            ? System.IO.Path.Combine(_root.Paths.Root, "bitacoras")
            : configurada;

    private void AlArchivarLinea(object? remitente, string linea) => _bitacora?.Anotar(linea);

    /// <summary>Guarda lo que quedaba en pantalla y cierra el archivo.</summary>
    private void CerrarBitacora()
    {
        // Se desuscribe: DesarmarParaReconectar pasa por acá en cada reconexión y las suscripciones
        // se acumulaban.
        _volcadoDeBitacora.Stop();
        _volcadoDeBitacora.Tick -= AlTocarElVolcado;

        if (_bitacora is not { } bitacora)
        {
            return;
        }

        if (_terminal is { } terminal)
        {
            terminal.LineaArchivada -= AlArchivarLinea;

            foreach (var linea in terminal.LineasEnPantalla)
            {
                bitacora.Anotar(linea);
            }
        }

        bitacora.Dispose();
        _bitacora = null;
    }

    /// <summary>Deja el terminal con su tamaño real antes de pedirle el pseudo-terminal al servidor.</summary>
    private void MedirElTerminal()
    {
        // El marco se muestra recién en Connected, y un elemento colapsado no se mide: la sesion se
        // abria con el 80x24 del constructor de TerminalControl y el servidor dimensionaba su
        // bienvenida a 24 filas.
        var visibilidad = _marcoSesion.Visibility;

        _marcoSesion.Visibility = Visibility.Visible;
        _marcoSesion.UpdateLayout();
        _marcoSesion.Visibility = visibilidad;
    }

    /// <summary>Adaptador entre SshSession y el terminal de esta vista.</summary>
    private sealed class PedidoDeContraseñaEnConsola(SessionView vista) : IInteractivePasswordPrompt
    {
        public Task<string?> PedirAsync(
            string userName, string host, int intento, string? errorPrevio, CancellationToken ct)
            => vista.PedirContraseñaInteractivaAsync(userName, host, errorPrevio);
    }

    /// <summary>Arranca el pedido en el hilo de interfaz y devuelve una tarea que se completa recién cuando el usuario aprieta Enter o Escape.</summary>
    private Task<string?> PedirContraseñaInteractivaAsync(
        string userName, string host, string? errorPrevio)
    {
        var tcs = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);

        Dispatcher.BeginInvoke(() => IniciarEntradaDeContraseña(userName, host, errorPrevio, tcs));

        return tcs.Task;
    }

    private void IniciarEntradaDeContraseña(
        string userName, string host, string? errorPrevio, TaskCompletionSource<string?> tcs)
    {
        if (_dispuesto || _terminal is not { } terminal)
        {
            tcs.TrySetResult(null);
            return;
        }

        _aviso.Visibility = Visibility.Collapsed;
        _marcoSesion.Visibility = Visibility.Visible;

        var texto = new StringBuilder();

        if (errorPrevio is not null)
        {
            texto.Append(errorPrevio).Append("\r\n");
        }

        texto.Append($"Contraseña de {userName}@{host}: ");

        terminal.Write(Encoding.UTF8.GetBytes(texto.ToString()));
        terminal.Focus();

        _usuarioInteractivoPendiente = userName;
        _tcsContraseña = tcs;
        _entradaDeContraseña = new EntradaDeContrasenaInteractiva();
    }

    /// <summary>Recibe lo que se tecleó mientras hay un pedido de contraseña en curso. No se hace eco de nada —ni el texto ni asteriscos—, igual que PuTTY.</summary>
    private void AlTipearEnPedidoDeContraseña(EntradaDeContrasenaInteractiva entrada, byte[] bytes)
    {
        var resultado = entrada.Alimentar(bytes);

        if (resultado == ResultadoDeEntrada.Continua)
        {
            return;
        }

        _entradaDeContraseña = null;
        var tcs = _tcsContraseña;
        _tcsContraseña = null;

        _terminal?.Write("\r\n"u8.ToArray());

        if (resultado == ResultadoDeEntrada.Cancelada)
        {
            entrada.TomarTexto();
            tcs?.TrySetResult(null);
            return;
        }

        var contraseña = entrada.TomarTexto();

        _usuarioInteractivoPendiente ??= string.Empty;
        _contraseñaInteractivaPendiente = contraseña.ToCharArray();

        tcs?.TrySetResult(contraseña);
    }

    /// <summary>Pisa con ceros la credencial descifrada que esta pestaña tenía viva. La sesión
    /// abierta sigue conectada: lo que ya se le entregó a SSH.NET o al control de RDP vive dentro
    /// de ellos y no se puede pisar desde acá.</summary>
    public void PisarCredencialViva()
    {
        _credencial?.Dispose();
        _credencial = null;
    }

    /// <summary>Nombre pendiente de ofrecer para guardar, una vez que ConsolidarCredencialInteractiva ya armó _credencial a partir de lo que se tipeó. null cuando no hay nada que ofrecer —incluida una conexión que nunca pidió nada por consola—.</summary>
    private string? _usuarioParaOfrecerGuardado;

    /// <summary>Pasa la contraseña recién tipeada de _contraseñaInteractivaPendiente a _credencial, síncronamente y apenas la sesión queda conectada.</summary>
    private void ConsolidarCredencialInteractiva()
    {
        if (_contraseñaInteractivaPendiente is not { } contraseña)
        {
            return;
        }

        _contraseñaInteractivaPendiente = null;
        var usuario = _usuarioInteractivoPendiente ?? string.Empty;
        _usuarioInteractivoPendiente = null;

        _credencial?.Dispose();
        _credencial = new StoredCredential(usuario, domain: null, contraseña);
        Array.Clear(contraseña);

        _usuarioParaOfrecerGuardado = usuario;
    }

    /// <summary>Borra de memoria cualquier contraseña tipeada por consola que haya quedado pendiente sin consolidarse en _credencial —porque la conexión terminó en error o se canceló antes de llegar a Conectada—.</summary>
    private void LimpiarContraseñaInteractivaPendiente()
    {
        if (_contraseñaInteractivaPendiente is { } contraseña)
        {
            Array.Clear(contraseña);
            _contraseñaInteractivaPendiente = null;
        }

        _usuarioInteractivoPendiente = null;
        _usuarioParaOfrecerGuardado = null;
    }

    /// <summary>Se va a pegar más de una línea sin que el servidor haya pedido el modo 2004.</summary>
    private void AlPedirConfirmacionDePegado(
        object? origen, Terminal.TerminalControl.ConfirmacionDePegado pregunta)
    {
        if (_terminalConservado)
        {
            pregunta.Aceptado = false;
            return;
        }

        if (Window.GetWindow(this) is not { } ventana)
        {
            return;
        }

        pregunta.Aceptado = Services.Dialogos.Confirmar(
            ventana,
            "Pegar varias líneas",
            $"Se van a pegar {pregunta.Lineas} líneas en «{_registro.Connection.Name}». El servidor no está "
            + "esperando un pegado, así que cada salto de línea va a ejecutarse como si lo "
            + "hubieras tecleado.",
            "Pegar");
    }

    /// <summary>Ofrece guardar en el vault la contraseña tipeada y, si se acepta, escribe sólo el secreto sin tocar la conexión en la base.</summary>
    /// <returns>Tarea que termina cuando se resolvió la oferta; un fallo de escritura se registra y no se propaga.</returns>
    private async Task OfrecerGuardarCredencialAsync()
    {
        if (_usuarioParaOfrecerGuardado is not { } usuario)
        {
            return;
        }

        _usuarioParaOfrecerGuardado = null;

        await Task.Yield();

        if (_dispuesto || Window.GetWindow(this) is not { } ventana)
        {
            return;
        }

        var guardar = Services.Dialogos.Confirmar(
            ventana,
            "Guardar contraseña",
            $"¿Guardar la contraseña de «{usuario}» cifrada en el vault de CMC para no "
            + "volver a pedirla la próxima vez que se conecte?",
            "Guardar");

        if (!guardar || _dispuesto || _credencial is not { HasSecret: true } credencial)
        {
            return;
        }

        try
        {
            await _root.Credentials.WriteAsync(
                ReferenciaDeSecreto.DeConexion(ConnectionId, Protocol.Ssh),
                credencial.Secret.ToArray()).ConfigureAwait(true);

            _registro.Connection.TieneSecreto = true;
        }
        catch (Exception ex)
        {
            _root.Logger.TechnicalError("guardar la contraseña interactiva", ex);
        }
    }

    private async Task GuardarTamanoDeLetraAsync(float puntos)
    {
        try
        {
            var prefs = await _root.AppSettings
                .GetTerminalPreferencesAsync().ConfigureAwait(true);

            await _root.AppSettings.SaveTerminalPreferencesAsync(
                prefs with { FontSize = (int)Math.Round(puntos) }).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            _root.Logger.TechnicalError("guardar el tamaño de letra del terminal", ex);
        }
    }

    /// <summary>Ctrl+0: vuelve al tamaño que está en las preferencias.</summary>
    private async Task VolverAlTamanoGuardadoAsync()
    {
        if (_terminal is not { } terminal)
        {
            return;
        }

        var prefs = await _root.AppSettings.GetTerminalPreferencesAsync().ConfigureAwait(true);

        if (terminal.Zoom(prefs.FontSize - terminal.TamanoDeLetra))
        {
            Informar($"Letra en {prefs.FontSize} pt");
        }
    }

    private void AlCambiarEstadoSsh(SessionStateChanged cambio, DateTimeOffset inicio)
    {
        switch (cambio.State)
        {
            case SessionState.Connected when _terminal is { } terminal:
                _conectoEnEsteIntento = true;
                _aviso.Visibility = Visibility.Collapsed;
                _marcoSesion.Visibility = Visibility.Visible;
                terminal.Focus();

                AnotarLaApertura(inicio);
                _root.Logger.ConnectionSucceeded(ConnectionId, TardoEnAbrir!.Value);

                ConsolidarCredencialInteractiva();

                _ = GuardarConexionExitosaAsync();
                _ = PrepararPanelesAsync();
                _ = LevantarTunelesAutomaticosAsync();
                _ = OfrecerGuardarCredencialAsync();
                break;

            case SessionState.Error:
                LimpiarContraseñaInteractivaPendiente();

                if (Services.TerminalDeSesionCaida.Conservar(cambio.State, _conectoEnEsteIntento))
                {
                    SoltarLaConexion();
                    MostrarCaida(cambio.Failure);
                    break;
                }

                DesarmarParaReconectar();

                MostrarError(cambio.Failure);
                break;

            case SessionState.Disconnected:
                LimpiarContraseñaInteractivaPendiente();
                _marcoSesion.Visibility = Visibility.Collapsed;
                _aviso.Visibility = Visibility.Visible;
                _mensaje.Text = "Sesión cerrada.";
                _reintentar.Visibility = Visibility.Visible;
                break;
        }

        CambiarEstado(cambio.State, cambio.Failure);
    }

    /// <summary>Las huellas de host que el usuario aceptó en esta vista; el rechazo no se recuerda.</summary>
    private readonly HuellasAceptadas _huellasAceptadas = new();

    /// <summary>Resuelve la huella que presenta un servidor: la aceptada antes en esta vista, o la que decida el usuario en el diálogo.</summary>
    /// <param name="connectionId">La conexión que verifica.</param>
    /// <param name="host">El servidor.</param>
    /// <param name="fingerprint">La huella presentada, con formato <c>SHA256:base64</c>.</param>
    /// <param name="known">La huella que traía el pedido al armarse; el diálogo muestra la vigente de la conexión si hay una.</param>
    /// <returns>La decisión sobre la huella.</returns>
    public HostKeyDecision Verify(Guid connectionId, string host, string fingerprint, string? known)
    {
        var conocida = HuellasAceptadas.Conocida(_registro.Ssh?.KnownHostFingerprint, known);

        return _huellasAceptadas.Resolver(
            fingerprint,
            () => Dispatcher.Invoke<HostKeyDecision>(
                () => PreguntarPorLaHuella(host, fingerprint, conocida)));
    }

    /// <summary>Muestra el diálogo de huella de host en el hilo de interfaz.</summary>
    /// <param name="host">El servidor.</param>
    /// <param name="fingerprint">La huella presentada.</param>
    /// <param name="conocida">La huella guardada de la conexión, o null si es la primera vez.</param>
    /// <returns>Rechazar si el usuario cierra el diálogo; aceptar, con o sin recordarla, si la acepta.</returns>
    private HostKeyDecision PreguntarPorLaHuella(string host, string fingerprint, string? conocida)
    {
        var ventana = new HostKeyWindow(host, fingerprint, conocida)
        {
            Owner = Window.GetWindow(this),
        };

        if (ventana.ShowDialog() != true)
        {
            return HostKeyDecision.Reject;
        }

        return ventana.Recordar
            ? HostKeyDecision.AcceptAndRemember
            : HostKeyDecision.Accept;
    }

    private void ConectarRdp(
        EffectiveSettings efectivo, DateTimeOffset inicio, bool conIdentidadDeWindows)
    {
        var peticion = new RdpSessionRequest(
            ConnectionId,
            _registro.Connection.Host,
            efectivo.ResolvedPort,
            efectivo.UserName.Value ?? string.Empty,
            _registro.Rdp?.Domain,
            efectivo.ResolvedClipboardEnabled,
            efectivo.ResolvedModoDeTamano,
            efectivo.ResolvedIgnoreCertificateWarnings,
            Domain.Settings.Defaults.ConnectionTimeoutSeconds,
            conIdentidadDeWindows,
            efectivo.ResolvedRendimiento,
            efectivo.ResolvedTipoDeRed,
            efectivo.ResolvedEscalaDeEscritorio,
            efectivo.ResolvedEscalaDeDispositivo,
            efectivo.ResolvedProgramaInicial,
            efectivo.ResolvedDirectorioDeTrabajo,
            efectivo.ResolvedComoRemoteApp);

        _peticionRdp = peticion;
        var sesionRdp = new RdpSession(peticion);
        _rdp = sesionRdp;

        sesionRdp.StateChanged += (_, cambio) => Dispatcher.Invoke(() =>
        {
            if (ReferenceEquals(sesionRdp, _rdp))
            {
                AlCambiarEstadoRdp(cambio, inicio);
            }
        });

        if (_rdp.CrearControl(_credencial) is not { } control)
        {
            return;
        }

        var contenedor = new System.Windows.Forms.ContainerControl
        {
            Dock = System.Windows.Forms.DockStyle.Fill,
        };

        contenedor.Controls.Add(control);
        contenedor.SizeChanged += (_, _) => RedondearEsquinas(contenedor);
        _contenedorRdp = contenedor;

        var fondo = ColorDelTema("Fondo", System.Drawing.SystemColors.Window);

        _cortinaRdp = new System.Windows.Forms.Label
        {
            Dock = System.Windows.Forms.DockStyle.Fill,
            TextAlign = System.Drawing.ContentAlignment.MiddleCenter,
            Font = new System.Drawing.Font("Segoe UI", 10f),
            Text = $"Conectando con {Nombre}…",
            UseMnemonic = false,
            BackColor = fondo,
            ForeColor = ColorDelTema("TextoTenue", fondo),
        };

        contenedor.Controls.Add(_cortinaRdp);
        _cortinaRdp.BringToFront();

        ArmarBarraDeRdp();

        if (_registro.Rdp?.AbreEnVentanaPropia == true || _elTrasladoCortaLaSesion)
        {
            AbrirEnVentanaPropia(conSesionViva: false);
            ConectarRdpCuandoHayVentana();
            return;
        }

        _host.Margin = default;
        _host.Child = contenedor;
        contenedor.ActiveControl = control;
        _marcoSesion.Visibility = Visibility.Visible;
        _aviso.Visibility = Visibility.Collapsed;

        _marcoSesion.SizeChanged += AlCambiarElTamanoDeLaSesion;

        // Conectar se aplaza un turno: el ActiveX de RDP acepta Connect sin ventana real y Connected se queda en 0 hasta el tiempo límite.
        if (_host.IsLoaded)
        {
            ConectarRdpCuandoHayVentana();
        }
        else
        {
            void AlCargar(object? s, RoutedEventArgs e)
            {
                _host.Loaded -= AlCargar;
                ConectarRdpCuandoHayVentana();
            }

            _host.Loaded += AlCargar;
        }
    }

    /// <summary>Recorta la ventana de RDP con las esquinas del marco de la sesión; el canto de la curva queda sin suavizar.</summary>
    /// <param name="contenedor">El contenedor del control de RDP.</param>
    private void RedondearEsquinas(System.Windows.Forms.Control contenedor)
    {
        var radios = _marcoSesion.CornerRadius;
        var escala = contenedor.DeviceDpi / 96.0;
        int Diametro(double radio) => (int)Math.Round(2 * radio * escala);

        var (ancho, alto) = (contenedor.Width, contenedor.Height);
        var (si, sd, id, ii) = (
            Diametro(radios.TopLeft), Diametro(radios.TopRight),
            Diametro(radios.BottomRight), Diametro(radios.BottomLeft));

        if (ancho <= Math.Max(si + sd, ii + id) || alto <= Math.Max(si + ii, sd + id))
        {
            return;
        }

        using var contorno = new System.Drawing.Drawing2D.GraphicsPath();
        SumarEsquina(contorno, 0, 0, si, 180);
        SumarEsquina(contorno, ancho - sd, 0, sd, 270);
        SumarEsquina(contorno, ancho - id, alto - id, id, 0);
        SumarEsquina(contorno, 0, alto - ii, ii, 90);
        contorno.CloseFigure();

        contenedor.Region = new System.Drawing.Region(contorno);
    }

    /// <summary>Suma al contorno una esquina: el arco si tiene radio, o el vértice si es recta.</summary>
    /// <param name="contorno">El contorno que se va armando en sentido horario.</param>
    /// <param name="x">Izquierda del cuadrado que contiene el arco, o el vértice.</param>
    /// <param name="y">Arriba del cuadrado que contiene el arco, o el vértice.</param>
    /// <param name="diametro">El diámetro del arco en píxeles; 0 para una esquina recta.</param>
    /// <param name="desde">El ángulo donde empieza el arco, en grados.</param>
    private static void SumarEsquina(
        System.Drawing.Drawing2D.GraphicsPath contorno, int x, int y, int diametro, float desde)
    {
        if (diametro > 0)
        {
            contorno.AddArc(x, y, diametro, diametro, desde, 90);
        }
        else
        {
            contorno.AddLine(x, y, x, y);
        }
    }

    /// <summary>Un color del tema para lo que se pinta con WinForms, que no tiene transparencia: se mezcla sobre el fondo dado.</summary>
    /// <param name="clave">La clave del pincel en la paleta.</param>
    /// <param name="fondo">Sobre qué se mezcla; también es lo que se devuelve si la clave no está.</param>
    /// <returns>El color opaco que se ve sobre ese fondo.</returns>
    private System.Drawing.Color ColorDelTema(string clave, System.Drawing.Color fondo)
    {
        if (TryFindResource(clave) is not System.Windows.Media.SolidColorBrush { Color: var c })
        {
            return fondo;
        }

        var opacidad = c.A / 255.0;
        int Mezclar(byte frente, byte atras) => (int)Math.Round(frente * opacidad + atras * (1 - opacidad));

        return System.Drawing.Color.FromArgb(Mezclar(c.R, fondo.R), Mezclar(c.G, fondo.G), Mezclar(c.B, fondo.B));
    }

    /// <summary>Destapa el control de RDP una vez conectado.</summary>
    private void QuitarCortinaDeRdp()
    {
        _cortinaRdp?.Dispose();
        _cortinaRdp = null;
    }

    /// <summary>Pide la conexión RDP una vez que el host tiene ventana de verdad.</summary>
    private void ConectarRdpCuandoHayVentana() =>
        Dispatcher.BeginInvoke(
            System.Windows.Threading.DispatcherPriority.ContextIdle,
            new Action(() =>
            {
                if (!_dispuesto)
                {
                    _rdp?.PrepararYConectar(_credencial);
                }
            }));

    private void AlCambiarEstadoRdp(SessionStateChanged cambio, DateTimeOffset inicio)
    {
        var enLaPestana = _ventanaPropia is null;

        switch (cambio.State)
        {
            case SessionState.Connected:
                QuitarCortinaDeRdp();

                if (enLaPestana)
                {
                    _aviso.Visibility = Visibility.Collapsed;
                    _marcoSesion.Visibility = Visibility.Visible;
                }

                AnotarLaApertura(inicio);
                _root.Logger.ConnectionSucceeded(ConnectionId, TardoEnAbrir!.Value);
                _ = GuardarConexionExitosaAsync();
                break;

            case SessionState.Error:
                if (CaerAlPedidoDeCredenciales(cambio.Failure))
                {
                    return;
                }

                MostrarError(cambio.Failure);
                break;

            case SessionState.Disconnected:
                _marcoSesion.Visibility = Visibility.Collapsed;
                _aviso.Visibility = Visibility.Visible;
                _mensaje.Text = "Sesión cerrada.";
                _reintentar.Visibility = Visibility.Visible;
                break;
        }

        CambiarEstado(cambio.State, cambio.Failure);
    }

    /// <summary>Fuera del dominio o contra un servidor que no confía, la identidad de Windows se descarta y la conexión se reintenta pidiendo credenciales en lugar de fallar.</summary>
    private bool CaerAlPedidoDeCredenciales(SessionFailure? fallo)
    {
        if (_dispuesto
            || _rdp is not { } rdp
            || fallo is null
            || !RdpSession.ConvieneCaerAlPedidoDeCredenciales(
                rdp.UsaIdentidadDeWindows, rdp.LlegoAConectar, fallo.Reason))
        {
            return false;
        }

        _identidadDeWindowsDescartada = true;

        _root.Logger.ConnectionFailed(ConnectionId, fallo.Reason, fallo.TechnicalDetail);

        _mensaje.Text = "El servidor no aceptó la identidad de Windows. "
                        + "Se piden las credenciales.";

        _aviso.Visibility = Visibility.Visible;
        _marcoSesion.Visibility = Visibility.Collapsed;
        _reintentar.Visibility = Visibility.Collapsed;

        // La reconexión espera un turno del despachador: el fallo llega del sondeo del propio ActiveX y desarmarlo dentro de ese callback lanza InvalidComObjectException desde RdpClientHost.
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => _ = ReconectarAsync()));

        return true;
    }

    private IconoVectorial? _iconoPantallaCompleta;

    /// <summary>Llena la barra de una sesión RDP la primera vez y la muestra.</summary>
    private void ArmarBarraDeRdp()
    {
        if (_accionesSesion.Children.Count == 0)
        {
            AclararLaBarraDeRdp();

            _iconoPantallaCompleta = AgregarAccionDeRdp(
                IconosDeLaInterfaz.PantallaCompleta,
                "Pantalla completa dentro de la aplicación",
                AlternarPantallaCompleta);

            AgregarAccionDeRdp(
                IconosDeLaInterfaz.VentanaPropia,
                "Sacar la sesión a una ventana propia",
                SacarAVentanaPropia);

            AgregarHerramientasDeRdp();
        }

        _barraSesion.Visibility = Visibility.Visible;
    }

    /// <summary>Pasa la barra a los colores sólidos del tema, porque en RDP flota sobre el escritorio remoto y no sobre el terminal negro.</summary>
    private void AclararLaBarraDeRdp()
    {
        _barraSesion.SetResourceReference(Border.BackgroundProperty, "Lateral");
        _barraSesion.SetResourceReference(Border.BorderBrushProperty, "Borde");
    }

    /// <summary>Un botón por herramienta externa instalada que atienda RDP.</summary>
    private void AgregarHerramientasDeRdp()
    {
        var instaladas = _root.Herramientas.Instaladas
            .Where(h => Infrastructure.ProtocolosDeHerramienta.Atiende(
                h, Domain.Connections.Protocol.Rdp));

        foreach (var herramienta in instaladas)
        {
            var nombre = Services.LanzadorExterno.Nombre(herramienta);
            var cual = herramienta;

            AgregarAccionDeRdp(
                IconosDeLaInterfaz.TerminalExterna,
                $"Abrir este servidor en {nombre}",
                () => _ = AbrirRdpEnAsync(cual));
        }
    }

    /// <summary>Lanza la herramienta con el host y el puerto de esta sesión, nunca con la contraseña, y avisa hasta que muestra su ventana.</summary>
    /// <param name="herramienta">La herramienta.</param>
    /// <returns>Termina cuando la herramienta mostró su ventana o no se pudo lanzar.</returns>
    private async Task AbrirRdpEnAsync(Infrastructure.HerramientaExterna herramienta)
    {
        if (_peticionRdp is not { } peticion
            || _root.Herramientas.Ruta(herramienta) is not { } ejecutable)
        {
            return;
        }

        var destino = new Infrastructure.DestinoRemoto(peticion.Host, peticion.Port);

        Informar(Services.LanzadorExterno.Abriendo(herramienta));

        var error = await Services.LanzadorExterno.AbrirAsync(herramienta, ejecutable, destino)
            .ConfigureAwait(true);

        Informar(error ?? $"{Services.LanzadorExterno.Nombre(herramienta)} abierto");
    }

    /// <summary>Suma a la barra de RDP un botón de icono con los colores del tema.</summary>
    /// <param name="icono">La clave del icono en <see cref="IconosDeLaInterfaz"/>.</param>
    /// <param name="ayuda">El texto de ayuda del botón.</param>
    /// <param name="accion">Lo que hace al tocarlo.</param>
    /// <returns>El icono, para cambiarlo después.</returns>
    private IconoVectorial AgregarAccionDeRdp(
        string icono, string ayuda, Action accion)
    {
        var dibujo = new IconoVectorial
        {
            Clave = icono,
            Tamano = 15,
        };

        dibujo.SetResourceReference(IconoVectorial.PincelProperty, "TextoTenue");

        var boton = new Button
        {
            Style = (Style)FindResource("BotonTenue"),
            Width = 30,
            Height = 24,
            Padding = new Thickness(0),
            ToolTip = ayuda,
            Content = dibujo,
        };

        System.Windows.Automation.AutomationProperties.SetName(boton, ayuda);
        ToolTipService.SetInitialShowDelay(boton, PanelInventario.DemoraDeLaAyuda);

        boton.Click += (_, _) => accion();
        _accionesSesion.Children.Add(boton);

        return dibujo;
    }

    /// <summary>La sesión ocupa toda la ventana, sin el árbol al costado, y volver la deja como estaba sin reconectar: no mueve el control de lugar.</summary>
    private void AlternarPantallaCompleta()
    {
        if (_recorte is { } recorte)
        {
            recorte.Deshacer();
            _recorte = null;
            MostrarIconoDePantallaCompleta(ampliada: false);
            Informar("Sesión restaurada");
            return;
        }

        if (_ventanaPropia is { } propia)
        {
            propia.WindowState = WindowState.Maximized;
            propia.Activate();
            return;
        }

        _recorte = RecorteDeLaVentana.Aplicar(this);

        if (_recorte is null)
        {
            Informar("No se pudo ampliar la sesión");
            return;
        }

        MostrarIconoDePantallaCompleta(ampliada: true);
        Informar("Sesión a pantalla completa; el mismo botón la devuelve");
    }

    private void MostrarIconoDePantallaCompleta(bool ampliada)
    {
        if (_iconoPantallaCompleta is { } dibujo)
        {
            dibujo.Clave = ampliada
                ? IconosDeLaInterfaz.RestaurarTamano
                : IconosDeLaInterfaz.PantallaCompleta;
        }
    }

    private void SacarAVentanaPropia()
    {
        if (_ventanaPropia is { } abierta)
        {
            abierta.Activate();
            return;
        }

        if (_recorte is { } recorte)
        {
            recorte.Deshacer();
            _recorte = null;
            MostrarIconoDePantallaCompleta(ampliada: false);
        }

        AbrirEnVentanaPropia(conSesionViva: State == SessionState.Connected);
    }

    /// <summary>Mueve el control de RDP a una ventana propia sin reconectar: los dos <c>WindowsFormsHost</c> viven en el mismo hilo de interfaz, que es lo que hace posible reparentar un ActiveX con afinidad de hilo.</summary>
    private void AbrirEnVentanaPropia(bool conSesionViva)
    {
        if (_contenedorRdp is not { } contenedor)
        {
            return;
        }

        var ventana = new VentanaDeSesion(_registro.Connection.Name)
        {
            Owner = Window.GetWindow(this),
        };

        ventana.Devolvio += (_, _) => DevolverDeLaVentanaPropia();

        _ventanaPropia = ventana;

        if (conSesionViva)
        {
            _rdp?.SuspenderVigilancia();
        }

        _marcoSesion.SizeChanged -= AlCambiarElTamanoDeLaSesion;
        _host.Child = null;

        ventana.Show();
        ventana.Alojar(contenedor);
        ventana.SizeChanged += AlCambiarElTamanoDeLaSesion;

        _marcoSesion.Visibility = Visibility.Collapsed;
        _aviso.Visibility = Visibility.Visible;
        _reintentar.Visibility = Visibility.Collapsed;
        _mensaje.Text = "Esta sesión está en su propia ventana. Cerrá esa ventana para "
                        + "devolverla a esta pestaña.";

        if (conSesionViva)
        {
            ComprobarQueElTrasladoNoCortoLaSesion();
        }
    }

    /// <summary>La pestaña queda reservada mientras la sesión está afuera; al cerrarse la ventana vuelve a alojarla.</summary>
    private void DevolverDeLaVentanaPropia()
    {
        _ventanaPropia = null;

        if (_dispuesto || _contenedorRdp is not { } contenedor)
        {
            return;
        }

        _rdp?.SuspenderVigilancia();

        _host.Margin = default;
        _host.Child = contenedor;
        _marcoSesion.Visibility = Visibility.Visible;
        _aviso.Visibility = Visibility.Collapsed;
        _marcoSesion.SizeChanged += AlCambiarElTamanoDeLaSesion;

        ComprobarQueElTrasladoNoCortoLaSesion();
    }

    /// <summary>Al segundo y medio se le pregunta al control si sigue conectado: si el traslado la cortó, se dice; no se reconecta por atrás.</summary>
    private void ComprobarQueElTrasladoNoCortoLaSesion()
    {
        var reloj = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1500) };

        reloj.Tick += (_, _) =>
        {
            reloj.Stop();

            if (_dispuesto || _rdp is not { } rdp)
            {
                return;
            }

            rdp.RetomarVigilancia();

            if (rdp.SigueConectado)
            {
                AjustarResolucionRemota();
                return;
            }

            AnotarQueElTrasladoNoSobrevive();
        };

        reloj.Start();
    }

    /// <summary>El intercambio en caliente no sobrevivió en este equipo: de acá en más las sesiones arrancan en su ventana propia y no se mueven.</summary>
    private void AnotarQueElTrasladoNoSobrevive()
    {
        Aislar(() => _ventanaPropia?.SoltarYCerrar());
        _ventanaPropia = null;

        _mensaje.Text = "Mover la sesión de ventana cortó la conexión con el servidor. "
                        + "De ahora en más esta conexión se abre directamente en su propia "
                        + "ventana, sin moverse.";

        _aviso.Visibility = Visibility.Visible;
        _marcoSesion.Visibility = Visibility.Collapsed;
        _reintentar.Visibility = Visibility.Visible;

        _root.Logger.ConnectionFailed(
            ConnectionId,
            SessionFailureReason.UnexpectedDisconnect,
            "El control de RDP no sobrevivió al cambio de ventana.");

        // Va a los ajustes de la aplicación y no a la conexión: que el control de RDP no sobreviva
        // al cambio de ventana es propiedad de este equipo, y la bandera de la conexión es la
        // preferencia que el usuario marca en el editor.
        _ = _root.AppSettings.SaveWindowMoveBreaksSessionAsync(true);
    }

    private void AlCambiarElTamanoDeLaSesion(object sender, SizeChangedEventArgs e)
    {
        _demoraDeResolucion.Stop();
        _demoraDeResolucion.Start();
    }

    /// <summary>Le pide al servidor la resolución del tamaño real del control, para que maximizar no deje una imagen escalada.</summary>
    private void AjustarResolucionRemota()
    {
        if (_rdp is not { } rdp || _contenedorRdp is not { } contenedor)
        {
            return;
        }

        if (contenedor.Width > 0 && contenedor.Height > 0)
        {
            rdp.Resize(contenedor.Width, contenedor.Height);
        }
    }

    /// <summary>Esconde todo lo que rodea a un elemento dentro de su ventana y lo devuelve como estaba. Recorre el árbol lógico y no el visual: así no entra en las plantillas de control.</summary>
    private sealed class RecorteDeLaVentana
    {
        private readonly List<UIElement> _escondidos = [];

        private readonly List<(ColumnDefinition Columna, GridLength Ancho, double Minimo)>
            _columnas = [];

        private readonly List<(RowDefinition Fila, GridLength Alto, double Minimo)> _filas = [];

        public static RecorteDeLaVentana? Aplicar(FrameworkElement foco)
        {
            if (Window.GetWindow(foco) is null)
            {
                return null;
            }

            var recorte = new RecorteDeLaVentana();
            DependencyObject actual = foco;

            while (LogicalTreeHelper.GetParent(actual) is { } padre)
            {
                recorte.Recortar(padre, actual);
                actual = padre;

                if (padre is Window)
                {
                    break;
                }
            }

            return recorte;
        }

        public void Deshacer()
        {
            foreach (var elemento in _escondidos)
            {
                elemento.Visibility = Visibility.Visible;
            }

            foreach (var (columna, ancho, minimo) in _columnas)
            {
                columna.Width = ancho;
                columna.MinWidth = minimo;
            }

            foreach (var (fila, alto, minimo) in _filas)
            {
                fila.Height = alto;
                fila.MinHeight = minimo;
            }

            _escondidos.Clear();
            _columnas.Clear();
            _filas.Clear();
        }

        private void Recortar(DependencyObject padre, DependencyObject hijo)
        {
            // Las otras pestañas no se esconden: sin sus cabeceras no habría cómo volver a ellas.
            if (padre is not TabControl)
            {
                foreach (var hermano in LogicalTreeHelper.GetChildren(padre).OfType<UIElement>())
                {
                    if (!ReferenceEquals(hermano, hijo)
                        && hermano.Visibility == Visibility.Visible)
                    {
                        _escondidos.Add(hermano);
                        hermano.Visibility = Visibility.Collapsed;
                    }
                }
            }

            if (padre is Grid grilla && hijo is FrameworkElement elemento)
            {
                Encoger(grilla, elemento);
            }
        }

        /// <summary>Esconder el elemento no alcanza: una columna con MinWidth sigue ocupando su lugar.</summary>
        private void Encoger(Grid grilla, FrameworkElement elemento)
        {
            var columna = Grid.GetColumn(elemento);
            var columnas = Grid.GetColumnSpan(elemento);
            var fila = Grid.GetRow(elemento);
            var filas = Grid.GetRowSpan(elemento);

            for (var i = 0; i < grilla.ColumnDefinitions.Count; i++)
            {
                if (i >= columna && i < columna + columnas)
                {
                    continue;
                }

                var pista = grilla.ColumnDefinitions[i];
                _columnas.Add((pista, pista.Width, pista.MinWidth));
                pista.MinWidth = 0;
                pista.Width = new GridLength(0);
            }

            for (var i = 0; i < grilla.RowDefinitions.Count; i++)
            {
                if (i >= fila && i < fila + filas)
                {
                    continue;
                }

                var pista = grilla.RowDefinitions[i];
                _filas.Add((pista, pista.Height, pista.MinHeight));
                pista.MinHeight = 0;
                pista.Height = new GridLength(0);
            }
        }
    }

    private void AnotarLaApertura(DateTimeOffset inicio)
    {
        TardoEnAbrir = DateTimeOffset.UtcNow - inicio;
        AbiertaA = DateTimeOffset.Now;
    }

    private void CambiarEstado(SessionState estado, SessionFailure? fallo)
    {
        State = estado;
        UltimoFallo = fallo;
        MostrarElProgreso(estado == SessionState.Connecting);
        StateChanged?.Invoke(this, new SessionStateChanged(estado, fallo));
    }

    /// <summary>Muestra u oculta el indicador de progreso del aviso, y lo anima sólo mientras se ve.</summary>
    /// <param name="visible">Verdadero mientras la sesión está conectando.</param>
    private void MostrarElProgreso(bool visible)
    {
        _progreso.IsIndeterminate = visible;
        _progreso.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Deja el terminal a la vista, sin entrada, y muestra en una franja el motivo del corte con el botón para reintentar.</summary>
    /// <param name="fallo">El motivo del corte, o null si la sesión no lo informó.</param>
    private void MostrarCaida(SessionFailure? fallo)
    {
        _terminalConservado = true;
        _textoDeCaida.Text = Services.TerminalDeSesionCaida.TextoDeLaFranja(fallo);
        _franjaDeCaida.Visibility = Visibility.Visible;
        _aviso.Visibility = Visibility.Collapsed;
        _marcoSesion.Visibility = Visibility.Visible;
        MostrarElProgreso(false);

        _root.Logger.ConnectionFailed(
            ConnectionId,
            fallo?.Reason ?? SessionFailureReason.Other,
            fallo?.TechnicalDetail);
    }

    private void MostrarError(SessionFailure? fallo)
    {
        _marcoSesion.Visibility = Visibility.Collapsed;
        _aviso.Visibility = Visibility.Visible;
        _reintentar.Visibility = Visibility.Visible;
        MostrarElProgreso(false);

        _mensaje.Text = fallo is null
            ? "No se pudo conectar."
            : $"{fallo.UserMessage}{Environment.NewLine}{Environment.NewLine}{fallo.SuggestedAction}";

        _root.Logger.ConnectionFailed(
            ConnectionId,
            fallo?.Reason ?? SessionFailureReason.Other,
            fallo?.TechnicalDetail);
    }

    private async Task GuardarConexionExitosaAsync()
    {
        try
        {
            if (_ssh?.FingerprintToRemember is { } huella && _registro.Ssh is { } ssh)
            {
                ssh.KnownHostFingerprint = huella;

                await _root.Connections
                    .SetKnownHostFingerprintAsync(ConnectionId, huella).ConfigureAwait(true);
            }
        }
        catch (Exception ex)
        {
            _root.Logger.TechnicalError("registrar la conexión exitosa", ex);
        }
    }

    public void Dispose()
    {
        if (_dispuesto)
        {
            return;
        }

        _dispuesto = true;
        _demoraBusqueda.Stop();
        _demoraDeResolucion.Stop();
        Aislar(DejarDeVigilarElPuntero);

        // Cerrar la pestaña es el final normal de una sesión: sin esto la bitácora perdía su cola
        // —vuelca cada 5 s— y el reloj de la franja seguía muestreando sobre el canal ya dispuesto.
        Aislar(CerrarBitacora);
        Aislar(DetenerLaFranja);

        Aislar(() => _recorte?.Deshacer());
        _recorte = null;

        Aislar(() => _ventanaPropia?.SoltarYCerrar());
        _ventanaPropia = null;

        Aislar(() => _tcsContraseña?.TrySetResult(null));
        Aislar(LimpiarContraseñaInteractivaPendiente);

        Aislar(() => _panelEstado?.Detener());
        Aislar(() => _panelProcesos?.Detener());

        var rdpDeLaVista = _rdp;
        _rdp = null;
        Aislar(() => rdpDeLaVista?.Dispose());
        Aislar(() => _contenedorRdp?.Dispose());

        Aislar(() =>
        {
            if (_tuneles is { } tuneles)
            {
                _ = tuneles.DisposeAsync();
            }
        });

        Aislar(() =>
        {
            if (_comandos is { } comandos)
            {
                _ = comandos.DisposeAsync();
            }
        });

        var sshDeLaVista = _ssh;
        _ssh = null;

        Aislar(() =>
        {
            if (sshDeLaVista is not null)
            {
                _ = sshDeLaVista.DisposeAsync();
            }
        });

        Aislar(() =>
        {
            if (_archivos is { } archivos)
            {
                _ = archivos.DisposeAsync();
            }
        });

        Aislar(() => _terminal?.Dispose());
        Aislar(() => _credencial?.Dispose());

        GC.SuppressFinalize(this);
    }

    /// <summary>Corre un paso del cierre sin dejar que su fallo impida los siguientes.</summary>
    private void Aislar(Action paso)
    {
        try
        {
            paso();
        }
        catch (Exception ex)
        {
            _root.Logger.TechnicalError("cerrar la sesión", ex);
        }
    }

    /// <summary>Abre la barra de búsqueda sobre el terminal actual. La pide TerminalControl con Ctrl+Shift+F —Ctrl+F queda para el servidor (less, vim, readline); el control de WinForms se queda con la combinación antes de que llegue a la ventana—.</summary>
    private void AbrirBusqueda()
    {
        if (_terminal is null)
        {
            return;
        }

        _barraBusqueda.Visibility = Visibility.Visible;

        _textoBusqueda.SelectAll();
        _textoBusqueda.Focus();
        Keyboard.Focus(_textoBusqueda);

        if (_textoBusqueda.Text.Length > 0)
        {
            EjecutarBusqueda();
        }
    }

    private void AlCambiarTextoDeBusqueda(object sender, TextChangedEventArgs e)
    {
        _demoraBusqueda.Stop();
        _demoraBusqueda.Start();
    }

    private void AlTeclearEnBusqueda(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Escape:
                CerrarBusqueda();
                e.Handled = true;
                break;

            case Key.Enter when Keyboard.Modifiers.HasFlag(ModifierKeys.Shift):
                FlushBusquedaPendiente();
                _terminal?.BusquedaAnterior();
                ActualizarContadorBusqueda();
                e.Handled = true;
                break;

            case Key.Enter:
                FlushBusquedaPendiente();
                _terminal?.BusquedaSiguiente();
                ActualizarContadorBusqueda();
                e.Handled = true;
                break;
        }
    }

    private void FlushBusquedaPendiente()
    {
        if (!_demoraBusqueda.IsEnabled)
        {
            return;
        }

        _demoraBusqueda.Stop();
        EjecutarBusqueda();
    }

    private void EjecutarBusqueda()
    {
        _terminal?.Buscar(_textoBusqueda.Text);
        ActualizarContadorBusqueda();
    }

    private void AlPedirCoincidenciaAnterior(object sender, RoutedEventArgs e)
    {
        FlushBusquedaPendiente();
        _terminal?.BusquedaAnterior();
        ActualizarContadorBusqueda();
        _textoBusqueda.Focus();
    }

    private void AlPedirCoincidenciaSiguiente(object sender, RoutedEventArgs e)
    {
        FlushBusquedaPendiente();
        _terminal?.BusquedaSiguiente();
        ActualizarContadorBusqueda();
        _textoBusqueda.Focus();
    }

    private void AlCerrarBusqueda(object sender, RoutedEventArgs e) => CerrarBusqueda();

    private void CerrarBusqueda()
    {
        _demoraBusqueda.Stop();
        _barraBusqueda.Visibility = Visibility.Collapsed;
        _terminal?.Buscar(string.Empty);
        _terminal?.Focus();
    }

    private void ActualizarContadorBusqueda()
    {
        if (_terminal is not { } terminal)
        {
            return;
        }

        _contadorBusqueda.Text = _textoBusqueda.Text.Length == 0
            ? string.Empty
            : terminal.TotalCoincidencias == 0
                ? "Sin coincidencias"
                : $"{terminal.CoincidenciaActual} de {terminal.TotalCoincidencias}";
    }
}
