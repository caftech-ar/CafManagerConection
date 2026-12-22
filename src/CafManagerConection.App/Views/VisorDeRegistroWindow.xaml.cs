using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using CafManagerConection.App.Themes;
using CafManagerConection.Platform;
using CafManagerConection.Terminal;

namespace CafManagerConection.App.Views;

/// <summary>De dónde saca un visor el registro que muestra: leerlo entero, decir qué archivos mira y seguirlos.</summary>
public interface IFuenteDeRegistro
{
    string Titulo { get; }

    /// <summary>Por qué no se puede seguir en vivo, cuando <see cref="SeguirAsync"/> devolvió null.</summary>
    string? PorQueNoSigue { get; }

    Task<InventoryResult<string>> LeerAsync(CancellationToken ct = default);

    Task<IReadOnlyList<ArchivoSeguido>> ArchivosAsync(CancellationToken ct = default);

    /// <returns>El canal abierto, o null si esta fuente no se puede seguir.</returns>
    Task<IAsyncDisposable?> SeguirAsync(
        Action<string> onLinea, Action<string?> onCerrado, CancellationToken ct = default);

    /// <summary>Si el canal en vivo entrega al abrirse las últimas líneas, de modo que la lectura aparte sólo sirve de respaldo cuando no hay canal.</summary>
    bool SeguirIncluyeLoPrevio => false;
}

/// <summary>Una fuente cuyo registro se puede acotar por cantidad, ventana de tiempo, marcas de hora, texto y servicio.</summary>
public interface IFuenteAcotable : IFuenteDeRegistro
{
    /// <summary>Cómo se acota lo que se lee y se sigue; el visor la reemplaza antes de cada lectura.</summary>
    OpcionesDeRegistro Opciones { get; set; }

    /// <summary>Los servicios que se pueden elegir; vacía si la fuente no se divide por servicio.</summary>
    /// <param name="ct">Cancela la consulta.</param>
    /// <returns>Los nombres de servicio, ordenados.</returns>
    Task<IReadOnlyList<string>> ServiciosAsync(CancellationToken ct = default);
}

/// <summary>Visor de un registro remoto que se sigue en vivo, declara qué archivos mira y avisa cuando algo se rompe.</summary>
[SupportedOSPlatform("windows")]
public partial class VisorDeRegistroWindow : Window
{
    private const int FrecuenciaDeFechasSegundos = 30;
    private const int MilisegundosPorLote = 200;
    private const int LineasPorLote = 2000;

    private readonly IFuenteDeRegistro _fuente;
    private readonly DispatcherTimer _fechas;
    private readonly DispatcherTimer _lote;
    private readonly ConcurrentQueue<string> _entrantes = new();
    private readonly StringBuilder _copia = new();
    private readonly StringBuilder _pendiente = new();

    private TerminalControl? _terminal;
    private IAsyncDisposable? _canal;
    private CancellationTokenSource? _ctsCanal;
    private bool _listo;
    private bool _quiereSeguir = true;
    private int _lineas;
    private int _errores;
    private string? _cierrePropio;

    /// <summary>Arma el visor de la fuente indicada, con el foco inicial en el campo de búsqueda.</summary>
    /// <param name="fuente">De dónde sale el registro que se sigue.</param>
    private VisorDeRegistroWindow(IFuenteDeRegistro fuente)
    {
        _fuente = fuente;

        InitializeComponent();

        Title = fuente.Titulo;
        _titulo.Text = fuente.Titulo;

        _fechas = new DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(FrecuenciaDeFechasSegundos),
        };

        _fechas.Tick += async (_, _) => await DeclararArchivosAsync().ConfigureAwait(true);

