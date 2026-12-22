using System.Xml.Linq;

namespace CafManagerConection.App.Tests.Panels;

public sealed class FilasDelPanelDeEstadoTests
{
    private const string NombresXaml = "http://schemas.microsoft.com/winfx/2006/xaml";

    private static readonly string[] Listas = ["_discos", "_discoIo", "_red", "_rutas", "_temperaturas"];

    /// <summary>Los nombres de las listas del panel de estado cuyas filas llevan dos textos.</summary>
    /// <returns>Un caso por lista.</returns>
    public static TheoryData<string> ListasConFilaDeDosTextos()
    {
        var datos = new TheoryData<string>();

        foreach (var lista in Listas)
        {
            datos.Add(lista);
        }

        return datos;
    }

    [Theory]
    [MemberData(nameof(ListasConFilaDeDosTextos))]
    public void La_fila_reparte_su_celda_en_una_columna_que_sobra_y_otra_de_ancho_natural(string lista)
    {
        var anchos = FilaDe(lista)
            .Elements()
            .Single(e => e.Name.LocalName == "Grid.ColumnDefinitions")
            .Elements()
            .Select(c => (string?)c.Attribute("Width"))
            .ToList();

        Assert.Equal(["*", "Auto"], anchos);
    }

    [Theory]
    [MemberData(nameof(ListasConFilaDeDosTextos))]
    public void El_texto_de_la_izquierda_se_recorta_y_muestra_su_valor_completo_en_una_ayuda(string lista)
    {
        var izquierda = Hijos(FilaDe(lista), columna: "0")
            .SelectMany(e => e.DescendantsAndSelf())
            .Where(e => e.Name.LocalName == "TextBlock"
                        && (string?)e.Attribute("TextTrimming") == "CharacterEllipsis");

        var recortado = Assert.Single(izquierda);

        Assert.Contains(recortado.Attributes(), a => a.Name.LocalName == "AyudaDeTextoRecortado.Activa");
    }

    [Theory]
    [MemberData(nameof(ListasConFilaDeDosTextos))]
    public void Ningun_hijo_de_la_fila_comparte_celda_con_otro(string lista)
    {
        var fila = FilaDe(lista);

        var sinColumna = fila.Elements()
            .Where(e => !e.Name.LocalName.StartsWith("Grid.", StringComparison.Ordinal))
            .Where(e => (string?)e.Attribute("Grid.Column") is null)
            .ToList();

        Assert.Empty(sinColumna);
        Assert.Single(Hijos(fila, columna: "0"));
        Assert.Single(Hijos(fila, columna: "1"));
    }

    [Theory]
    [MemberData(nameof(ListasConFilaDeDosTextos))]
    public void El_texto_de_la_derecha_no_se_alinea_al_borde_sino_que_ocupa_su_columna(string lista)
    {
        var derecha = Hijos(FilaDe(lista), columna: "1")
            .SelectMany(e => e.DescendantsAndSelf());

        Assert.DoesNotContain(derecha, e => (string?)e.Attribute("HorizontalAlignment") == "Right");
    }

    [Fact]
    public void Todo_texto_recortado_del_panel_muestra_su_valor_completo_en_una_ayuda()
    {
        var documento = XDocument.Parse(FuenteDeLaAplicacion.Leer("Panels/StatusPanel.xaml"));

        var sinAyuda = documento.Descendants()
            .Where(e => e.Name.LocalName == "TextBlock"
                        && (string?)e.Attribute("TextTrimming") == "CharacterEllipsis")
            .Where(e => !e.Attributes().Any(a => a.Name.LocalName == "AyudaDeTextoRecortado.Activa"))
            .Where(e => !e.Ancestors().Any(a => a.Attribute("ToolTip") is not null))
            .Select(e => (string?)e.Attribute("Text")
                         ?? (string?)e.Attribute(XName.Get("Name", NombresXaml))
                         ?? "(sin texto)")
            .ToList();

        Assert.Empty(sinAyuda);
    }

    [Fact]
    public void Las_filas_que_se_prueban_existen_en_el_panel()
    {
        foreach (var lista in Listas)
        {
            Assert.NotNull(FilaDe(lista));
        }
    }

    /// <summary>La grilla de dos columnas que dibuja cada fila de la lista nombrada.</summary>
    /// <param name="lista">El nombre del ItemsControl en el XAML del panel de estado.</param>
    private static XElement FilaDe(string lista)
    {
        var plantilla = XDocument.Parse(FuenteDeLaAplicacion.Leer("Panels/StatusPanel.xaml"))
            .Descendants()
            .Single(e => (string?)e.Attribute(XName.Get("Name", NombresXaml)) == lista)
            .Descendants()
            .Single(e => e.Name.LocalName == "DataTemplate");

        return plantilla.Descendants().First(
            e => e.Name.LocalName == "Grid"
                 && e.Elements().Any(c => c.Name.LocalName == "Grid.ColumnDefinitions"));
    }

    /// <summary>Los hijos directos de la grilla que están en la columna indicada.</summary>
    /// <param name="fila">La grilla de la fila.</param>
    /// <param name="columna">El número de columna, como se escribe en el XAML.</param>
    private static List<XElement> Hijos(XElement fila, string columna) =>
        [.. fila.Elements().Where(e => (string?)e.Attribute("Grid.Column") == columna)];
}
