using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;
using CafManagerConection.App.Themes;
using CafManagerConection.Domain.Sessions;
using Wpf.Ui.Appearance;
using Wpf.Ui.Markup;

namespace CafManagerConection.App.Tests.Themes;

public sealed class PaletasTests
{
    private static readonly string[] Paletas = ["Paleta.Claro.xaml", "Paleta.Oscuro.xaml"];

    private static readonly Regex PincelLiteral = new(
        "<SolidColorBrush\\s+x:Key=\"(?<clave>[^\"]+)\"\\s+Color=\"#(?<argb>[0-9A-Fa-f]{8})\"",
        RegexOptions.Compiled);

    /// <summary>Cada color que las paletas piden a WPF-UI existe en su tema claro y en el oscuro.</summary>
    [Fact]
    public void Cada_color_que_las_paletas_piden_a_WPF_UI_existe_en_sus_dos_temas()
    {
        var carpeta = Path.Combine(RaizDelRepositorio(), "src", "CafManagerConection.App", "Themes");
        var faltan = new List<string>();
        var pedidas = 0;

        EnSta(() =>
        {
            RuntimeHelpers.RunClassConstructor(typeof(Application).TypeHandle);

            var temas = new[] { ApplicationTheme.Light, ApplicationTheme.Dark }
                .ToDictionary(t => t, t => new ThemesDictionary { Theme = t });

            foreach (var paleta in Paletas)
            {
                var contenido = File.ReadAllText(Path.Combine(carpeta, paleta));

                var propias = Regex.Matches(contenido, "x:Key=\"([^\"]+)\"")
                    .Select(m => m.Groups[1].Value)
                    .ToHashSet(StringComparer.Ordinal);

                var deWpfUi = Regex.Matches(contenido, @"\{DynamicResource\s+([^}\s]+)\s*\}")
                    .Select(m => m.Groups[1].Value)
                    .Where(clave => !propias.Contains(clave));

                foreach (var clave in deWpfUi)
                {
                    pedidas++;

                    faltan.AddRange(temas
                        .Where(tema => !tema.Value.Contains(clave))
                        .Select(tema => $"{paleta}: {clave} no está en el tema {tema.Key} de WPF-UI"));
                }
            }
        });

        Assert.True(pedidas > 0, "Las paletas no piden ningún color a WPF-UI: la búsqueda no encontró nada.");
        Assert.Empty(faltan);
    }

    /// <summary>El texto de los botones primario y destructivo se lee sobre su relleno en las dos paletas.</summary>
    /// <param name="paleta">Archivo de la paleta.</param>
    [Theory]
    [InlineData("Paleta.Claro.xaml")]
    [InlineData("Paleta.Oscuro.xaml")]
    public void El_texto_de_los_botones_primario_y_destructivo_cumple_el_contraste_del_texto(string paleta)
    {
        var colores = ColoresDe(paleta);

        foreach (var relleno in new[] { "Primario", "Destructivo" })
        {
            var relacion = Contraste.Relacion(colores["PrimarioTexto"], colores[relleno]);

            Assert.True(
                relacion >= Contraste.MinimoDelTexto,
                $"{paleta}: PrimarioTexto sobre {relleno} da {relacion:0.00}:1.");
        }
    }

    /// <summary>El botón destructivo toma su texto de la paleta y no de un color fijo.</summary>
    [Fact]
    public void El_boton_destructivo_toma_su_texto_de_la_paleta()
    {
        var estilos = File.ReadAllText(Path.Combine(
            RaizDelRepositorio(), "src", "CafManagerConection.App", "Themes", "Estilos.xaml"));

        var inicio = estilos.IndexOf("<Style x:Key=\"BotonDestructivo\"", StringComparison.Ordinal);
        var estilo = estilos[inicio..estilos.IndexOf("</Style>", inicio, StringComparison.Ordinal)];

        Assert.Contains("{DynamicResource PrimarioTexto}", estilo, StringComparison.Ordinal);
        Assert.DoesNotContain("Value=\"White\"", estilo, StringComparison.Ordinal);
    }

    /// <summary>La sigla de cada uno de los diez colores de etiqueta alcanza el contraste del texto en las dos paletas.</summary>
    /// <param name="paleta">Archivo de la paleta.</param>
    [Theory]
    [InlineData("Paleta.Claro.xaml")]
    [InlineData("Paleta.Oscuro.xaml")]
    public void La_sigla_de_cada_color_de_etiqueta_cumple_el_contraste_del_texto(string paleta)
    {
        var iconos = ColoresDe(paleta).Where(c => c.Key.StartsWith("Icono", StringComparison.Ordinal)).ToList();

        Assert.Equal(10, iconos.Count);

        foreach (var (clave, fondo) in iconos)
        {
            var relacion = Contraste.Relacion(Contraste.TextoSobre(fondo), fondo);

            Assert.True(
                relacion >= Contraste.MinimoDelTexto,
                $"{paleta}: la sigla sobre {clave} da {relacion:0.00}:1.");
        }
    }

