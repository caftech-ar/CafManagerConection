using System.Runtime.Versioning;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using CafManagerConection.App.Panels;
using CafManagerConection.App.Services;
using CafManagerConection.App.Themes;
using CafManagerConection.Domain.Settings;
using CafManagerConection.Platform;

namespace CafManagerConection.App.Views;

/// <summary>Ficha de un stack compose: cómo se levantó, sus servicios, de qué dependen, en qué redes están y qué dice su registro.</summary>
[SupportedOSPlatform("windows")]
public partial class StackWindow : Window
{
    private readonly ControlDeDocker _control;
    private readonly string _proyecto;
    private readonly string _servidor;
    private readonly IReadOnlyList<ComposeProject> _proyectos;
    private readonly Func<AccionDeCompose, Window, Task> _ejecutar;
    private readonly Func<string, Window, Task>? _actualizarServicio;
    private readonly Action<string, bool>? _escribirEnElPrompt;
    private readonly List<Button> _botonesDeServicio = [];

    private IReadOnlyList<ServicioDelStack> _servicios = [];
    private DestinoDeCompose? _destino;
    private bool _cerrada;

    /// <summary>Crea la ficha; los datos se leen al mostrarse.</summary>
    /// <param name="control">Lee el stack y su registro.</param>
    /// <param name="proyecto">El nombre del proyecto compose.</param>
    /// <param name="servidor">El nombre del servidor, para los títulos.</param>
    /// <param name="proyectos">Lo último que informó <c>docker compose ls</c>, con los servicios declarados.</param>
    /// <param name="ejecutar">Ejecuta pull, up -d o los dos, preguntando y avisando sobre la ventana que recibe.</param>
    /// <param name="actualizarServicio">Ejecuta pull y up -d sobre el servicio que recibe, preguntando y avisando sobre la ventana que recibe; null no ofrece la acción en las tarjetas.</param>
    /// <param name="escribirEnElPrompt">Escribe un texto en el prompt de la sesión, ejecutándolo o no; se pasa a la ficha de cada contenedor, y null no ofrece entrar a un contenedor.</param>
    public StackWindow(
        ControlDeDocker control,
        string proyecto,
        string servidor,
        IReadOnlyList<ComposeProject> proyectos,
        Func<AccionDeCompose, Window, Task> ejecutar,
        Func<string, Window, Task>? actualizarServicio = null,
        Action<string, bool>? escribirEnElPrompt = null)
    {
        _control = control;
        _proyecto = proyecto;
        _servidor = servidor;
        _proyectos = proyectos;
        _ejecutar = ejecutar;
        _actualizarServicio = actualizarServicio;
        _escribirEnElPrompt = escribirEnElPrompt;

        InitializeComponent();

        Title = $"Stack {proyecto} · {servidor}";
        _nombre.Text = proyecto;

        foreach (var boton in new[] { _pull, _up, _pullYUp, _restart, _stop, _start, _actualizar, _verCompose, _verRegistro })
        {
            ToolTipService.SetInitialShowDelay(boton, PanelInventario.DemoraDeLaAyuda);
            ToolTipService.SetShowOnDisabled(boton, true);
        }

        Loaded += async (_, _) => await CargarAsync().ConfigureAwait(true);
        Closed += (_, _) => _cerrada = true;
    }

    /// <summary>Lee el stack y lo muestra; si Docker no contesta, lo dice abajo y deja lo anterior.</summary>
    private async Task CargarAsync()
    {
        _estado.Text = "Leyendo el stack…";
        _estado.SetResourceReference(TextBlock.ForegroundProperty, "TextoTenue");
        Ocupar(true);

        var r = await _control.LeerStackAsync(_proyecto).ConfigureAwait(true);

        if (_cerrada)
        {
            return;
        }

        if (!r.Success)
        {
            Ocupar(false);
            _estado.Text = r.Error ?? "No se pudo leer el stack.";
            _estado.SetResourceReference(TextBlock.ForegroundProperty, "Destructivo");
            return;
        }

        _servicios = r.Value!;
        _destino = DestinoDeCompose.Resolver(
            _proyecto, _proyectos, _servicios.Select(s => s.Contenedor).ToList());

        Mostrar(_destino);
        Ocupar(false);

        _estado.Text = $"Actualizado {DateTimeOffset.Now:HH:mm:ss}";
    }

