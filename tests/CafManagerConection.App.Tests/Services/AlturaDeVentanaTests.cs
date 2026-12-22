using CafManagerConection.App.Services;

namespace CafManagerConection.App.Tests.Services;

public sealed class AlturaDeVentanaTests
{
    [Theory]
    [InlineData(1040, 1040)]
    [InlineData(693.3, 693.3)]
    [InlineData(768, 768)]
    public void La_altura_maxima_es_el_area_de_trabajo(double areaDeTrabajo, double esperada)
    {
        Assert.Equal(esperada, AlturaDeVentana.Maxima(areaDeTrabajo));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(double.NaN)]
    public void Un_area_de_trabajo_que_no_es_un_numero_positivo_no_pone_tope(double areaDeTrabajo)
    {
        Assert.Equal(double.PositiveInfinity, AlturaDeVentana.Maxima(areaDeTrabajo));
    }
}
