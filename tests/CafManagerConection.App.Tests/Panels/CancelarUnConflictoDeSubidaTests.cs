using System.Xml.Linq;
using CafManagerConection.App.Panels;
using CafManagerConection.App.Views;
using CafManagerConection.Ssh;

namespace CafManagerConection.App.Tests.Panels;

public sealed class CancelarUnConflictoDeSubidaTests
{
    private const string NombresXaml = "http://schemas.microsoft.com/winfx/2006/xaml";
    private const string Temas = "clr-namespace:CafManagerConection.App.Themes";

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

    private static XElement Boton(XElement raiz, string contenido) =>
        raiz.Descendants()
            .Single(e => e.Name.LocalName == "Button" && (string?)e.Attribute("Content") == contenido);

    [Fact]
    public void Preguntar_devuelve_un_resultado_anulable_para_poder_distinguir_cancelar()
    {
        var retorno = typeof(ConflictWindow).GetMethod(nameof(ConflictWindow.Preguntar))!.ReturnType;

        Assert.Equal(typeof((ConflictResolution, bool)?), retorno);
    }

    [Fact]
    public void Cancelar_se_cierra_sin_decision_y_Omitir_decide_por_su_cuenta()
    {
        var raiz = XDocument.Parse(FuenteDeLaAplicacion.Leer("Views/ConflictWindow.xaml")).Root!;

        var cancelar = Boton(raiz, "Cancelar");
        var omitir = Boton(raiz, "Omitir");

        Assert.Equal("True", (string?)cancelar.Attribute("IsCancel"));
        Assert.Null(cancelar.Attribute("Click"));
        Assert.Equal("AlOmitir", (string?)omitir.Attribute("Click"));
        Assert.Null(omitir.Attribute("IsCancel"));
    }

    [Fact]
    public void Cerrar_sin_decidir_no_se_confunde_con_omitir()
    {
        var cuerpo = Cuerpo(
            FuenteDeLaAplicacion.Leer("Views/ConflictWindow.xaml.cs"),
            "public static (ConflictResolution Resolution, bool ApplyToAll)? Preguntar(");

        Assert.Contains("ShowDialog() != true", cuerpo, StringComparison.Ordinal);
        Assert.Contains("return null;", cuerpo, StringComparison.Ordinal);
        Assert.DoesNotContain("ConflictResolution.Skip", cuerpo, StringComparison.Ordinal);
    }

    [Fact]
    public void El_boton_por_defecto_es_el_que_se_ve_destacado_y_no_es_el_destructivo()
    {
        var raiz = XDocument.Parse(FuenteDeLaAplicacion.Leer("Views/ConflictWindow.xaml")).Root!;

        var conservar = Boton(raiz, "Conservar ambos");
        var sobrescribir = Boton(raiz, "Sobrescribir");

        Assert.Equal("True", (string?)conservar.Attribute("IsDefault"));
        Assert.Equal("{StaticResource BotonPrimario}", (string?)conservar.Attribute("Style"));
        Assert.Null(sobrescribir.Attribute("IsDefault"));
        Assert.Equal("{StaticResource BotonDestructivo}", (string?)sobrescribir.Attribute("Style"));
    }

    [Fact]
    public void El_nombre_en_conflicto_muestra_su_ayuda_emergente_cuando_esta_recortado()
    {
        var raiz = XDocument.Parse(FuenteDeLaAplicacion.Leer("Views/ConflictWindow.xaml")).Root!;

        var nombre = raiz.Descendants()
            .Single(e => (string?)e.Attribute(XName.Get("Name", NombresXaml)) == "_nombre");

        Assert.Equal(
            "True",
            (string?)nombre.Attribute(XName.Get("AyudaDeTextoRecortado.Activa", Temas)));
    }

    [Fact]
    public void Una_subida_cancelada_dice_cuantos_archivos_ya_se_habian_subido()
    {
        var texto = ResumenDeListado.SubidaCancelada(1, "/srv/app");

        Assert.Contains("cancelada", texto, StringComparison.Ordinal);
        Assert.Contains("1 archivo(s)", texto, StringComparison.Ordinal);
        Assert.Contains("/srv/app", texto, StringComparison.Ordinal);
        Assert.Contains("No se subió nada más", texto, StringComparison.Ordinal);
    }

    [Fact]
    public void Cancelar_un_conflicto_corta_la_subida_de_archivos_y_la_de_carpetas()
    {
        var codigo = FuenteDeLaAplicacion.Leer("Panels/FilesPanel.xaml.cs");

        var archivos = Cuerpo(codigo, "private async Task<(int Enviados, bool Cancelada)> SubirArchivosAsync(");
        var subida = Cuerpo(codigo, "private async Task SubirAsync(");

        Assert.Contains("is not { } respuesta", archivos, StringComparison.Ordinal);
        Assert.Contains("return (enviados, true);", archivos, StringComparison.Ordinal);
        Assert.Contains("return (enviados, false);", archivos, StringComparison.Ordinal);

        var cancelada = subida.IndexOf("var deCarpetas = cancelada", StringComparison.Ordinal);
        var carpetas = subida.IndexOf("SubirCarpetasAsync(", StringComparison.Ordinal);

        Assert.True(cancelada >= 0 && carpetas > cancelada, "Las carpetas se suben aunque se haya cancelado.");
        Assert.Contains("ResumenDeListado.SubidaCancelada(enviados, destino.Ruta)", subida, StringComparison.Ordinal);
    }

    [Fact]
    public void Omitir_sigue_saltando_solo_el_archivo_en_conflicto()
    {
        var archivos = Cuerpo(
            FuenteDeLaAplicacion.Leer("Panels/FilesPanel.xaml.cs"),
            "private async Task<(int Enviados, bool Cancelada)> SubirArchivosAsync(");

        var omitir = archivos.IndexOf("respuesta.Resolution == ConflictResolution.Skip", StringComparison.Ordinal);

        Assert.True(omitir >= 0, "No se encontró el manejo de Omitir.");
        Assert.Contains("continue;", archivos[omitir..], StringComparison.Ordinal);
    }
}