        _lote = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(MilisegundosPorLote),
        };

        _lote.Tick += (_, _) => ProcesarEntrantes(LineasPorLote);
        _lote.Start();

        PrepararOpciones();
        CrearTerminal();

        _host.Loaded += (_, _) => Volcar();

        Loaded += (_, _) => _buscar.Focus();
        Loaded += async (_, _) => await ArrancarAsync().ConfigureAwait(true);
        Closed += async (_, _) => await CerrarCanalAsync().ConfigureAwait(false);
    }

    /// <summary>Crea el terminal que muestra el registro, reemplazando el anterior, y deja el contador de búsqueda al día cuando el terminal rehace la búsqueda.</summary>
    private void CrearTerminal()
    {
        _terminal?.Dispose();

        _terminal = new TerminalControl
        {
            Dock = System.Windows.Forms.DockStyle.Fill,
            ConservarDesplazamiento = true,
        };

        _terminal.ApplyTheme(dark: true, "Cascadia Mono", 10, scrollback: 5000);
        _terminal.BusquedaActualizada += (_, _) => Dispatcher.BeginInvoke(MostrarResultadoDeLaBusqueda);

        _host.Child = _terminal;
    }

    /// <summary>Muestra las opciones de acotado sólo si la fuente las admite y las deja en los valores de la fuente.</summary>
    private void PrepararOpciones()
    {
        if (_fuente is not IFuenteAcotable acotable)
        {
            return;
        }

        _acotar.Visibility = Visibility.Visible;
        _cantidad.SelectedItem = ItemConTag(_cantidad, acotable.Opciones.Lineas.ToString()) ?? _cantidad.Items[1];
        _ventana.SelectedItem = ItemConTag(_ventana, acotable.Opciones.Desde ?? string.Empty) ?? _ventana.Items[0];
        _conHora.IsChecked = acotable.Opciones.ConHora;
        _filtro.Text = acotable.Opciones.Texto ?? string.Empty;
    }

    /// <summary>Busca en un combo el elemento cuyo Tag es el valor indicado.</summary>
    /// <param name="combo">El combo.</param>
    /// <param name="valor">El Tag buscado.</param>
    /// <returns>El elemento, o null si el combo no lo ofrece.</returns>
    private static ComboBoxItem? ItemConTag(ComboBox combo, string valor) =>
        combo.Items.OfType<ComboBoxItem>().FirstOrDefault(i => Equals(i.Tag, valor));

    /// <summary>El Tag del elemento elegido en un combo.</summary>
    /// <param name="combo">El combo.</param>
    /// <returns>El Tag como texto, o vacío si no hay elemento elegido.</returns>
    private static string TagElegido(ComboBox combo) =>
        (combo.SelectedItem as ComboBoxItem)?.Tag as string ?? string.Empty;

    /// <summary>Convierte el texto vacío en null, que es como las opciones dicen «sin acotar».</summary>
    /// <param name="texto">El texto elegido.</param>
    /// <returns>El texto, o null si está vacío.</returns>
    private static string? ConVacioComoNulo(string texto) => texto.Length > 0 ? texto : null;

    /// <summary>Ofrece los servicios del stack en el selector, con «todos» como primera opción.</summary>
    private async Task CargarServiciosAsync()
    {
        if (_fuente is not IFuenteAcotable acotable || _servicio.Items.Count > 0)
        {
            return;
        }

        var servicios = await acotable.ServiciosAsync().ConfigureAwait(true);

        if (servicios.Count == 0)
        {
            return;
        }

        _servicio.Items.Add(new ComboBoxItem { Content = "todos", Tag = string.Empty });

        foreach (var servicio in servicios)
        {
            _servicio.Items.Add(new ComboBoxItem { Content = servicio, Tag = servicio });
        }

        _servicio.SelectedItem = ItemConTag(_servicio, acotable.Opciones.Servicio ?? string.Empty)
                                 ?? _servicio.Items[0];

        _filaServicio.Visibility = Visibility.Visible;
    }

    /// <summary>Pasa a la fuente lo que el usuario eligió en las opciones.</summary>
    /// <returns>El motivo por el que no se puede leer así, o null si las opciones son válidas.</returns>
    private string? TomarOpciones()
    {
        if (_fuente is not IFuenteAcotable acotable)
        {
            return null;
        }

        var lineas = int.TryParse(
            TagElegido(_cantidad), System.Globalization.CultureInfo.InvariantCulture, out var cantidad)
            ? cantidad
            : ComandosDeRegistro.LineasPorOmision;

        var opciones = new OpcionesDeRegistro(
            lineas,
            ConVacioComoNulo(TagElegido(_ventana)),
            _conHora.IsChecked == true,
            ConVacioComoNulo(_filtro.Text),
            ConVacioComoNulo(TagElegido(_servicio)));

        if (ComandosDeRegistro.Validar(opciones) is { } problema)
        {
            return problema;
        }

        acotable.Opciones = opciones;

        return null;
    }

    /// <summary>Abre el registro: el canal en vivo si ya entrega las últimas líneas, y si no, la lectura aparte y después el canal.</summary>
    /// <param name="seguir">Si además de leer se sigue en vivo.</param>
    private async Task CargarAsync(bool seguir)
    {
        if (TomarOpciones() is { } problema)
        {
            _estado.Text = problema;
            Avisar(problema);
            return;
        }

        await CargarServiciosAsync().ConfigureAwait(true);

        var abierto = seguir && _fuente.SeguirIncluyeLoPrevio
                      && await SeguirAsync().ConfigureAwait(true);

        if (!abierto)
        {
            await LeerAsync().ConfigureAwait(true);
        }

        await DeclararArchivosAsync().ConfigureAwait(true);

        if (seguir && !_fuente.SeguirIncluyeLoPrevio)
        {
            await SeguirAsync().ConfigureAwait(true);
        }
    }

    private async Task ArrancarAsync()
    {
        await CargarAsync(seguir: true).ConfigureAwait(true);

        _fechas.Start();
    }

    private async Task LeerAsync()
    {
        _estado.Text = "Leyendo el registro…";
        _forzar.IsEnabled = false;

        var r = await _fuente.LeerAsync().ConfigureAwait(true);

        _forzar.IsEnabled = true;

        if (!r.Success)
        {
            _estado.Text = r.Error ?? "No se pudo leer el registro.";
            Avisar(r.Error ?? "No se pudo leer el registro.");
            return;
        }

        Escribir(r.Value ?? string.Empty);
        VolcarLote();
        _estado.Text = $"Leído {DateTimeOffset.Now:HH:mm:ss}";
    }

    /// <summary>Escribe cada línea con el color de su nivel, para no perder el error entre miles de líneas.</summary>
    private void Escribir(string registro)
    {
        var conError = registro
            .ReplaceLineEndings("\n")
            .Split('\n')
            .Count(linea => Agregar(linea, avisar: false));

        if (conError == 0)
        {
            return;
        }

        _errores += conError;
        Avisar($"El registro que se leyó trae {conError} línea(s) de error.");
    }

    /// <returns>Si la línea es de error, para poder contarlas.</returns>
    private bool Agregar(string linea, bool avisar)
    {
        if (SeguimientoDeArchivo.Diagnostico(linea) is { } diagnostico)
        {
            AgregarConColor(diagnostico.Texto, GravedadDeLinea.Error);

            if (diagnostico.Clase == ClaseDeAviso.Inaccesible)
            {
                Avisar(diagnostico.Texto);
                return false;
            }

            _estado.Text = diagnostico.Texto;
            return false;
        }

        var gravedad = NivelDeLinea.De(linea);

        AgregarConColor(linea, gravedad);

        if (gravedad != GravedadDeLinea.Error)
        {
            return false;
        }

        if (!avisar)
        {
            return true;
        }

        _errores++;
        Avisar($"Apareció una línea de error en el registro ({_errores} desde que se abrió).");

        return true;
    }

    private void AgregarConColor(string linea, GravedadDeLinea gravedad)
    {
        var codigo = gravedad switch
        {
            GravedadDeLinea.Error => "\x1b[91m",
            GravedadDeLinea.Advertencia => "\x1b[93m",
            _ => null,
        };

        var texto = linea.Contains('\x1b') || codigo is null
            ? linea + "\r\n"
            : codigo + linea + "\x1b[0m\r\n";

        _copia.AppendLine(linea);

        if (_copia.Length > 8_000_000)
        {
            _copia.Remove(0, _copia.Length / 2);
        }

        _lineas++;
        _pendiente.Append(texto);
    }

    /// <summary>El terminal ya existe: se escribe lo que se juntó mientras no estaba.</summary>
    private void Volcar()
    {
        _listo = true;

        VolcarLote();
    }

    /// <summary>Escribe de una vez en el terminal las líneas juntadas desde el lote anterior y actualiza la cuenta.</summary>
    private void VolcarLote()
    {
        _cuentaLineas.Text = _lineas switch
        {
            0 => string.Empty,
            1 => "1 línea",
            _ => $"{_lineas} líneas",
        };

        if (!_listo || _pendiente.Length == 0)
        {
            return;
        }

        _terminal?.Write(Encoding.UTF8.GetBytes(_pendiente.ToString()));
        _pendiente.Clear();
    }

    /// <summary>Pasa al visor las líneas que llegaron del canal desde otro hilo y las escribe en un solo lote.</summary>
    /// <param name="maximo">Cuántas líneas como mucho se toman en esta vuelta, para que la ventana siga respondiendo si el servidor emite sin parar.</param>
    private void ProcesarEntrantes(int maximo)
    {
        for (var tomadas = 0; tomadas < maximo && _entrantes.TryDequeue(out var linea); tomadas++)
        {
            Agregar(linea, avisar: true);
        }

        VolcarLote();
    }

    /// <summary>Dice qué archivos se están mirando y cuándo cambió cada uno.</summary>
    private async Task DeclararArchivosAsync()
    {
        var archivos = await _fuente.ArchivosAsync().ConfigureAwait(true);

        _archivos.Children.Clear();

        if (archivos.Count == 0)
        {
            _archivos.Children.Add(Fila(
                "No se pudo resolver ningún archivo de registro en el servidor.", tenue: true));

            return;
        }

        foreach (var archivo in archivos)
        {
            _archivos.Children.Add(Fila($"{archivo.Ruta}  ·  {archivo.Cambio()}", tenue: false));
        }
    }

    /// <summary>Arma la fila de un archivo mirado, recortada con puntos suspensivos y con el texto entero en una ayuda.</summary>
    /// <param name="texto">Ruta y último cambio del archivo, o el aviso de que no hay ninguno.</param>
    /// <param name="tenue">Si va con el color tenue en vez del normal.</param>
    /// <returns>El TextBlock de la fila.</returns>
    private TextBlock Fila(string texto, bool tenue)
    {
        var t = new TextBlock
        {
            Text = texto,
            TextTrimming = TextTrimming.CharacterEllipsis,
            FontFamily = (System.Windows.Media.FontFamily)FindResource("FuenteMono"),
            FontSize = (double)FindResource("CuerpoChico"),
            Margin = new Thickness(0, 1, 0, 1),
        };

        AyudaDeTextoRecortado.SetActiva(t, true);

        t.SetResourceReference(
            TextBlock.ForegroundProperty, tenue ? "TextoTenue" : "Texto");

        return t;
    }

    /// <summary>Abre el canal en vivo de la fuente; las líneas pasan por la cola y se escriben por lotes.</summary>
    /// <returns>True si el canal quedó abierto; false si la fuente no se puede seguir, la apertura falló, ya había uno abierto o, al volver de abrir, otro reinicio ya lo había reemplazado y el canal recién abierto se descartó.</returns>
    private async Task<bool> SeguirAsync()
    {
        if (_canal is not null)
        {
            return false;
        }

        _seguir.IsEnabled = false;
        _aplicar.IsEnabled = false;
        _filtro.IsEnabled = false;

        var cts = new CancellationTokenSource();
        _ctsCanal = cts;

        try
        {
            var canal = await _fuente.SeguirAsync(
                _entrantes.Enqueue,
                motivo => Dispatcher.BeginInvoke(() =>
                {
                    if (!cts.IsCancellationRequested)
                    {
                        Corto(motivo);
                    }
                }),
                cts.Token).ConfigureAwait(true);

            if (!ReferenceEquals(_ctsCanal, cts))
            {
                if (canal is not null)
                {
                    await canal.DisposeAsync().ConfigureAwait(true);
                }

                return false;
            }

            if (canal is null)
            {
                _quiereSeguir = false;
                _seguir.IsChecked = false;
                _seguir.IsEnabled = true;
                _seguir.ToolTip = _fuente.PorQueNoSigue;
                _estado.Text = _fuente.PorQueNoSigue ?? "Este registro no se puede seguir en vivo.";
                return false;
            }

            _canal = canal;
            _quiereSeguir = true;
            _seguir.IsChecked = true;
            _seguir.IsEnabled = true;
            _puntoEnVivo.SetResourceReference(
                System.Windows.Shapes.Shape.FillProperty, "EstadoConectado");

            _estado.Text = "En vivo.";

            return true;
        }
        catch (Exception ex)
        {
            if (!ReferenceEquals(_ctsCanal, cts))
            {
                return false;
            }

            _seguir.IsChecked = false;
            _seguir.IsEnabled = true;
            _estado.Text = ex.Message;
            Avisar($"No se pudo abrir el seguimiento en vivo: {ex.Message}");

            return false;
        }
        finally
        {
            if (_ctsCanal is null || ReferenceEquals(_ctsCanal, cts))
            {
                _seguir.IsEnabled = true;
                _aplicar.IsEnabled = true;
                _filtro.IsEnabled = true;
            }
        }
    }

    /// <summary>Cierra el canal abierto y cancela la apertura que esté en curso, para que el canal que termine de abrirse después se descarte.</summary>
    private async Task CerrarCanalAsync()
    {
        var canal = _canal;
        var cts = _ctsCanal;

        _canal = null;
        _ctsCanal = null;
        cts?.Cancel();
        cts?.Dispose();

        if (canal is not null)
        {
            await canal.DisposeAsync().ConfigureAwait(true);
        }
    }

    private async Task PararAsync()
    {
        await CerrarCanalAsync().ConfigureAwait(true);

        _quiereSeguir = false;
        _seguir.IsChecked = false;
        _puntoEnVivo.SetResourceReference(
            System.Windows.Shapes.Shape.FillProperty, "EstadoInactivo");

        _estado.Text = "Sin seguir. Lo que se ve es de la última lectura.";
    }

    /// <summary>El canal se cerró por su cuenta: se libera su conexión y se avisa, o el registro queda congelado sin decirlo; si lo cortó una acción propia anunciada, sólo queda su frase en el registro y no se enciende el aviso.</summary>
    private void Corto(string? motivo)
    {
        ProcesarEntrantes(int.MaxValue);

        _ = CerrarCanalAsync();

        _seguir.IsChecked = false;

        if (_cierrePropio is { } propio)
        {
            _cierrePropio = null;
            _puntoEnVivo.SetResourceReference(
                System.Windows.Shapes.Shape.FillProperty, "EstadoInactivo");

            AgregarConColor($"« {propio} »", GravedadDeLinea.Normal);
            _estado.Text = propio;

            return;
        }

        _puntoEnVivo.SetResourceReference(
            System.Windows.Shapes.Shape.FillProperty, "EstadoError");

        var texto = motivo is { Length: > 0 }
            ? motivo
            : "Se cortó el canal del registro en vivo.";

        AgregarConColor($"« {texto} »", GravedadDeLinea.Error);
        Avisar(texto);
    }

    /// <summary>El aviso vive en la ventana y no en el registro: tiene que verse aunque el usuario esté en otra pestaña.</summary>
    private void Avisar(string texto)
    {
        _aviso.Text = texto;
        _marcoAviso.Visibility = Visibility.Visible;

        Title = _errores > 0
            ? $"{_fuente.Titulo} · {_errores} con error"
            : $"{_fuente.Titulo} · atención";
    }

    private void AlDescartarAviso(object sender, RoutedEventArgs e)
    {
        _marcoAviso.Visibility = Visibility.Collapsed;
        Title = _fuente.Titulo;
    }

    private async void AlAlternarSeguir(object sender, RoutedEventArgs e)
    {
        if (_canal is not null)
        {
            await PararAsync().ConfigureAwait(true);
            return;
        }

        if (_fuente.SeguirIncluyeLoPrevio)
        {
            await ReiniciarAsync(seguir: true).ConfigureAwait(true);
            return;
        }

        await SeguirAsync().ConfigureAwait(true);
    }

    /// <summary>Relee el registro con las opciones elegidas y vuelve a dibujar: no alcanza con repintar lo que ya estaba.</summary>
    private async void AlForzarLectura(object sender, RoutedEventArgs e) =>
        await ReiniciarAsync(_quiereSeguir).ConfigureAwait(true);

    /// <summary>Cierra el canal, vacía la vista y vuelve a cargar el registro desde cero.</summary>
    /// <param name="seguir">Si después de leer se sigue en vivo.</param>
    private async Task ReiniciarAsync(bool seguir)
    {
        await CerrarCanalAsync().ConfigureAwait(true);

        CrearTerminal();

        _listo = true;
        _entrantes.Clear();
        _pendiente.Clear();
        _copia.Clear();
        _lineas = 0;

        await CargarAsync(seguir).ConfigureAwait(true);
    }

    /// <summary>Enter en el campo de texto aplica las opciones, igual que el botón.</summary>
    private async void AlTeclearEnElFiltro(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter)
        {
            return;
        }

        e.Handled = true;

        await ReiniciarAsync(_quiereSeguir).ConfigureAwait(true);
    }

    /// <summary>Busca en el terminal el texto escrito y muestra cuántas coincidencias hay.</summary>
    /// <param name="sender">El campo de búsqueda.</param>
    /// <param name="e">El cambio de texto.</param>
    private void AlBuscar(object sender, TextChangedEventArgs e)
    {
        if (_terminal is not { } terminal)
        {
            return;
        }

        terminal.Buscar(_buscar.Text);
        MostrarResultadoDeLaBusqueda();
    }

    /// <summary>Muestra cuántas coincidencias tiene la búsqueda del terminal y cuál es la actual.</summary>
    private void MostrarResultadoDeLaBusqueda()
    {
        if (_terminal is not { } terminal)
        {
            return;
        }

        _resultado.Text = _buscar.Text.Length == 0
            ? string.Empty
            : terminal.TotalCoincidencias == 0
                ? "sin coincidencias"
                : $"{terminal.CoincidenciaActual} de {terminal.TotalCoincidencias}";
    }

    private void AlCopiar(object sender, RoutedEventArgs e)
    {
        try
        {
            Clipboard.SetText(_copia.ToString());
        }
        catch (COMException)
        {
        }
    }

    private void AlCerrar(object sender, RoutedEventArgs e) => Close();

    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e);

        _fechas.Stop();
        _lote.Stop();
        _host.Child = null;
        _terminal?.Dispose();
        _terminal = null;
    }

    /// <summary>Si el registro se está siguiendo en vivo, o sea, si hay un canal abierto.</summary>
    public bool Siguiendo => _canal is not null;

    /// <summary>Anuncia que una acción propia va a cortar el canal, para que su cierre se muestre como lo que es y no como una falla.</summary>
    /// <param name="cierre">Lo que se escribe en el registro cuando el canal se cierra, como «El contenedor se detuvo.».</param>
    public void AnunciarAccionPropia(string cierre) => _cierrePropio = cierre;

    /// <summary>Termina la acción propia anunciada: si salió bien y se pide, reabre el seguimiento con las últimas líneas; si falló, descarta el anuncio; si salió bien y el canal todavía no avisó que cerró, deja el anuncio para ese cierre.</summary>
    /// <param name="salioBien">Si la acción terminó sin error.</param>
    /// <param name="reabrir">Si hay que volver a abrir el seguimiento.</param>
    public async Task TerminarAccionPropiaAsync(bool salioBien, bool reabrir)
    {
        if (!salioBien || reabrir || _canal is null)
        {
            _cierrePropio = null;
        }

        if (salioBien && reabrir && IsVisible)
        {
            await ReiniciarAsync(seguir: true).ConfigureAwait(true);
        }
    }

    /// <summary>Abre el visor sin bloquear la sesión: seguir en vivo dentro de una ventana modal no sirve de nada.</summary>
    public static VisorDeRegistroWindow Mostrar(Window owner, IFuenteDeRegistro fuente)
    {
        var visor = new VisorDeRegistroWindow(fuente) { Owner = owner };

        visor.Show();

        return visor;
    }
}
