using CafManagerConection.Domain.Connections;
using CafManagerConection.UseCases.Abstractions;
using CafManagerConection.UseCases.Connections;
using NSubstitute;

namespace CafManagerConection.UseCases.Tests.Connections;

public sealed class UsuarioYClaveAdmisiblesTests
{
    private static ConnectionRecord Registro(
        Protocol protocolo, string? usuario, string? rutaDeClave = null)
    {
        var conexion = new Connection(Guid.NewGuid(), "Servidor", protocolo, "192.0.2.10")
        {
            UserName = usuario,
        };

        return protocolo == Protocol.Ssh
            ? new ConnectionRecord(
                conexion,
                Ssh: new SshSettings
                {
                    ConnectionId = conexion.Id,
                    AuthMethod = rutaDeClave is null ? SshAuthMethod.Password : SshAuthMethod.PrivateKey,
                    PrivateKeyPath = rutaDeClave,
                })
            : new ConnectionRecord(conexion);
    }

    [Theory]
    [InlineData(@"x -m C:\datos\notas.txt -l y")]
    [InlineData("-m")]
    [InlineData("a\"b")]
    public void Un_usuario_ssh_hostil_se_rechaza_sobre_el_campo_del_usuario(string usuario)
    {
        var resultado = ConnectionValidator.Validate(Registro(Protocol.Ssh, usuario));

        Assert.False(resultado.IsValid);
        Assert.Contains(resultado.Errors, e => e.Field == nameof(Connection.UserName));
    }

    [Fact]
    public void Un_usuario_ssh_comun_es_valido() =>
        Assert.True(ConnectionValidator.Validate(Registro(Protocol.Ssh, "operador")).IsValid);

    [Fact]
    public void Un_usuario_ssh_vacio_hereda_y_es_valido() =>
        Assert.True(ConnectionValidator.Validate(Registro(Protocol.Ssh, null)).IsValid);

    [Fact]
    public void Un_usuario_rdp_con_espacios_sigue_siendo_valido() =>
        Assert.True(ConnectionValidator.Validate(Registro(Protocol.Rdp, "Administrador local")).IsValid);

    [Fact]
    public void Una_ruta_de_clave_con_comilla_doble_se_rechaza_sobre_el_campo_de_la_ruta()
    {
        var resultado = ConnectionValidator.Validate(
            Registro(Protocol.Ssh, "operador", "C:\\k.ppk\" -m \"C:\\datos\\notas.txt"));

        Assert.False(resultado.IsValid);
        Assert.Contains(resultado.Errors, e => e.Field == nameof(SshSettings.PrivateKeyPath));
    }

    [Fact]
    public void Una_ruta_de_clave_con_espacios_es_valida() =>
        Assert.True(
            ConnectionValidator.Validate(
                Registro(Protocol.Ssh, "operador", @"C:\Users\Mi Usuario\.ssh\id_rsa")).IsValid);

    [Fact]
    public async Task La_conexion_rapida_con_un_usuario_hostil_no_se_guarda()
    {
        var conexiones = Substitute.For<IConnectionRepository>();
        var carpetas = Substitute.For<IFolderRepository>();
        var credenciales = Substitute.For<ICredentialStore>();
        var servicio = new ConnectionService(conexiones, carpetas, credenciales);

        var resultado = await servicio.CreateQuickAsync(@"x -m C:\datos\notas.txt -l y", "192.0.2.10", 22);

        Assert.False(resultado.Success);
        await conexiones.DidNotReceive().AddAsync(Arg.Any<ConnectionRecord>(), Arg.Any<CancellationToken>());
    }
}
