using System.Xml.Linq;
using CafManagerConection.App.Themes;

namespace CafManagerConection.App.Tests.Themes;

public sealed class AyudaDeTextoRecortadoTests
{
    private const string NombresXaml = "http://schemas.microsoft.com/winfx/2006/xaml";

    [Theory]
    [InlineData(300, 200, true)]
    [InlineData(200.4, 200, false)]
    [InlineData(200.6, 200, true)]
    [InlineData(120, 200, false)]
    [InlineData(200, 200, false)]
    public void El_texto_excede_cuando_pasa_de_lo_visible_por_mas_que_la_tolerancia(
        double necesario, double visible, bool esperado)
    {
        Assert.Equal(esperado, AyudaDeTextoRecortado.Excede(necesario, visible));
    }

    [Theory]
    [InlineData("Panels/FilesPanel.xaml", "_destino")]
    [InlineData("Panels/StatusPanel.xaml", "_host")]
    [InlineData("Panels/StatusPanel.xaml", "_cpuModelo")]
    [InlineData("Views/ContenedorWindow.xaml", "_imagen")]
    [InlineData("Views/ContenedorWindow.xaml", "_monitoreado")]
    [InlineData("Views/ContenedorWindow.xaml", "_estado")]
    [InlineData("Views/StackWindow.xaml", "_directorio")]
    [InlineData("Views/StackWindow.xaml", "_estado")]
    [InlineData("Views/DominioDeNginxWindow.xaml", "_nombre")]
    [InlineData("Views/DominioDeNginxWindow.xaml", "_origen")]
    [InlineData("Views/DominioDeNginxWindow.xaml", "_estado")]
    [InlineData("Views/VisorDeRegistroWindow.xaml", "_estado")]
    [InlineData("Views/PreferenciasWindow.xaml", "_estado")]
    [InlineData("Views/PaletaDeComandosWindow.xaml", "_destino")]
    [InlineData("Views/ConflictWindow.xaml", "_nombre")]
    public void Todo_texto_que_se_trunca_muestra_su_texto_completo_en_una_ayuda(
        string relativa, string nombre)
    {
        var elemento = XDocument.Parse(FuenteDeLaAplicacion.Leer(relativa))
            .Descendants()
            .Single(e => (string?)e.Attribute(XName.Get("Name", NombresXaml)) == nombre);

        var activa = elemento.Attributes()
            .Single(a => a.Name.LocalName == "AyudaDeTextoRecortado.Activa");

        Assert.Equal("True", activa.Value);
    }

    [Theory]
    [InlineData("Views/ContenedorWindow.xaml")]
    [InlineData("Views/StackWindow.xaml")]
    [InlineData("Views/DominioDeNginxWindow.xaml")]
    [InlineData("Views/VisorDeRegistroWindow.xaml")]
    [InlineData("Views/PreferenciasWindow.xaml")]
    public void El_estado_que_trae_errores_remotos_ajusta_lineas_con_una_altura_maxima(string relativa)
    {
        var estado = XDocument.Parse(FuenteDeLaAplicacion.Leer(relativa))
            .Descendants()
            .Single(e => (string?)e.Attribute(XName.Get("Name", NombresXaml)) == "_estado");

        Assert.Equal("Wrap", (string?)estado.Attribute("TextWrapping"));
        Assert.NotNull(estado.Attribute("MaxHeight"));
        Assert.Null(estado.Attribute("TextTrimming"));
    }

    [Fact]
    public void La_columna_de_estado_de_los_tuneles_recorta_dentro_de_su_celda()
    {
        var plantilla = XDocument.Parse(FuenteDeLaAplicacion.Leer("Panels/TunnelsPanel.xaml"))
            .Descendants()
            .Single(e => e.Name.LocalName == "DataTemplate");

        Assert.Contains(plantilla.Elements(), e => e.Name.LocalName == "DockPanel");
        Assert.DoesNotContain(plantilla.Elements(), e => e.Name.LocalName == "StackPanel");

        var texto = plantilla.Descendants().Single(e => e.Name.LocalName == "TextBlock");

        Assert.Equal("CharacterEllipsis", (string?)texto.Attribute("TextTrimming"));
        Assert.Contains(texto.Attributes(), a => a.Name.LocalName == "AyudaDeTextoRecortado.Activa");
    }

    [Fact]
    public void El_inventario_usa_el_ayudante_compartido_y_no_una_copia_privada()
    {
        var inventario = FuenteDeLaAplicacion.Leer("Panels/PanelInventario.xaml.cs");

        Assert.Contains("AyudaDeTextoRecortado.NoEntra(texto)", inventario, StringComparison.Ordinal);
        Assert.DoesNotContain("private static bool NoEntra", inventario, StringComparison.Ordinal);
        Assert.DoesNotContain("new System.Windows.Media.FormattedText", inventario, StringComparison.Ordinal);
    }
}
