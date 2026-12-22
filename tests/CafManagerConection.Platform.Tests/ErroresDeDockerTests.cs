using CafManagerConection.Platform;
using CafManagerConection.UseCases.Abstractions;

namespace CafManagerConection.Platform.Tests;

public sealed class ErroresDeDockerTests
{
    private const string SinDemonio =
        "Cannot connect to the Docker daemon at unix:///var/run/docker.sock. Is the docker daemon running?";

    private const string SinPlugin = "docker: 'compose' is not a docker command.\nSee 'docker --help'";

    [Fact]
    public void Un_cliente_que_no_llega_al_demonio_sigue_diciendo_que_el_servicio_no_esta_corriendo()
    {
        var mensaje = PlatformInventory.TraducirDocker(SinDemonio);

        Assert.StartsWith(
            "El servicio de Docker no está corriendo en el servidor.", mensaje, StringComparison.Ordinal);
    }

    [Fact]
    public void El_mensaje_de_demonio_inalcanzable_explica_la_causa_rootless_y_como_comprobarla()
    {
        var mensaje = PlatformInventory.TraducirDocker(SinDemonio);

        Assert.Contains("rootless", mensaje, StringComparison.Ordinal);
        Assert.Contains("DOCKER_HOST", mensaje, StringComparison.Ordinal);
        Assert.Contains("contexto activo", mensaje, StringComparison.Ordinal);
        Assert.Contains("/run/user/<uid>/docker.sock", mensaje, StringComparison.Ordinal);
        Assert.Contains("echo $DOCKER_HOST", mensaje, StringComparison.Ordinal);
        Assert.Contains("docker context ls", mensaje, StringComparison.Ordinal);
    }

    [Fact]
    public void El_permiso_denegado_sigue_traduciendose_como_permiso()
    {
        var mensaje = PlatformInventory.TraducirDocker(
            "permission denied while trying to connect to the Docker daemon socket");

        Assert.StartsWith("El usuario remoto no tiene permisos sobre Docker.", mensaje, StringComparison.Ordinal);
    }

    [Fact]
    public void Un_error_desconocido_se_muestra_con_el_texto_de_docker() =>
        Assert.Equal(
            "No se pudo consultar Docker: algo raro",
            PlatformInventory.TraducirDocker("algo raro\n"));

    [Fact]
    public void Un_cliente_sin_el_plugin_de_compose_se_traduce_a_que_falta_el_plugin()
    {
        var mensaje = PlatformInventory.TraducirDocker(SinPlugin);

        Assert.StartsWith(PlatformInventory.SinPluginDeCompose, mensaje, StringComparison.Ordinal);
        Assert.Contains("no tiene el plugin docker compose", mensaje, StringComparison.Ordinal);
        Assert.True(PlatformInventory.FaltaElPluginDeCompose(mensaje));
    }

    [Theory]
    [InlineData("docker: 'compose' is not a docker command.\nSee 'docker --help'")]
    [InlineData("Este servidor no tiene el plugin docker compose. Hay que instalar el plugin.")]
    public void Se_reconoce_que_falta_el_plugin_por_el_texto_de_docker_o_por_el_traducido(string error) =>
        Assert.True(PlatformInventory.FaltaElPluginDeCompose(error));

    [Theory]
    [InlineData("El comando excedió los 10 s.")]
    [InlineData("timed out")]
    [InlineData("No se pudo consultar Docker: permission denied")]
    [InlineData("docker: 'foo' is not a docker command.")]
    [InlineData("")]
    [InlineData(null)]
    public void Cualquier_otro_error_no_se_toma_por_falta_del_plugin(string? error) =>
        Assert.False(PlatformInventory.FaltaElPluginDeCompose(error));

    [Fact]
    public async Task Listar_proyectos_en_un_servidor_sin_el_plugin_devuelve_el_error_que_lo_dice()
    {
        var inventario = new PlatformInventory(new Ejecutor(exito: false, error: SinPlugin));

        var r = await inventario.GetComposeProjectsAsync([]);

        Assert.False(r.Success);
        Assert.True(PlatformInventory.FaltaElPluginDeCompose(r.Error));
    }

    [Fact]
    public async Task Listar_proyectos_con_el_tiempo_agotado_devuelve_el_error_sin_decir_que_falta_el_plugin()
    {
        var inventario = new PlatformInventory(
            new Ejecutor(exito: false, error: "El comando excedió los 10 s."));

        var r = await inventario.GetComposeProjectsAsync([]);

        Assert.False(r.Success);
        Assert.Contains("excedió los 10 s", r.Error, StringComparison.Ordinal);
        Assert.False(PlatformInventory.FaltaElPluginDeCompose(r.Error));
    }

    /// <summary>Un ejecutor que contesta siempre lo mismo.</summary>
    private sealed class Ejecutor(bool exito, string error) : IEjecutorConPrivilegios
    {
        /// <inheritdoc />
        public Task<(bool Success, string Output, string Error)> RunAsync(
            string command, int timeoutSeconds, CancellationToken ct = default) =>
            Task.FromResult((exito, string.Empty, error));

        /// <inheritdoc />
        public Task<(bool Success, string Output, string Error)> RunWithSudoAsync(
            string command, int timeoutSeconds, CancellationToken ct = default) =>
            RunAsync(command, timeoutSeconds, ct);
    }
}
