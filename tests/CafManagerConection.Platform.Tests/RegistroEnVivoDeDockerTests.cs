using CafManagerConection.Platform;
using CafManagerConection.UseCases.Abstractions;

namespace CafManagerConection.Platform.Tests;

public sealed class RegistroEnVivoDeDockerTests
{
    private const string Denegacion =
        "permission denied while trying to connect to the Docker daemon socket at unix:///var/run/docker.sock: "
        + "dial unix /var/run/docker.sock: connect: permission denied";

    private static readonly DestinoDeCompose Destino = new(
        "miapp", ["/srv/miapp/compose.yaml"], "/srv/miapp");

    /// <summary>Un ejecutor con canal de seguimiento que anota lo que se le pide y deja que la prueba emita líneas y cierre el canal.</summary>
    private sealed class EjecutorFalso(bool exito = true, string salida = "", string error = "")
        : IEjecutorConPrivilegios, ISeguidorDeRegistro
    {
        public List<(string Comando, int Tiempo)> Lecturas { get; } = [];

        public List<string> Seguimientos { get; } = [];

        public Action<string> Emitir { get; private set; } = _ => { };

        public Action<string?> Cerrar { get; private set; } = _ => { };

        /// <inheritdoc />
        public Task<(bool Success, string Output, string Error)> RunAsync(
            string command, int timeoutSeconds, CancellationToken ct = default)
        {
            Lecturas.Add((command, timeoutSeconds));
            return Task.FromResult((exito, salida, error));
        }

        /// <inheritdoc />
        public Task<(bool Success, string Output, string Error)> RunWithSudoAsync(
            string command, int timeoutSeconds, CancellationToken ct = default) =>
            RunAsync(command, timeoutSeconds, ct);

        /// <inheritdoc />
        public Task<IAsyncDisposable> SeguirAsync(
            string command, Action<string> onLinea, Action<string?> onCerrado, CancellationToken ct = default)
        {
            Seguimientos.Add(command);
            Emitir = onLinea;
            Cerrar = onCerrado;

            return Task.FromResult<IAsyncDisposable>(new CanalFalso());
        }
    }

