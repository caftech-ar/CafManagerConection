namespace CafManagerConection.App.Tests.Views;

// La vista de sesión no se puede abrir en la suite: se lee su fuente para vigilar que reintentar
// pase por el mismo camino que reconectar y no apile el terminal, la bitácora ni el control RDP.
public sealed class ReintentarDesarmaLaSesionAnteriorTests
{
    private static string Fuente =>
        FuenteDeLaAplicacion.Leer("Views/SessionView.xaml.cs").ReplaceLineEndings("\n");

    private static string Bloque(string firma)
    {
        var inicio = Fuente.IndexOf(firma, StringComparison.Ordinal);

        Assert.True(inicio >= 0, $"No se encontró «{firma}».");

        var fin = Fuente.IndexOf("\n    }\n", inicio, StringComparison.Ordinal);

        Assert.True(fin > inicio, $"No se encontró el final de «{firma}».");

        return Fuente[inicio..fin];
    }

    private static string Expresion(string firma)
    {
        var inicio = Fuente.IndexOf(firma, StringComparison.Ordinal);

        Assert.True(inicio >= 0, $"No se encontró «{firma}».");

        var fin = Fuente.IndexOf(";\n", inicio, StringComparison.Ordinal);

        Assert.True(fin > inicio, $"No se encontró el final de «{firma}».");

        return Fuente[inicio..fin];
    }

    [Fact]
    public void Reintentar_reconecta_por_el_camino_que_desarma_la_sesion_anterior()
    {
        var cuerpo = Expresion("private void AlReintentar(");

        Assert.Contains("ReconectarAsync()", cuerpo, StringComparison.Ordinal);
        Assert.DoesNotContain("ConnectAsync()", cuerpo, StringComparison.Ordinal);
    }

    [Fact]
    public void Reconectar_avisa_desarma_y_recien_despues_conecta_con_la_guarda_contra_el_doble_clic()
    {
        var cuerpo = Bloque("public async Task ReconectarAsync()");

        var guarda = cuerpo.IndexOf("_dispuesto || _reconectando", StringComparison.Ordinal);
        var aviso = cuerpo.IndexOf("Informar(\"Cerrando la conexión…\");", StringComparison.Ordinal);
        var desarme = cuerpo.IndexOf("DesarmarParaReconectar();", StringComparison.Ordinal);
        var conexion = cuerpo.IndexOf("await ConnectAsync()", StringComparison.Ordinal);

        Assert.True(guarda >= 0 && aviso > guarda && desarme > aviso && conexion > desarme,
            "Reconectar tiene que cuidar el doble clic, avisar, desarmar y recién entonces conectar.");
        Assert.Contains("_reconectando = false;", cuerpo, StringComparison.Ordinal);
    }

    [Fact]
    public void Desarmar_cierra_la_bitacora_con_el_terminal_vivo_y_despues_suelta_el_terminal()
    {
        var cuerpo = Bloque("private void DesarmarParaReconectar()");

        var conexion = cuerpo.IndexOf("SoltarLaConexion();", StringComparison.Ordinal);
        var terminal = cuerpo.IndexOf("SoltarElTerminalYElMarco();", StringComparison.Ordinal);

        Assert.True(conexion >= 0 && terminal > conexion,
            "El terminal se suelta antes de cerrar la bitácora y ésta pierde su último volcado.");
    }

    [Theory]
    [InlineData("_ssh = null;")]
    [InlineData("_rdp?.Dispose()")]
    [InlineData("_contenedorRdp?.Dispose()")]
    [InlineData("_marcoSesion.SizeChanged -= AlCambiarElTamanoDeLaSesion;")]
    [InlineData("Aislar(CerrarBitacora);")]
    public void Soltar_la_conexion_libera_lo_que_reintentar_antes_dejaba_vivo(string fragmento)
    {
        Assert.Contains(fragmento, Bloque("private void SoltarLaConexion()"), StringComparison.Ordinal);
    }

    [Fact]
    public void Cerrar_la_bitacora_desuscribe_el_reloj_de_volcado()
    {
        var cuerpo = Bloque("private void CerrarBitacora()");

        Assert.Contains("_volcadoDeBitacora.Tick -= AlTocarElVolcado;", cuerpo, StringComparison.Ordinal);
    }
}
