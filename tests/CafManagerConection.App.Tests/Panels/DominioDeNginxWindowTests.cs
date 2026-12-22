using CafManagerConection.App.Views;
using CafManagerConection.Platform;

namespace CafManagerConection.App.Tests.Panels;

public sealed class DominioDeNginxWindowTests
{
    [Theory]
    [InlineData("[::]", 443, true, true, "[::]:443 ssl default_server")]
    [InlineData("192.0.2.10", 8080, false, false, "192.0.2.10:8080")]
    [InlineData(null, 80, false, false, "80")]
    [InlineData("unix:/run/nginx.sock", 0, false, false, "unix:/run/nginx.sock")]
    public void Cada_escucha_se_muestra_como_se_escribe_en_la_configuracion(
        string? direccion, int puerto, bool tls, bool porOmision, string esperado)
    {
        Assert.Equal(
            esperado,
            DominioDeNginxWindow.TextoDeEscucha(new EscuchaDeNginx(direccion, puerto, tls, porOmision)));
    }

    [Fact]
    public void El_doble_clic_en_un_server_o_una_ruta_abre_la_ficha_y_no_el_archivo()
    {
        var fuente = FuenteDeLaAplicacion.Leer("Panels/PanelesPlataforma.cs");
        var inicio = fuente.IndexOf("private void AlDobleClic(System.Windows.Input.MouseButtonEventArgs e)", fuente.IndexOf("public sealed class NginxPanel", StringComparison.Ordinal), StringComparison.Ordinal);
        var cuerpo = fuente[inicio..fuente.IndexOf("\n    }\n", inicio, StringComparison.Ordinal)];

        Assert.Contains("AbrirFicha(elegida)", cuerpo, StringComparison.Ordinal);
        Assert.DoesNotContain("VerArchivoAsync", cuerpo, StringComparison.Ordinal);
    }
}