    private sealed class CanalFalso : IAsyncDisposable
    {
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    [Fact]
    public async Task Seguir_un_contenedor_envia_el_comando_con_sonda_y_las_opciones()
    {
        var ejecutor = new EjecutorFalso();
        var control = new ControlDeDocker(ejecutor);

        await using var canal = await control.SeguirRegistroAsync(
            "miapp-web-1", _ => { }, _ => { }, opciones: new OpcionesDeRegistro(500, "10m"));

        var comando = Assert.Single(ejecutor.Seguimientos);
        Assert.Contains("docker ps -q", comando, StringComparison.Ordinal);
        Assert.Contains("exec $s docker logs -f --tail 500 --since 10m", comando, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Seguir_el_stack_abre_un_unico_canal_con_las_ultimas_doscientas_lineas()
    {
        var ejecutor = new EjecutorFalso();
        var control = new ControlDeDocker(ejecutor);

        await using var canal = await control.SeguirRegistroDelStackAsync(Destino, _ => { }, _ => { });

        var comando = Assert.Single(ejecutor.Seguimientos);
        Assert.Contains(" logs -f --tail 200", comando, StringComparison.Ordinal);
        Assert.Empty(ejecutor.Lecturas);
    }

    [Fact]
    public async Task Seguir_un_servicio_del_stack_pide_solo_ese_servicio()
    {
        var ejecutor = new EjecutorFalso();
        var control = new ControlDeDocker(ejecutor);

        await using var canal = await control.SeguirRegistroDelStackAsync(
            Destino, _ => { }, _ => { }, opciones: new OpcionesDeRegistro(Servicio: "api"));

        var comando = Assert.Single(ejecutor.Seguimientos);
        Assert.Contains(" logs -f --tail 200 '\\''api'\\''", comando, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Un_rechazo_de_permiso_durante_el_seguimiento_se_dice_como_tal_y_no_llega_al_registro()
    {
        var ejecutor = new EjecutorFalso();
        var control = new ControlDeDocker(ejecutor);
        var lineas = new List<string>();
        string? motivo = null;

        await using var canal = await control.SeguirRegistroAsync(
            "miapp-web-1", lineas.Add, m => motivo = m);

        ejecutor.Emitir(Denegacion);
        ejecutor.Cerrar("dejó de llegar el registro");

        Assert.Empty(lineas);
        Assert.NotNull(motivo);
        Assert.Contains(ComandosDeRegistro.DockerNecesitaSudo, motivo, StringComparison.Ordinal);
        Assert.DoesNotContain("dejó de llegar", motivo, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Un_cierre_que_no_es_de_permiso_conserva_su_motivo_y_las_lineas_llegan_una_vez()
    {
        var ejecutor = new EjecutorFalso();
        var control = new ControlDeDocker(ejecutor);
        var lineas = new List<string>();
        string? motivo = null;

        await using var canal = await control.SeguirRegistroAsync(
            "miapp-web-1", lineas.Add, m => motivo = m);

        ejecutor.Emitir("info: escuchando en 192.0.2.4:8080");
        ejecutor.Cerrar("Error response from daemon: No such container: miapp-web-1");

        Assert.Equal(["info: escuchando en 192.0.2.4:8080"], lineas);
        Assert.Equal("Error response from daemon: No such container: miapp-web-1", motivo);
    }

    [Fact]
    public async Task Seguir_sin_canal_de_registro_falla_con_un_motivo()
    {
        var control = new ControlDeDocker(new SinCanal());

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            control.SeguirRegistroAsync("miapp-web-1", _ => { }, _ => { }));
    }

    [Fact]
    public async Task Seguir_con_opciones_invalidas_no_abre_ningun_canal()
    {
        var ejecutor = new EjecutorFalso();
        var control = new ControlDeDocker(ejecutor);

        await Assert.ThrowsAsync<ArgumentException>(() => control.SeguirRegistroAsync(
            "miapp-web-1", _ => { }, _ => { }, opciones: new OpcionesDeRegistro(Desde: "7d")));

        Assert.Empty(ejecutor.Seguimientos);
    }

    [Fact]
    public async Task Leer_el_registro_de_un_contenedor_espera_al_menos_sesenta_segundos()
    {
        var ejecutor = new EjecutorFalso(salida: "info: listo");
        var control = new ControlDeDocker(ejecutor, timeoutSeconds: 10);

        var r = await control.LeerRegistroDeContenedorAsync("miapp-web-1", new OpcionesDeRegistro());

        Assert.True(r.Success);
        Assert.Equal("info: listo", r.Value);

        var lectura = Assert.Single(ejecutor.Lecturas);
        Assert.Equal("docker logs --tail 200 'miapp-web-1' 2>&1", lectura.Comando);
        Assert.Equal(60, lectura.Tiempo);
    }

    [Fact]
    public async Task Leer_el_registro_del_stack_con_servicio_y_ventana_los_lleva_al_comando()
    {
        var ejecutor = new EjecutorFalso(salida: "api-1  | info: listo");
        var control = new ControlDeDocker(ejecutor);

        var r = await control.LeerRegistroDelStackAsync(
            Destino, new OpcionesDeRegistro(100, "1h", ConHora: true, Servicio: "api"));

        Assert.True(r.Success);
        Assert.EndsWith(" logs --tail 100 --since 1h -t 'api' 2>&1", Assert.Single(ejecutor.Lecturas).Comando, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Leer_con_el_permiso_rechazado_dice_que_docker_necesita_sudo()
    {
        var ejecutor = new EjecutorFalso(exito: false, salida: Denegacion);
        var control = new ControlDeDocker(ejecutor);

        var r = await control.LeerRegistroDeContenedorAsync("miapp-web-1", new OpcionesDeRegistro());

        Assert.False(r.Success);
        Assert.Contains(ComandosDeRegistro.DockerNecesitaSudo, r.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Leer_con_otro_fallo_conserva_el_error_de_docker()
    {
        var ejecutor = new EjecutorFalso(
            exito: false, salida: string.Empty, error: "Error response from daemon: No such container: miapp-web-1");

        var control = new ControlDeDocker(ejecutor);

        var r = await control.LeerRegistroDeContenedorAsync("miapp-web-1", new OpcionesDeRegistro());

        Assert.False(r.Success);
        Assert.Contains("No such container", r.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Leer_con_opciones_invalidas_no_envia_nada()
    {
        var ejecutor = new EjecutorFalso();
        var control = new ControlDeDocker(ejecutor);

        var r = await control.LeerRegistroDeContenedorAsync(
            "miapp-web-1", new OpcionesDeRegistro(Lineas: 0));

        Assert.False(r.Success);
        Assert.Empty(ejecutor.Lecturas);
    }

    [Fact]
    public async Task La_ficha_marca_el_registro_sin_permiso_y_no_lo_muestra_como_lineas()
    {
        var detalle = DetalleDeContenedor.Interpretar(
            "miapp-web-1", $"cmc:resumen\n/miapp-web-1|nginx|running|0|2026-08-23T11:04:18Z|no|/|nginx\ncmc:registro\n{Denegacion}");

        Assert.True(detalle.RegistroSinPermiso);
        Assert.True(detalle.RegistroLeido);
    }

    [Fact]
    public void Un_registro_con_lineas_no_es_un_registro_sin_permiso()
    {
        var detalle = DetalleDeContenedor.Interpretar(
            "miapp-web-1", "cmc:registro\ninfo: escuchando en 192.0.2.4:8080");

        Assert.False(detalle.RegistroSinPermiso);
    }

    /// <summary>Un ejecutor sin canal de seguimiento.</summary>
    private sealed class SinCanal : IEjecutorConPrivilegios
    {
        /// <inheritdoc />
        public Task<(bool Success, string Output, string Error)> RunAsync(
            string command, int timeoutSeconds, CancellationToken ct = default) =>
            Task.FromResult((true, string.Empty, string.Empty));

        /// <inheritdoc />
        public Task<(bool Success, string Output, string Error)> RunWithSudoAsync(
            string command, int timeoutSeconds, CancellationToken ct = default) =>
            RunAsync(command, timeoutSeconds, ct);
    }
}
