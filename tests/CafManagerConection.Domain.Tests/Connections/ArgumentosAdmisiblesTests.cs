using CafManagerConection.Domain.Connections;

namespace CafManagerConection.Domain.Tests.Connections;

public sealed class ArgumentosAdmisiblesTests
{
    [Theory]
    [InlineData("operador")]
    [InlineData("deploy_01")]
    [InlineData(@"DOMINIO\operador")]
    [InlineData("operador.apellido-1")]
    public void Un_usuario_comun_es_admisible(string usuario) =>
        Assert.Null(ArgumentosAdmisibles.MotivoDelUsuario(usuario));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Sin_usuario_no_hay_nada_que_rechazar(string? usuario) =>
        Assert.Null(ArgumentosAdmisibles.MotivoDelUsuario(usuario));

    [Theory]
    [InlineData(@"x -m C:\datos\notas.txt -l y", "espacios")]
    [InlineData("dos palabras", "espacios")]
    [InlineData("con\ttabulacion", "espacios")]
    [InlineData("con\nsalto", "espacios")]
    [InlineData("-m", "guion")]
    [InlineData("-oProxyCommand", "guion")]
    [InlineData("a\"b", "comillas")]
    [InlineData("a'b", "comillas")]
    public void Un_usuario_con_espacios_comillas_o_guion_inicial_se_rechaza(string usuario, string motivo)
    {
        var mensaje = ArgumentosAdmisibles.MotivoDelUsuario(usuario);

        Assert.NotNull(mensaje);
        Assert.Contains(motivo, mensaje, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Un_guion_que_no_es_inicial_se_admite() =>
        Assert.Null(ArgumentosAdmisibles.MotivoDelUsuario("a-m"));

    [Fact]
    public void El_largo_maximo_del_usuario_se_admite()
    {
        var usuario = new string('a', ArgumentosAdmisibles.LongitudMaximaDelUsuario);

        Assert.Null(ArgumentosAdmisibles.MotivoDelUsuario(usuario));
    }

    [Fact]
    public void Un_usuario_mas_largo_que_el_maximo_se_rechaza()
    {
        var usuario = new string('a', ArgumentosAdmisibles.LongitudMaximaDelUsuario + 1);

        var mensaje = ArgumentosAdmisibles.MotivoDelUsuario(usuario);

        Assert.NotNull(mensaje);
        Assert.Contains(
            ArgumentosAdmisibles.LongitudMaximaDelUsuario.ToString(System.Globalization.CultureInfo.InvariantCulture),
            mensaje,
            StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(@"C:\claves\id.ppk")]
    [InlineData(@"C:\Users\Mi Usuario\.ssh\id_rsa")]
    [InlineData(null)]
    [InlineData("")]
    public void Una_ruta_de_clave_sin_comillas_es_admisible(string? ruta) =>
        Assert.Null(ArgumentosAdmisibles.MotivoDeLaRutaDeClave(ruta));

    [Fact]
    public void Una_ruta_de_clave_con_comilla_doble_se_rechaza()
    {
        var mensaje = ArgumentosAdmisibles.MotivoDeLaRutaDeClave("C:\\k.ppk\" -m \"C:\\datos\\notas.txt");

        Assert.NotNull(mensaje);
        Assert.Contains("comillas", mensaje, StringComparison.OrdinalIgnoreCase);
    }
}
