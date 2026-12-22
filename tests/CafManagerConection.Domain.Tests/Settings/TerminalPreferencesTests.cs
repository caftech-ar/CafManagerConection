using CafManagerConection.Domain.Settings;

namespace CafManagerConection.Domain.Tests.Settings;

/// <summary>El tope del historial del terminal en las preferencias.</summary>
public sealed class TerminalPreferencesTests
{
    [Fact]
    public void El_tope_es_de_doscientas_mil_lineas() =>
        Assert.Equal(200_000, TerminalPreferences.MaximoDeHistorial);

    [Fact]
    public void El_valor_por_omision_esta_dentro_del_tope() =>
        Assert.InRange(TerminalPreferences.Default.ScrollbackLines, 1, TerminalPreferences.MaximoDeHistorial);

    [Theory]
    [InlineData(1, 1)]
    [InlineData(10_000, 10_000)]
    [InlineData(200_000, 200_000)]
    [InlineData(200_001, 200_000)]
    [InlineData(2_000_000_000, 200_000)]
    [InlineData(int.MaxValue, 200_000)]
    [InlineData(0, 0)]
    [InlineData(-1, 0)]
    [InlineData(int.MinValue, 0)]
    public void Un_historial_se_acota_entre_cero_y_el_tope(int pedido, int esperado) =>
        Assert.Equal(esperado, TerminalPreferences.AcotarHistorial(pedido));
}
