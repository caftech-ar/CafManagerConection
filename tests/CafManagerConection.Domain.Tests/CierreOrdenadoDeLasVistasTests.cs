namespace CafManagerConection.Domain.Tests;

// Las ventanas WPF no se pueden instanciar en la suite, así que estos dos defectos de ciclo de vida
// se vigilan leyendo el orden de las líneas del método.
public sealed class CierreOrdenadoDeLasVistasTests
{
    [Fact]
    public void El_cierre_de_la_ventana_principal_se_cancela_antes_de_cualquier_espera()
    {
        var cuerpo = CuerpoDe("Views/MainWindow.xaml.cs", "async void AlCerrar(");

        var cancela = cuerpo.IndexOf("e.Cancel = true", StringComparison.Ordinal);
        var espera = cuerpo.IndexOf("await ", StringComparison.Ordinal);

        Assert.True(cancela >= 0, "AlCerrar no cancela el cierre.");
        Assert.True(
            cancela < espera,
            "AlCerrar espera antes de cancelar: si la espera cede, la ventana se cierra sin preguntar.");
    }

    [Fact]
    public void Cuando_el_servidor_cierra_el_canal_el_visor_libera_su_conexion()
    {
        var cuerpo = CuerpoDe("Views/VisorDeRegistroWindow.xaml.cs", "private void Corto(");

        Assert.Contains("CerrarCanalAsync()", cuerpo, StringComparison.Ordinal);
        Assert.DoesNotContain("_canal = null", cuerpo, StringComparison.Ordinal);
    }

    private static string CuerpoDe(string archivoDeLaApp, string firma)
    {
        var ruta = Path.Combine(
            Repositorio.Raiz(), "src", "CafManagerConection.App", archivoDeLaApp);

        var texto = File.ReadAllText(ruta).ReplaceLineEndings("\n");
        var inicio = texto.IndexOf(firma, StringComparison.Ordinal);

        Assert.True(inicio >= 0, $"No se encontró «{firma}» en {archivoDeLaApp}.");

        var fin = texto.IndexOf("\n    }\n", inicio, StringComparison.Ordinal);

        Assert.True(fin > inicio, $"No se encontró el final de «{firma}».");

        return texto[inicio..fin];
    }
}