    /// <summary>Habilita los botones según haya algo en curso, una acción de compose sobre el stack o un motivo para no poder ejecutarla.</summary>
    /// <param name="si">Si la ficha está leyendo o ejecutando algo.</param>
    private void Ocupar(bool si)
    {
        var problema = AccionesDeComposeEnCurso.Que(_servidor, _proyecto) is { } enCurso
            ? $"Ya hay un docker compose {enCurso} en curso sobre este stack."
            : _destino is null ? null : ComandosDeCompose.Validar(_destino);

        foreach (var boton in new[] { _pull, _up, _pullYUp, _restart, _stop, _start }.Concat(_botonesDeServicio))
        {
            boton.IsEnabled = !si && _destino is not null && problema is null;
            boton.ToolTip = problema ?? boton.Tag;
        }

        _verCompose.IsEnabled = !si && _destino is { Archivos.Count: > 0 };
        _verRegistro.IsEnabled = !si && _destino is not null;
        _actualizar.IsEnabled = !si;
    }

    /// <summary>Pinta la cabecera, los datos del proyecto y una tarjeta por servicio.</summary>
    /// <param name="destino">Cómo se levantó el stack.</param>
    private void Mostrar(DestinoDeCompose destino)
    {
        var sinLevantar = ServiciosSinContenedor();
        var terminados = _servicios.Count(s => s.Contenedor.TerminoBien);
        var enMarcha = _servicios.Count(s => s.Contenedor.IsRunning);
        var esperados = _servicios.Count + sinLevantar.Count - terminados;

        _resumen.Text = terminados > 0
            ? $"{enMarcha} de {esperados} corriendo · {terminados} terminado(s)"
            : $"{enMarcha} de {esperados} corriendo";

        _punto.SetResourceReference(
            System.Windows.Shapes.Shape.FillProperty,
            ColorDeGravedad(GravedadDelStack(_servicios.Select(s => s.Contenedor))));

        _directorio.Text = destino.Directorio ?? "El servidor no informa el directorio de trabajo.";

        Datos(destino);

        _tarjetas.Children.Clear();
        _botonesDeServicio.Clear();

        foreach (var servicio in _servicios)
        {
            _tarjetas.Children.Add(Tarjeta(servicio));
        }

        foreach (var nombre in sinLevantar)
        {
            _tarjetas.Children.Add(TarjetaSinContenedor(nombre));
        }
    }

