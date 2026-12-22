using System.Runtime.Versioning;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using CafManagerConection.App.Panels;
using CafManagerConection.App.Themes;
using CafManagerConection.Platform;

namespace CafManagerConection.App.Views;

/// <summary>Ficha de un dominio de nginx: sus server con sus escuchas, rutas, certificados, raíces, registros y upstreams.</summary>
[SupportedOSPlatform("windows")]
public partial class DominioDeNginxWindow : Window
{
    private readonly NginxPanel _panel;
    private readonly string _claveDelDominio;
    private readonly string _idDelResaltado;
    private readonly List<Button> _botonesDeServer = [];

    private IReadOnlyList<NginxPanel.Fila> _filas = [];
    private bool _cerrada;

    /// <summary>Crea la ficha con lo que el panel ya leyó del dominio.</summary>
    /// <param name="panel">El panel de nginx, que vuelve a leer la configuración, abre archivos y registros, y valida y recarga.</param>
    /// <param name="claveDelDominio">La clave del dominio en el árbol del panel.</param>
    /// <param name="idDelResaltado">El identificador del server que se resalta.</param>
    public DominioDeNginxWindow(NginxPanel panel, string claveDelDominio, string idDelResaltado)
    {
        _panel = panel;
        _claveDelDominio = claveDelDominio;
        _idDelResaltado = idDelResaltado;

        InitializeComponent();

        _acciones.Visibility = panel.PuedeRecargar ? Visibility.Visible : Visibility.Collapsed;

        foreach (var boton in new[] { _verArchivo, _registros, _validar, _recargar, _actualizar })
        {
            ToolTipService.SetInitialShowDelay(boton, PanelInventario.DemoraDeLaAyuda);
            ToolTipService.SetShowOnDisabled(boton, true);
        }

        Loaded += (_, _) =>
        {
            Mostrar(_panel.FilasDe(_claveDelDominio));

            if (Dominio is not null)
            {
                Informar("Lo que leyó el panel; «Actualizar» vuelve a leer nginx.");
            }
        };

        Closed += (_, _) => _cerrada = true;
    }

    /// <summary>La cabecera del dominio; null si ya no está en la configuración.</summary>
    private NginxPanel.Fila? Dominio => _filas.FirstOrDefault(f => f.EsDominio);

    /// <summary>Las filas de los server del dominio, en el orden del árbol.</summary>
    private List<NginxPanel.Fila> Servers => _filas.Where(f => f.Padres.Count == 1).ToList();

    /// <summary>El server resaltado: el de la fila desde la que se abrió o, si ya no está, el primero.</summary>
    private NginxPanel.Fila? Resaltado =>
        Servers.FirstOrDefault(s => s.Sitios[0].Id == _idDelResaltado) ?? Servers.FirstOrDefault();

    /// <summary>Las rutas de un server.</summary>
    /// <param name="server">La fila del server.</param>
    /// <returns>Sus filas de ruta, en el orden de la configuración.</returns>
    private List<NginxPanel.Fila> RutasDe(NginxPanel.Fila server) =>
        _filas.Where(f => f.Padres.Count == 2 && ReferenceEquals(f.Sitios[0], server.Sitios[0])).ToList();

