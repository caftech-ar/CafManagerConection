using CafManagerConection.App.Services;

namespace CafManagerConection.App.Tests.Services;

public sealed class ObjetoDeLaContrasenaCopiadaTests
{
    [Theory]
    [InlineData(ClipboardService.FormatoHistorial)]
    [InlineData(ClipboardService.FormatoNube)]
    [InlineData(ClipboardService.FormatoMonitores)]
    public void El_objeto_lleva_los_tres_formatos_de_exclusion(string formato)
    {
        var objeto = ClipboardService.CrearObjetoSecreto("clave-de-prueba");

        Assert.True(objeto.GetDataPresent(formato));
    }

    [Theory]
    [InlineData(ClipboardService.FormatoHistorial)]
    [InlineData(ClipboardService.FormatoNube)]
    public void El_historial_y_la_nube_quedan_en_cero(string formato)
    {
        var objeto = ClipboardService.CrearObjetoSecreto("clave-de-prueba");

        Assert.Equal(new byte[] { 0, 0, 0, 0 }, Bytes(objeto.GetData(formato)));
    }

    [Fact]
    public void La_exclusion_de_monitores_ocupa_cuatro_bytes()
    {
        var objeto = ClipboardService.CrearObjetoSecreto("clave-de-prueba");

        Assert.Equal(4, Bytes(objeto.GetData(ClipboardService.FormatoMonitores)).Length);
    }

    [Fact]
    public void El_objeto_conserva_el_secreto_como_texto()
    {
        var objeto = ClipboardService.CrearObjetoSecreto("clave-de-prueba");

        Assert.Equal("clave-de-prueba", objeto.GetText());
    }

    private static byte[] Bytes(object? dato)
    {
        var flujo = Assert.IsAssignableFrom<MemoryStream>(dato);
        return flujo.ToArray();
    }
}
