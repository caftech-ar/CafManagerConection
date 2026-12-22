using System.Xml.Linq;
using CafManagerConection.App.Services;
using CafManagerConection.Domain.Sessions;

namespace CafManagerConection.App.Tests.Services;

public sealed class TerminalDeSesionCaidaTests
{
    private const string NombresXaml = "http://schemas.microsoft.com/winfx/2006/xaml";

    [Fact]
    public void Un_error_despues_de_haber_conectado_conserva_el_terminal() =>
        Assert.True(TerminalDeSesionCaida.Conservar(SessionState.Error, conectoEnEsteIntento: true));

    [Fact]
    public void Un_error_antes_de_conectar_descarta_el_terminal() =>
        Assert.False(TerminalDeSesionCaida.Conservar(SessionState.Error, conectoEnEsteIntento: false));

    [Theory]
    [InlineData(SessionState.Connecting)]
    [InlineData(SessionState.Connected)]
    [InlineData(SessionState.Disconnected)]
    public void Un_estado_que_no_es_un_error_no_conserva_nada(SessionState estado)
    {
        Assert.False(TerminalDeSesionCaida.Conservar(estado, conectoEnEsteIntento: true));
        Assert.False(TerminalDeSesionCaida.Conservar(estado, conectoEnEsteIntento: false));
    }

    [Fact]
    public void La_franja_junta_el_mensaje_y_la_accion_sugerida_en_una_linea()
    {
        var fallo = new SessionFailure(
            SessionFailureReason.UnexpectedDisconnect,
            "El servidor cerró la sesión.",
            "Podés reconectar desde la pestaña.");

        Assert.Equal(
            "El servidor cerró la sesión. Podés reconectar desde la pestaña.",
            TerminalDeSesionCaida.TextoDeLaFranja(fallo));
    }

    [Fact]
    public void Sin_motivo_la_franja_dice_que_la_sesion_se_corto() =>
        Assert.Equal("La sesión se cortó.", TerminalDeSesionCaida.TextoDeLaFranja(null));

    [Fact]
    public void Sin_accion_sugerida_la_franja_no_deja_espacios_colgados()
    {
        var fallo = new SessionFailure(SessionFailureReason.Other, "Se perdió la conexión.", string.Empty);

        Assert.Equal("Se perdió la conexión.", TerminalDeSesionCaida.TextoDeLaFranja(fallo));
    }

    [Fact]
    public void La_franja_esta_en_el_marco_de_la_sesion_antes_del_terminal_y_reintenta()
    {
        var documento = XDocument.Parse(FuenteDeLaAplicacion.Leer("Views/SessionView.xaml"));

        var franja = Elemento(documento, "_franjaDeCaida");
        var marco = Elemento(documento, "_marcoSesion");
        var host = Elemento(documento, "_host");
        var reintentar = Elemento(documento, "_reintentarCaida");

        Assert.Equal("Bottom", (string?)franja.Attribute("DockPanel.Dock"));
        Assert.Equal("Collapsed", (string?)franja.Attribute("Visibility"));
        Assert.Equal("AlReintentar", (string?)reintentar.Attribute("Click"));
        Assert.Contains(franja, marco.Descendants());
        Assert.Same(franja.Parent, host.Parent);
        Assert.True(franja.IsBefore(host));
    }

    [Fact]
    public void Reintentar_dispone_el_terminal_viejo_antes_de_conectar_con_uno_nuevo()
    {
        var codigo = FuenteDeLaAplicacion.Leer("Views/SessionView.xaml.cs");
        var desde = codigo.IndexOf("public async Task ConnectAsync()", StringComparison.Ordinal);
        var metodo = codigo[desde..codigo.IndexOf("\n    }", desde, StringComparison.Ordinal)];

        var suelta = metodo.IndexOf("SoltarElTerminalYElMarco();", StringComparison.Ordinal);
        var conecta = metodo.IndexOf("ConectarSshAsync(", StringComparison.Ordinal);

        Assert.True(suelta >= 0 && conecta > suelta);
        Assert.Contains("_conectoEnEsteIntento = false;", metodo, StringComparison.Ordinal);
    }

    [Fact]
    public void El_error_de_una_sesion_que_ya_conecto_conserva_el_terminal_y_el_de_una_que_no_lo_descarta()
    {
        var codigo = FuenteDeLaAplicacion.Leer("Views/SessionView.xaml.cs");
        var desde = codigo.IndexOf("case SessionState.Error:", StringComparison.Ordinal);
        var rama = codigo[desde..codigo.IndexOf("case SessionState.Disconnected:", desde, StringComparison.Ordinal)];

        Assert.Contains("TerminalDeSesionCaida.Conservar(cambio.State, _conectoEnEsteIntento)", rama, StringComparison.Ordinal);
        Assert.Contains("SoltarLaConexion();", rama, StringComparison.Ordinal);
        Assert.Contains("MostrarCaida(cambio.Failure);", rama, StringComparison.Ordinal);
        Assert.Contains("DesarmarParaReconectar();", rama, StringComparison.Ordinal);
        Assert.Contains("MostrarError(cambio.Failure);", rama, StringComparison.Ordinal);
    }

    /// <summary>El elemento del XAML con el nombre dado.</summary>
    /// <param name="documento">El XAML de la vista.</param>
    /// <param name="nombre">El valor de x:Name.</param>
    private static XElement Elemento(XDocument documento, string nombre) =>
        documento.Descendants()
            .Single(e => (string?)e.Attribute(XName.Get("Name", NombresXaml)) == nombre);
}
