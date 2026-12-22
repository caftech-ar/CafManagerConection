using CafManagerConection.Platform;
using CafManagerConection.UseCases.Abstractions;

namespace CafManagerConection.Platform.Tests;

public sealed class ComposePorServicioTests
{
    private static readonly DestinoDeCompose Simple = new(
        "miapp", ["/srv/miapp/compose.yaml"], "/srv/miapp");

    /// <summary>Un ejecutor que contesta siempre lo mismo y anota cada llamada y la condición de escalada que recibió.</summary>
    private sealed class RunnerFalso(bool exito = true, string salida = "", string error = "")
        : IEjecutorConPrivilegios
    {
        public Func<string, bool>? EscalarSi { get; private set; }

        public List<string> Comandos { get; } = [];

        /// <inheritdoc />
        public Task<(bool Success, string Output, string Error)> EjecutarEnVivoAsync(
            string command,
            int timeoutSeconds,
            Action<string> alRecibir,
            Func<string, bool>? escalarSi = null,
            CancellationToken ct = default)
        {
            EscalarSi = escalarSi;

            return RunWithSudoAsync(command, timeoutSeconds, ct);
        }

        /// <inheritdoc />
        public Task<(bool Success, string Output, string Error)> RunAsync(
            string command, int timeoutSeconds, CancellationToken ct = default)
        {
            Comandos.Add(command);
            return Task.FromResult((exito, salida, error));
        }

        /// <inheritdoc />
        public Task<(bool Success, string Output, string Error)> RunWithSudoAsync(
            string command, int timeoutSeconds, CancellationToken ct = default)
        {
            Comandos.Add(command);
            return Task.FromResult((exito, salida, error));
        }
    }

    /// <summary>El pull y el up van sobre el servicio, con el nombre entre comillas y el up sin dependencias.</summary>
    [Fact]
    public void Con_servicio_el_pull_y_el_up_actuan_solo_sobre_ese_servicio()
    {
        var guion = ComandosDeCompose.Armar(AccionDeCompose.PullYUp, Simple, "web");

        Assert.Contains(
            "-f '/srv/miapp/compose.yaml' pull 'web' 2>&1", guion, StringComparison.Ordinal);
        Assert.Contains(
            "-f '/srv/miapp/compose.yaml' up -d --no-deps 'web' 2>&1", guion, StringComparison.Ordinal);
    }

    /// <summary>El pull va antes y el up depende de él: si el pull falla, el up no corre.</summary>
    [Fact]
    public void Con_servicio_el_up_sigue_dependiendo_del_pull()
    {
        var guion = ComandosDeCompose.Armar(AccionDeCompose.PullYUp, Simple, "web");

        var pull = guion.IndexOf(" pull 'web' 2>&1", StringComparison.Ordinal);
        var up = guion.IndexOf(" up -d --no-deps 'web' 2>&1", StringComparison.Ordinal);

        Assert.True(pull > 0 && up > pull, guion);
        Assert.Contains("&&", guion[pull..up], StringComparison.Ordinal);
        Assert.DoesNotContain(";", guion[pull..up], StringComparison.Ordinal);
    }

    /// <summary>El anuncio de cada paso lleva el servicio.</summary>
    [Fact]
    public void El_anuncio_de_cada_paso_lleva_el_servicio()
    {
        var guion = ComandosDeCompose.Armar(AccionDeCompose.PullYUp, Simple, "web");

        Assert.Contains("echo '$ docker compose pull web'", guion, StringComparison.Ordinal);
        Assert.Contains("echo '$ docker compose up -d --no-deps web'", guion, StringComparison.Ordinal);
    }

    /// <summary>Sin servicio el guion es el de siempre, sin <c>--no-deps</c>.</summary>
    [Theory]
    [InlineData(AccionDeCompose.Pull)]
    [InlineData(AccionDeCompose.Up)]
    [InlineData(AccionDeCompose.PullYUp)]
    [InlineData(AccionDeCompose.Stop)]
    [InlineData(AccionDeCompose.Start)]
    [InlineData(AccionDeCompose.Restart)]
    public void Sin_servicio_el_guion_no_cambia(AccionDeCompose accion)
    {
        var guion = ComandosDeCompose.Armar(accion, Simple, null);

        Assert.Equal(ComandosDeCompose.Armar(accion, Simple), guion);
        Assert.DoesNotContain("--no-deps", guion, StringComparison.Ordinal);
    }