    /// <summary>Pinta la cabecera, los datos del dominio y una tarjeta por server; si el dominio ya no está, lo dice.</summary>
    /// <param name="filas">Las filas del dominio en el árbol del panel.</param>
    private void Mostrar(IReadOnlyList<NginxPanel.Fila> filas)
    {
        _filas = filas;
        _datos.Children.Clear();
        _tarjetas.Children.Clear();
        _botonesDeServer.Clear();

        if (Dominio is not { } dominio)
        {
            Avisar("El dominio ya no está en la configuración de nginx.");
            Ocupar(false);
            return;
        }

        var servers = Servers;
        var rutas = _filas.Where(f => f.Padres.Count == 2).ToList();
        var rotas = rutas.Count(r => r.GravedadDelEstado == GravedadDeSitio.Falla);

        Title = $"nginx · {dominio.Nombre}";
        _nombre.Text = dominio.Nombre;
        _icono.Clave = dominio.Identidad;
        _resumen.Text = $"{servers.Count} server · {rutas.Count} ruta(s)" + (rotas > 0 ? $" · {rotas} rota(s)" : string.Empty);

        _punto.SetResourceReference(
            System.Windows.Shapes.Shape.FillProperty,
            ColorDeGravedad(Peor(servers.Select(s => s.GravedadDelVencimiento).Concat(rutas.Select(r => r.GravedadDelEstado)))));

        var archivos = servers
            .Select(s => s.RutaDelArchivo)
            .OfType<string>()
            .Distinct(StringComparer.Ordinal)
            .ToList();

        _origen.Text = archivos.Count > 0 ? $"{dominio.Origen} · {string.Join(", ", archivos)}" : dominio.Origen;

        Datos(dominio, servers);

        var resaltado = Resaltado;
        Border? tarjetaResaltada = null;

        foreach (var server in servers)
        {
            var tarjeta = Tarjeta(server, ReferenceEquals(server, resaltado));
            _tarjetas.Children.Add(tarjeta);

            if (ReferenceEquals(server, resaltado))
            {
                tarjetaResaltada = tarjeta;
            }
        }

        if (tarjetaResaltada is not null)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => tarjetaResaltada.BringIntoView());
        }

        Ocupar(false);
    }

    /// <summary>La peor de varias gravedades.</summary>
    /// <param name="gravedades">Las gravedades.</param>
    /// <returns>La peor; normal si no hay ninguna.</returns>
    private static GravedadDeSitio Peor(IEnumerable<GravedadDeSitio> gravedades) =>
        gravedades.DefaultIfEmpty(GravedadDeSitio.Normal).Max();

    /// <summary>La clave del pincel del tema que le corresponde a una gravedad.</summary>
    /// <param name="gravedad">La gravedad.</param>
    /// <returns>Rojo si falla, ámbar si hay que mirarlo y verde si no.</returns>
    private static string ColorDeGravedad(GravedadDeSitio gravedad) => gravedad switch
    {
        GravedadDeSitio.Falla => "EstadoError",
        GravedadDeSitio.Advertencia => "IconoAmbar",
        _ => "EstadoConectado",
    };

    /// <summary>La clave del pincel de un texto según su gravedad: tenue si no hay nada que avisar.</summary>
    /// <param name="gravedad">La gravedad.</param>
    /// <returns>La clave del pincel.</returns>
    private static string ColorDeTexto(GravedadDeSitio gravedad) =>
        gravedad == GravedadDeSitio.Normal ? "TextoTenue" : ColorDeGravedad(gravedad);

    /// <summary>Habilita los botones según haya algo en curso.</summary>
    /// <param name="si">Si la ficha está leyendo o abriendo algo.</param>
    private void Ocupar(bool si)
    {
        var hayDominio = Dominio is not null;

        _verArchivo.IsEnabled = !si && Resaltado is { RutaDelArchivo: not null };
        _registros.IsEnabled = !si && hayDominio;
        _validar.IsEnabled = !si && hayDominio;
        _recargar.IsEnabled = !si && hayDominio;
        _actualizar.IsEnabled = !si;

        foreach (var boton in _botonesDeServer)
        {
            boton.IsEnabled = !si;
        }
    }

    /// <summary>Muestra un problema en la línea de estado de la cabecera.</summary>
    /// <param name="texto">Qué pasó.</param>
    private void Avisar(string texto)
    {
        _estado.Text = texto;
        _estado.SetResourceReference(TextBlock.ForegroundProperty, "Destructivo");
    }

    /// <summary>Muestra en la línea de estado algo que salió bien.</summary>
    /// <param name="texto">Qué pasó.</param>
    private void Informar(string texto)
    {
        _estado.Text = texto;
        _estado.SetResourceReference(TextBlock.ForegroundProperty, "TextoTenue");
    }

    /// <summary>La columna izquierda: nombres, escuchas, certificados, raíces, registros y upstreams del dominio.</summary>
    /// <param name="dominio">La cabecera del dominio.</param>
    /// <param name="servers">Las filas de sus server.</param>
    private void Datos(NginxPanel.Fila dominio, IReadOnlyList<NginxPanel.Fila> servers)
    {
        var sitios = dominio.Sitios;
        var lectura = dominio.Lectura;

        Titulo("Dominio", dominio.Identidad, "IconoCyan", primero: true);

        var nombres = sitios.SelectMany(s => s.ServerNames).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

        Dato("Nombres", nombres.Count > 0 ? string.Join(Environment.NewLine, nombres) : "sin server_name");
        Dato("nginx", dominio.Origen);
        Dato("Lectura", lectura.Aproximada ? "de los archivos de configuración, sin nginx -T" : "nginx -T");

        Titulo("Escuchas", IconosDeLaInterfaz.PuertoExpuesto, "IconoNaranja");

        foreach (var server in servers)
        {
            Dato(server.Nombre, string.Join(Environment.NewLine, server.Sitios[0].Escuchas.Select(TextoDeEscucha)));
        }

        Titulo("Certificados", IconosDeLaInterfaz.SitioSeguro, "IconoVerde");

        var seguros = servers.Where(s => s.Sitios[0].EsSeguro).ToList();

        if (seguros.Count == 0)
        {
            Texto("Ningún server del dominio atiende TLS.");
        }

        foreach (var server in seguros)
        {
            Dato(
                server.Nombre,
                server.Sitios[0].Certificados.Count > 0
                    ? string.Join(Environment.NewLine, server.Sitios[0].Certificados)
                    : "no declara ssl_certificate");

            Dato(
                "Vence",
                server.Vence,
                server.GravedadDelVencimiento == GravedadDeSitio.Normal ? null : ColorDeGravedad(server.GravedadDelVencimiento));
        }

        Titulo("Raíz", IconosDeLaInterfaz.Carpeta, "IconoAmbar");

        var raices = sitios.Select(s => s.DocumentRoot).OfType<string>().Distinct(StringComparer.Ordinal).ToList();

        if (raices.Count > 0)
        {
            Texto(string.Join(Environment.NewLine, raices));
        }
        else
        {
            Texto("Ningún server declara root.");
        }

        Titulo("Registros", IconosDeLaInterfaz.ArchivoRegistro, "IconoVioleta");

        var registros = sitios.SelectMany(s => s.Registros).DistinctBy(r => (r.Clase, r.Ruta)).ToList();

        Dato("Accesos", RutasDeRegistro(registros, ClaseDeRegistroDeNginx.Accesos));
        Dato("Errores", RutasDeRegistro(registros, ClaseDeRegistroDeNginx.Errores));

        var upstreams = sitios
            .SelectMany(s => s.Locations)
            .Where(l => l.Directiva is "proxy_pass" or "fastcgi_pass" or "grpc_pass")
            .Select(l => DestinoDeNginx.Resolver(l.Destino, lectura.Configuracion.Upstreams).Upstream)
            .OfType<UpstreamDeNginx>()
            .DistinctBy(u => u.Nombre)
            .ToList();

        if (upstreams.Count > 0)
        {
            Titulo("Upstreams", IconosDeLaInterfaz.Dependencias, "IconoAzul");

            foreach (var upstream in upstreams)
            {
                Dato(upstream.Nombre, string.Join(Environment.NewLine, upstream.Servidores.Select(s => s.Texto)));
            }
        }
    }

    /// <summary>Un <c>listen</c> como se escribe en la configuración.</summary>
    /// <param name="escucha">La escucha.</param>
    /// <returns>Como <c>[::]:443 ssl default_server</c>.</returns>
    public static string TextoDeEscucha(EscuchaDeNginx escucha)
    {
        var donde = escucha.Puerto == 0 ? escucha.Direccion ?? "—"
            : escucha.Direccion is null ? $"{escucha.Puerto}"
            : $"{escucha.Direccion}:{escucha.Puerto}";

        return donde + (escucha.Tls ? " ssl" : string.Empty) + (escucha.PorOmision ? " default_server" : string.Empty);
    }

    /// <summary>Las rutas de los registros de una clase, una por renglón.</summary>
    /// <param name="registros">Los registros del dominio, sin repetir.</param>
    /// <param name="clase">Accesos o errores.</param>
    /// <returns>Las rutas; «ninguno» si no hay.</returns>
    private static string RutasDeRegistro(IEnumerable<RegistroDeNginx> registros, ClaseDeRegistroDeNginx clase)
    {
        var rutas = registros.Where(r => r.Clase == clase).Select(r => r.Ruta).ToList();

        return rutas.Count > 0 ? string.Join(Environment.NewLine, rutas) : "ninguno";
    }

    /// <summary>La tarjeta de un server: sus puertos y el vencimiento, sus nombres, archivo y raíz, la redirección o sus rutas, y el botón para ver su archivo.</summary>
    /// <param name="server">La fila del server.</param>
    /// <param name="resaltado">Si es el server desde el que se abrió la ficha.</param>
    /// <returns>La tarjeta.</returns>
    private Border Tarjeta(NginxPanel.Fila server, bool resaltado)
    {
        var sitio = server.Sitios[0];
        var rutas = RutasDe(server);
        var redirige = DominiosDeNginx.RedirigeAHttps(sitio);
        var gravedad = Peor(rutas.Select(r => r.GravedadDelEstado).Append(server.GravedadDelVencimiento));
        var pila = new StackPanel();

        pila.Children.Add(Encabezado(server.Identidad, server.Nombre, server.Vence, ColorDeTexto(server.GravedadDelVencimiento)));

        if (sitio.ServerNames.Count > 0)
        {
            pila.Children.Add(Linea($"server_name {string.Join(' ', sitio.ServerNames)}", mono: true));
        }

        if (server.RutaDelArchivo is { } archivo)
        {
            pila.Children.Add(Linea(
                server.LineaDelServer > 0 ? $"{archivo}, línea {server.LineaDelServer}" : archivo, mono: true));
        }

        if (sitio.DocumentRoot is { } raiz)
        {
            pila.Children.Add(Linea($"root {raiz}", mono: true));
        }

        if (redirige)
        {
            pila.Children.Add(Linea(server.Destino, mono: true));
        }

        if (rutas.Count > 0)
        {
            pila.Children.Add(TablaDeRutas(rutas));
        }

        if (server.RutaDelArchivo is not null)
        {
            pila.Children.Add(BotonVerArchivo(server));
        }

        var tarjeta = Marco(redirige ? "TextoTenue" : ColorDeGravedad(gravedad), pila);

        if (resaltado)
        {
            tarjeta.SetResourceReference(Border.BackgroundProperty, "Seleccion");
        }

        return tarjeta;
    }

    /// <summary>Las rutas de un server en tres columnas: la ruta, a dónde manda lo que recibe y si responde.</summary>
    /// <param name="rutas">Las filas de ruta del server.</param>
    /// <returns>La grilla, con una fila de títulos.</returns>
    private Grid TablaDeRutas(IReadOnlyList<NginxPanel.Fila> rutas)
    {
        var grilla = new Grid { Margin = new Thickness(23, 8, 0, 2) };

        grilla.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto, MaxWidth = 260 });
        grilla.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grilla.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto, MaxWidth = 260 });

        grilla.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        foreach (var (titulo, columna) in new[] { ("RUTA", 0), ("DESTINO", 1), ("ESTADO", 2) })
        {
            var celda = Celda(titulo, 0, columna, mono: false, "TextoTenue");
            celda.FontSize = 10;
            celda.FontWeight = FontWeights.SemiBold;
            celda.Margin = new Thickness(0, 0, 14, 3);
            grilla.Children.Add(celda);
        }

        for (var i = 0; i < rutas.Count; i++)
        {
            var ruta = rutas[i];
            grilla.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var nombre = Celda(ruta.Nombre, i + 1, 0, mono: true, pincel: null);
            nombre.FontWeight = FontWeights.SemiBold;

            grilla.Children.Add(nombre);
            grilla.Children.Add(Celda(ruta.Destino, i + 1, 1, mono: true, pincel: null));
            grilla.Children.Add(Celda(ruta.Estado, i + 1, 2, mono: false, ColorDeTexto(ruta.GravedadDelEstado)));
        }

        return grilla;
    }

    /// <summary>Una celda de la tabla de rutas, que se corta en varios renglones si no entra.</summary>
    /// <param name="texto">El texto.</param>
    /// <param name="fila">La fila de la grilla.</param>
    /// <param name="columna">La columna de la grilla.</param>
    /// <param name="mono">Si va en letra de ancho fijo.</param>
    /// <param name="pincel">La clave del pincel del texto; null para el normal.</param>
    /// <returns>La celda, ya ubicada.</returns>
    private TextBlock Celda(string texto, int fila, int columna, bool mono, string? pincel)
    {
        var celda = new TextBlock
        {
            Text = texto,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 2, 14, 2),
            VerticalAlignment = VerticalAlignment.Top,
        };

        if (mono)
        {
            celda.FontFamily = (FontFamily)FindResource("FuenteMono");
            celda.FontSize = (double)FindResource("CuerpoChico");
        }

        if (pincel is not null)
        {
            celda.SetResourceReference(TextBlock.ForegroundProperty, pincel);
        }

        Grid.SetRow(celda, fila);
        Grid.SetColumn(celda, columna);

        return celda;
    }

    /// <summary>El botón de la tarjeta que abre el archivo del server en la línea donde empieza.</summary>
    /// <param name="server">La fila del server.</param>
    /// <returns>El botón.</returns>
    private Button BotonVerArchivo(NginxPanel.Fila server)
    {
        var boton = new Button
        {
            Content = "Ver el archivo",
            Style = (Style)FindResource("BotonSecundario"),
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 8, 0, 0),
            ToolTip = server.LineaDelServer > 0
                ? $"Abre {server.RutaDelArchivo} en la línea {server.LineaDelServer}"
                : $"Abre {server.RutaDelArchivo}",
        };

        BotonConIcono.SetClave(boton, IconosDeLaInterfaz.ArchivoTexto);
        ToolTipService.SetInitialShowDelay(boton, PanelInventario.DemoraDeLaAyuda);
        boton.Click += async (_, e) =>
        {
            e.Handled = true;
            await VerArchivoAsync(server).ConfigureAwait(true);
        };

        _botonesDeServer.Add(boton);

        return boton;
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

    /// <summary>La primera línea de una tarjeta: icono y puertos a la izquierda, vencimiento a la derecha.</summary>
    /// <param name="icono">La clave del icono del server.</param>
    /// <param name="titulo">Los puertos del server.</param>
    /// <param name="estado">El vencimiento del certificado; vacío si no tiene.</param>
    /// <param name="color">La clave del pincel del vencimiento.</param>
    /// <returns>La línea.</returns>
    private static Grid Encabezado(string icono, string titulo, string estado, string color)
    {
        var grilla = new Grid { Margin = new Thickness(0, 0, 0, 4) };
        grilla.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grilla.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var izquierda = new StackPanel { Orientation = Orientation.Horizontal };

        var glifo = new IconoVectorial
        {
            Clave = icono,
            Tamano = 15,
            Margin = new Thickness(0, 0, 8, 0),
            VerticalAlignment = VerticalAlignment.Center,
        };

        glifo.SetResourceReference(IconoVectorial.PincelProperty, "IconoCyan");

        izquierda.Children.Add(glifo);
        izquierda.Children.Add(new TextBlock
        {
            Text = titulo,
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
    /// <param name="mono">Si va en letra de ancho fijo, como una ruta.</param>
    /// <returns>La línea.</returns>
    private TextBlock Linea(string texto, bool mono = false)
    {
        var linea = new TextBlock
        {
            Text = texto,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(23, 1, 0, 1),
        };

        linea.SetResourceReference(StyleProperty, "Tenue");

        if (mono)
        {
            linea.FontFamily = (FontFamily)FindResource("FuenteMono");
            linea.FontSize = (double)FindResource("CuerpoChico");
        }

        return linea;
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

    /// <summary>Abre el archivo de un server en la línea donde empieza, con los botones apagados mientras se lee.</summary>
    /// <param name="server">La fila del server.</param>
    private async Task VerArchivoAsync(NginxPanel.Fila server)
    {
        Ocupar(true);

        try
        {
            await _panel.VerArchivoAsync(server, this, Avisar).ConfigureAwait(true);
        }
        finally
        {
            if (!_cerrada)
            {
                Ocupar(false);
            }
        }
    }

    /// <summary>Abre el archivo del server resaltado.</summary>
    /// <param name="sender">El botón.</param>
    /// <param name="e">El clic.</param>
    private async void AlVerArchivo(object sender, RoutedEventArgs e)
    {
        if (Resaltado is { } server)
        {
            await VerArchivoAsync(server).ConfigureAwait(true);
        }
    }

    /// <summary>Despliega bajo el botón un acceso por cada registro de los server del dominio.</summary>
    /// <param name="sender">El botón.</param>
    /// <param name="e">El clic.</param>
    private void AlVerRegistros(object sender, RoutedEventArgs e)
    {
        if (Dominio is not { } dominio)
        {
            return;
        }

        var items = _panel.ItemsDeRegistros(dominio, this, Avisar);

        if (items.Count == 0)
        {
            Avisar("Los server de este dominio no declaran registros, o no hay una sesión con la que leerlos.");
            return;
        }

        var menu = new ContextMenu { PlacementTarget = _registros, Placement = PlacementMode.Bottom };

        foreach (var item in items)
        {
            menu.Items.Add(item);
        }

        menu.IsOpen = true;
    }

    /// <summary>Prueba la configuración del nginx del dominio.</summary>
    /// <param name="sender">El botón.</param>
    /// <param name="e">El clic.</param>
    private async void AlValidar(object sender, RoutedEventArgs e)
    {
        if (Dominio is not { } dominio)
        {
            return;
        }

        Ocupar(true);

        try
        {
            await _panel.ValidarAsync(dominio.OrigenLeido, this).ConfigureAwait(true);
        }
        finally
        {
            if (!_cerrada)
            {
                Ocupar(false);
            }
        }
    }

    /// <summary>Recarga el nginx del dominio, preguntando antes, y si se recargó vuelve a mostrar el dominio.</summary>
    /// <param name="sender">El botón.</param>
    /// <param name="e">El clic.</param>
    private async void AlRecargar(object sender, RoutedEventArgs e)
    {
        if (Dominio is not { } dominio)
        {
            return;
        }

        Ocupar(true);

        var recargado = false;

        try
        {
            recargado = await _panel.RecargarAsync(dominio.OrigenLeido, this).ConfigureAwait(true);
        }
        finally
        {
            if (!_cerrada)
            {
                Ocupar(false);
            }
        }

        if (recargado && !_cerrada)
        {
            Mostrar(_panel.FilasDe(_claveDelDominio));
            Informar($"nginx recargado y vuelto a leer a las {DateTimeOffset.Now:HH:mm:ss}");
        }
    }

    /// <summary>Vuelve a leer nginx y muestra el dominio otra vez; si nginx no responde, deja lo anterior y lo dice.</summary>
    /// <param name="sender">El botón.</param>
    /// <param name="e">El clic.</param>
    private async void AlActualizar(object sender, RoutedEventArgs e)
    {
        Ocupar(true);
        Informar("Leyendo nginx…");

        var leido = await _panel.LeerAsync().ConfigureAwait(true);

        if (_cerrada)
        {
            return;
        }

        if (!leido)
        {
            Ocupar(false);
            Avisar("nginx no respondió; la ficha muestra la lectura anterior y el panel dice el motivo.");
            return;
        }

        Mostrar(_panel.FilasDe(_claveDelDominio));

        if (Dominio is not null)
        {
            Informar($"Actualizado {DateTimeOffset.Now:HH:mm:ss}");
        }
    }
}
