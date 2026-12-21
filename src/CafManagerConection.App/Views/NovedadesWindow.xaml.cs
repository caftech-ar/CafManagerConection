using System.IO;
using System.Runtime.Versioning;
using System.Text;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using CafManagerConection.App.Services;
using CafManagerConection.Domain.Settings;

namespace CafManagerConection.App.Views;

/// <summary>Las novedades de las versiones instaladas desde la última vez, o el historial entero, tal como están en el CHANGELOG del repositorio.</summary>
[SupportedOSPlatform("windows")]
public partial class NovedadesWindow : Window
{
    /// <summary>Qué es cada bloque del cuerpo de una versión.</summary>
    public enum ClaseDeBloque
    {
        /// <summary>Un título de tercer nivel, como «Novedades» o «Corregido».</summary>
        Subtitulo,

        /// <summary>Un ítem de una lista con guion.</summary>
        Vineta,

        /// <summary>Un párrafo suelto.</summary>
        Parrafo,
    }

    private static readonly Lazy<IReadOnlyList<(string Version, string Texto)>> HistorialIncrustado = new(LeerHistorial);

    private readonly IReadOnlyList<(string Version, string Texto)> _historial;

    /// <summary>Crea la ventana con las novedades de las versiones dadas y el historial entero a mano.</summary>
    /// <param name="historial">Todas las versiones, de la más nueva a la más vieja.</param>
    /// <param name="nuevas">Las versiones que se muestran al abrir.</param>
    public NovedadesWindow(
        IReadOnlyList<(string Version, string Texto)> historial,
        IReadOnlyList<(string Version, string Texto)> nuevas)
    {
        InitializeComponent();

        _historial = historial;
        Title = "Novedades de CafManagerConection";

        if (nuevas.Count == 0)
        {
            MostrarElHistorial();
            return;
        }

        _titulo.Text = nuevas.Count == 1
            ? $"Novedades de la versión {nuevas[0].Version}"
            : $"Novedades de las versiones {nuevas[^1].Version} a {nuevas[0].Version}";
        _subtitulo.Text = "Lo que cambió desde la última versión que abriste.";
        _documento.Document = Documento(nuevas);
    }

    /// <summary>Muestra las novedades de la versión que está corriendo, o el historial entero si no figura en él.</summary>
    /// <param name="owner">La ventana dueña.</param>
    public static void MostrarLaActual(Window owner)
    {
        var historial = Historial();
        var actual = historial.Where(v => v.Version == VersionDeLaAplicacion.Corta).ToList();

        new NovedadesWindow(historial, actual) { Owner = owner }.ShowDialog();
    }

    /// <summary>El historial de versiones que viaja dentro de la aplicación.</summary>
    /// <returns>Las versiones en el orden del archivo, de la más nueva a la más vieja; ninguna si no está incrustado.</returns>
    public static IReadOnlyList<(string Version, string Texto)> Historial() => HistorialIncrustado.Value;

    /// <summary>Parte el historial en versiones por sus títulos <c>## x.y.z</c>.</summary>
    /// <param name="historial">El texto del CHANGELOG.</param>
    /// <returns>Cada versión con el texto que va debajo de su título, sin el título.</returns>
    public static IReadOnlyList<(string Version, string Texto)> Versiones(string historial)
    {
        var versiones = new List<(string Version, string Texto)>();
        string? version = null;
        var cuerpo = new StringBuilder();

        foreach (var linea in historial.ReplaceLineEndings("\n").Split('\n'))
        {
            if (!linea.StartsWith("## ", StringComparison.Ordinal))
            {
                cuerpo.Append(linea).Append('\n');
                continue;
            }

            if (version is not null)
            {
                versiones.Add((version, cuerpo.ToString().Trim()));
            }

            version = linea[3..].Trim().Split(' ')[0];
            cuerpo.Clear();
        }

        if (version is not null)
        {
            versiones.Add((version, cuerpo.ToString().Trim()));
        }

        return versiones;
    }

    /// <summary>Las versiones cuyas novedades corresponde mostrar al abrir <paramref name="actual"/> después de haber avisado <paramref name="avisada"/>.</summary>
    /// <param name="historial">Todas las versiones.</param>
    /// <param name="avisada">La última versión de la que se avisó, o null si nunca se avisó de ninguna.</param>
    /// <param name="actual">La versión que está corriendo.</param>
    /// <returns>Las posteriores a la avisada hasta la actual inclusive, en el orden del historial; sólo la actual si nunca se avisó; ninguna si la actual no es una versión.</returns>
    public static IReadOnlyList<(string Version, string Texto)> Pendientes(
        IReadOnlyList<(string Version, string Texto)> historial, string? avisada, string actual)
    {
        if (!VersionDeAplicacion.TryParse(actual, out var hasta) || hasta is null)
        {
            return [];
        }

        var desde = VersionDeAplicacion.TryParse(avisada, out var anterior) ? anterior : null;

        return historial
            .Where(v => VersionDeAplicacion.TryParse(v.Version, out var esta) && esta is not null
                        && esta <= hasta
                        && (desde is null ? esta == hasta : esta > desde))
            .ToList();
    }

