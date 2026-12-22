using CafManagerConection.App.Views;

namespace CafManagerConection.App.Tests.Views;

public sealed class ClaveMaestraWindowTests
{
    [Fact]
    public void Al_cambiar_la_clave_el_motivo_habla_de_la_clave_actual()
    {
        var motivo = ClaveMaestraWindow.MotivoDeClaveIncorrecta(ModoDeClaveMaestra.Cambiar);

        Assert.Contains("actual", motivo, StringComparison.Ordinal);
        Assert.Contains("no es correcta", motivo, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(ModoDeClaveMaestra.Desbloquear)]
    [InlineData(ModoDeClaveMaestra.Crear)]
    public void Al_desbloquear_el_motivo_dice_que_la_clave_no_es_correcta(ModoDeClaveMaestra modo)
    {
        var motivo = ClaveMaestraWindow.MotivoDeClaveIncorrecta(modo);

        Assert.Contains("no es correcta", motivo, StringComparison.Ordinal);
        Assert.DoesNotContain("actual", motivo, StringComparison.Ordinal);
    }
}
