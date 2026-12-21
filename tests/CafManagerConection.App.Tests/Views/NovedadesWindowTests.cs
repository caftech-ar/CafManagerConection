using CafManagerConection.App.Services;
using CafManagerConection.App.Views;
using static CafManagerConection.App.Views.NovedadesWindow;

namespace CafManagerConection.App.Tests.Views;

public sealed class NovedadesWindowTests
{
    private const string Historial = """
        # Historial de versiones

        ## 0.3.0

        ### Novedades

        - **Algo grande**, con una línea
          que sigue abajo.
        - Otra cosa.

        ## 0.2.1

        Un párrafo suelto.

        ## 0.2.0

        - Versión inicial.
        """;

    [Fact]
    public void El_historial_se_parte_por_versiones_sin_el_titulo_general()
    {
        var versiones = Versiones(Historial);

        Assert.Equal(["0.3.0", "0.2.1", "0.2.0"], versiones.Select(v => v.Version));
        Assert.StartsWith("### Novedades", versiones[0].Texto, StringComparison.Ordinal);
        Assert.Equal("Un párrafo suelto.", versiones[1].Texto);
    }

    [Fact]
    public void Se_muestran_las_posteriores_a_la_avisada_hasta_la_actual()
    {
        var pendientes = Pendientes(Versiones(Historial), avisada: "0.2.0", actual: "0.3.0");

        Assert.Equal(["0.3.0", "0.2.1"], pendientes.Select(v => v.Version));
    }

    [Fact]
    public void Sin_ninguna_avisada_se_muestra_solo_la_actual()
    {
        var pendientes = Pendientes(Versiones(Historial), avisada: null, actual: "0.2.1");

        Assert.Equal(["0.2.1"], pendientes.Select(v => v.Version));
    }

    [Theory]
    [InlineData("0.3.0", "0.3.0")]
    [InlineData("0.3.0", "0.2.1")]
    [InlineData("0.2.0", "desconocida")]
    public void Volver_a_la_misma_o_a_una_anterior_no_muestra_nada(string avisada, string actual)
    {
        Assert.Empty(Pendientes(Versiones(Historial), avisada, actual));
    }

    [Fact]
    public void Las_versiones_futuras_del_historial_no_se_muestran()
    {
        var pendientes = Pendientes(Versiones(Historial), avisada: "0.2.0", actual: "0.2.1");

        Assert.Equal(["0.2.1"], pendientes.Select(v => v.Version));
    }

    [Fact]
    public void Las_vinetas_juntan_sus_lineas_de_continuacion()
    {
        var bloques = Bloques(Versiones(Historial)[0].Texto);

        Assert.Equal(
            [
                (ClaseDeBloque.Subtitulo, "Novedades"),
                (ClaseDeBloque.Vineta, "**Algo grande**, con una línea que sigue abajo."),
                (ClaseDeBloque.Vineta, "Otra cosa."),
            ],
            bloques);
    }

    [Fact]
    public void Los_tramos_sacan_las_marcas_y_guardan_el_estilo()
    {
        var tramos = Tramos("**Docker:** *pull* y `up -d` a * b");

        Assert.Equal(
            [
                ("Docker:", true, false, false),
                (" ", false, false, false),
                ("pull", false, true, false),
                (" y ", false, false, false),
                ("up -d", false, false, true),
                (" a * b", false, false, false),
            ],
            tramos);
    }

    [Fact]
    public void La_version_del_programa_tiene_su_seccion_en_el_historial_incrustado()
    {
        Assert.Contains(NovedadesWindow.Historial(), v => v.Version == VersionDeLaAplicacion.Corta);
    }
}
