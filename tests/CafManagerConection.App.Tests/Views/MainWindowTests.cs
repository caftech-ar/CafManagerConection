using CafManagerConection.App.Views;
using CafManagerConection.Domain.Connections;
using CafManagerConection.Domain.Sessions;

namespace CafManagerConection.App.Tests.Views;

public sealed class MainWindowTests
{
    [Fact]
    public void Con_solo_sesiones_no_menciona_tuneles()
    {
        var texto = MainWindow.TextoDeAvisoDeCierre(sesiones: 2, tunelesActivos: 0);

        Assert.Equal("Hay 2 sesión(es) abierta(s). Se van a cerrar.", texto);
    }

    [Fact]
    public void Con_solo_tuneles_no_menciona_sesiones()
    {
        var texto = MainWindow.TextoDeAvisoDeCierre(sesiones: 0, tunelesActivos: 3);

        Assert.Equal("Hay 3 túnel(es) activo(s). Se van a cerrar.", texto);
    }

    [Fact]
    public void Con_las_dos_cosas_las_menciona_juntas()
    {
        var texto = MainWindow.TextoDeAvisoDeCierre(sesiones: 1, tunelesActivos: 2);

        Assert.Equal("Hay 1 sesión(es) abierta(s) y 2 túnel(es) activo(s). Se van a cerrar.", texto);
    }

    [Theory]
    [InlineData(SessionState.Connected, true)]
    [InlineData(SessionState.Connecting, false)]
    [InlineData(SessionState.Error, false)]
    [InlineData(SessionState.Disconnected, false)]
    public void Solo_una_sesion_conectada_pide_confirmar_el_cierre(SessionState estado, bool esperado) =>
        Assert.Equal(esperado, MainWindow.CierreRequiereConfirmacion(estado));

    [Fact]
    public void La_pregunta_de_cierre_nombra_la_sesion_y_dice_que_lo_que_corre_se_corta()
    {
        var texto = MainWindow.TextoDeConfirmacionDeCierre("Servidor de prueba", esConexionRapida: false);

        Assert.Contains("«Servidor de prueba»", texto, StringComparison.Ordinal);
        Assert.Contains("se corta", texto, StringComparison.Ordinal);
        Assert.DoesNotContain("conexión rápida", texto, StringComparison.Ordinal);
    }

    [Fact]
    public void La_pregunta_de_cierre_de_una_conexion_rapida_avisa_que_tambien_se_borra()
    {
        var texto = MainWindow.TextoDeConfirmacionDeCierre("192.0.2.10", esConexionRapida: true);

        Assert.Contains("conexión rápida", texto, StringComparison.Ordinal);
        Assert.Contains("se borra", texto, StringComparison.Ordinal);
    }

    [Fact]
    public void La_confirmacion_de_reconectar_una_sesion_ssh_habla_del_terminal() =>
        Assert.Contains(
            "terminal",
            SessionView.TextoDeReconexion(Protocol.Ssh),
            StringComparison.Ordinal);

    [Fact]
    public void La_confirmacion_de_reconectar_una_sesion_rdp_no_habla_del_terminal()
    {
        var texto = SessionView.TextoDeReconexion(Protocol.Rdp);

        Assert.DoesNotContain("terminal", texto, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("escritorio remoto", texto, StringComparison.Ordinal);
    }
}
