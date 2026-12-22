using System.Runtime.Versioning;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using CafManagerConection.App.Panels;
using CafManagerConection.App.Services;
using CafManagerConection.Monitoring;
using CafManagerConection.Platform;
using CafManagerConection.App.Themes;

namespace CafManagerConection.App.Views;

/// <summary>Ficha de un contenedor: qué es, cómo está, qué consume y qué dice su registro.</summary>
[SupportedOSPlatform("windows")]
public partial class ContenedorWindow : Window
{
    private readonly ControlDeDocker _control;
    private readonly string _contenedor;
    private readonly string _servidor;

    private readonly Action<string, bool>? _escribirEnElPrompt;

    private DetalleDeContenedor? _detalle;
    private VisorDeRegistroWindow? _visor;

    private int _errores;
    private DateTimeOffset _ultimaLectura = DateTimeOffset.Now;

    /// <summary>Refresca el «hace tanto» sin preguntarle nada al servidor.</summary>
    private readonly System.Windows.Threading.DispatcherTimer _reloj = new()
    {
        Interval = TimeSpan.FromSeconds(15),
    };

    /// <summary>Crea la ficha del contenedor; los datos se leen al mostrarse.</summary>
    /// <param name="control">Lee el contenedor y ejecuta las acciones sobre él.</param>
    /// <param name="contenedor">El nombre del contenedor.</param>
    /// <param name="servidor">El nombre del servidor, para los títulos y avisos.</param>
    /// <param name="escribirEnElPrompt">Escribe un texto en el prompt de la sesión, ejecutándolo o no; null no ofrece entrar al contenedor.</param>
    public ContenedorWindow(
        ControlDeDocker control,
        string contenedor,
        string servidor,
        Action<string, bool>? escribirEnElPrompt = null)
    {
        _control = control;
        _contenedor = contenedor;
        _servidor = servidor;
        _escribirEnElPrompt = escribirEnElPrompt;

        InitializeComponent();

        Title = $"{contenedor} · {servidor}";
        _nombre.Text = contenedor;

        // El pulgar del tema claro es #40000000 y desaparece sobre FondoConsola.
        _registro.Resources["Pulgar"] = FindResource("PulgarConsola");
        _registro.Resources["PulgarActivo"] = FindResource("PulgarConsolaActivo");

        _seguir.Visibility = _control.PuedeSeguirRegistro ? Visibility.Visible : Visibility.Collapsed;

        _reloj.Tick += (_, _) => Declarar();
        _reloj.Start();

        Declarar();

        Loaded += async (_, _) => await CargarAsync().ConfigureAwait(true);

        Closed += (_, _) => _reloj.Stop();
    }

    /// <summary>Dice qué se está monitoreando y cuándo se leyó por última vez.</summary>
    private void Declarar() =>
        _monitoreado.Text =
            $"docker logs {_contenedor} · stdout y stderr · última lectura {SeguimientoDeArchivo.Hace(_ultimaLectura)}";

    /// <summary>El aviso vive en la ventana y no entre las líneas del registro: tiene que verse aunque el usuario esté en otra pestaña.</summary>
    private void Avisar(string texto)
    {
        _aviso.Text = texto;
        _marcoAviso.Visibility = Visibility.Visible;

        Title = _errores > 0
            ? $"{_contenedor} · {_servidor} · {_errores} con error"
            : $"{_contenedor} · {_servidor} · atención";
    }

    private void AlDescartarAviso(object sender, RoutedEventArgs e)
    {
        _marcoAviso.Visibility = Visibility.Collapsed;
        Title = $"{_contenedor} · {_servidor}";
    }

    private async Task CargarAsync()
    {
        _estado.Text = "Consultando el contenedor…";
        Ocupar(true);

        var r = await _control.GetDetalleAsync(_contenedor).ConfigureAwait(true);

        Ocupar(false);

        if (!r.Success || r.Value is null)
        {
            _estado.Text = r.Error ?? "No se pudo leer el contenedor.";
            _estado.Foreground = (Brush)FindResource("Destructivo");
            return;
        }

        _estado.Text = $"Actualizado {DateTimeOffset.Now:HH:mm:ss}";
        _estado.Foreground = (Brush)FindResource("TextoTenue");

        _detalle = r.Value;
        Mostrar(r.Value);
    }