    /// <summary>Los bloques del cuerpo de una versión: subtítulos, viñetas con sus líneas de continuación y párrafos.</summary>
    /// <param name="cuerpo">El texto de la versión, sin su título.</param>
    /// <returns>Cada bloque con su texto en una sola línea.</returns>
    public static IReadOnlyList<(ClaseDeBloque Clase, string Texto)> Bloques(string cuerpo)
    {
        var bloques = new List<(ClaseDeBloque Clase, string Texto)>();

        foreach (var linea in cuerpo.ReplaceLineEndings("\n").Split('\n'))
        {
            var limpia = linea.Trim();

            if (limpia.Length == 0)
            {
                bloques.Add((ClaseDeBloque.Parrafo, string.Empty));
            }
            else if (limpia.StartsWith("### ", StringComparison.Ordinal))
            {
                bloques.Add((ClaseDeBloque.Subtitulo, limpia[4..].Trim()));
            }
            else if (limpia.StartsWith("- ", StringComparison.Ordinal))
            {
                bloques.Add((ClaseDeBloque.Vineta, limpia[2..].Trim()));
            }
            else if (bloques.Count > 0 && bloques[^1] is { Texto.Length: > 0 } anterior
                     && anterior.Clase != ClaseDeBloque.Subtitulo)
            {
                bloques[^1] = (anterior.Clase, $"{anterior.Texto} {limpia}");
            }
            else
            {
                bloques.Add((ClaseDeBloque.Parrafo, limpia));
            }
        }

        return bloques.Where(b => b.Texto.Length > 0).ToList();
    }

    /// <summary>Parte una línea en tramos según las marcas de negrita (<c>**</c>), itálica (<c>*</c>) y código (<c>`</c>).</summary>
    /// <param name="linea">La línea, con sus marcas.</param>
    /// <returns>Los tramos sin las marcas, cada uno con su estilo.</returns>
    public static IReadOnlyList<(string Texto, bool Negrita, bool Italica, bool Codigo)> Tramos(string linea)
    {
        var tramos = new List<(string Texto, bool Negrita, bool Italica, bool Codigo)>();
        var texto = new StringBuilder();
        var negrita = false;
        var italica = false;
        var i = 0;

        while (i < linea.Length)
        {
            var cierre = linea[i] == '`' ? linea.IndexOf('`', i + 1) : -1;

            if (cierre > i)
            {
                Volcar(tramos, texto, negrita, italica);
                tramos.Add((linea[(i + 1)..cierre], negrita, italica, true));
                i = cierre + 1;
            }
            else if (linea.AsSpan(i).StartsWith("**") && EsMarca(linea, i, 2, negrita))
            {
                Volcar(tramos, texto, negrita, italica);
                negrita = !negrita;
                i += 2;
            }
            else if (linea[i] == '*' && EsMarca(linea, i, 1, italica))
            {
                Volcar(tramos, texto, negrita, italica);
                italica = !italica;
                i++;
            }
            else
            {
                texto.Append(linea[i]);
                i++;
            }
        }

        Volcar(tramos, texto, negrita, italica);
        return tramos;
    }

    /// <summary>Si los asteriscos en <paramref name="i"/> abren o cierran un estilo y no son un asterisco suelto del texto.</summary>
    /// <param name="linea">La línea.</param>
    /// <param name="i">Dónde están los asteriscos.</param>
    /// <param name="largo">Cuántos son.</param>
    /// <param name="abierto">Si el estilo ya está abierto, en cuyo caso cierran.</param>
    /// <returns>Verdadero si abren pegados a la palabra que sigue o cierran pegados a la anterior.</returns>
    private static bool EsMarca(string linea, int i, int largo, bool abierto) =>
        abierto
            ? i > 0 && !char.IsWhiteSpace(linea[i - 1])
            : i + largo < linea.Length && !char.IsWhiteSpace(linea[i + largo]);

    /// <summary>Pasa el texto acumulado a un tramo con el estilo vigente y lo vacía.</summary>
    /// <param name="tramos">Donde se agrega.</param>
    /// <param name="texto">Lo acumulado.</param>
    /// <param name="negrita">Si va en negrita.</param>
    /// <param name="italica">Si va en itálica.</param>
    private static void Volcar(
        List<(string Texto, bool Negrita, bool Italica, bool Codigo)> tramos, StringBuilder texto, bool negrita, bool italica)
    {
        if (texto.Length > 0)
        {
            tramos.Add((texto.ToString(), negrita, italica, false));
            texto.Clear();
        }
    }

