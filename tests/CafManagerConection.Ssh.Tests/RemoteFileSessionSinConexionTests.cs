using CafManagerConection.Domain.Connections;
using CafManagerConection.Domain.Credentials;
using Renci.SshNet.Common;

namespace CafManagerConection.Ssh.Tests;

public sealed class RemoteFileSessionSinConexionTests
{
    private static SshSessionRequest Pedido(int keepAliveSegundos = 0) => new(
        Guid.NewGuid(),
        "192.0.2.30",
        22,
        "prueba",
        SshAuthMethod.Password,
        null,
        null,
        keepAliveSegundos,
        80,
        24,
        5);

    private static RemoteFileSession Sesion() =>
        new(Pedido(), new ServidorDePrueba.AceptaTodo(), null);

    [Fact]
    public async Task Listar_sin_conexion_lanza_y_no_devuelve_una_carpeta_vacia()
    {
        await using var sesion = Sesion();

        await Assert.ThrowsAsync<SshConnectionException>(() => sesion.ListAsync("/srv"));
    }

    [Fact]
    public async Task Conectar_una_sesion_ya_liberada_informa_sesion_cerrada_y_no_conecta()
    {
        var sesion = Sesion();
        await sesion.DisposeAsync();

        var fallo = await sesion.ConnectAsync();

        Assert.Equal(SshCommandRunner.TextoDeSesionCerrada, fallo);
        Assert.False(sesion.IsConnected);
    }

    [Fact]
    public async Task Consultar_la_existencia_sin_conexion_dice_que_no_se_pudo_saber()
    {
        await using var sesion = Sesion();

        var existencia = await sesion.ExistsAsync("/srv/config.json");

        Assert.True(existencia.NoSePudoSaber);
        Assert.Null(existencia.Existe);
        Assert.Equal(RemoteFileSession.ConexionPerdida, existencia.Error);
    }

    [Fact]
    public void Un_fallo_de_conexion_se_traduce_a_conexion_perdida()
    {
        Assert.Equal(
            RemoteFileSession.ConexionPerdida,
            RemoteFileSession.Traducir(new SshConnectionException("Client not connected."), "/srv"));
    }

    [Fact]
    public async Task Bajar_una_carpeta_sin_conexion_informa_que_no_hay_sesion()
    {
        await using var sesion = Sesion();

        var resultado = await sesion.DownloadDirectoryAsync("/srv/datos", Path.GetTempPath());

        Assert.NotNull(resultado.Error);
        Assert.Equal(0, resultado.Transferred);
    }

    [Fact]
    public void El_cliente_SFTP_usa_el_keep_alive_de_la_conexion()
    {
        var sesion = new SshSession(Pedido(keepAliveSegundos: 30), new ServidorDePrueba.AceptaTodo());

        using var cliente = sesion.CreateSftpClient(new StoredCredential("prueba", null, "clave"));

        Assert.Equal(TimeSpan.FromSeconds(30), cliente.KeepAliveInterval);
    }

    [Fact]
    public void Con_keep_alive_en_cero_el_cliente_SFTP_no_lo_activa()
    {
        var sesion = new SshSession(Pedido(keepAliveSegundos: 0), new ServidorDePrueba.AceptaTodo());

        using var cliente = sesion.CreateSftpClient(new StoredCredential("prueba", null, "clave"));

        Assert.True(cliente.KeepAliveInterval <= TimeSpan.Zero);
    }
}