    private void Ocupar(bool si)
    {
        _reiniciar.IsEnabled = !si;
        _detener.IsEnabled = !si;
        _iniciar.IsEnabled = !si;
    }

    /// <summary>Muestra el detalle leído: el estado, las métricas, los datos y el registro, y los botones que corresponden al estado.</summary>
    /// <param name="d">El detalle del contenedor.</param>
    private void Mostrar(DetalleDeContenedor d)
    {
        var corriendo = d.Estado.Equals("running", StringComparison.OrdinalIgnoreCase);

        _punto.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, ColorDeGravedad(d.Gravedad));

        _imagen.Text = d.Imagen;

        _detener.Visibility = corriendo ? Visibility.Visible : Visibility.Collapsed;
        _iniciar.Visibility = corriendo ? Visibility.Collapsed : Visibility.Visible;
        _entrar.Visibility = corriendo && _escribirEnElPrompt is not null ? Visibility.Visible : Visibility.Collapsed;

        if (d.Salud is { Length: > 0 } salud)
        {
            _salud.Text = salud;
            _marcaSalud.Visibility = Visibility.Visible;
            _marcaSalud.SetResourceReference(Border.BackgroundProperty, ColorDeGravedad(d.Gravedad));
        }
        else
        {
            _marcaSalud.Visibility = Visibility.Collapsed;
        }