    /// <summary>En el tema claro la medida normal, los puntos de estado y el pulgar se distinguen del fondo de WPF-UI.</summary>
    [Fact]
    public void En_el_tema_claro_la_medida_normal_los_puntos_de_estado_y_el_pulgar_cumplen_su_minimo() => EnSta(() =>
    {
        RuntimeHelpers.RunClassConstructor(typeof(Application).TypeHandle);

        var fondo = (Color)new ThemesDictionary { Theme = ApplicationTheme.Light }["ApplicationBackgroundColor"];
        var colores = ColoresDe("Paleta.Claro.xaml");

        Assert.True(
            Contraste.Relacion(colores["MedidaNormal"], fondo) >= Contraste.MinimoDelTexto,
            "MedidaNormal no alcanza el contraste del texto.");

        foreach (var punto in new[] { "EstadoConectando", "EstadoInactivo" })
        {
            Assert.True(
                Contraste.Relacion(colores[punto], fondo) >= Contraste.MinimoDelGrafico,
                $"{punto} no alcanza el contraste de un elemento gráfico.");
        }

        Assert.True(
            Contraste.Relacion(Componer(colores["Pulgar"], fondo), fondo) >= Contraste.MinimoDelGrafico,
            "Pulgar no alcanza el contraste de un elemento gráfico.");
    });

    /// <summary>El texto tenue y los niveles de la consola se leen sobre su superficie, con los mismos valores en las dos paletas.</summary>
    [Fact]
    public void El_texto_y_los_niveles_de_la_consola_cumplen_el_contraste_del_texto_y_son_iguales_en_las_dos_paletas()
    {
        var claro = ColoresDe("Paleta.Claro.xaml");
        var oscuro = ColoresDe("Paleta.Oscuro.xaml");

        foreach (var clave in new[] { "TextoConsola", "TextoConsolaTenue", "ConsolaAdvertencia", "ConsolaError" })
        {
            Assert.Equal(claro[clave], oscuro[clave]);

            foreach (var superficie in new[] { "SuperficieConsola", "FondoConsola" })
            {
                var relacion = Contraste.Relacion(claro[clave], claro[superficie]);

                Assert.True(
                    relacion >= Contraste.MinimoDelTexto,
                    $"{clave} sobre {superficie} da {relacion:0.00}:1.");
            }
        }
    }

    /// <summary>El contraste del negro contra el blanco es el máximo y no depende del orden.</summary>
    [Fact]
    public void El_contraste_del_negro_contra_el_blanco_es_21()
    {
        Assert.Equal(21.0, Contraste.Relacion(Colors.Black, Colors.White), 6);
        Assert.Equal(21.0, Contraste.Relacion(Colors.White, Colors.Black), 6);
        Assert.Equal(1.0, Contraste.Relacion(Colors.Gray, Colors.Gray), 6);
    }

    /// <summary>En los dos temas, el texto de cada etiqueta suave se lee sobre su fondo, que a su vez se distingue de la barra lateral.</summary>
    [Theory]
    [InlineData("Paleta.Claro.xaml", ApplicationTheme.Light)]
    [InlineData("Paleta.Oscuro.xaml", ApplicationTheme.Dark)]
    public void Cada_color_de_etiqueta_suave_se_lee_sobre_su_fondo(string paleta, ApplicationTheme tema)
    {
        var archivo = Path.Combine(RaizDelRepositorio(), "src", "CafManagerConection.App", "Themes", paleta);

        var colores = PincelLiteral.Matches(File.ReadAllText(archivo))
            .Where(m => m.Groups["clave"].Value.StartsWith("Icono", StringComparison.Ordinal))
            .Select(m => (
                Clave: m.Groups["clave"].Value,
                Color: (Color)ColorConverter.ConvertFromString("#" + m.Groups["argb"].Value)))
            .ToList();

        var superficie = Colors.Transparent;

        EnSta(() =>
        {
            RuntimeHelpers.RunClassConstructor(typeof(Application).TypeHandle);
            superficie = (Color)new ThemesDictionary { Theme = tema }["SolidBackgroundFillColorSecondary"];
        });

        Assert.Equal(10, colores.Count);

        foreach (var (clave, color) in colores)
        {
            var (fondo, texto) = Contraste.EtiquetaSuave(color, superficie);

            Assert.True(
                Contraste.Relacion(texto, fondo) >= Contraste.DelTextoDeEtiqueta,
                $"{paleta}: {clave} da {Contraste.Relacion(texto, fondo):0.00} entre texto y fondo.");

            Assert.NotEqual(superficie, fondo);
        }
    }

    /// <summary>Sobre un fondo claro se escribe en casi negro y sobre uno oscuro, en blanco.</summary>
    [Fact]
    public void El_texto_sobre_un_fondo_claro_es_oscuro_y_sobre_uno_oscuro_es_claro()
    {
        Assert.Equal(Contraste.TextoOscuro, Contraste.TextoSobre(Colors.White));
        Assert.Equal(Contraste.TextoOscuro, Contraste.TextoSobre(Color.FromRgb(0xA3, 0xE6, 0x35)));
        Assert.Equal(Contraste.TextoClaro, Contraste.TextoSobre(Colors.Black));
        Assert.Equal(Contraste.TextoClaro, Contraste.TextoSobre(Color.FromRgb(0x25, 0x63, 0xEB)));
    }