    /// <summary>El guion con servicio conserva la comprobación previa de directorio y archivos.</summary>
    [Fact]
    public void Con_servicio_el_guion_conserva_la_comprobacion_previa()
    {
        var guion = ComandosDeCompose.Armar(AccionDeCompose.PullYUp, Simple, "web");

        Assert.StartsWith(
            "for f in '/srv/miapp' '/srv/miapp/compose.yaml'; do", guion, StringComparison.Ordinal);
    }

    /// <summary>Un nombre que no cumple el patrón se rechaza antes de armar nada.</summary>
    [Theory]
    [InlineData("web; reboot")]
    [InlineData("web$(id)")]
    [InlineData("-v")]
    [InlineData("a b")]
    [InlineData("_web")]
    [InlineData("")]
    public void Un_nombre_de_servicio_invalido_se_rechaza_antes_de_armar(string servicio)
    {
        Assert.NotNull(ComandosDeCompose.ValidarServicio(servicio));
        Assert.NotNull(ComandosDeCompose.Validar(Simple, servicio));
        Assert.Throws<ArgumentException>(
            () => ComandosDeCompose.Armar(AccionDeCompose.PullYUp, Simple, servicio));
    }

    /// <summary>Los nombres de servicio habituales de compose son válidos.</summary>
    [Theory]
    [InlineData("web")]
    [InlineData("db-primary")]
    [InlineData("cache_1")]
    [InlineData("api.v2")]
    public void Un_nombre_de_servicio_habitual_es_valido(string servicio)
    {
        Assert.Null(ComandosDeCompose.ValidarServicio(servicio));
        Assert.Null(ComandosDeCompose.Validar(Simple, servicio));
    }

    /// <summary>Sin servicio no hay nada que validar.</summary>
    [Fact]
    public void Sin_servicio_no_hay_nada_que_validar()
    {
        Assert.Null(ComandosDeCompose.ValidarServicio(null));
        Assert.Null(ComandosDeCompose.Validar(Simple, null));
    }

    /// <summary>Un destino inválido gana sobre un servicio válido.</summary>
    [Fact]
    public void Un_destino_invalido_se_informa_aunque_el_servicio_sea_valido() =>
        Assert.NotNull(ComandosDeCompose.Validar(new DestinoDeCompose("miapp", [], null), "web"));

    /// <summary>El nombre de la acción sobre un servicio lleva el servicio.</summary>
    [Fact]
    public void El_nombre_de_la_accion_lleva_el_servicio()
    {
        Assert.Equal("pull + up -d web", ComandosDeCompose.Verbo(AccionDeCompose.PullYUp, "web"));
        Assert.Equal("pull", ComandosDeCompose.Verbo(AccionDeCompose.Pull, null));
        Assert.Equal("pull + up -d", ComandosDeCompose.Verbo(AccionDeCompose.PullYUp));
    }

    /// <summary>Los pasos con servicio se reconocen en la salida por su anuncio con el servicio.</summary>
    [Fact]
    public void Los_pasos_con_servicio_se_reconocen_en_la_salida()
    {
        const string soloElPull = "$ docker compose pull web\n web Pulled\n";
        const string losDos = soloElPull + "\n$ docker compose up -d --no-deps web\n web Started\n";

        Assert.Equal(0, ComandosDeCompose.PasosQueEmpezaron(AccionDeCompose.PullYUp, string.Empty, "web"));
        Assert.Equal(1, ComandosDeCompose.PasosQueEmpezaron(AccionDeCompose.PullYUp, soloElPull, "web"));
        Assert.Equal(2, ComandosDeCompose.PasosQueEmpezaron(AccionDeCompose.PullYUp, losDos, "web"));
    }

    /// <summary>El anuncio del proyecto entero no cuenta como paso de un servicio, ni al revés.</summary>
    [Fact]
    public void El_anuncio_del_proyecto_entero_no_cuenta_como_paso_de_un_servicio()
    {
        const string delProyecto = "$ docker compose pull\n";
        const string delServicio = "$ docker compose pull web\n";

        Assert.Equal(0, ComandosDeCompose.PasosQueEmpezaron(AccionDeCompose.Pull, delProyecto, "web"));
        Assert.Equal(0, ComandosDeCompose.PasosQueEmpezaron(AccionDeCompose.Pull, delServicio));
        Assert.Equal(1, ComandosDeCompose.PasosQueEmpezaron(AccionDeCompose.Pull, delServicio, "web"));
    }

