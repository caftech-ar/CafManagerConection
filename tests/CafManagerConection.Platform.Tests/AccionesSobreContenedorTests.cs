using CafManagerConection.Platform;
using CafManagerConection.UseCases.Abstractions;

namespace CafManagerConection.Platform.Tests;

public sealed class AccionesSobreContenedorTests
{
    /// <summary>Un ejecutor que contesta siempre lo mismo y anota el tiempo límite de cada llamada.</summary>
    private sealed class RunnerFalso(bool exito = true, string salida = "", string error = "")
        : IEjecutorConPrivilegios
    {
        public List<(string Comando, int Tiempo)> Llamadas { get; } = [];

        /// <inheritdoc />
        public Task<(bool Success, string Output, string Error)> RunAsync(
            string command, int timeoutSeconds, CancellationToken ct = default)
        {
            Llamadas.Add((command, timeoutSeconds));
            return Task.FromResult((exito, salida, error));
        }

        /// <inheritdoc />
        public Task<(bool Success, string Output, string Error)> RunWithSudoAsync(
            string command, int timeoutSeconds, CancellationToken ct = default)
        {
            Llamadas.Add((command, timeoutSeconds));
            return Task.FromResult((exito, salida, error));
        }
    }

    /// <summary>Iniciar, detener y reiniciar esperan al menos 60 segundos aunque el límite de las lecturas sea de 10.</summary>
    [Theory]
    [InlineData(AccionDeContenedor.Iniciar, "docker start miapp-web-1")]
    [InlineData(AccionDeContenedor.Detener, "docker stop miapp-web-1")]
    [InlineData(AccionDeContenedor.Reiniciar, "docker restart miapp-web-1")]
    public async Task Las_acciones_esperan_al_menos_sesenta_segundos(AccionDeContenedor accion, string comando)
    {
        var runner = new RunnerFalso();
        var control = new ControlDeDocker(runner, timeoutSeconds: 10);

        var r = await control.EjecutarAsync(accion, "miapp-web-1");

        Assert.True(r.Success);

        var llamada = Assert.Single(runner.Llamadas);
        Assert.Equal(comando, llamada.Comando);
        Assert.Equal(60, llamada.Tiempo);
    }

    /// <summary>Un límite de lectura mayor que 60 segundos se respeta.</summary>
    [Fact]
    public async Task Un_limite_mayor_que_sesenta_segundos_se_respeta()
    {
        var runner = new RunnerFalso();
        var control = new ControlDeDocker(runner, timeoutSeconds: 120);

        await control.EjecutarAsync(AccionDeContenedor.Reiniciar, "miapp-web-1");

        Assert.Equal(120, Assert.Single(runner.Llamadas).Tiempo);
    }

    /// <summary>El tiempo agotado dice que la acción pudo haber terminado igual en el servidor.</summary>
    [Theory]
    [InlineData("El comando excedió los 60 segundos.")]
    [InlineData("Operation has timed out.")]
    public async Task Un_tiempo_agotado_aclara_que_la_accion_pudo_haber_terminado(string error)
    {
        var runner = new RunnerFalso(exito: false, error: error);
        var control = new ControlDeDocker(runner);

        var r = await control.EjecutarAsync(AccionDeContenedor.Reiniciar, "miapp-web-1");

        Assert.False(r.Success);
        Assert.StartsWith(error, r.Error, StringComparison.Ordinal);
        Assert.Contains("pudo haber terminado igual", r.Error, StringComparison.Ordinal);
    }

    /// <summary>Un permiso denegado se informa tal cual, sin decir que la acción pudo haber terminado.</summary>
    [Fact]
    public async Task Un_permiso_denegado_no_dice_que_la_accion_pudo_haber_terminado()
    {
        const string denegado = "permission denied while trying to connect to the Docker daemon socket";

        var runner = new RunnerFalso(exito: false, error: denegado);
        var control = new ControlDeDocker(runner);

        var r = await control.EjecutarAsync(AccionDeContenedor.Detener, "miapp-web-1");

        Assert.Equal(denegado, r.Error);
    }

    /// <summary>Un contenedor que no existe se informa tal cual.</summary>
    [Fact]
    public async Task Un_contenedor_inexistente_se_informa_tal_cual()
    {
        const string noExiste = "Error response from daemon: No such container: miapp-web-1";

        var runner = new RunnerFalso(exito: false, error: noExiste);
        var control = new ControlDeDocker(runner);

        var r = await control.EjecutarAsync(AccionDeContenedor.Iniciar, "miapp-web-1");

        Assert.Equal(noExiste, r.Error);
    }

    /// <summary>Un nombre raro no se envía y no consume ningún intento.</summary>
    [Fact]
    public async Task Un_nombre_raro_no_llega_al_ejecutor()
    {
        var runner = new RunnerFalso();
        var control = new ControlDeDocker(runner);

        var r = await control.EjecutarAsync(AccionDeContenedor.Reiniciar, "miapp; reboot");

        Assert.False(r.Success);
        Assert.Empty(runner.Llamadas);
    }
}