        Metricas(d);
        Datos(d);
        PintarRegistro(d);
    }

    /// <summary>Pincel del tema que le corresponde a cada gravedad.</summary>
    private static string ColorDeGravedad(GravedadDeContenedor gravedad) => gravedad switch
    {
        GravedadDeContenedor.Corriendo => "EstadoConectado",
        GravedadDeContenedor.Advertencia => "IconoAmbar",
        GravedadDeContenedor.Falla => "EstadoError",
        _ => "EstadoInactivo",
    };

    private void Metricas(DetalleDeContenedor d)
    {
        _metricas.Children.Clear();

        Metrica("CPU", d.Cpu, DetalleDeLaCpu(d), Tramo(d.Cpu));
        Metrica("Memoria", d.MemoriaPorcentaje, DetalleDeLaMemoria(d), Tramo(d.MemoriaPorcentaje));

        if (d.Uptime is { } arriba)
        {
            Metrica("Arriba", TiempoArriba(arriba));
        }
        else if (d.FraseDeSalida(DateTimeOffset.Now) is not null && d.CodigoDeSalida is { } codigo)
        {
            Metrica(
                "Salió con",
                codigo.ToString(System.Globalization.CultureInfo.CurrentCulture),
                d.SinMemoria ? "sin memoria" : null,
                codigo == 0 && !d.SinMemoria ? NivelDeMedida.Normal : NivelDeMedida.Critico);
        }

        Metrica(
            "Reinicios",
            d.Reinicios.ToString(System.Globalization.CultureInfo.CurrentCulture),
            nivel: d.Reinicios > 0 ? NivelDeMedida.Advertencia : NivelDeMedida.Normal);
    }

    /// <summary>La línea de debajo de la métrica de CPU: el límite del contenedor.</summary>
    /// <param name="d">El detalle del contenedor.</param>
    /// <returns>Como «límite 1.5 núcleo(s)» o «sin límite»; null si no se leyó.</returns>
    private static string? DetalleDeLaCpu(DetalleDeContenedor d) => d.LimiteDeCpu switch
    {
        > 0.0 and var nucleos => $"límite {nucleos:0.##} núcleo(s)",
        0.0 => "sin límite",
        _ => null,
    };

    /// <summary>La línea de debajo de la métrica de memoria: lo que usa y el límite del contenedor.</summary>
    /// <param name="d">El detalle del contenedor.</param>
    /// <returns>Como «486.3MiB / 2GiB · límite 2 GiB»; sin el límite si no se leyó.</returns>
    private static string? DetalleDeLaMemoria(DetalleDeContenedor d)
    {
        var limite = d.LimiteDeMemoria switch
        {
            > 0 and var bytes => $"límite {DockerPanel.Tamano(bytes)}",
            0 => "sin límite",
            _ => null,
        };

        return limite is null
            ? d.Memoria
            : d.Memoria.Length > 0 ? $"{d.Memoria} · {limite}" : limite;
    }

    // Docker escribe el decimal con punto: con la cultura del equipo, 23.75 se leería 2375.
    /// <summary>Tramo de un porcentaje como el que escribe docker stats: «23.75%».</summary>
    private static NivelDeMedida Tramo(string? porcentaje)
    {
        var texto = porcentaje?.Trim().TrimEnd('%');

        return double.TryParse(
            texto,
            System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture,
            out var valor)
            ? NivelDeUso.DePorcentaje(valor)
            : NivelDeMedida.Normal;
    }

    private void Metrica(
        string titulo,
        string valor,
        string? detalle = null,
        NivelDeMedida nivel = NivelDeMedida.Normal)
    {
        var marco = new Border
        {
            Margin = new Thickness(0, 0, 10, 0),
            Padding = new Thickness(10, 7, 10, 8),
            CornerRadius = new CornerRadius(4),
            BorderThickness = new Thickness(3, 0, 0, 0),
        };

        marco.SetResourceReference(Border.BackgroundProperty, "Fondo");
        marco.SetResourceReference(Border.BorderBrushProperty, PincelDe(nivel));

        var pila = new StackPanel();

        var etiqueta = new TextBlock { Text = titulo, Margin = new Thickness(0) };
        etiqueta.SetResourceReference(StyleProperty, "Etiqueta");

        var numero = new TextBlock
        {
            Text = valor is { Length: > 0 } ? valor : "—",
            FontSize = 19,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 1, 0, 0),
        };

        if (nivel != NivelDeMedida.Normal)
        {
            numero.SetResourceReference(TextBlock.ForegroundProperty, PincelDe(nivel));
        }

        pila.Children.Add(etiqueta);
        pila.Children.Add(numero);

        if (detalle is { Length: > 0 })
        {
            var chico = new TextBlock
            {
                Text = detalle,
                TextTrimming = TextTrimming.CharacterEllipsis,
                FontSize = 11,
            };

            chico.SetResourceReference(StyleProperty, "Tenue");
            pila.Children.Add(chico);
        }

        marco.Child = pila;
        _metricas.Children.Add(marco);
    }

    private static string PincelDe(NivelDeMedida nivel) => nivel switch
    {
        NivelDeMedida.Critico => "MedidaCritica",
        NivelDeMedida.Advertencia => "MedidaAdvertencia",
        _ => "Borde",
    };

    private static string TiempoArriba(TimeSpan arriba) => arriba switch
    {
        { TotalSeconds: < 60 } => $"{(int)arriba.TotalSeconds} s",
        { TotalMinutes: < 60 } => $"{(int)arriba.TotalMinutes} min",
        { TotalHours: < 24 } => $"{arriba.Hours} h {arriba.Minutes} min",
        _ => $"{arriba.Days} d {arriba.Hours} h",
    };

    private void Datos(DetalleDeContenedor d)
    {
        _datos.Children.Clear();

        Titulo("Identidad", IconosDeLaInterfaz.PanelDocker, "IconoCyan", primero: true);
        Dato("Imagen", d.Imagen);
        Dato("Digest de la imagen", d.Digest ?? "—");
        Dato("Identificador", d.Id ?? "—");
        Dato("Creado", d.Creado?.ToLocalTime().ToString("dd/MM/yyyy HH:mm") ?? "—");

        if (d.Proyecto is { Length: > 0 })
        {
            Dato(
                "Compose",
                d.Servicio is { Length: > 0 } ? $"{d.Proyecto} · {d.Servicio}" : d.Proyecto,
                "IconoVioleta");
        }

        Titulo(
            "Estado",
            d.Gravedad == GravedadDeContenedor.Corriendo ? IconosDeLaInterfaz.Ok : IconosDeLaInterfaz.Alerta,
            ColorDeGravedad(d.Gravedad));

        Dato("Estado", d.Estado, ColorDeGravedad(d.Gravedad));

        if (d.FraseDeSalida(DateTimeOffset.Now) is { } salida)
        {
            Dato("Última salida", salida, d.CodigoDeSalida == 0 && !d.SinMemoria ? null : "EstadoError");
        }

        if (d.ErrorDelEstado is { Length: > 0 } errorDelEstado)
        {
            Dato("Error de Docker", errorDelEstado, "EstadoError");
        }

        if (d.Salud is { Length: > 0 })
        {
            Dato("Salud", d.Salud, ColorDeGravedad(d.Gravedad));
        }

        if (d.FraseDelChequeo() is { } chequeo)
        {
            Dato("Último chequeo de salud", chequeo);
        }

        Dato("Reinicios", d.Reinicios.ToString(), d.Reinicios > 0 ? "IconoAmbar" : null);
        Dato("Política de reinicio", d.Politica ?? "ninguna");
        Dato(
            d.EstaCorriendo ? "Desde" : "Último arranque",
            d.Desde?.ToLocalTime().ToString("dd/MM/yyyy HH:mm") ?? "—");

        Titulo("Arranque", IconosDeLaInterfaz.TerminalExterna, "IconoLima");
        Dato("Comando", d.Comando ?? "—");
        Dato("Directorio", d.Directorio ?? "—");

        Titulo("Consumo", IconosDeLaInterfaz.PanelEstado, "IconoAzul");

        if (d.LimiteDeMemoria is { } memoria)
        {
            Dato("Límite de memoria", memoria > 0 ? DockerPanel.Tamano(memoria) : "sin límite");
        }

        if (d.LimiteDeCpu is { } cpus)
        {
            Dato("Límite de CPU", cpus > 0 ? $"{cpus:0.##} núcleo(s)" : "sin límite");
        }

        Dato("Red", d.Red);
        Dato("Disco", d.Disco);
        Dato("Procesos", d.Procesos);

        Titulo("Red", IconosDeLaInterfaz.PanelPuertos, "IconoNaranja");
        Lista("Redes", d.Redes, "No está conectado a ninguna.");
        Lista("Puertos publicados", d.Puertos, "No publica ninguno.");

        if (d.ReglasDeTraefik.Count > 0)
        {
            Dato("Dominio / ruta", string.Join(Environment.NewLine, d.ReglasDeTraefik));
        }

        Titulo("Almacenamiento", IconosDeLaInterfaz.PanelArchivos, "IconoRosa");
        Lista("Volúmenes", d.Volumenes, "No monta ninguno.");
    }

    /// <summary>Encabezado de un bloque de la ficha: icono con color, y el nombre en mayúsculas pequeñas.</summary>
    private void Titulo(string texto, string icono, string color, bool primero = false)
    {
        var fila = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(0, primero ? 0 : 16, 0, 7),
        };

        var glifo = new IconoVectorial
        {
            Clave = icono,
            Tamano = 13,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 7, 0),
        };

        glifo.SetResourceReference(IconoVectorial.PincelProperty, color);

        var t = new TextBlock
        {
            Text = texto.ToUpperInvariant(),
            FontSize = 10,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0),
        };

        t.SetResourceReference(TextBlock.ForegroundProperty, "TextoTenue");

        fila.Children.Add(glifo);
        fila.Children.Add(t);

        _datos.Children.Add(fila);
    }

    private void Dato(string titulo, string valor, string? pincel = null)
    {
        var pila = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };

        var etiqueta = new TextBlock { Text = titulo, Margin = new Thickness(0) };
        etiqueta.SetResourceReference(StyleProperty, "Etiqueta");

        var texto = new TextBlock
        {
            Text = valor is { Length: > 0 } ? valor : "—",
            TextWrapping = TextWrapping.Wrap,
            FontFamily = (FontFamily)FindResource("FuenteMono"),
            FontSize = (double)FindResource("CuerpoChico"),
            Margin = new Thickness(0, 2, 0, 0),
        };

        if (pincel is not null)
        {
            texto.SetResourceReference(TextBlock.ForegroundProperty, pincel);
            texto.FontWeight = FontWeights.SemiBold;
        }

        pila.Children.Add(etiqueta);
        pila.Children.Add(texto);

        _datos.Children.Add(pila);
    }

    private void Lista(string titulo, IReadOnlyList<string> valores, string vacio)
    {
        Dato(titulo, valores.Count > 0 ? string.Join(Environment.NewLine, valores) : vacio);
    }

    /// <summary>Abre el registro en vivo del contenedor en el visor, que no es modal y cuelga de la ventana de la sesión para sobrevivir a esta ficha; si ya hay uno abierto lo trae al frente.</summary>
    private void AlSeguir(object sender, RoutedEventArgs e)
    {
        if (_visor is { IsVisible: true } abierto)
        {
            abierto.Activate();
            return;
        }

        _visor = VisorDeRegistroWindow.Mostrar(
            VentanaDeLaSesion(), new RegistroDeContenedor(_control, _contenedor));
    }

    /// <summary>La ventana de más arriba en la cadena de dueñas, que es la de la sesión.</summary>
    /// <returns>La dueña de más arriba, o esta ficha si no tiene dueña.</returns>
    private Window VentanaDeLaSesion()
    {
        Window ventana = this;

        while (ventana.Owner is { } dueña)
        {
            ventana = dueña;
        }

        return ventana;
    }

    /// <summary>Dibuja el registro de la última consulta, con cada línea en el color de su nivel.</summary>
    private void PintarRegistro(DetalleDeContenedor d)
    {
        var documento = new FlowDocument
        {
            PageWidth = 4000,
            FontFamily = _registro.FontFamily,
            FontSize = _registro.FontSize,
            PagePadding = new Thickness(0),
        };

        var lineas = d.Registro.Length > 0 && !d.RegistroSinPermiso
            ? d.Registro.ReplaceLineEndings("\n").Split('\n')
            : [];

        foreach (var linea in lineas)
        {
            documento.Blocks.Add(Parrafo(linea));
        }

        _registro.Document = documento;
        _ultimaLectura = DateTimeOffset.Now;

        Declarar();

        var conError = lineas.Count(l => NivelDeLinea.De(l) == GravedadDeLinea.Error);

        if (conError > 0)
        {
            _errores += conError;
            Avisar($"El registro que se leyó trae {conError} línea(s) de error.");
        }

        _cuentaLineas.Text = lineas.Length switch
        {
            0 => string.Empty,
            1 => "1 línea",
            _ => $"{lineas.Length} líneas",
        };

        if (lineas.Length > 0)
        {
            _registroVacio.Visibility = Visibility.Collapsed;
            return;
        }

        _registroVacio.Visibility = Visibility.Visible;
        _registroVacio.Text = d.RegistroSinPermiso
            ? $"No se pudo leer el registro: {ComandosDeRegistro.DockerNecesitaSudo} y sudo pide contraseña."
            : d.RegistroLeido
                ? "El contenedor no escribió nada en su registro."
                : "No se pudo leer el registro: el contenedor puede usar un driver de registro que «docker logs» no lee.";
    }

    private Paragraph Parrafo(string linea)
    {
        var run = new Run(linea)
        {
            Foreground = NivelDeLinea.De(linea) switch
            {
                GravedadDeLinea.Error => (Brush)FindResource("ConsolaError"),
                GravedadDeLinea.Advertencia => (Brush)FindResource("ConsolaAdvertencia"),
                _ => (Brush)FindResource("TextoConsola"),
            },
        };

        return new Paragraph(run) { Margin = new Thickness(0) };
    }

    private async void AlActualizar(object sender, RoutedEventArgs e) =>
        await CargarAsync().ConfigureAwait(true);

    /// <summary>Relee el registro del servidor y lo vuelve a dibujar.</summary>
    private async void AlForzarRegistro(object sender, RoutedEventArgs e)
    {
        _forzarRegistro.IsEnabled = false;

        var r = await _control.GetDetalleAsync(_contenedor).ConfigureAwait(true);

        _forzarRegistro.IsEnabled = true;

        if (!r.Success || r.Value is null)
        {
            var motivo = r.Error ?? "No se pudo releer el registro.";

            _estado.Text = motivo;
            _estado.Foreground = (Brush)FindResource("Destructivo");
            Avisar(motivo);
            return;
        }

        _detalle = r.Value;
        PintarRegistro(r.Value);

        _estado.Text = $"Registro releído {DateTimeOffset.Now:HH:mm:ss}";
        _estado.Foreground = (Brush)FindResource("TextoTenue");
    }

    /// <summary>Ofrece las dos variantes del comando para entrar al contenedor, con sudo y sin él.</summary>
    /// <param name="sender">El botón.</param>
    /// <param name="e">El clic.</param>
    private void AlEntrar(object sender, RoutedEventArgs e)
    {
        var texto = (Brush)FindResource("Texto");

        var menu = new ContextMenu
        {
            PlacementTarget = _entrar,
            Placement = System.Windows.Controls.Primitives.PlacementMode.Top,
        };

        menu.Items.Add(MenuIconos.Item(
            "Entrar al contenedor", () => Entrar(conSudo: false),
            icono: IconosDeLaInterfaz.Ssh, color: texto));
        menu.Items.Add(MenuIconos.Item(
            "Entrar al contenedor (con sudo)", () => Entrar(conSudo: true),
            icono: IconosDeLaInterfaz.Elevar, color: texto));

        menu.IsOpen = true;
    }

    /// <summary>Escribe el comando en el prompt de la sesión y cierra las fichas que tapan el terminal para que se pueda revisar y ejecutar.</summary>
    /// <param name="conSudo">Si el comando lleva sudo delante.</param>
    private void Entrar(bool conSudo)
    {
        if (_escribirEnElPrompt is not { } escribir
            || !DockerPanel.EscribirEntrada(this, escribir, _contenedor, conSudo))
        {
            return;
        }

        var duena = Owner;

        Close();

        if (duena is StackWindow stack)
        {
            stack.Close();
        }
    }

    private async void AlReiniciar(object sender, RoutedEventArgs e) =>
        await EjecutarAsync(AccionDeContenedor.Reiniciar).ConfigureAwait(true);

    private async void AlDetener(object sender, RoutedEventArgs e) =>
        await EjecutarAsync(AccionDeContenedor.Detener).ConfigureAwait(true);

    private async void AlIniciar(object sender, RoutedEventArgs e) =>
        await EjecutarAsync(AccionDeContenedor.Iniciar).ConfigureAwait(true);

    /// <summary>Inicia, detiene o reinicia el contenedor después de confirmarlo y vuelve a leer su estado, también si la acción falla, porque pudo haber cambiado algo; con el registro en vivo abierto se lo anuncia al visor y, si reinició con éxito, lo reabre antes de releer.</summary>
    /// <param name="accion">Qué se hace.</param>
    private async Task EjecutarAsync(AccionDeContenedor accion)
    {
        var verbo = accion switch
        {
            AccionDeContenedor.Iniciar => "iniciar",
            AccionDeContenedor.Detener => "detener",
            _ => "reiniciar",
        };

        var Verbo = char.ToUpperInvariant(verbo[0]) + verbo[1..];

        var confirmado = Dialogos.Confirmar(
            this,
            $"¿{Verbo} el contenedor?",
            $"Se va a {verbo} «{_contenedor}» en {_servidor}.",
            Verbo);

        if (!confirmado)
        {
            return;
        }

        Ocupar(true);
        _estado.Text = $"{Verbo}ando «{_contenedor}»…";

        var visor = _visor is { IsVisible: true } abierto ? abierto : null;
        var seguia = visor?.Siguiendo == true;

        if (visor is not null && FraseDeCierre(accion) is { } cierre)
        {
            visor.AnunciarAccionPropia(cierre);
        }

        var r = await _control.EjecutarAsync(accion, _contenedor).ConfigureAwait(true);

        if (visor is not null)
        {
            await visor
                .TerminarAccionPropiaAsync(r.Success, DebeReabrirElSeguimiento(accion, seguia, r.Success))
                .ConfigureAwait(true);
        }

        Cambio = true;
        await CargarAsync().ConfigureAwait(true);

        if (!r.Success)
        {
            _estado.Text = $"{r.Error ?? "No se pudo."} · {_estado.Text}";
            _estado.Foreground = (Brush)FindResource("Destructivo");
        }
    }

    /// <summary>Lo que el visor escribe cuando una acción propia le corta el seguimiento.</summary>
    /// <param name="accion">La acción que se ejecuta.</param>
    /// <returns>La frase para detener y reiniciar; null para iniciar, que no corta ningún seguimiento.</returns>
    public static string? FraseDeCierre(AccionDeContenedor accion) => accion switch
    {
        AccionDeContenedor.Detener => "El contenedor se detuvo.",
        AccionDeContenedor.Reiniciar => "El contenedor se reinició.",
        _ => null,
    };

    /// <summary>Si después de la acción hay que reabrir el seguimiento: sólo al reiniciar con éxito un contenedor cuyo registro se seguía.</summary>
    /// <param name="accion">La acción que se ejecutó.</param>
    /// <param name="seguia">Si el registro se seguía antes de la acción.</param>
    /// <param name="salioBien">Si la acción terminó sin error.</param>
    /// <returns>True si hay que reabrir el seguimiento.</returns>
    public static bool DebeReabrirElSeguimiento(AccionDeContenedor accion, bool seguia, bool salioBien) =>
        accion == AccionDeContenedor.Reiniciar && seguia && salioBien;

    /// <summary>Si se ejecutó alguna acción, para que el panel se refresque al cerrar.</summary>
    public bool Cambio { get; private set; }
}