    /// <summary>Con éxito todos los pasos del servicio quedan listos.</summary>
    [Fact]
    public void Con_exito_los_pasos_del_servicio_quedan_listos()
    {
        var r = ComandosDeCompose.Interpretar(
            AccionDeCompose.PullYUp,
            true,
            "$ docker compose pull web\n\n$ docker compose up -d --no-deps web\n web Started\n",
            string.Empty,
            "web");

        Assert.True(r.Exito);
        Assert.Equal("pull: listo · up -d: listo", r.Pasos);
    }

    /// <summary>Si falla el pull del servicio, el up figura como no ejecutado y no como ausente.</summary>
    [Fact]
    public void Si_falla_el_pull_del_servicio_el_up_figura_como_no_ejecutado()
    {
        var r = ComandosDeCompose.Interpretar(
            AccionDeCompose.PullYUp, false, "$ docker compose pull web\n web Error\n", "manifest unknown", "web");

        Assert.Equal(DesenlaceDeCompose.Fallo, r.Desenlace);
        Assert.Equal("pull: falló · up -d: no se ejecutó", r.Pasos);
    }

    /// <summary>ControlDeDocker ejecuta el guion con el servicio y le entrega al ejecutor la condición con el anuncio del servicio.</summary>
    [Fact]
    public async Task El_control_ejecuta_el_guion_del_servicio_y_escala_segun_su_anuncio()
    {
        var runner = new RunnerFalso(salida: "$ docker compose pull web\n$ docker compose up -d --no-deps web");
        var control = new ControlDeDocker(runner);

        var r = await control.EjecutarComposeAsync(
            AccionDeCompose.PullYUp, Simple, servicio: "web");

        Assert.True(r.Exito);
        Assert.Equal(ComandosDeCompose.Armar(AccionDeCompose.PullYUp, Simple, "web"), Assert.Single(runner.Comandos));

        Assert.NotNull(runner.EscalarSi);
        Assert.True(runner.EscalarSi("permission denied: /srv/miapp"));
        Assert.True(runner.EscalarSi(
            "$ docker compose pull web\npermission denied while trying to connect to the Docker daemon socket at unix:///var/run/docker.sock"));
        Assert.False(runner.EscalarSi(
            "$ docker compose pull web\n web Pulled\n\n$ docker compose up -d --no-deps web\nexec /app: permission denied"));
    }

    /// <summary>La salida del servicio se interpreta con su servicio y no como «no llegó a empezar».</summary>
    [Fact]
    public async Task El_control_interpreta_la_salida_con_el_servicio()
    {
        var runner = new RunnerFalso(
            exito: false,
            salida: "$ docker compose pull web\n web Error\n",
            error: "manifest unknown");

        var control = new ControlDeDocker(runner);

        var r = await control.EjecutarComposeAsync(
            AccionDeCompose.PullYUp, Simple, servicio: "web");

        Assert.Equal(DesenlaceDeCompose.Fallo, r.Desenlace);
        Assert.Equal("pull: falló · up -d: no se ejecutó", r.Pasos);
    }

    /// <summary>Un servicio inválido no llega a ejecutar nada.</summary>
    [Fact]
    public async Task Un_servicio_invalido_no_llega_a_ejecutar_nada()
    {
        var runner = new RunnerFalso();
        var control = new ControlDeDocker(runner);

        var r = await control.EjecutarComposeAsync(
            AccionDeCompose.PullYUp, Simple, servicio: "web; reboot");

        Assert.Equal(DesenlaceDeCompose.NoSeEjecuto, r.Desenlace);
        Assert.Contains("web; reboot", r.Texto, StringComparison.Ordinal);
        Assert.Empty(runner.Comandos);
    }

    /// <summary>Sin servicio la ejecución es la del proyecto entero, como antes.</summary>
    [Fact]
    public async Task Sin_servicio_el_control_ejecuta_el_proyecto_entero()
    {
        var runner = new RunnerFalso(salida: "$ docker compose pull");
        var control = new ControlDeDocker(runner);

        await control.EjecutarComposeAsync(AccionDeCompose.Pull, Simple);

        Assert.Equal(ComandosDeCompose.Armar(AccionDeCompose.Pull, Simple), Assert.Single(runner.Comandos));
    }
}
