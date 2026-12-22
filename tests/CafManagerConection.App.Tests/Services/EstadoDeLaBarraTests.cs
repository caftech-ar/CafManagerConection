using CafManagerConection.App.Services;
using CafManagerConection.Domain.Sessions;

namespace CafManagerConection.App.Tests.Services;

public sealed class EstadoDeLaBarraTests
{
    [Fact]
    public void El_destino_lleva_usuario_y_servidor() =>
        Assert.Equal("deploy@192.0.2.10", EstadoDeLaBarra.Destino("192.0.2.10", "deploy"));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void Sin_usuario_el_destino_es_el_servidor(string? usuario) =>
        Assert.Equal("192.0.2.10", EstadoDeLaBarra.Destino("192.0.2.10", usuario));

    [Fact]
    public void Una_sesion_conectada_muestra_su_destino_con_el_punto_verde()
    {
        var (texto, recurso) = EstadoDeLaBarra.Componer("deploy@192.0.2.10", SessionState.Connected, null);

        Assert.Equal("Conectado · deploy@192.0.2.10", texto);
        Assert.Equal("EstadoConectado", recurso);
    }

    [Fact]
    public void Una_sesion_conectando_lo_dice_con_su_destino()
    {
        var (texto, recurso) = EstadoDeLaBarra.Componer("192.0.2.10", SessionState.Connecting, null);

        Assert.Equal("Conectando a 192.0.2.10…", texto);
        Assert.Equal("EstadoConectando", recurso);
    }

    [Fact]
    public void Una_sesion_en_error_muestra_el_motivo_y_el_punto_de_error()
    {
        var fallo = new SessionFailure(
            SessionFailureReason.UnexpectedDisconnect,
            "El servidor cerró la sesión.",
            "Podés reconectar desde la pestaña.");

        var (texto, recurso) = EstadoDeLaBarra.Componer("192.0.2.10", SessionState.Error, fallo);

        Assert.Equal("Error · El servidor cerró la sesión.", texto);
        Assert.Equal("EstadoError", recurso);
    }

    [Fact]
    public void Un_error_sin_motivo_dice_que_no_hay_detalle() =>
        Assert.Equal(
            "Error · sin detalle",
            EstadoDeLaBarra.Componer("192.0.2.10", SessionState.Error, null).Texto);

    [Fact]
    public void Una_sesion_desconectada_muestra_su_destino_con_el_punto_inactivo()
    {
        var (texto, recurso) = EstadoDeLaBarra.Componer("192.0.2.10", SessionState.Disconnected, null);

        Assert.Equal("Desconectado · 192.0.2.10", texto);
        Assert.Equal("EstadoInactivo", recurso);
    }

    [Fact]
    public void Cada_estado_tiene_su_propio_color_de_punto()
    {
        var recursos = Enum.GetValues<SessionState>()
            .Select(e => EstadoDeLaBarra.Componer("192.0.2.10", e, null).Recurso)
            .Distinct()
            .Count();

        Assert.Equal(Enum.GetValues<SessionState>().Length, recursos);
    }

    [Fact]
    public void Al_elegir_otra_pestana_la_barra_sigue_a_la_elegida()
    {
        var codigo = FuenteDeLaAplicacion.Leer("Views/MainWindow.xaml.cs");
        var desde = codigo.IndexOf("private void AlCambiarDeSesion(", StringComparison.Ordinal);
        var manejador = codigo[desde..codigo.IndexOf("\n    }", desde, StringComparison.Ordinal)];

        Assert.Contains("MostrarEstadoDeLaPestanaElegida();", manejador, StringComparison.Ordinal);
    }

    [Fact]
    public void Una_pestana_de_herramienta_deja_la_barra_en_Listo_sin_punto()
    {
        var codigo = FuenteDeLaAplicacion.Leer("Views/MainWindow.xaml.cs");
        var desde = codigo.IndexOf("private void MostrarEstadoDeLaPestanaElegida()", StringComparison.Ordinal);
        var metodo = codigo[desde..codigo.IndexOf("\n    }", desde, StringComparison.Ordinal)];

        Assert.Contains("_estado.Text = Services.EstadoDeLaBarra.Listo;", metodo, StringComparison.Ordinal);
        Assert.Contains("_puntoEstado.Visibility = Visibility.Collapsed;", metodo, StringComparison.Ordinal);
        Assert.Contains("vista.UltimoFallo", metodo, StringComparison.Ordinal);
    }

    [Fact]
    public void El_aviso_de_una_pestana_que_no_es_la_activa_no_se_escribe_en_la_barra()
    {
        var codigo = FuenteDeLaAplicacion.Leer("Views/MainWindow.xaml.cs");
        var desde = codigo.IndexOf("vista.Informo +=", StringComparison.Ordinal);
        var manejador = codigo[desde..codigo.IndexOf("};", desde, StringComparison.Ordinal)];

        Assert.Contains("ReferenceEquals(_sesiones.SelectedItem, pestana)", manejador, StringComparison.Ordinal);
        Assert.Contains("_estado.Text = mensaje;", manejador, StringComparison.Ordinal);
    }
}