    /// <summary>Los servicios que el compose declara y que no tienen ningún contenedor.</summary>
    /// <returns>Los nombres, ordenados.</returns>
    private List<string> ServiciosSinContenedor()
    {
        var presentes = _servicios.Select(s => s.Servicio).ToHashSet(StringComparer.Ordinal);

        return (_proyectos.FirstOrDefault(p => p.Name == _proyecto)?.Services ?? [])
            .Select(s => s.Name)
            .Where(s => !presentes.Contains(s))
            .OrderBy(s => s, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>La gravedad del stack sin contar los trabajos que terminaron bien.</summary>
    /// <param name="contenedores">Los contenedores del stack.</param>
    /// <returns>Falla si alguno falla; si no, corriendo si alguno corre; si no, advertencia o detenido.</returns>
    private static GravedadDeContenedor GravedadDelStack(IEnumerable<ContainerInfo> contenedores)
    {
        var gravedades = contenedores.Where(c => !c.TerminoBien).Select(c => c.Gravedad).ToHashSet();

        if (gravedades.Contains(GravedadDeContenedor.Falla))
        {
            return GravedadDeContenedor.Falla;
        }

        if (gravedades.Contains(GravedadDeContenedor.Corriendo))
        {
            return GravedadDeContenedor.Corriendo;
        }

        return gravedades.Contains(GravedadDeContenedor.Advertencia)
            ? GravedadDeContenedor.Advertencia
            : GravedadDeContenedor.Detenido;
    }

    /// <summary>La clave del pincel del tema que le corresponde a una gravedad.</summary>
    /// <param name="gravedad">La gravedad.</param>
    /// <returns>La clave del pincel.</returns>
    private static string ColorDeGravedad(GravedadDeContenedor gravedad) => gravedad switch
    {
        GravedadDeContenedor.Corriendo => "EstadoConectado",
        GravedadDeContenedor.Advertencia => "IconoAmbar",
        GravedadDeContenedor.Falla => "EstadoError",
        _ => "EstadoInactivo",
    };

    /// <summary>La columna izquierda: cómo se levantó el stack, quién espera a quién y en qué redes está cada servicio.</summary>
    /// <param name="destino">Cómo se levantó el stack.</param>
    private void Datos(DestinoDeCompose destino)
    {
        _datos.Children.Clear();

        Titulo("Proyecto", IconosDeLaInterfaz.Stack, "IconoCyan", primero: true);
        Dato("Directorio de trabajo", destino.Directorio ?? "—");
        Dato("Archivos compose", destino.Archivos.Count > 0 ? string.Join(Environment.NewLine, destino.Archivos) : "—");
        Dato(
            "Archivos de entorno",
            destino.ArchivosDeEntorno is { Count: > 0 } entorno
                ? string.Join(Environment.NewLine, entorno)
                : "ninguno");

        var versiones = _servicios
            .Select(s => s.VersionDeCompose)
            .OfType<string>()
            .Distinct(StringComparer.Ordinal)
            .ToList();

        Dato("Versión de compose que lo levantó", versiones.Count > 0 ? string.Join(", ", versiones) : "—");

        if (destino.Discrepancia is { } discrepancia)
        {
            Dato("Discrepancia entre contenedores", discrepancia, "IconoAmbar");
        }

        Titulo("Dependencias", IconosDeLaInterfaz.Dependencias, "IconoVioleta");

        var dependencias = _servicios
            .SelectMany(s => s.Dependencias.Select(d => QueEspera(s.Servicio, d.Servicio, d.Condicion)))
            .ToList();

        Texto(dependencias.Count > 0
            ? string.Join(Environment.NewLine, dependencias)
            : "Ningún servicio espera a otro.");

        Titulo("Redes", IconosDeLaInterfaz.PuertoInterno, "IconoNaranja");

        var redes = _servicios
            .SelectMany(s => s.Redes.Select(r => (Red: r, s.Servicio)))
            .GroupBy(x => x.Red, StringComparer.Ordinal)
            .OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (redes.Count == 0)
        {
            Texto("Ningún contenedor está conectado a una red.");
        }

        foreach (var red in redes)
        {
            Dato(red.Key, string.Join(", ", red.Select(x => x.Servicio).Distinct(StringComparer.Ordinal)));
        }
    }

    /// <summary>Una dependencia dicha en castellano, como «backend espera a que migrate termine bien».</summary>
    /// <param name="servicio">El que espera.</param>
    /// <param name="dependencia">El esperado.</param>
    /// <param name="condicion">La condición de compose, como <c>service_healthy</c>.</param>
    /// <returns>La frase.</returns>
    public static string QueEspera(string servicio, string dependencia, string condicion) => condicion switch
    {
        "service_completed_successfully" => $"{servicio} espera a que {dependencia} termine bien",
        "service_healthy" => $"{servicio} espera a que {dependencia} esté sano",
        "service_started" => $"{servicio} espera a que {dependencia} arranque",
        _ => $"{servicio} espera a {dependencia} ({condicion})",
    };

    /// <summary>El estado de un servicio en una frase corta: si corre, su salud y desde cuándo; si terminó, cómo y cuándo.</summary>
    /// <param name="s">El servicio.</param>
    /// <returns>La frase.</returns>
    public static string EstadoDe(ServicioDelStack s)
    {
        var c = s.Contenedor;

        if (c.IsRunning)
        {
            var salud = s.Salud switch
            {
                "healthy" => " · sano",
                "unhealthy" => " · no sano",
                "starting" => " · arrancando",
                null => string.Empty,
                var otra => $" · {otra}",
            };

            return $"corriendo{salud}" + (s.Desde is { } desde ? $" · desde {SeguimientoDeArchivo.Hace(desde)}" : string.Empty);
        }

        var cuando = s.Hasta is { } hasta ? $" · {SeguimientoDeArchivo.Hace(hasta)}" : string.Empty;

        return c.State switch
        {
            "exited" when s.CodigoDeSalida == 0 => $"terminó bien{cuando}",
            "exited" => $"detenido con código {s.CodigoDeSalida}{cuando}",
            var otro => otro,
        };
    }

    /// <summary>La tarjeta de un servicio: estado, imagen completa, puertos, origen de la imagen y reinicios, y el botón para actualizar sólo ese servicio. Se resalta al pasar por arriba y con un clic abre la ficha del contenedor.</summary>
    /// <param name="s">El servicio.</param>
    /// <returns>La tarjeta.</returns>
    private Border Tarjeta(ServicioDelStack s)
    {
        var c = s.Contenedor;
        var color = c.TerminoBien ? "TextoTenue" : ColorDeGravedad(c.Gravedad);
        var pila = new StackPanel();

        pila.Children.Add(Encabezado(s.Servicio, EstadoDe(s), color, c.Image));
        pila.Children.Add(Linea(c.Image, mono: true, ayuda: "Imagen"));

        if (c.Name != s.Servicio)
        {
            pila.Children.Add(Linea($"contenedor {c.Name}"));
        }

        if (c.Puertos is { Count: > 0 } puertos)
        {
            pila.Children.Add(Puertos(puertos));
        }

        if (Origen(s) is { } origen)
        {
            pila.Children.Add(ConIcono(IconosDeLaInterfaz.OrigenDeImagen, "IconoVioleta", origen));
        }

        if (s.Reinicios > 0)
        {
            var veces = s.Reinicios == 1 ? "1 vez" : $"{s.Reinicios} veces";
            var reinicios = Linea($"Docker lo reinició {veces} · política de reinicio {s.Politica ?? "ninguna"}");
            reinicios.SetResourceReference(TextBlock.ForegroundProperty, "IconoAmbar");
            pila.Children.Add(reinicios);
        }

        if (_actualizarServicio is not null)
        {
            pila.Children.Add(BotonActualizarServicio(s.Servicio));
        }

        var tarjeta = Marco(color, pila);
        tarjeta.Cursor = System.Windows.Input.Cursors.Hand;
        tarjeta.ToolTip = "Clic: ficha del contenedor";
        ToolTipService.SetInitialShowDelay(tarjeta, PanelInventario.DemoraDeLaAyuda);

        void Resaltar(bool encima) =>
            tarjeta.SetResourceReference(Border.BackgroundProperty, encima ? "Seleccion" : "Fondo");

        tarjeta.MouseEnter += (_, _) => Resaltar(true);
        tarjeta.MouseLeave += (_, _) => Resaltar(false);
        tarjeta.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            AbrirContenedor(c.Name);
            Resaltar(tarjeta.IsMouseOver);
        };

        return tarjeta;
    }

    /// <summary>El botón de la tarjeta que baja la imagen de un solo servicio y recrea sólo su contenedor.</summary>
    /// <param name="servicio">El nombre del servicio.</param>
    /// <returns>El botón, que no abre la ficha del contenedor al tocarlo.</returns>
    private Button BotonActualizarServicio(string servicio)
    {
        var boton = new Button
        {
            Content = "Actualizar este servicio…",
            Style = (Style)FindResource("BotonSecundario"),
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 6, 0, 0),
            Tag = $"docker compose pull y up -d --no-deps sobre «{servicio}»: baja su imagen y recrea sólo su contenedor; el resto del stack no se toca; pregunta antes",
        };

        BotonConIcono.SetClave(boton, IconosDeLaInterfaz.Refrescar);
        boton.ToolTip = boton.Tag;
        ToolTipService.SetInitialShowDelay(boton, PanelInventario.DemoraDeLaAyuda);
        ToolTipService.SetShowOnDisabled(boton, true);

        boton.Click += async (_, e) =>
        {
            e.Handled = true;
            await ActualizarServicioAsync(servicio).ConfigureAwait(true);
        };

        _botonesDeServicio.Add(boton);

        return boton;
    }

