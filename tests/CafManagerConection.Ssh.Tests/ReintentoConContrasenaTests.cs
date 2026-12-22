using CafManagerConection.Domain.Connections;
using CafManagerConection.Domain.Credentials;
using CafManagerConection.Domain.Sessions;
using Renci.SshNet.Common;

namespace CafManagerConection.Ssh.Tests;

public sealed class ReintentoConContrasenaTests
{
    private static readonly SshAuthenticationException FalloDeAutenticacion =
        new("No suitable authentication method found to complete authentication (password).");

    [Fact]
    public void Se_reintenta_cuando_el_servidor_nunca_pidio_nada() =>
        Assert.True(SshSession.HayQueReintentarConContraseña(
            FalloDeAutenticacion,
            preguntoPorTeclado: false,
            haySecretoGuardado: false,
            hayQuienPregunte: true));

    [Fact]
    public void No_se_reintenta_si_el_servidor_ya_habia_preguntado() =>
        Assert.False(SshSession.HayQueReintentarConContraseña(
            FalloDeAutenticacion,
            preguntoPorTeclado: true,
            haySecretoGuardado: false,
            hayQuienPregunte: true));

    [Fact]
    public void No_se_reintenta_si_habia_una_contrasena_guardada() =>
        Assert.False(SshSession.HayQueReintentarConContraseña(
            FalloDeAutenticacion,
            preguntoPorTeclado: false,
            haySecretoGuardado: true,
            hayQuienPregunte: true));

    [Fact]
    public void No_se_reintenta_si_no_hay_quien_pregunte() =>
        Assert.False(SshSession.HayQueReintentarConContraseña(
            FalloDeAutenticacion,
            preguntoPorTeclado: false,
            haySecretoGuardado: false,
            hayQuienPregunte: false));

    [Theory]
    [MemberData(nameof(FallosQueNoSonDeAutenticacion))]
    public void No_se_reintenta_ante_un_fallo_que_no_es_de_autenticacion(Exception fallo) =>
        Assert.False(SshSession.HayQueReintentarConContraseña(
            fallo,
            preguntoPorTeclado: false,
            haySecretoGuardado: false,
            hayQuienPregunte: true));

    public static TheoryData<Exception> FallosQueNoSonDeAutenticacion() =>
    [
        new SshConnectionException("El servidor cortó la conexión."),
        new SshOperationTimeoutException("Se agotó el tiempo de espera."),
        new System.Net.Sockets.SocketException(10061),
    ];

    [Fact]
    public async Task Un_fallo_de_red_no_pide_ninguna_contrasena()
    {
        var prompt = new PromptQueCuenta();

        var pedido = new SshSessionRequest(
            ConnectionId: Guid.NewGuid(),
            Host: "127.0.0.1",
            Port: 4,
            UserName: "testuser",
            AuthMethod: SshAuthMethod.Password,
            PrivateKeyPath: null,
            KnownHostFingerprint: null,
            KeepAliveSeconds: 0,
            InitialColumns: 80,
            InitialRows: 24,
            TimeoutSeconds: 2);

        await using var sesion = new SshSession(pedido, new SiempreAcepta(), null, prompt);

        await sesion.ConnectAsync(new StoredCredential("testuser", null, null));

        Assert.Equal(SessionState.Error, sesion.State);
        Assert.Equal(0, prompt.Veces);
    }

    private static SshSession SesionConPrompt(IInteractivePasswordPrompt prompt) =>
        new(
            new SshSessionRequest(
                ConnectionId: Guid.NewGuid(),
                Host: "192.0.2.10",
                Port: 22,
                UserName: "prueba",
                AuthMethod: SshAuthMethod.Password,
                PrivateKeyPath: null,
                KnownHostFingerprint: null,
                KeepAliveSeconds: 0,
                InitialColumns: 80,
                InitialRows: 24,
                TimeoutSeconds: 2),
            new SiempreAcepta(),
            null,
            prompt);

    [Fact]
    public async Task La_primera_vuelta_pide_el_intento_uno_sin_aviso()
    {
        var prompt = new PromptGuionado("uno");
        await using var sesion = SesionConPrompt(prompt);

        var seguir = await sesion.PedirContraseñaDeReintentoAsync(null, CancellationToken.None);

        Assert.True(seguir);
        var pedido = Assert.Single(prompt.Pedidos);
        Assert.Equal(1, pedido.Intento);
        Assert.Null(pedido.ErrorPrevio);
    }

