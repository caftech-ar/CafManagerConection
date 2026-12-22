using System.Runtime.Versioning;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using CafManagerConection.Domain.Settings;
using CafManagerConection.Monitoring;
using CafManagerConection.UseCases.Abstractions;

namespace CafManagerConection.App.Panels;

/// <summary>Procesos del servidor, ordenables por CPU, memoria o disco, con los hijos del elegido.</summary>
[SupportedOSPlatform("windows")]
public partial class ProcesosPanel : UserControl
{
    /// <summary>Cuántos procesos se muestran como raíz. Los hijos salen debajo del suyo, sin contar acá.</summary>
    private const int CuantasFilas = 40;

    private readonly MonitorDeProcesos _monitor;
    private readonly IAppSettingsService _ajustes;
    private readonly DispatcherTimer _reloj;

    /// <summary>Con qué abrir la ficha de un proceso, o null si esta sesión no puede.</summary>
    private readonly Func<int, string, Task>? _verProceso;

    /// <summary>Los PID desplegados, para que un refresco no cierre lo que el usuario abrió.</summary>
    private readonly HashSet<int> _desplegados = [];

    /// <summary>El PID del proceso elegido, para volver a marcarlo tras cada lectura; null si no hay ninguno.</summary>
    private int? _elegido;

    private CriterioDeProcesos _criterio = CriterioDeProcesos.Cpu;
    private ResultadoDeSondeo? _sondeo;
    private bool _leyendo;

    /// <summary>Arma el panel de procesos de una sesión; el reloj no arranca hasta <see cref="Iniciar"/>.</summary>
    /// <param name="monitor">La muestra de procesos compartida con el panel de estado.</param>
    /// <param name="ajustes">Preferencias de la aplicación, de donde sale el intervalo de muestreo.</param>
    /// <param name="verProceso">Abre la ficha de un proceso; null si no hay.</param>
    public ProcesosPanel(
        MonitorDeProcesos monitor,
        IAppSettingsService ajustes,
        Func<int, string, Task>? verProceso = null)
    {
        _monitor = monitor;
        _ajustes = ajustes;
        _verProceso = verProceso;

        // El reloj antes de InitializeComponent: AlCambiarIntervalo lo desreferencia y el XAML puede dispararlo al construir.
        _reloj = new DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(Defaults.MetricsSampleIntervalSeconds),
        };

        _reloj.Tick += async (_, _) => await LeerAsync().ConfigureAwait(true);

        InitializeComponent();

        // Marcado por código y no en el XAML: ahí el Checked corre durante InitializeComponent(),
        // cuando _arbol todavía es null, y el panel entero no abre.
        _porCpu.IsChecked = true;

        _intervalo.ItemsSource = Defaults.IntervalosDeMuestreo.Select(s => $"{s} s").ToList();

