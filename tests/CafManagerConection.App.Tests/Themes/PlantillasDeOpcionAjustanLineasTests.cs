using System.Xml.Linq;

namespace CafManagerConection.App.Tests.Themes;

public sealed class PlantillasDeOpcionAjustanLineasTests
{
    private static readonly XNamespace Xaml = "http://schemas.microsoft.com/winfx/2006/xaml";

    /// <summary>Devuelve el elemento Style con una clave, o el implícito de un tipo, de Estilos.xaml.</summary>
    /// <param name="clave">La clave del estilo; null para buscar el implícito por tipo.</param>
    /// <param name="tipo">El TargetType del estilo implícito.</param>
    /// <returns>El elemento Style.</returns>
    private static XElement Estilo(string? clave, string tipo) =>
        XDocument.Parse(FuenteDeLaAplicacion.Leer("Themes/Estilos.xaml")).Root!.Elements()
            .Single(e => e.Name.LocalName == "Style"
                         && (string?)e.Attribute("TargetType") == tipo
                         && (string?)e.Attribute(Xaml + "Key") == clave);

    /// <summary>Devuelve la raíz de la plantilla de un control con plantilla propia.</summary>
    /// <param name="control">El TargetType del estilo implícito del control.</param>
    /// <returns>La plantilla de control, con todos sus hijos.</returns>
    private static XElement Plantilla(string control) =>
        Estilo(null, control).Descendants().Single(e => e.Name.LocalName == "ControlTemplate");

    [Theory]
    [InlineData("CheckBox")]
    [InlineData("RadioButton")]
    public void La_plantilla_pone_el_indicador_y_el_texto_en_un_Grid_de_columna_Auto_y_columna_estrella(string control)
    {
        var raiz = Plantilla(control).Elements().First(e => e.Name.LocalName != "ControlTemplate.Triggers");

        var columnas = raiz.Element(raiz.Name.Namespace + (raiz.Name.LocalName + ".ColumnDefinitions"))!
            .Elements()
            .Select(c => (string?)c.Attribute("Width"))
            .ToList();

        Assert.Equal("Grid", raiz.Name.LocalName);
        Assert.Equal(new string?[] { "Auto", "*" }, columnas);
    }

    [Theory]
    [InlineData("CheckBox")]
    [InlineData("RadioButton")]
    public void El_texto_de_la_opcion_va_en_la_columna_estrella_con_el_estilo_que_ajusta_lineas(string control)
    {
        var presentador = Plantilla(control).Descendants().Single(e => e.Name.LocalName == "ContentPresenter");

        var estilo = presentador.Descendants().Single(e => e.Name.LocalName == "Style");

        Assert.Equal("1", (string?)presentador.Attribute("Grid.Column"));
        Assert.Equal("TextBlock", (string?)estilo.Attribute("TargetType"));
        Assert.Equal("{StaticResource TextoDeOpcion}", (string?)estilo.Attribute("BasedOn"));
    }

    [Theory]
    [InlineData("CheckBox")]
    [InlineData("RadioButton")]
    public void Ninguna_plantilla_vuelve_a_poner_el_texto_en_un_StackPanel_horizontal_que_mide_sin_limite(string control)
    {
        var plantilla = Plantilla(control);

        Assert.DoesNotContain(
            plantilla.Descendants(),
            e => e.Name.LocalName == "StackPanel" && (string?)e.Attribute("Orientation") == "Horizontal");
    }

    [Fact]
    public void El_estilo_de_opcion_ajusta_lineas_y_conserva_el_estilo_implicito_del_texto()
    {
        var estilo = Estilo("TextoDeOpcion", "TextBlock");

        var ajuste = estilo.Elements().Single(s => (string?)s.Attribute("Property") == "TextWrapping");

        Assert.Equal("Wrap", (string?)ajuste.Attribute("Value"));
        Assert.Equal("{StaticResource {x:Type TextBlock}}", (string?)estilo.Attribute("BasedOn"));
    }

    [Fact]
    public void Las_opciones_del_instalador_son_RadioButton_en_una_pila_vertical_dentro_de_una_ventana_de_460()
    {
        var raiz = XDocument.Parse(FuenteDeLaAplicacion.Leer("Views/InstaladorWindow.xaml")).Root!;

        var opciones = raiz.Descendants()
            .Single(e => (string?)e.Attribute(Xaml + "Name") == "_opciones");

        Assert.Equal("StackPanel", opciones.Name.LocalName);
        Assert.Null(opciones.Attribute("Orientation"));
        Assert.Equal("460", (string?)raiz.Attribute("Width"));
        Assert.Contains("new RadioButton", FuenteDeLaAplicacion.Leer("Views/InstaladorWindow.xaml.cs"), StringComparison.Ordinal);
    }
}