    /// <summary>Ejecuta pull y up -d sobre un servicio y después vuelve a leer el stack.</summary>
    /// <param name="servicio">El nombre del servicio.</param>
    private async Task ActualizarServicioAsync(string servicio)
    {
        if (_actualizarServicio is null)
        {
            return;
        }

        Ocupar(true);

        try
        {
            await _actualizarServicio(servicio, this).ConfigureAwait(true);
        }
        finally
        {
            if (!_cerrada)
            {
                Ocupar(false);
            }
        }

        if (!_cerrada)
        {
            await CargarAsync().ConfigureAwait(true);
        }
    }

    /// <summary>La tarjeta de un servicio que el compose declara y que no tiene contenedor.</summary>
    /// <param name="servicio">El nombre del servicio.</param>
    /// <returns>La tarjeta.</returns>
    private Border TarjetaSinContenedor(string servicio)
    {
        var pila = new StackPanel();

        pila.Children.Add(Encabezado(servicio, "sin levantar", "TextoTenue", imagen: null));
        pila.Children.Add(Linea("El compose lo declara, pero no hay ningún contenedor de este servicio."));

        return Marco("TextoTenue", pila);
    }

    /// <summary>El marco de una tarjeta, con el borde izquierdo del color de su estado.</summary>
    /// <param name="color">La clave del pincel del borde.</param>
    /// <param name="contenido">Lo de adentro.</param>
    /// <returns>El marco.</returns>
    private static Border Marco(string color, UIElement contenido)
    {
        var marco = new Border
        {
            Margin = new Thickness(0, 0, 0, 10),
            Padding = new Thickness(12, 9, 12, 10),
            CornerRadius = new CornerRadius(4),
            BorderThickness = new Thickness(3, 0, 0, 0),
            Child = contenido,
        };

        marco.SetResourceReference(Border.BackgroundProperty, "Fondo");
        marco.SetResourceReference(Border.BorderBrushProperty, color);

        return marco;
    }