        Loaded += async (_, _) =>
            AplicarIntervalo(await _ajustes.GetStatusIntervalAsync().ConfigureAwait(true));
    }

    /// <summary>Arranca el muestreo por reloj y lee una vez enseguida; quien lo aloja lo arranca y lo detiene según lo que esté a la vista.</summary>
    public void Iniciar()
    {
        _reloj.Start();
        _ = LeerAsync();
    }

    /// <summary>Detiene el muestreo por reloj.</summary>
    public void Detener() => _reloj.Stop();

    /// <summary>Qué se sabe de la escalada de esta sesión: sin esto el botón no aparece.</summary>
    public void AplicarSondeo(ResultadoDeSondeo? sondeo)
    {
        _sondeo = sondeo;
        MostrarEscalada();
    }

    private void MostrarEscalada()
    {
        if (!_monitor.PuedeEscalar || _monitor.ConPrivilegios)
        {
            _escalada.Visibility = _monitor.ConPrivilegios ? Visibility.Visible : Visibility.Collapsed;
            _botonEscalar.Visibility = Visibility.Collapsed;

            if (_monitor.ConPrivilegios)
            {
                _escaladaTexto.Text =
                    "Leyendo con privilegios: la entrada y salida de disco de los procesos ajenos "
                    + "también se ve.";
            }

            return;
        }

        _escalada.Visibility = Visibility.Visible;
        _escaladaTexto.Text = MensajeDeEscalada.Texto(_sondeo, "la E/S de los procesos ajenos");

        _botonEscalar.Visibility = MensajeDeEscalada.MuestraElBoton(_sondeo)
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private async void AlEscalar(object sender, RoutedEventArgs e)
    {
        _monitor.ConPrivilegios = true;
        MostrarEscalada();

        await LeerAsync().ConfigureAwait(true);

        if (_monitor.UltimoError is { Length: > 0 })
        {
            _monitor.ConPrivilegios = false;
            MostrarEscalada();

            _escaladaTexto.Text =
                "La escalada no sirvió y se sigue leyendo sin privilegios: "
                + _monitor.UltimoError;
        }
    }

    private void AplicarIntervalo(int segundos)
    {
        _reloj.Interval = TimeSpan.FromSeconds(segundos);

        var i = Array.IndexOf(Defaults.IntervalosDeMuestreo, segundos);

        if (i >= 0 && _intervalo.SelectedIndex != i)
        {
            _intervalo.SelectedIndex = i;
        }
    }

    private void AlCambiarIntervalo(object sender, SelectionChangedEventArgs e)
    {
        if (_intervalo.SelectedIndex < 0
            || _intervalo.SelectedIndex >= Defaults.IntervalosDeMuestreo.Length)
        {
            return;
        }

        var segundos = Defaults.IntervalosDeMuestreo[_intervalo.SelectedIndex];

        if (_reloj.Interval == TimeSpan.FromSeconds(segundos))
        {
            return;
        }

        _reloj.Interval = TimeSpan.FromSeconds(segundos);
        _ = _ajustes.SaveStatusIntervalAsync(segundos);

        _ = LeerAsync();
    }

    private void AlCambiarOrden(object sender, RoutedEventArgs e)
    {
        _criterio = ReferenceEquals(sender, _porMemoria)
            ? CriterioDeProcesos.Memoria
            : ReferenceEquals(sender, _porDisco)
                ? CriterioDeProcesos.Disco
                : CriterioDeProcesos.Cpu;

        if (_monitor.Ultima is { } filas)
        {
            Pintar(filas);
        }
    }

    /// <summary>Cuánto vale la muestra que ya trajo el otro panel antes de pedir otra.</summary>
    private TimeSpan Frescura() => _reloj.Interval * 0.6;

    private async Task LeerAsync()
    {
        if (_leyendo)
        {
            return;
        }

        _leyendo = true;

        IReadOnlyList<ProcesoMedido>? filas;

        try
        {
            filas = await _monitor
                .MuestraAsync(Frescura(), Defaults.MetricsQueryTimeoutSeconds)
                .ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            SinLectura(ex.Message);
            return;
        }
        finally
        {
            _leyendo = false;
        }

        if (filas is null)
        {
            SinLectura(_monitor.UltimoError ?? "No se pudieron leer los procesos del servidor.");
            return;
        }

        Pintar(filas);

        _ultimaLectura.Text = _monitor.Instante is { } cuando
            ? $"leído {cuando.ToLocalTime():HH:mm:ss}"
            : string.Empty;
    }

    private void SinLectura(string motivo)
    {
        _arbol.ItemsSource = null;
        _resumen.Text = motivo;
        _resumen.Foreground = (Brush)FindResource("Destructivo");
    }

    /// <summary>Dibuja el árbol y el resumen de una lectura, conservando el proceso elegido, el foco y el desplazamiento.</summary>
    /// <param name="filas">Los procesos leídos del servidor.</param>
    private void Pintar(IReadOnlyList<ProcesoMedido> filas)
    {
        var indice = new IndiceDeProcesos(filas);
        var raices = OrdenDeProcesos.Primeros(filas, _criterio, CuantasFilas);

        if (_elegido is { } pid && !filas.Any(p => p.Pid == pid))
        {
            _elegido = null;
        }

        ReemplazarFilas(raices.Select(p => Nodo(indice.Subarbol(p))).ToList());

        _resumen.Foreground = (Brush)FindResource("TextoTenue");

        var conDisco = filas.Count(p => p.TieneDisco);

        _resumen.Text = _monitor.TienePorcentajes
            ? $"{filas.Count} procesos · {conDisco} con E/S visible · "
              + $"orden por {Criterio()}"
            : $"{filas.Count} procesos · el % de CPU sale en la próxima lectura, "
              + "que es la diferencia contra ésta";
    }

    /// <summary>Cambia las filas raíz del árbol y deja como estaban el proceso elegido, el foco de teclado y la posición vertical.</summary>
    /// <param name="raices">Las filas raíz nuevas, ya con su elegido y sus desplegados marcados.</param>
    private void ReemplazarFilas(IReadOnlyList<FilaDeProceso> raices)
    {
        var teniaFoco = _arbol.IsKeyboardFocusWithin;
        var desplazador = BuscarDesplazador(_arbol);
        var desplazamiento = desplazador?.VerticalOffset ?? 0;

        _arbol.ItemsSource = raices;
        _arbol.UpdateLayout();

        if (teniaFoco)
        {
            ContenedorDelElegido(raices)?.Focus();
        }

        desplazador?.ScrollToVerticalOffset(desplazamiento);
    }

    /// <summary>Devuelve el contenedor visual del proceso elegido, o null si no hay elegido o no está dibujado.</summary>
    /// <param name="raices">Las filas raíz que muestra el árbol.</param>
    private TreeViewItem? ContenedorDelElegido(IReadOnlyList<FilaDeProceso> raices)
    {
        if (_elegido is not { } pid)
        {
            return null;
        }

        var camino = CaminoHasta(raices, pid);
        ItemsControl actual = _arbol;

        foreach (var fila in camino)
        {
            if (actual.ItemContainerGenerator.ContainerFromItem(fila) is not TreeViewItem contenedor)
            {
                return null;
            }

            actual = contenedor;
        }

        return camino.Count > 0 ? actual as TreeViewItem : null;
    }

    /// <summary>Devuelve las filas que llevan desde una raíz hasta el proceso con ese PID, ambas puntas incluidas.</summary>
    /// <param name="raices">Las filas por donde empezar a buscar.</param>
    /// <param name="pid">El PID buscado.</param>
    /// <returns>El recorrido de arriba hacia abajo, o una lista vacía si el proceso no está.</returns>
    public static IReadOnlyList<FilaDeProceso> CaminoHasta(IReadOnlyList<FilaDeProceso> raices, int pid)
    {
        foreach (var raiz in raices)
        {
            if (raiz.Pid == pid)
            {
                return [raiz];
            }

            var resto = CaminoHasta(raiz.Hijos, pid);

            if (resto.Count > 0)
            {
                return [raiz, .. resto];
            }
        }

        return [];
    }

    /// <summary>Busca el primer visor con desplazamiento dentro de un elemento visual.</summary>
    /// <param name="raiz">El elemento desde donde buscar.</param>
    /// <returns>El visor con desplazamiento, o null si la plantilla todavía no se aplicó.</returns>
    private static ScrollViewer? BuscarDesplazador(DependencyObject raiz)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(raiz); i++)
        {
            var hijo = VisualTreeHelper.GetChild(raiz, i);

            if (hijo is ScrollViewer desplazador)
            {
                return desplazador;
            }

            if (BuscarDesplazador(hijo) is { } interno)
            {
                return interno;
            }
        }

        return null;
    }

    private string Criterio() => _criterio switch
    {
        CriterioDeProcesos.Memoria => "memoria residente",
        CriterioDeProcesos.Disco => "bytes leídos y escritos",
        _ => "CPU del instante",
    };

    private FilaDeProceso Nodo(NodoDeProceso nodo)
    {
        var p = nodo.Proceso;

        var detalle = string.Join(" · ", new[]
        {
            $"PID {p.Pid}",
            p.Usuario is { Length: > 0 } ? p.Usuario : null,
            $"{p.Hilos} hilo(s)",
            $"estado {p.Estado}",
            p.TiempoCorriendo is { } corriendo
                ? $"corriendo hace {Magnitudes.Duracion(corriendo)}"
                : null,
            nodo.Hijos.Count > 0
                ? $"{nodo.Hijos.Count} hijo(s) · el subárbol suma "
                  + $"{nodo.CpuDelSubarbol:0.#}% y {Magnitudes.Tamano(nodo.BytesResidentesDelSubarbol)}"
                : null,
            p.TieneDisco ? null : "sin permiso para ver su E/S",
        }.Where(t => t is { Length: > 0 }));

        return new FilaDeProceso(
            p.Pid,
            p.Nombre,
            p.Usuario,
            p.PorcentajeDeCpu is { } cpu ? $"{cpu:0.#}%" : "—",
            Magnitudes.Tamano(p.BytesResidentes),
            p.TieneDisco ? Magnitudes.Tamano(p.BytesDeDisco) : "—",
            PincelDeCpu(p.PorcentajeDeCpu),
            _verProceso is null ? detalle : detalle + "\nDoble clic para la ficha completa",
            p.Nombre,
            [.. nodo.Hijos.Select(Nodo)],
            _desplegados.Contains(p.Pid),
            Desplegar,
            _elegido == p.Pid,
            Elegir);
    }

    /// <summary>Recuerda el proceso que el usuario eligió para volver a marcarlo en la lectura siguiente.</summary>
    /// <param name="pid">El PID del proceso que quedó elegido.</param>
    private void Elegir(int pid) => _elegido = pid;

    private void Desplegar(int pid, bool abierto)
    {
        if (abierto)
        {
            _desplegados.Add(pid);
        }
        else
        {
            _desplegados.Remove(pid);
        }
    }

    // El porcentaje es de un núcleo, como en htop: un proceso con 82 hilos en ocho núcleos marca 341 % y el color se mira contra 100, no contra el total de la máquina.
    private Brush PincelDeCpu(double? porcentaje)
    {
        if (porcentaje is not { } valor)
        {
            return (Brush)FindResource("TextoTenue");
        }

        return (Brush)FindResource(NivelDeUso.DePorcentaje(valor) switch
        {
            NivelDeMedida.Critico => "MedidaCritica",
            NivelDeMedida.Advertencia => "MedidaAdvertencia",
            _ => "MedidaNormal",
        });
    }

    private void AlProcesoDobleClic(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount < 2
            || _verProceso is not { } abrir
            || sender is not FrameworkElement { DataContext: FilaDeProceso fila })
        {
            return;
        }

        e.Handled = true;
        _ = abrir(fila.Pid, fila.Comando);
    }

    /// <summary>Una fila del árbol de procesos, con sus hijos, si el usuario la dejó abierta y si es la elegida.</summary>
    public sealed class FilaDeProceso(
        int pid,
        string nombre,
        string usuario,
        string cpu,
        string memoria,
        string disco,
        Brush colorCpu,
        string ayuda,
        string comando,
        IReadOnlyList<FilaDeProceso> hijos,
        bool expandido,
        Action<int, bool> recordar,
        bool seleccionado,
        Action<int> elegir)
    {
        private bool _expandido = expandido;
        private bool _seleccionado = seleccionado;

        public int Pid => pid;

        public string PidTexto => pid.ToString(System.Globalization.CultureInfo.InvariantCulture);

        public string Nombre => nombre;

        /// <summary>Vacío cuando el servidor no dejó leer el dueño del proceso.</summary>
        public string Usuario => usuario;

        /// <summary>Clave del icono; el genérico cuando el proceso no se reconoce.</summary>
        public string ClaveDeIcono => Domain.Monitoring.IconoDeProceso.ClaveDeIcono(nombre);

        /// <summary>Pincel del icono: el genérico va apagado para no competir con los reconocidos.</summary>
        public string ClaveDePincelDelIcono =>
            Domain.Monitoring.IconoDeProceso.EsConocido(nombre) ? "Texto" : "TextoTenue";

        public string Cpu => cpu;

        public string Memoria => memoria;

        public string Disco => disco;

        public Brush ColorCpu => colorCpu;

        public string Ayuda => ayuda;

        public string Comando => comando;

        public IReadOnlyList<FilaDeProceso> Hijos => hijos;

        /// <summary>El estilo implícito de TreeViewItem la ata a IsExpanded en las dos direcciones.</summary>
        public bool Expandido
        {
            get => _expandido;

            set
            {
                _expandido = value;
                recordar(pid, value);
            }
        }

        /// <summary>Si la fila está elegida; el contenedor propio del árbol la ata a IsSelected y sólo se avisa al marcarla.</summary>
        public bool Seleccionado
        {
            get => _seleccionado;

            set
            {
                _seleccionado = value;

                if (value)
                {
                    elegir(pid);
                }
            }
        }
    }
}
