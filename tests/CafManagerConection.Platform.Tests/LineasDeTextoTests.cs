using CafManagerConection.Platform;

namespace CafManagerConection.Platform.Tests;

public sealed class LineasDeTextoTests
{
    private const string Texto = "a\nbb\nccc";

    [Theory]
    [InlineData(1, 0)]
    [InlineData(2, 2)]
    [InlineData(3, 5)]
    public void El_indice_de_una_linea_es_el_de_su_primer_caracter(int linea, int esperado)
    {
        Assert.Equal(esperado, LineasDeTexto.IndiceDeLinea(Texto, linea));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-4)]
    public void Una_linea_menor_que_uno_da_la_primera(int linea)
    {
        Assert.Equal(0, LineasDeTexto.IndiceDeLinea(Texto, linea));
    }

    [Fact]
    public void Una_linea_pasada_del_final_da_el_largo_del_texto()
    {
        Assert.Equal(Texto.Length, LineasDeTexto.IndiceDeLinea(Texto, 9));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void Un_texto_vacio_no_tiene_lineas_a_las_que_ir(string? texto)
    {
        Assert.Equal(0, LineasDeTexto.IndiceDeLinea(texto, 5));
    }

    [Fact]
    public void El_fin_de_una_linea_es_su_salto_o_el_final_del_texto()
    {
        Assert.Equal(1, LineasDeTexto.FinDeLinea(Texto, 0));
        Assert.Equal(4, LineasDeTexto.FinDeLinea(Texto, 2));
        Assert.Equal(Texto.Length, LineasDeTexto.FinDeLinea(Texto, 5));
    }

    [Fact]
    public void Un_inicio_pasado_del_final_no_rompe()
    {
        Assert.Equal(Texto.Length, LineasDeTexto.FinDeLinea(Texto, 99));
    }
}