    /// <summary>La primera línea de una tarjeta: icono de la aplicación y nombre a la izquierda, estado a la derecha.</summary>
    /// <param name="servicio">El nombre del servicio.</param>
    /// <param name="estado">El estado en una frase.</param>
    /// <param name="color">La clave del pincel del estado.</param>
    /// <param name="imagen">La imagen, para reconocer la aplicación; null si no hay contenedor.</param>
    /// <returns>La línea.</returns>
    private static Grid Encabezado(string servicio, string estado, string color, string? imagen)
    {
        var grilla = new Grid { Margin = new Thickness(0, 0, 0, 4) };
        grilla.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grilla.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var producto = imagen is null ? null : AplicacionesConocidas.Reconocer(imagen);
        var izquierda = new StackPanel { Orientation = Orientation.Horizontal };

        var icono = new IconoVectorial
        {
            Clave = producto is null ? IconosPorOmision.Desconocido : IconosDeAplicacion.Glifo(producto),
            Tamano = 15,
            Margin = new Thickness(0, 0, 8, 0),
            VerticalAlignment = VerticalAlignment.Center,
        };

        icono.SetResourceReference(IconoVectorial.PincelProperty, PincelDelEnfasis.ClaveDelPincel(producto is not null));

        izquierda.Children.Add(icono);
        izquierda.Children.Add(new TextBlock
        {
            Text = servicio,
            FontSize = 14,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
        });

        var derecha = new TextBlock
        {
            Text = estado,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(12, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
        };

        derecha.SetResourceReference(TextBlock.ForegroundProperty, color);
        Grid.SetColumn(derecha, 1);

        grilla.Children.Add(izquierda);
        grilla.Children.Add(derecha);

        return grilla;
    }

    /// <summary>Una línea tenue de una tarjeta, que se corta en varias si no entra.</summary>
    /// <param name="texto">El texto.</param>
    /// <param name="mono">Si va en letra de ancho fijo, como una imagen o una ruta.</param>
    /// <param name="ayuda">La ayuda emergente; null si no tiene.</param>
    /// <returns>La línea.</returns>
    private TextBlock Linea(string texto, bool mono = false, string? ayuda = null)
    {
        var linea = new TextBlock
        {
            Text = texto,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(23, 1, 0, 1),
            ToolTip = ayuda,
        };

        linea.SetResourceReference(StyleProperty, "Tenue");

        if (mono)
        {
            linea.FontFamily = (FontFamily)FindResource("FuenteMono");
            linea.FontSize = (double)FindResource("CuerpoChico");
        }

        return linea;
    }

    /// <summary>Una línea de una tarjeta con un icono delante.</summary>
    /// <param name="icono">La clave del icono.</param>
    /// <param name="color">La clave del pincel del icono.</param>
    /// <param name="texto">El texto.</param>
    /// <returns>La línea.</returns>
    private StackPanel ConIcono(string icono, string color, string texto)
    {
        var fila = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(23, 3, 0, 1) };

        var glifo = new IconoVectorial
        {
            Clave = icono,
            Tamano = 13,
            Margin = new Thickness(0, 0, 6, 0),
            VerticalAlignment = VerticalAlignment.Center,
        };

        glifo.SetResourceReference(IconoVectorial.PincelProperty, color);

        var linea = Linea(texto);
        linea.Margin = new Thickness(0);
        linea.VerticalAlignment = VerticalAlignment.Center;

        fila.Children.Add(glifo);
        fila.Children.Add(linea);

        return fila;
    }