    [Fact]
    public async Task La_segunda_vuelta_pide_el_intento_dos_con_el_aviso_de_contrasena_incorrecta()
    {
        var prompt = new PromptGuionado("uno", "dos");
        await using var sesion = SesionConPrompt(prompt);

        await sesion.PedirContraseñaDeReintentoAsync(null, CancellationToken.None);
        var seguir = await sesion.PedirContraseñaDeReintentoAsync(null, CancellationToken.None);

        Assert.True(seguir);
        Assert.Equal(2, prompt.Pedidos.Count);
        Assert.Equal(2, prompt.Pedidos[1].Intento);
        Assert.Equal(SshSession.AvisoDeContraseñaIncorrecta, prompt.Pedidos[1].ErrorPrevio);
        Assert.Equal("Contraseña incorrecta.", SshSession.AvisoDeContraseñaIncorrecta);
    }

    [Fact]
    public async Task Al_alcanzar_el_maximo_termina_en_contrasenas_agotadas_sin_volver_a_preguntar()
    {
        var prompt = new PromptGuionado("uno", "dos", "tres", "cuatro");
        await using var sesion = SesionConPrompt(prompt);

        for (var vuelta = 0; vuelta < 3; vuelta++)
        {
            Assert.True(
                await sesion.PedirContraseñaDeReintentoAsync(null, CancellationToken.None));
        }

        var cuarta = await sesion.PedirContraseñaDeReintentoAsync(null, CancellationToken.None);

        Assert.False(cuarta);
        Assert.Equal(3, prompt.Pedidos.Count);
        Assert.Equal(SessionState.Error, sesion.State);
        Assert.Equal(SessionFailureReason.AuthenticationRejected, sesion.Failure?.Reason);
        Assert.Contains("3", sesion.Failure?.UserMessage);
    }

    [Fact]
    public async Task Tras_agotarse_la_cuenta_vuelve_a_cero()
    {
        var prompt = new PromptGuionado("uno", "dos", "tres", "cuatro");
        await using var sesion = SesionConPrompt(prompt);

        for (var vuelta = 0; vuelta < 4; vuelta++)
        {
            await sesion.PedirContraseñaDeReintentoAsync(null, CancellationToken.None);
        }

        var otra = await sesion.PedirContraseñaDeReintentoAsync(null, CancellationToken.None);

        Assert.True(otra);
        Assert.Equal(4, prompt.Pedidos.Count);
        Assert.Equal(1, prompt.Pedidos[3].Intento);
        Assert.Null(prompt.Pedidos[3].ErrorPrevio);
    }

    [Fact]
    public async Task Cancelar_el_pedido_desconecta_y_no_gasta_un_intento()
    {
        var prompt = new PromptGuionado(null, "dos");
        await using var sesion = SesionConPrompt(prompt);

        var seguir = await sesion.PedirContraseñaDeReintentoAsync(null, CancellationToken.None);

        Assert.False(seguir);
        Assert.Equal(SessionState.Disconnected, sesion.State);

        await sesion.PedirContraseñaDeReintentoAsync(null, CancellationToken.None);

        Assert.Equal(1, prompt.Pedidos[1].Intento);
        Assert.Null(prompt.Pedidos[1].ErrorPrevio);
    }

    private sealed class PromptGuionado(params string?[] respuestas) : IInteractivePasswordPrompt
    {
        private readonly Queue<string?> _respuestas = new(respuestas);

        public List<(int Intento, string? ErrorPrevio)> Pedidos { get; } = [];

        public Task<string?> PedirAsync(
            string userName, string host, int intento, string? errorPrevio, CancellationToken ct)
        {
            Pedidos.Add((intento, errorPrevio));
            return Task.FromResult(_respuestas.Dequeue());
        }
    }

    private sealed class PromptQueCuenta : IInteractivePasswordPrompt
    {
        public int Veces { get; private set; }

        public Task<string?> PedirAsync(
            string userName, string host, int intento, string? errorPrevio, CancellationToken ct)
        {
            Veces++;
            return Task.FromResult<string?>("lo-que-sea");
        }
    }

    private sealed class SiempreAcepta : IHostKeyVerifier
    {
        public HostKeyDecision Verify(
            Guid connectionId, string host, string fingerprint, string? known) =>
            HostKeyDecision.Accept;
    }
}