    /// <summary>El convertidor entrega un pincel de texto para un fondo de un solo color y nada para otro tipo de fondo.</summary>
    [Fact]
    public void El_convertidor_de_texto_sobre_fondo_elige_por_el_color_del_pincel() => EnSta(() =>
    {
        var convertidor = new TextoSobreFondo();

        var sobreClaro = Assert.IsType<SolidColorBrush>(convertidor.Convert(
            new SolidColorBrush(Colors.White), typeof(Brush), null!, System.Globalization.CultureInfo.InvariantCulture));

        var sobreOscuro = Assert.IsType<SolidColorBrush>(convertidor.Convert(
            new SolidColorBrush(Colors.Black), typeof(Brush), null!, System.Globalization.CultureInfo.InvariantCulture));

        Assert.Equal(Contraste.TextoOscuro, sobreClaro.Color);
        Assert.Equal(Contraste.TextoClaro, sobreOscuro.Color);

        Assert.Same(
            DependencyProperty.UnsetValue,
            convertidor.Convert(null, typeof(Brush), null!, System.Globalization.CultureInfo.InvariantCulture));
    });

    /// <summary>Cada estado de sesión apunta a su pincel de la paleta y lo desconocido cae en el inactivo.</summary>
    [Theory]
    [InlineData(SessionState.Connected, "EstadoConectado")]
    [InlineData(SessionState.Connecting, "EstadoConectando")]
    [InlineData(SessionState.Error, "EstadoError")]
    [InlineData(SessionState.Disconnected, "EstadoInactivo")]
    [InlineData(null, "EstadoInactivo")]
    public void Cada_estado_de_sesion_apunta_a_su_pincel(SessionState? estado, string esperada)
    {
        Assert.Equal(esperada, ColorDeEstado.ClaveDelPincel(estado));
    }

    /// <summary>Los colores literales de una paleta, por clave.</summary>
    /// <param name="paleta">Archivo de la paleta dentro de Themes.</param>
    private static Dictionary<string, Color> ColoresDe(string paleta)
    {
        var archivo = Path.Combine(RaizDelRepositorio(), "src", "CafManagerConection.App", "Themes", paleta);

        return PincelLiteral.Matches(File.ReadAllText(archivo)).ToDictionary(
            m => m.Groups["clave"].Value,
            m => DeArgb(Convert.ToUInt32(m.Groups["argb"].Value, 16)));
    }

    /// <summary>Arma un color con los cuatro canales de un entero ARGB.</summary>
    /// <param name="argb">Canales alfa, rojo, verde y azul, de mayor a menor peso.</param>
    private static Color DeArgb(uint argb) =>
        Color.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb);

    /// <summary>El color que se ve al dibujar uno translúcido sobre un fondo opaco.</summary>
    /// <param name="encima">Color translúcido.</param>
    /// <param name="fondo">Color opaco de abajo.</param>
    private static Color Componer(Color encima, Color fondo)
    {
        var opacidad = encima.A / 255.0;

        byte Mezclar(byte arriba, byte abajo) => (byte)Math.Round((arriba * opacidad) + (abajo * (1 - opacidad)));

        return Color.FromRgb(Mezclar(encima.R, fondo.R), Mezclar(encima.G, fondo.G), Mezclar(encima.B, fondo.B));
    }

    /// <summary>Corre la prueba en un hilo STA, que es lo que exige WPF.</summary>
    /// <param name="prueba">Cuerpo de la prueba.</param>
    /// <exception cref="Xunit.Sdk.XunitException">Si la prueba lanzó una excepción.</exception>
    private static void EnSta(Action prueba)
    {
        Exception? falla = null;

        var hilo = new Thread(() =>
        {
            try
            {
                prueba();
            }
            catch (Exception ex)
            {
                falla = ex;
            }
        });

        hilo.SetApartmentState(ApartmentState.STA);
        hilo.Start();
        hilo.Join();

        if (falla is not null)
        {
            throw new Xunit.Sdk.XunitException(falla.ToString());
        }
    }

    /// <summary>Carpeta del repositorio, buscada hacia arriba desde la de la prueba.</summary>
    /// <returns>La ruta de la carpeta que tiene src y tests.</returns>
    /// <exception cref="DirectoryNotFoundException">Si no la encuentra.</exception>
    private static string RaizDelRepositorio()
    {
        var directorio = new DirectoryInfo(AppContext.BaseDirectory);

        while (directorio is not null)
        {
            if (Directory.Exists(Path.Combine(directorio.FullName, "src"))
                && Directory.Exists(Path.Combine(directorio.FullName, "tests")))
            {
                return directorio.FullName;
            }

            directorio = directorio.Parent;
        }

        throw new DirectoryNotFoundException("No se encontró la raíz del repositorio.");
    }
}