    /// <summary>Lee el CHANGELOG incrustado en el ensamblado.</summary>
    /// <returns>Sus versiones; ninguna si no está.</returns>
    private static IReadOnlyList<(string Version, string Texto)> LeerHistorial()
    {
        using var flujo = typeof(NovedadesWindow).Assembly.GetManifestResourceStream("CHANGELOG.md");

        if (flujo is null)
        {
            return [];
        }

        using var lector = new StreamReader(flujo, Encoding.UTF8);
        return Versiones(lector.ReadToEnd());
    }

    /// <summary>Muestra todas las versiones y esconde el botón que lleva a ellas.</summary>
    private void MostrarElHistorial()
    {
        _titulo.Text = "Historial de versiones";
        _subtitulo.Text = "Todas las versiones, de la más nueva a la más vieja.";
        _documento.Document = Documento(_historial);
        _verHistorial.Visibility = Visibility.Collapsed;
    }

    /// <summary>El documento con las versiones dadas, cada una con su título y su cuerpo con formato.</summary>
    /// <param name="versiones">Las versiones, en el orden en que se muestran.</param>
    /// <returns>El documento, con la fuente y los colores del tema.</returns>
    private FlowDocument Documento(IReadOnlyList<(string Version, string Texto)> versiones)
    {
        var documento = new FlowDocument
        {
            FontFamily = (FontFamily)FindResource("Fuente"),
            FontSize = 13,
            PagePadding = new Thickness(18, 14, 18, 18),
        };

        documento.SetResourceReference(FlowDocument.ForegroundProperty, "Texto");
        documento.SetResourceReference(FlowDocument.BackgroundProperty, "Fondo");

        foreach (var (version, texto) in versiones)
        {
            var titulo = new Paragraph(new Run($"Versión {version}"))
            {
                FontSize = 18,
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, documento.Blocks.Count == 0 ? 0 : 22, 0, 4),
            };

            documento.Blocks.Add(titulo);
            AgregarCuerpo(documento, texto);
        }

        return documento;
    }

    /// <summary>Agrega al documento el cuerpo de una versión: subtítulos, listas de viñetas y párrafos.</summary>
    /// <param name="documento">Donde se agrega.</param>
    /// <param name="cuerpo">El texto de la versión, sin su título.</param>
    private void AgregarCuerpo(FlowDocument documento, string cuerpo)
    {
        List? lista = null;

        foreach (var (clase, texto) in Bloques(cuerpo))
        {
            var parrafo = Parrafo(texto);

            if (clase == ClaseDeBloque.Vineta)
            {
                if (lista is null)
                {
                    lista = new List { MarkerStyle = TextMarkerStyle.Disc, Margin = new Thickness(0, 2, 0, 6), Padding = new Thickness(18, 0, 0, 0) };
                    documento.Blocks.Add(lista);
                }

                parrafo.Margin = new Thickness(0, 0, 0, 5);
                lista.ListItems.Add(new ListItem(parrafo));
                continue;
            }

            lista = null;

            if (clase == ClaseDeBloque.Subtitulo)
            {
                parrafo.FontSize = 14;
                parrafo.FontWeight = FontWeights.SemiBold;
                parrafo.Margin = new Thickness(0, 10, 0, 2);
                parrafo.SetResourceReference(TextElement.ForegroundProperty, "IconoAzul");
            }
            else
            {
                parrafo.Margin = new Thickness(0, 4, 0, 4);
            }

            documento.Blocks.Add(parrafo);
        }
    }

    /// <summary>Un párrafo con los tramos de la línea en negrita, itálica o código.</summary>
    /// <param name="linea">La línea, con sus marcas.</param>
    /// <returns>El párrafo.</returns>
    private Paragraph Parrafo(string linea)
    {
        var parrafo = new Paragraph();

        foreach (var (texto, negrita, italica, codigo) in Tramos(linea))
        {
            var run = new Run(texto)
            {
                FontWeight = negrita ? FontWeights.SemiBold : FontWeights.Normal,
                FontStyle = italica ? FontStyles.Italic : FontStyles.Normal,
            };

            if (codigo)
            {
                run.FontFamily = (FontFamily)FindResource("FuenteMono");
                run.FontSize = 12;
                run.SetResourceReference(TextElement.BackgroundProperty, "Apagado");
            }

            parrafo.Inlines.Add(run);
        }

        return parrafo;
    }

    /// <summary>Cambia lo que se ve por el historial entero.</summary>
    /// <param name="sender">El botón.</param>
    /// <param name="e">El clic.</param>
    private void AlVerElHistorial(object sender, RoutedEventArgs e) => MostrarElHistorial();
}
