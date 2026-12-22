using CafManagerConection.Domain.Connections;
using CafManagerConection.Domain.Credentials;

namespace CafManagerConection.Ssh.Tests;

public sealed class EjecutorDeComandosSinLanzarTests
{
    private static SshSessionRequest PedidoSinServidor() => new(
        ConnectionId: Guid.NewGuid(),
        Host: "127.0.0.1",
        Port: 4,
        UserName: "prueba",
        AuthMethod: SshAuthMethod.Password,
        PrivateKeyPath: null,
        KnownHostFingerprint: null,
        KeepAliveSeconds: 0,
        InitialColumns: 80,
        InitialRows: 24,
        TimeoutSeconds: 2);

    private static SshCommandRunner Ejecutor() => new(
        PedidoSinServidor(),
        new ServidorDePrueba.AceptaTodo(),
        new StoredCredential("prueba", null, "no-importa"));

    [Fact]
    public async Task Ejecutar_tras_cerrar_devuelve_sesion_cerrada_y_no_lanza()
    {
        var ejecutor = Ejecutor();
        await ejecutor.DisposeAsync();

        var resultado = await ejecutor.RunAsync("echo hola", 5);

        Assert.Equal(-1, resultado.ExitCode);
        Assert.Equal(SshCommandRunner.TextoDeSesionCerrada, resultado.Error);
    }

    [Fact]
    public async Task Conectar_tras_cerrar_devuelve_falso_y_deja_el_motivo()
    {
        var ejecutor = Ejecutor();
        await ejecutor.DisposeAsync();

        var conectado = await ejecutor.ConnectAsync();

        Assert.False(conectado);
        Assert.IsType<ObjectDisposedException>(ejecutor.LastError);
    }

    [Fact]
    public async Task Cerrar_dos_veces_no_lanza()
    {
        var ejecutor = Ejecutor();

        await ejecutor.DisposeAsync();
        await ejecutor.DisposeAsync();

        var resultado = await ejecutor.RunAsync("echo hola", 5);

        Assert.Equal(SshCommandRunner.TextoDeSesionCerrada, resultado.Error);
    }

    [Fact]
    public async Task Ejecutar_con_el_token_cancelado_devuelve_cancelado_y_no_lanza()
    {
        await using var ejecutor = Ejecutor();
        using var cancelado = new CancellationTokenSource();
        await cancelado.CancelAsync();

        var resultado = await ejecutor.RunAsync("echo hola", 5, cancelado.Token);

        Assert.Equal(-1, resultado.ExitCode);
        Assert.Equal(SshCommandRunner.TextoDeCancelado, resultado.Error);
        Assert.DoesNotContain("excedió", resultado.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Conectar_con_el_token_cancelado_devuelve_falso_y_no_lanza()
    {
        await using var ejecutor = Ejecutor();
        using var cancelado = new CancellationTokenSource();
        await cancelado.CancelAsync();

        var conectado = await ejecutor.ConnectAsync(cancelado.Token);

        Assert.False(conectado);
        Assert.IsAssignableFrom<OperationCanceledException>(ejecutor.LastError);
    }

    [Fact]
    public async Task Ejecutar_con_escalada_y_el_token_cancelado_devuelve_cancelado()
    {
        await using var ejecutor = Ejecutor();
        using var cancelado = new CancellationTokenSource();
        await cancelado.CancelAsync();

        var resultado = await ejecutor.RunWithSudoFallbackAsync("echo hola", 5, cancelado.Token);

        Assert.Equal(SshCommandRunner.TextoDeCancelado, resultado.Error);
    }

    [Fact]
    public async Task Sin_servidor_y_sin_cancelar_se_informa_que_no_hay_conexion()
    {
        await using var ejecutor = Ejecutor();

        var resultado = await ejecutor.RunAsync("echo hola", 5);

        Assert.Equal(-1, resultado.ExitCode);
        Assert.Equal("No hay conexión con el servidor.", resultado.Error);
    }

    [Fact]
    public void El_corte_por_cancelacion_del_llamador_no_se_confunde_con_el_tiempo_agotado()
    {
        using var cancelado = new CancellationTokenSource();
        cancelado.Cancel();

        var delLlamador = SshCommandRunner.ResultadoDeCorte(cancelado.Token, 7);
        var delLimite = SshCommandRunner.ResultadoDeCorte(CancellationToken.None, 7);

        Assert.Equal(SshCommandRunner.TextoDeCancelado, delLlamador.Error);
        Assert.Equal("El comando excedió los 7 segundos.", delLimite.Error);
    }

    [Fact]
    public async Task Cerrar_mientras_otras_llamadas_esperan_no_hace_lanzar_a_ninguna()
    {
        var ejecutor = Ejecutor();

        var llamadas = Enumerable.Range(0, 8)
            .Select(_ => ejecutor.RunAsync("echo hola", 5))
            .ToList();

        var cierre = ejecutor.DisposeAsync().AsTask();

        var resultados = await Task.WhenAll(llamadas);
        await cierre;

        Assert.All(resultados, r => Assert.Equal(-1, r.ExitCode));
        Assert.All(
            resultados,
            r => Assert.Contains(
                r.Error,
                new[] { "No hay conexión con el servidor.", SshCommandRunner.TextoDeSesionCerrada }));
    }
}
