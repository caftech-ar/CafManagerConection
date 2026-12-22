using CafManagerConection.Platform;
using CafManagerConection.UseCases.Abstractions;

namespace CafManagerConection.Platform.Tests;

public sealed class EscaladaDeComposeTests
{
    private const string DenegacionDelSocket =
        "permission denied while trying to connect to the Docker daemon socket at unix:///var/run/docker.sock: "
        + "Get \"http://%2Fvar%2Frun%2Fdocker.sock/v1.47/containers/json\": "
        + "dial unix /var/run/docker.sock: connect: permission denied";

    private static readonly DestinoDeCompose Simple = new(
        "miapp", ["/srv/miapp/compose.yaml"], "/srv/miapp");

    /// <summary>Un ejecutor que contesta lo que dice el guion de la prueba y anota cada llamada y la condición de escalada que recibió.</summary>
    private sealed class RunnerGuionado(Func<string, (bool Success, string Output, string Error)> responder)
        : IEjecutorConPrivilegios
    {
        public Func<string, bool>? EscalarSi { get; private set; }

        public List<(string Comando, int Tiempo, bool ConSudo)> Llamadas { get; } = [];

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
            Llamadas.Add((command, timeoutSeconds, false));
            return Task.FromResult(responder(command));
        }

        /// <inheritdoc />
        public Task<(bool Success, string Output, string Error)> RunWithSudoAsync(
            string command, int timeoutSeconds, CancellationToken ct = default)
        {
            Llamadas.Add((command, timeoutSeconds, true));
            return Task.FromResult(responder(command));
        }
    }

    /// <summary>Arma el control de Docker sobre un ejecutor que siempre contesta lo mismo.</summary>
    private static (ControlDeDocker Control, RunnerGuionado Runner) Control(
        bool exito = true, string salida = "", string error = "")
    {
        var runner = new RunnerGuionado(_ => (exito, salida, error));

        return (new ControlDeDocker(runner), runner);
    }

    /// <summary>Cuando compose sólo dijo que el socket de Docker no se puede usar, no hizo nada y repetir con sudo es seguro.</summary>
    [Theory]
    [InlineData(AccionDeCompose.Pull)]
    [InlineData(AccionDeCompose.Up)]
    [InlineData(AccionDeCompose.PullYUp)]
    [InlineData(AccionDeCompose.Stop)]
    [InlineData(AccionDeCompose.Start)]
    [InlineData(AccionDeCompose.Restart)]
    public async Task Si_compose_solo_dijo_que_el_socket_esta_denegado_se_reintenta_con_sudo(AccionDeCompose accion)
    {
        var (control, runner) = Control();
        await control.EjecutarComposeAsync(accion, Simple);

        var primerVerbo = ComandosDeCompose.Verbo(accion).Split(" + ")[0];
        var salida = $"$ docker compose {primerVerbo}\n{DenegacionDelSocket}\n";

        Assert.NotNull(runner.EscalarSi);
        Assert.True(runner.EscalarSi(salida));
    }

    /// <summary>La decisión es por la denegación y no por la frase de una versión de Docker.</summary>
    [Theory]
    [InlineData("permission denied while trying to connect to the Docker daemon socket at unix:///var/run/docker.sock: connect: permission denied")]
    [InlineData("permission denied while trying to connect to the docker API at unix:///var/run/docker.sock")]
    [InlineData("Got permission denied while trying to connect to the Docker daemon socket")]
    [InlineData("PERMISSION DENIED: dial unix /var/run/docker.sock")]
    public void La_redaccion_exacta_de_docker_no_decide(string denegacion) =>
        Assert.True(ComandosDeCompose.DebeEscalarse(
            AccionDeCompose.Pull, $"$ docker compose pull\n{denegacion}\n"));

    /// <summary>Las líneas vacías y el espacio alrededor no cuentan como salida adicional.</summary>
    [Fact]
    public void Las_lineas_vacias_y_el_espacio_no_cuentan_como_salida_adicional() =>
        Assert.True(ComandosDeCompose.DebeEscalarse(
            AccionDeCompose.Up, $"\n  $ docker compose up -d  \n\n  {DenegacionDelSocket}  \r\n\n"));

    /// <summary>Un permiso denegado que no es el del socket no se repite con sudo.</summary>
    [Fact]
    public void Un_permiso_denegado_de_otro_origen_no_escala()
    {
        Assert.False(ComandosDeCompose.DebeEscalarse(
            AccionDeCompose.Up,
            "$ docker compose up -d\nexec /docker-entrypoint.sh: permission denied"));

        Assert.False(ComandosDeCompose.SoloLaDenegacionDelSocket(
            AccionDeCompose.Up,
            "$ docker compose up -d\nopen /srv/miapp/.env: permission denied"));
    }

    /// <summary>Con salida adicional además de la denegación, compose pudo haber hecho algo y no se repite.</summary>
    [Fact]
    public void Con_salida_adicional_ademas_de_la_denegacion_no_escala()
    {
        Assert.False(ComandosDeCompose.DebeEscalarse(
            AccionDeCompose.Up,
            $"$ docker compose up -d\n web Recreating\n{DenegacionDelSocket}\n"));

        Assert.False(ComandosDeCompose.DebeEscalarse(
            AccionDeCompose.PullYUp,
            $"$ docker compose pull\n web Pulled\n\n$ docker compose up -d\n{DenegacionDelSocket}\n"));
    }

    /// <summary>El permiso que falta antes de compose, sin ningún anuncio, sigue escalando.</summary>
    [Fact]
    public void Si_no_empezo_ningun_paso_se_sigue_escalando()
    {
        Assert.True(ComandosDeCompose.DebeEscalarse(AccionDeCompose.Up, "permission denied: /srv/miapp"));
        Assert.True(ComandosDeCompose.DebeEscalarse(AccionDeCompose.Up, string.Empty));
    }

    /// <summary>Sin ninguna línea fuera de los anuncios no hay denegación que reconocer.</summary>
    [Fact]
    public void Solo_con_los_anuncios_no_hay_denegacion_del_socket() =>
        Assert.False(ComandosDeCompose.SoloLaDenegacionDelSocket(
            AccionDeCompose.PullYUp, "$ docker compose pull\n\n$ docker compose up -d\n"));

    /// <summary>La condición que recibe el ejecutor de ControlDeDocker incluye la denegación del socket.</summary>
    [Fact]
    public async Task El_control_entrega_al_ejecutor_la_condicion_con_la_denegacion_del_socket()
    {
        var (control, runner) = Control();
        await control.EjecutarComposeAsync(AccionDeCompose.PullYUp, Simple);

        Assert.NotNull(runner.EscalarSi);
        Assert.True(runner.EscalarSi($"$ docker compose pull\n{DenegacionDelSocket}"));
        Assert.True(runner.EscalarSi("permission denied: /srv/miapp"));
        Assert.False(runner.EscalarSi(
            "$ docker compose pull\n web Pulled\n\n$ docker compose up -d\nexec /app: permission denied"));
    }

    /// <summary>La denegación del socket después del anuncio es «no llegó a empezar» y no un fallo de la acción.</summary>
    [Fact]
    public void La_denegacion_del_socket_despues_del_anuncio_no_llego_a_empezar()
    {
        var r = ComandosDeCompose.Interpretar(
            AccionDeCompose.Pull, false, $"$ docker compose pull\n{DenegacionDelSocket}\n", string.Empty);

        Assert.Equal(DesenlaceDeCompose.NoSeEjecuto, r.Desenlace);
        Assert.Empty(r.Pasos);
        Assert.Contains("No llegó a empezar", r.Texto, StringComparison.Ordinal);
        Assert.Contains("docker.sock", r.Texto, StringComparison.Ordinal);
    }

    /// <summary>Con salida de compose además de la denegación, el desenlace sigue siendo un fallo.</summary>
    [Fact]
    public void Con_salida_de_compose_ademas_de_la_denegacion_sigue_siendo_un_fallo()
    {
        var r = ComandosDeCompose.Interpretar(
            AccionDeCompose.Pull,
            false,
            $"$ docker compose pull\n web Pulling\n{DenegacionDelSocket}\n",
            string.Empty);

        Assert.Equal(DesenlaceDeCompose.Fallo, r.Desenlace);
        Assert.Equal("pull: falló", r.Pasos);
    }

    /// <summary>Si la acción terminó bien la salida no se reinterpreta aunque mencione el socket.</summary>
    [Fact]
    public void Si_termino_bien_no_se_reinterpreta()
    {
        var r = ComandosDeCompose.Interpretar(
            AccionDeCompose.Pull, true, $"$ docker compose pull\n{DenegacionDelSocket}\n", string.Empty);

        Assert.Equal(DesenlaceDeCompose.Listo, r.Desenlace);
    }

    /// <summary>La lectura de etiquetas del destino termina mal si la consulta de contenedores fue rechazada.</summary>
    [Fact]
    public async Task La_lectura_del_destino_propaga_el_fallo_de_la_consulta_de_contenedores()
    {
        var (control, runner) = Control(salida: string.Empty);
        await control.ResolverDestinoAsync("miapp", []);

        var comando = Assert.Single(runner.Llamadas).Comando;
        var esperado = "ids=$(docker ps -aq --filter 'label=com.docker.compose.project=miapp') || exit 1";

        Assert.StartsWith(esperado, comando, StringComparison.Ordinal);
    }

    /// <summary>La lectura de la ficha del stack termina mal si la consulta de contenedores fue rechazada.</summary>
    [Fact]
    public async Task La_lectura_del_stack_propaga_el_fallo_de_la_consulta_de_contenedores()
    {
        var (control, runner) = Control(salida: string.Empty);
        await control.LeerStackAsync("miapp");

        var comando = Assert.Single(runner.Llamadas).Comando;
        var esperado = "ids=$(docker ps -aq --filter 'label=com.docker.compose.project=miapp') || exit 1";

        Assert.StartsWith(esperado, comando, StringComparison.Ordinal);
    }

    /// <summary>Con el permiso rechazado aun con sudo, el destino falla con el motivo y no sale vacío.</summary>
    [Fact]
    public async Task Con_el_permiso_rechazado_el_destino_falla_en_vez_de_salir_vacio()
    {
        var (control, _) = Control(exito: false, error: DenegacionDelSocket);

        var r = await control.ResolverDestinoAsync("miapp", []);

        Assert.False(r.Success);
        Assert.Null(r.Value);
        Assert.Contains("permission denied", r.Error, StringComparison.Ordinal);
    }

    /// <summary>Con el permiso rechazado aun con sudo, la ficha del stack falla con el motivo y no sale vacía.</summary>
    [Fact]
    public async Task Con_el_permiso_rechazado_la_ficha_del_stack_falla_en_vez_de_salir_vacia()
    {
        var (control, _) = Control(exito: false, error: DenegacionDelSocket);

        var r = await control.LeerStackAsync("miapp");

        Assert.False(r.Success);
        Assert.Contains("permission denied", r.Error, StringComparison.Ordinal);
    }

    /// <summary>Un proyecto sin contenedores, con la consulta aceptada, sigue dando un resultado válido.</summary>
    [Fact]
    public async Task Un_proyecto_sin_contenedores_con_la_consulta_aceptada_sigue_siendo_valido()
    {
        var (control, _) = Control(salida: string.Empty);

        var r = await control.LeerStackAsync("miapp");

        Assert.True(r.Success);
        Assert.Empty(r.Value!);
    }

    /// <summary>La lectura de servicios sin levantar empieza por una consulta de Docker que falla con estado distinto de cero.</summary>
    [Fact]
    public async Task La_lectura_de_servicios_empieza_por_una_sonda_que_propaga_el_fallo()
    {
        var runner = new RunnerGuionado(comando => comando.StartsWith("docker compose ls", StringComparison.Ordinal)
            ? (true, """[{"Name":"miapp","Status":"running(1)","ConfigFiles":"/srv/miapp/compose.yaml"}]""", string.Empty)
            : (true, "web\ndb\n###CMC###\n", string.Empty));

        var inventario = new PlatformInventory(runner);

        await inventario.GetComposeProjectsAsync([], incluirServicios: true);

        var lectura = Assert.Single(runner.Llamadas, l => l.Comando.Contains("config --services", StringComparison.Ordinal)).Comando;

        Assert.StartsWith("docker ps -q >/dev/null || exit 1; ", lectura, StringComparison.Ordinal);
        Assert.EndsWith("; exit 0", lectura, StringComparison.Ordinal);
    }

    /// <summary>Un compose ausente en un proyecto no descarta a los demás: el guion sigue terminando en exit 0.</summary>
    [Fact]
    public async Task Un_compose_ausente_en_un_proyecto_no_descarta_a_los_demas()
    {
        var runner = new RunnerGuionado(comando => comando.StartsWith("docker compose ls", StringComparison.Ordinal)
            ? (true,
                """[{"Name":"uno","Status":"running(1)","ConfigFiles":"/srv/uno/compose.yaml"},{"Name":"dos","Status":"exited(1)","ConfigFiles":"/srv/dos/compose.yaml"}]""",
                string.Empty)
            : (true, "\n###CMC###\nweb\ndb\n###CMC###\n", string.Empty));

        var inventario = new PlatformInventory(runner);

        var r = await inventario.GetComposeProjectsAsync([], incluirServicios: true);

        Assert.True(r.Success);
        Assert.Empty(r.Value!.Single(p => p.Name == "uno").Services);
        Assert.Equal(["web", "db"], r.Value!.Single(p => p.Name == "dos").Services.Select(s => s.Name));
    }
}
