using CafManagerConection.App.Views;
using CafManagerConection.Platform;

namespace CafManagerConection.App.Tests.Views;

public sealed class ReiniciarConservaElSeguimientoTests
{
    /// <summary>Detener y reiniciar dicen qué pasó con el contenedor; iniciar no corta ningún seguimiento y no dice nada.</summary>
    [Theory]
    [InlineData(AccionDeContenedor.Detener, "El contenedor se detuvo.")]
    [InlineData(AccionDeContenedor.Reiniciar, "El contenedor se reinició.")]
    [InlineData(AccionDeContenedor.Iniciar, null)]
    public void El_cierre_del_seguimiento_dice_que_paso_con_el_contenedor(
        AccionDeContenedor accion, string? esperada)
    {
        Assert.Equal(esperada, ContenedorWindow.FraseDeCierre(accion));
    }

    /// <summary>El cierre por una acción propia no se redacta como falla.</summary>
    [Theory]
    [InlineData(AccionDeContenedor.Detener)]
    [InlineData(AccionDeContenedor.Reiniciar)]
    public void El_cierre_propio_no_suena_a_falla(AccionDeContenedor accion)
    {
        var frase = ContenedorWindow.FraseDeCierre(accion);

        Assert.NotNull(frase);
        Assert.DoesNotContain("dejó de llegar", frase, StringComparison.Ordinal);
        Assert.DoesNotContain("cortó", frase, StringComparison.Ordinal);
    }

    /// <summary>Sólo se reabre al reiniciar con éxito un contenedor cuyo registro se seguía.</summary>
    [Theory]
    [InlineData(AccionDeContenedor.Reiniciar, true, true, true)]
    [InlineData(AccionDeContenedor.Reiniciar, true, false, false)]
    [InlineData(AccionDeContenedor.Reiniciar, false, true, false)]
    [InlineData(AccionDeContenedor.Detener, true, true, false)]
    [InlineData(AccionDeContenedor.Iniciar, true, true, false)]
    public void Se_reabre_el_seguimiento_solo_al_reiniciar_con_exito_lo_que_se_seguia(
        AccionDeContenedor accion, bool seguia, bool salioBien, bool esperado)
    {
        Assert.Equal(esperado, ContenedorWindow.DebeReabrirElSeguimiento(accion, seguia, salioBien));
    }
}
