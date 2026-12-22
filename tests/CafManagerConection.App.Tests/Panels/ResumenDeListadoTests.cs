using CafManagerConection.App.Panels;

namespace CafManagerConection.App.Tests.Panels;

public sealed class ResumenDeListadoTests
{
    [Fact]
    public void Sin_enlaces_omitidos_el_resumen_no_los_menciona()
    {
        var texto = ResumenDeListado.Describir("/var", 2, 5, 0);

        Assert.Equal("/var — 2 carpeta(s), 5 archivo(s)", texto);
        Assert.DoesNotContain("enlace", texto, StringComparison.OrdinalIgnoreCase);
    }

    // Un listado que calla lo que sacó se ve igual que un directorio con menos archivos.
    [Fact]
    public void Con_enlaces_omitidos_el_resumen_dice_cuantos()
    {
        Assert.Equal(
            "/etc — 1 carpeta(s), 3 archivo(s), 4 enlace(s) simbólico(s) omitido(s)",
            ResumenDeListado.Describir("/etc", 1, 3, 4));
    }

    [Fact]
    public void Un_solo_enlace_omitido_tambien_se_informa()
    {
        Assert.Contains(
            "1 enlace(s) simbólico(s) omitido(s)",
            ResumenDeListado.Describir("/", 0, 0, 1),
            StringComparison.Ordinal);
    }

    [Fact]
    public void La_conexion_perdida_se_dice_y_no_se_confunde_con_una_carpeta_vacia()
    {
        var texto = ResumenDeListado.ConexionPerdida("/srv/datos");

        Assert.Contains("se perdió la conexión", texto, StringComparison.Ordinal);
        Assert.Contains("Reconectar", texto, StringComparison.Ordinal);
        Assert.DoesNotContain("0 carpeta(s)", texto, StringComparison.Ordinal);
    }

    [Fact]
    public void La_bajada_sin_omitidas_no_las_menciona()
    {
        Assert.Equal(
            "12 archivo(s) guardados en D:\\bajadas",
            ResumenDeListado.DeBajada(12, "D:\\bajadas", 0));
    }

    [Fact]
    public void La_bajada_con_omitidas_dice_cuantas()
    {
        Assert.Equal(
            "10 archivo(s) guardados en D:\\bajadas, 2 entrada(s) omitida(s) por tener un nombre que Windows no admite",
            ResumenDeListado.DeBajada(10, "D:\\bajadas", 2));
    }

    [Fact]
    public void El_destino_de_la_subida_se_anuncia_con_la_carpeta_y_el_servidor()
    {
        Assert.Equal(
            "Se van a subir 3 elemento(s) a «/srv/app» en produccion."
            + Environment.NewLine
            + "Nada se transfiere hasta que lo confirmes.",
            ResumenDeListado.ConfirmacionDeSubida("/srv/app", "produccion", 3));
    }

    [Fact]
    public void Un_solo_elemento_se_anuncia_igual_con_su_carpeta_de_destino()
    {
        Assert.Contains(
            "a «/» en local",
            ResumenDeListado.ConfirmacionDeSubida("/", "local", 1),
            StringComparison.Ordinal);
    }
}
