using System.Net;
using System.Net.Sockets;
using CafManagerConection.Domain.Connections;
using CafManagerConection.Domain.Credentials;
using Renci.SshNet;

namespace CafManagerConection.Ssh.Tests;

public sealed class TunelHostConcurrenciaTests
{
    private static SshSessionRequest Pedido(int keepAliveSegundos = 45) => new(
        Guid.NewGuid(),
        "192.0.2.20",
        22,
        "prueba",
        SshAuthMethod.Password,
        null,
        null,
        keepAliveSegundos,
        80,
        24,
        5);

    private static SshTunnel Tunel(int puertoLocal) =>
        new(Guid.NewGuid(), Guid.NewGuid(), "base", puertoLocal, "localhost", 3306);

    private static int PuertoLibre()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var puerto = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();

        return puerto;
    }

    [Fact]
    public void El_cliente_de_tuneles_usa_el_keep_alive_de_la_conexion()
    {
        var anfitrion = new TunnelHost(
            Pedido(keepAliveSegundos: 45),
            new ServidorDePrueba.AceptaTodo(),
            new StoredCredential("prueba", null, "clave"));

        using var cliente = anfitrion.CrearClienteDeTuneles();

        Assert.Equal(TimeSpan.FromSeconds(45), cliente.KeepAliveInterval);
    }

    [Fact]
    public void Con_keep_alive_en_cero_el_cliente_de_tuneles_no_lo_activa()
    {
        var anfitrion = new TunnelHost(
            Pedido(keepAliveSegundos: 0),
            new ServidorDePrueba.AceptaTodo(),
            new StoredCredential("prueba", null, "clave"));

        using var cliente = anfitrion.CrearClienteDeTuneles();

        Assert.True(cliente.KeepAliveInterval <= TimeSpan.Zero);
    }

    [Fact]
    public async Task Dos_arranques_simultaneos_no_crean_dos_clientes_a_la_vez()
    {
        var puertoCerrado = PuertoLibre();
        using var compuerta = new ManualResetEventSlim(false);
        var creados = 0;

        SshClient Fabrica()
        {
            Interlocked.Increment(ref creados);
            compuerta.Wait(TimeSpan.FromSeconds(10));

            return new SshClient("127.0.0.1", puertoCerrado, "prueba", "clave");
        }

        await using var anfitrion = new TunnelHost(
            Pedido(), new ServidorDePrueba.AceptaTodo(), null, Fabrica);

        var tunel = Tunel(PuertoLibre());

        var primero = Task.Run(() => anfitrion.StartAsync(tunel));
        var segundo = Task.Run(() => anfitrion.StartAsync(tunel));

        await Task.Delay(300);
        Assert.Equal(1, Volatile.Read(ref creados));

        compuerta.Set();
        var errores = await Task.WhenAll(primero, segundo);

        Assert.All(errores, error => Assert.NotNull(error));
    }

    [Fact]
    public async Task Si_la_conexion_falla_el_cliente_se_libera_y_no_queda_asignado()
    {
        var puertoCerrado = PuertoLibre();
        var clientes = new List<SshClient>();

        SshClient Fabrica()
        {
            var cliente = new SshClient("127.0.0.1", puertoCerrado, "prueba", "clave");
            clientes.Add(cliente);

            return cliente;
        }

        await using var anfitrion = new TunnelHost(
            Pedido(), new ServidorDePrueba.AceptaTodo(), null, Fabrica);

        var tunel = Tunel(PuertoLibre());

        Assert.NotNull(await anfitrion.StartAsync(tunel));
        Assert.NotNull(await anfitrion.StartAsync(tunel));

        Assert.Equal(2, clientes.Count);
        Assert.All(clientes, c => Assert.Throws<ObjectDisposedException>(() => c.Connect()));
        Assert.False(anfitrion.IsActive(tunel.Id));
    }

    [Fact]
    public async Task Bajar_un_tunel_que_no_esta_activo_no_hace_nada()
    {
        await using var anfitrion = new TunnelHost(
            Pedido(), new ServidorDePrueba.AceptaTodo(), null);

        var avisos = 0;
        anfitrion.StatusChanged += (_, _) => avisos++;

        anfitrion.Stop(Tunel(PuertoLibre()));

        Assert.Equal(0, avisos);
    }

    [PruebaDeIntegracionSsh]
    public async Task Dos_arranques_simultaneos_comparten_un_solo_cliente_conectado()
    {
        var creados = 0;

        SshClient Fabrica()
        {
            Interlocked.Increment(ref creados);

            return new SshSession(ServidorDePrueba.Pedido(), new ServidorDePrueba.AceptaTodo())
                .CreateClientForCommands(ServidorDePrueba.Credencial());
        }

        await using var anfitrion = new TunnelHost(
            ServidorDePrueba.Pedido(),
            new ServidorDePrueba.AceptaTodo(),
            ServidorDePrueba.Credencial(),
            Fabrica);

        var tunel = Tunel(PuertoLibre());

        var errores = await Task.WhenAll(
            anfitrion.StartAsync(tunel), anfitrion.StartAsync(tunel));

        Assert.All(errores, error => Assert.Null(error));
        Assert.Equal(1, creados);
        Assert.True(anfitrion.IsActive(tunel.Id));
    }
}
