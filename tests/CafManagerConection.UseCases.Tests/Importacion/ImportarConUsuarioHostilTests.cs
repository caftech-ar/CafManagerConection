using CafManagerConection.Domain.Connections;
using CafManagerConection.Domain.Importacion;
using CafManagerConection.UseCases.Abstractions;
using CafManagerConection.UseCases.Connections;
using CafManagerConection.UseCases.Importacion;
using NSubstitute;

namespace CafManagerConection.UseCases.Tests.Importacion;

public sealed class ImportarConUsuarioHostilTests
{
    private readonly IConnectionRepository _conexiones = Substitute.For<IConnectionRepository>();
    private readonly IFolderRepository _carpetas = Substitute.For<IFolderRepository>();
    private readonly ICredentialStore _credenciales = Substitute.For<ICredentialStore>();

    public ImportarConUsuarioHostilTests()
    {
        _carpetas.GetAllAsync(Arg.Any<CancellationToken>()).Returns(new List<Folder>());
        _conexiones.GetAllAsync(Arg.Any<CancellationToken>()).Returns(new List<Connection>());
    }

    private ImportadorDeConexiones Importador() =>
        new(_carpetas, _conexiones, new ConnectionService(_conexiones, _carpetas, _credenciales));

    private static ConexionImportada Sesion(
        OrigenDeImportacion origen, string usuario, string? rutaDeClave = null) =>
        new(origen, "Servidor", [], "192.0.2.10", 22, usuario, rutaDeClave, "ssh");

    [Theory]
    [InlineData(OrigenDeImportacion.Putty)]
    [InlineData(OrigenDeImportacion.WinScpRegistro)]
    [InlineData(OrigenDeImportacion.FileZilla)]
    [InlineData(OrigenDeImportacion.Rdm)]
    public async Task Un_usuario_con_opciones_embebidas_no_se_importa_de_ningun_origen(
        OrigenDeImportacion origen)
    {
        var resultado = await Importador().ImportarAsync(
            [Sesion(origen, @"x -m C:\datos\notas.txt -l y")], traerContrasenas: false);

        Assert.Equal(0, resultado.Creadas);
        Assert.Single(resultado.Fallidas);
        await _conexiones.DidNotReceive().AddAsync(Arg.Any<ConnectionRecord>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Una_ruta_de_clave_con_comillas_no_se_importa()
    {
        var resultado = await Importador().ImportarAsync(
            [Sesion(OrigenDeImportacion.Putty, "operador", "C:\\k.ppk\" -m \"C:\\datos\\notas.txt")],
            traerContrasenas: false);

        Assert.Equal(0, resultado.Creadas);
        Assert.Single(resultado.Fallidas);
    }

    [Fact]
    public async Task Una_sesion_valida_entra_junto_a_la_hostil()
    {
        var resultado = await Importador().ImportarAsync(
            [
                Sesion(OrigenDeImportacion.Putty, @"x -m C:\datos\notas.txt -l y"),
                Sesion(OrigenDeImportacion.Putty, "operador") with { Nombre = "Otro" },
            ],
            traerContrasenas: false);

        Assert.Equal(1, resultado.Creadas);
        Assert.Single(resultado.Fallidas);
    }
}