    /// <summary>Los puertos de una tarjeta, juntados por alcance con su icono; la dirección de cada uno queda en la ayuda emergente.</summary>
    /// <param name="puertos">Los puertos del contenedor.</param>
    /// <returns>La línea.</returns>
    private WrapPanel Puertos(IReadOnlyList<PuertoDeContenedor> puertos)
    {
        var fila = new WrapPanel
        {
            Margin = new Thickness(23, 3, 0, 1),
            ToolTip = string.Join(Environment.NewLine, puertos.Select(DockerPanel.DescribirPuerto)),
        };

        foreach (var tramo in DockerPanel.TramosDe(puertos, clave => (Brush)FindResource(clave)))
        {
            var glifo = new IconoVectorial
            {
                Clave = tramo.Icono,
                Tamano = 13,
                Pincel = tramo.Color,
                Margin = new Thickness(0, 0, 6, 0),
                VerticalAlignment = VerticalAlignment.Center,
            };

            var texto = new TextBlock
            {
                Text = tramo.Texto,
                Margin = new Thickness(0, 0, 14, 0),
                VerticalAlignment = VerticalAlignment.Center,
            };

            fila.Children.Add(glifo);
            fila.Children.Add(texto);
        }

        return fila;
    }

    /// <summary>De dónde sale la imagen, según sus etiquetas OCI: repositorio, versión y commit.</summary>
    /// <param name="s">El servicio.</param>
    /// <returns>La frase, o null si la imagen no trae ninguna de las tres etiquetas.</returns>
    public static string? Origen(ServicioDelStack s)
    {
        var partes = new List<string>();

        if (s.OrigenDeImagen is { } origen)
        {
            partes.Add(origen);
        }

        if (s.VersionDeImagen is { } version)
        {
            partes.Add($"versión {version}");
        }

        if (s.RevisionDeImagen is { } revision)
        {
            partes.Add($"commit {revision[..Math.Min(12, revision.Length)]}");
        }

        return partes.Count > 0 ? string.Join(" · ", partes) : null;
    }

    /// <summary>Encabezado de un bloque de la columna izquierda: icono con color y el nombre en mayúsculas pequeñas.</summary>
    /// <param name="texto">El nombre del bloque.</param>
    /// <param name="icono">La clave del icono.</param>
    /// <param name="color">La clave del pincel del icono.</param>
    /// <param name="primero">Si es el primero, sin espacio arriba.</param>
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

    /// <summary>Un dato de la columna izquierda: el nombre arriba y el valor en letra de ancho fijo.</summary>
    /// <param name="titulo">El nombre del dato.</param>
    /// <param name="valor">El valor.</param>
    /// <param name="pincel">La clave del pincel del valor, para destacarlo; null para el normal.</param>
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

    /// <summary>Un párrafo de la columna izquierda, sin nombre.</summary>
    /// <param name="texto">El texto; cada línea, un renglón.</param>
    private void Texto(string texto)
    {
        var bloque = new TextBlock
        {
            Text = texto,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 10),
            LineHeight = 20,
        };

