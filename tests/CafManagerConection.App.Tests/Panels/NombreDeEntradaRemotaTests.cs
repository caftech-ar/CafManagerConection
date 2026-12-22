using System.Xml.Linq;
using CafManagerConection.App.Panels;
using CafManagerConection.Ssh;

namespace CafManagerConection.App.Tests.Panels;

public sealed class NombreDeEntradaRemotaTests
{
    private const string NombresXaml = "http://schemas.microsoft.com/winfx/2006/xaml";

    /// <summary>Devuelve el texto de un miembro, desde su firma hasta el siguiente miembro o su documentación.</summary>
    /// <param name="fuente">El archivo entero.</param>
    /// <param name="firma">El comienzo de la firma, tal como está escrito.</param>
    /// <returns>El texto del miembro.</returns>
    private static string Cuerpo(string fuente, string firma)
    {
        var desde = fuente.IndexOf(firma, StringComparison.Ordinal);

        Assert.True(desde >= 0, $"No se encontró «{firma}».");

        var fin = new[] { "\n    private ", "\n    public ", "\n    protected ", "\n    ///" }
            .Select(marca => fuente.IndexOf(marca, desde + firma.Length, StringComparison.Ordinal))
            .Where(indice => indice >= 0)
            .DefaultIfEmpty(fuente.Length)
            .Min();

        return fuente[desde..fin];
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(".")]
    [InlineData("..")]
    [InlineData(" .. ")]
    [InlineData("../informe.txt")]
    [InlineData("a/b")]
    [InlineData("/")]
    [InlineData("carpeta/")]
    public void Un_nombre_vacio_relativo_o_con_barra_se_rechaza_con_su_motivo(string nombre)
    {
        var motivo = NombreDeEntradaRemota.MotivoDeRechazo(nombre);

        Assert.False(string.IsNullOrWhiteSpace(motivo));
    }

    [Theory]
    [InlineData("informe.txt")]
    [InlineData("a..b")]
    [InlineData("...")]
    [InlineData(".env")]
    [InlineData("mi carpeta")]
    [InlineData("a\\b")]
    public void Un_nombre_simple_es_valido_aunque_tenga_puntos_internos(string nombre) =>
        Assert.Null(NombreDeEntradaRemota.MotivoDeRechazo(nombre));

    [Fact]
    public void El_motivo_del_nombre_vacio_dice_que_falta_el_nombre() =>
        Assert.Contains("nombre", NombreDeEntradaRemota.MotivoDeRechazo(""), StringComparison.Ordinal);

    [Fact]
    public void El_motivo_de_una_ruta_hacia_arriba_nombra_la_barra()
    {
        var motivo = NombreDeEntradaRemota.MotivoDeRechazo("../informe.txt");

        Assert.Contains("«/»", motivo, StringComparison.Ordinal);
    }

    [Fact]
    public void El_motivo_de_los_puntos_solos_los_nombra()
    {
        Assert.Contains("«..»", NombreDeEntradaRemota.MotivoDeRechazo(".."), StringComparison.Ordinal);
        Assert.Contains("«.»", NombreDeEntradaRemota.MotivoDeRechazo("."), StringComparison.Ordinal);
    }

    [Fact]
    public void Crear_y_renombrar_piden_el_nombre_por_el_camino_que_lo_valida()
    {
        var codigo = FuenteDeLaAplicacion.Leer("Panels/FilesPanel.xaml.cs");

        foreach (var firma in new[] { "private async void AlCrearCarpeta(", "private async void AlRenombrar(" })
        {
            var cuerpo = Cuerpo(codigo, firma);

            Assert.Contains("PedirNombreValido(", cuerpo, StringComparison.Ordinal);
            Assert.DoesNotContain("TextPromptWindow.Pedir(", cuerpo, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void El_pedido_valida_y_vuelve_a_preguntar_con_lo_escrito()
    {
        var cuerpo = Cuerpo(
            FuenteDeLaAplicacion.Leer("Panels/FilesPanel.xaml.cs"),
            "private string? PedirNombreValido(");

        Assert.Contains("while (true)", cuerpo, StringComparison.Ordinal);
        Assert.Contains("NombreDeEntradaRemota.MotivoDeRechazo(escrito)", cuerpo, StringComparison.Ordinal);
        Assert.Contains("Dialogos.Advertir(ventana, titulo, motivo);", cuerpo, StringComparison.Ordinal);
        Assert.Contains("propuesto = escrito;", cuerpo, StringComparison.Ordinal);
    }

    [Fact]
    public void Aceptar_queda_deshabilitado_mientras_el_campo_esta_vacio()
    {
        var raiz = XDocument.Parse(FuenteDeLaAplicacion.Leer("Views/TextPromptWindow.xaml")).Root!;
        var codigo = FuenteDeLaAplicacion.Leer("Views/TextPromptWindow.xaml.cs");

        var aceptar = raiz.Descendants()
            .Single(e => (string?)e.Attribute(XName.Get("Name", NombresXaml)) == "_aceptar");
        var campo = raiz.Descendants()
            .Single(e => (string?)e.Attribute(XName.Get("Name", NombresXaml)) == "_valor");

        Assert.Equal("True", (string?)aceptar.Attribute("IsDefault"));
        Assert.Equal("AlCambiarElTexto", (string?)campo.Attribute("TextChanged"));
        Assert.Contains(
            "_aceptar.IsEnabled = _valor.Text.Trim().Length > 0;",
            Cuerpo(codigo, "private void ActualizarAceptar("),
            StringComparison.Ordinal);
        Assert.Contains("ActualizarAceptar();", Cuerpo(codigo, "private TextPromptWindow("), StringComparison.Ordinal);
    }

    [Fact]
    public void El_combinado_de_rutas_remotas_no_filtra_las_barras_internas()
    {
        Assert.Equal("/srv/a/b", RutaRemota.Combinar("/srv", "a/b"));
    }
}