        _datos.Children.Add(bloque);
    }

    /// <summary>Abre la ficha de un contenedor del stack y vuelve a leer el stack si se hizo algo con él.</summary>
    /// <param name="contenedor">El nombre del contenedor.</param>
    private void AbrirContenedor(string contenedor)
    {
        if (!ControlDeDocker.EsNombreValido(contenedor))
        {
            return;
        }

        var ficha = new ContenedorWindow(_control, contenedor, _servidor, _escribirEnElPrompt) { Owner = this };

        ficha.ShowDialog();

        if (ficha.Cambio)
        {
            _ = CargarAsync();
        }
    }

    /// <summary>Ejecuta una acción de compose sobre el stack y después lo vuelve a leer.</summary>
    /// <param name="accion">Qué se ejecuta.</param>
    private async Task EjecutarAsync(AccionDeCompose accion)
    {
        Ocupar(true);

        try
        {
            await _ejecutar(accion, this).ConfigureAwait(true);
        }
        finally
        {
            if (!_cerrada)
            {
                Ocupar(false);
            }
        }

        if (!_cerrada)
        {
            await CargarAsync().ConfigureAwait(true);
        }
    }

    /// <summary>Baja las imágenes del stack.</summary>
    /// <param name="sender">El botón.</param>
    /// <param name="e">El clic.</param>
    private async void AlPull(object sender, RoutedEventArgs e) =>
        await EjecutarAsync(AccionDeCompose.Pull).ConfigureAwait(true);

    /// <summary>Levanta el stack, preguntando antes.</summary>
    /// <param name="sender">El botón.</param>
    /// <param name="e">El clic.</param>
    private async void AlUp(object sender, RoutedEventArgs e) =>
        await EjecutarAsync(AccionDeCompose.Up).ConfigureAwait(true);

    /// <summary>Baja las imágenes y levanta el stack, preguntando antes.</summary>
    /// <param name="sender">El botón.</param>
    /// <param name="e">El clic.</param>
    private async void AlPullYUp(object sender, RoutedEventArgs e) =>
        await EjecutarAsync(AccionDeCompose.PullYUp).ConfigureAwait(true);

    /// <summary>Reinicia los contenedores del stack sin recrearlos, preguntando antes.</summary>
    /// <param name="sender">El botón.</param>
    /// <param name="e">El clic.</param>
    private async void AlRestart(object sender, RoutedEventArgs e) =>
        await EjecutarAsync(AccionDeCompose.Restart).ConfigureAwait(true);

    /// <summary>Detiene los contenedores del stack sin borrarlos, preguntando antes.</summary>
    /// <param name="sender">El botón.</param>
    /// <param name="e">El clic.</param>
    private async void AlStop(object sender, RoutedEventArgs e) =>
        await EjecutarAsync(AccionDeCompose.Stop).ConfigureAwait(true);

    /// <summary>Arranca los contenedores detenidos del stack, preguntando antes.</summary>
    /// <param name="sender">El botón.</param>
    /// <param name="e">El clic.</param>
    private async void AlStart(object sender, RoutedEventArgs e) =>
        await EjecutarAsync(AccionDeCompose.Start).ConfigureAwait(true);

    /// <summary>Vuelve a leer el stack.</summary>
    /// <param name="sender">El botón.</param>
    /// <param name="e">El clic.</param>
    private async void AlActualizar(object sender, RoutedEventArgs e) =>
        await CargarAsync().ConfigureAwait(true);

    /// <summary>Muestra los archivos compose tal como están en el servidor; los de entorno no, porque llevan contraseñas.</summary>
    /// <param name="sender">El botón.</param>
    /// <param name="e">El clic.</param>
    private async void AlVerCompose(object sender, RoutedEventArgs e)
    {
        if (_destino is not { } destino)
        {
            return;
        }

        _verCompose.IsEnabled = false;

        var r = await _control.LeerArchivosDeComposeAsync(destino).ConfigureAwait(true);

        if (_cerrada)
        {
            return;
        }

        _verCompose.IsEnabled = true;

        if (!r.Success)
        {
            Dialogos.Advertir(this, "No se pudo leer el compose", r.Error ?? "El servidor no devolvió nada.");
            return;
        }

        TextViewerWindow.MostrarArchivo(
            this, $"{string.Join(", ", destino.Archivos)} · {_servidor}", r.Value ?? string.Empty);
    }

    /// <summary>Abre el registro de todos los servicios del stack, siguiendo lo que llega.</summary>
    /// <param name="sender">El botón.</param>
    /// <param name="e">El clic.</param>
    private void AlVerRegistro(object sender, RoutedEventArgs e)
    {
        if (_destino is { } destino)
        {
            VisorDeRegistroWindow.Mostrar(Owner ?? this, new RegistroDelStack(_control, destino));
        }
    }
}
