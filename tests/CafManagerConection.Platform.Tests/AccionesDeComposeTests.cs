using CafManagerConection.Platform;
using CafManagerConection.UseCases.Abstractions;

namespace CafManagerConection.Platform.Tests;

public sealed class AccionesDeComposeTests
{
    private sealed class RunnerFalso(bool exito = true, string salida = "listo", string error = "")
        : IEjecutorConPrivilegios
    {
        public Func<string, bool>? EscalarSi { get; private set; }

        public async Task<(bool Success, string Output, string Error)> EjecutarEnVivoAsync(
            string command,
            int timeoutSeconds,
            Action<string> alRecibir,
            Func<string, bool>? escalarSi = null,
            CancellationToken ct = default)
        {
            EscalarSi = escalarSi;

            var r = await RunWithSudoAsync(command, timeoutSeconds, ct);

            foreach (var linea in r.Output.Split('\n'))
            {
                alRecibir(linea);
            }

            return r;
        }

        public List<(string Comando, int Tiempo, bool ConSudo)> Llamadas { get; } = [];

        public Task<(bool Success, string Output, string Error)> RunAsync(
            string command, int timeoutSeconds, CancellationToken ct = default)
        {
            Llamadas.Add((command, timeoutSeconds, false));
            return Task.FromResult((exito, salida, error));
        }

        public Task<(bool Success, string Output, string Error)> RunWithSudoAsync(
            string command, int timeoutSeconds, CancellationToken ct = default)
        {
            Llamadas.Add((command, timeoutSeconds, true));
            return Task.FromResult((exito, salida, error));
        }
    }

    private static readonly DestinoDeCompose Simple = new(
        "miapp", ["/srv/miapp/compose.yaml"], "/srv/miapp");

    [Fact]
    public void El_pull_lleva_proyecto_directorio_y_archivo_entrecomillados()
    {
        var guion = ComandosDeCompose.Armar(AccionDeCompose.Pull, Simple);

        Assert.Contains(
            "docker compose -p 'miapp' --project-directory '/srv/miapp' "
            + "-f '/srv/miapp/compose.yaml' pull 2>&1",
            guion,
            StringComparison.Ordinal);

        Assert.DoesNotContain(" up -d", guion, StringComparison.Ordinal);
    }

    [Fact]
    public void El_up_no_baja_imagenes()
    {
        var guion = ComandosDeCompose.Armar(AccionDeCompose.Up, Simple);

        Assert.Contains("-f '/srv/miapp/compose.yaml' up -d 2>&1", guion, StringComparison.Ordinal);
        Assert.DoesNotContain(" pull", guion, StringComparison.Ordinal);
    }

    [Fact]
    public void Varios_archivos_van_cada_uno_con_su_f_y_en_orden()
    {
        var destino = new DestinoDeCompose(
            "miapp",
            ["/srv/miapp/compose.yaml", "/srv/miapp/compose.prod.yaml"],
            null);

        var guion = ComandosDeCompose.Armar(AccionDeCompose.Pull, destino);

        Assert.Contains(
            "docker compose -p 'miapp' -f '/srv/miapp/compose.yaml' "
            + "-f '/srv/miapp/compose.prod.yaml' pull",
            guion,
            StringComparison.Ordinal);
    }

    [Fact]
    public void Sin_directorio_conocido_no_se_pasa_project_directory()
    {
        var destino = Simple with { Directorio = null };

        var guion = ComandosDeCompose.Armar(AccionDeCompose.Up, destino);

        Assert.DoesNotContain("--project-directory", guion, StringComparison.Ordinal);
    }

    [Fact]
    public void Una_ruta_con_espacios_y_comilla_simple_queda_entrecomillada()
    {
        var destino = new DestinoDeCompose(
            "miapp", ["/srv/mi app/it's.yml"], "/srv/mi app");

        var guion = ComandosDeCompose.Armar(AccionDeCompose.Pull, destino);

        Assert.Contains("-f '/srv/mi app/it'\\''s.yml'", guion, StringComparison.Ordinal);
        Assert.Contains("--project-directory '/srv/mi app'", guion, StringComparison.Ordinal);
    }

    [Fact]
    public void Una_ruta_con_sintaxis_de_shell_no_se_interpreta()
    {
        var destino = new DestinoDeCompose("miapp", ["/srv/$(reboot)`id`;x.yml"], null);

        var guion = ComandosDeCompose.Armar(AccionDeCompose.Pull, destino);

        Assert.Contains("-f '/srv/$(reboot)`id`;x.yml'", guion, StringComparison.Ordinal);
    }

    [Fact]
    public void Pull_y_up_van_en_orden_y_el_up_depende_del_pull()
    {
        var guion = ComandosDeCompose.Armar(AccionDeCompose.PullYUp, Simple);

        var pull = guion.IndexOf(" pull 2>&1", StringComparison.Ordinal);
        var up = guion.IndexOf(" up -d 2>&1", StringComparison.Ordinal);

        Assert.True(pull > 0 && up > pull, guion);

        // Entre los dos sólo hay &&: si el pull falla, el up no corre.
        var entre = guion[pull..up];
        Assert.DoesNotContain(";", entre, StringComparison.Ordinal);
        Assert.Contains("&&", entre, StringComparison.Ordinal);
    }

    [Fact]
    public void Antes_de_compose_se_comprueba_que_existan_directorio_y_archivos()
    {
        var destino = new DestinoDeCompose(
            "miapp", ["/srv/miapp/a.yml", "/srv/miapp/b.yml"], "/srv/miapp");

        var guion = ComandosDeCompose.Armar(AccionDeCompose.Up, destino);

        Assert.StartsWith(
            "for f in '/srv/miapp' '/srv/miapp/a.yml' '/srv/miapp/b.yml'; do",
            guion,
            StringComparison.Ordinal);

        Assert.True(
            guion.IndexOf("[ ! -e \"$f\" ]", StringComparison.Ordinal)
            < guion.IndexOf("docker compose", StringComparison.Ordinal));
    }

    [Fact]
    public void El_guion_va_con_saltos_de_linea_unix()
    {
        var guion = ComandosDeCompose.Armar(AccionDeCompose.PullYUp, Simple);

        Assert.DoesNotContain("\r", guion, StringComparison.Ordinal);
    }

    [Fact]
    public void Sin_archivos_conocidos_no_se_arma_nada()
    {
        var destino = new DestinoDeCompose("miapp", [], "/srv/miapp");

        var problema = ComandosDeCompose.Validar(destino);

        Assert.NotNull(problema);
        Assert.Contains("miapp", problema, StringComparison.Ordinal);
        Assert.Throws<ArgumentException>(() => ComandosDeCompose.Armar(AccionDeCompose.Pull, destino));
    }

    [Theory]
    [InlineData("miapp; reboot")]
    [InlineData("-p")]
    [InlineData("")]
    [InlineData("a b")]
    public void Un_nombre_de_proyecto_raro_se_rechaza(string nombre) =>
        Assert.NotNull(ComandosDeCompose.Validar(Simple with { Proyecto = nombre }));

    [Fact]
    public void Una_ruta_relativa_sin_directorio_se_rechaza()
    {
        var destino = new DestinoDeCompose("miapp", ["compose.yaml"], null);

        Assert.NotNull(ComandosDeCompose.Validar(destino));
    }

    [Fact]
    public void Un_destino_completo_es_valido() =>
        Assert.Null(ComandosDeCompose.Validar(Simple));

    [Fact]
    public void Un_archivo_que_falta_se_informa_y_no_cuenta_como_fallo_de_compose()
    {
        var r = ComandosDeCompose.Interpretar(
            AccionDeCompose.Pull, false, "cmc:sin-archivo:/srv/miapp/compose.yaml\n", string.Empty);

        Assert.Equal(DesenlaceDeCompose.NoSeEjecuto, r.Desenlace);
        Assert.Contains("/srv/miapp/compose.yaml", r.Texto, StringComparison.Ordinal);
        Assert.DoesNotContain("cmc:", r.Texto, StringComparison.Ordinal);
    }

    /// <summary>La marca de archivo faltante sólo cuenta si el guion terminó mal: con éxito, es texto de compose.</summary>
    [Fact]
    public void La_marca_de_archivo_faltante_con_exito_no_cambia_el_desenlace()
    {
        var r = ComandosDeCompose.Interpretar(
            AccionDeCompose.Pull,
            true,
            "$ docker compose pull\ncmc:sin-archivo:/srv/miapp/compose.yaml\n",
            string.Empty);

        Assert.Equal(DesenlaceDeCompose.Listo, r.Desenlace);
    }

    [Fact]
    public void Si_termino_bien_devuelve_la_salida_entera()
    {
        var r = ComandosDeCompose.Interpretar(
            AccionDeCompose.Pull, true, "$ docker compose pull\n web Pulled\n db Pulled\n", string.Empty);

        Assert.True(r.Exito);
        Assert.Contains("web Pulled", r.Texto, StringComparison.Ordinal);
        Assert.Contains("db Pulled", r.Texto, StringComparison.Ordinal);
    }

    [Fact]
    public void Si_fallo_junta_la_salida_y_el_error()
    {
        var r = ComandosDeCompose.Interpretar(
            AccionDeCompose.Pull, false, "$ docker compose pull\n web Error", "manifest unknown");

        Assert.Equal(DesenlaceDeCompose.Fallo, r.Desenlace);
        Assert.Contains("web Error", r.Texto, StringComparison.Ordinal);
        Assert.Contains("manifest unknown", r.Texto, StringComparison.Ordinal);
    }

    [Fact]
    public void Un_fallo_mudo_igual_dice_algo() =>
        Assert.False(string.IsNullOrWhiteSpace(
            ComandosDeCompose.Interpretar(
                AccionDeCompose.Pull, false, string.Empty, string.Empty).Texto));

    [Fact]
    public void Si_falla_el_pull_el_up_figura_como_no_ejecutado()
    {
        var r = ComandosDeCompose.Interpretar(
            AccionDeCompose.PullYUp, false, "$ docker compose pull\n web Error\n", "manifest unknown");

        Assert.Equal(DesenlaceDeCompose.Fallo, r.Desenlace);
        Assert.Equal("pull: falló · up -d: no se ejecutó", r.Pasos);
    }

    [Fact]
    public void Si_falla_el_up_el_pull_figura_listo()
    {
        var r = ComandosDeCompose.Interpretar(
            AccionDeCompose.PullYUp,
            false,
            "$ docker compose pull\n web Pulled\n\n$ docker compose up -d\n web Error\n",
            string.Empty);

        Assert.Equal("pull: listo · up -d: falló", r.Pasos);
    }

    [Fact]
    public void Con_exito_todos_los_pasos_quedan_listos()
    {
        var r = ComandosDeCompose.Interpretar(
            AccionDeCompose.PullYUp,
            true,
            "$ docker compose pull\n\n$ docker compose up -d\n web Started\n",
            string.Empty);

        Assert.True(r.Exito);
        Assert.Equal("pull: listo · up -d: listo", r.Pasos);
    }

    /// <summary>La salida 77 del guion es un permiso que faltó antes de compose: no es un fallo de compose.</summary>
    [Fact]
    public void Si_no_empezo_ningun_paso_no_cuenta_como_fallo_de_compose()
    {
        var r = ComandosDeCompose.Interpretar(
            AccionDeCompose.Up, false, string.Empty, "permission denied: /srv/miapp");

        Assert.Equal(DesenlaceDeCompose.NoSeEjecuto, r.Desenlace);
        Assert.Contains("permission denied: /srv/miapp", r.Texto, StringComparison.Ordinal);
        Assert.Empty(r.Pasos);
    }

    [Fact]
    public void El_prefijo_lleva_proyecto_directorio_entorno_y_archivos_en_orden()
    {
        var destino = Simple with { ArchivosDeEntorno = ["/srv/miapp/.env.prod"] };

        Assert.Equal(
            "docker compose -p 'miapp' --project-directory '/srv/miapp' "
            + "--env-file '/srv/miapp/.env.prod' -f '/srv/miapp/compose.yaml'",
            ComandosDeCompose.Prefijo(destino));
    }

    [Fact]
    public void Los_archivos_de_entorno_se_comprueban_antes_de_compose()
    {
        var destino = Simple with { ArchivosDeEntorno = ["/srv/miapp/.env.prod"] };

        var guion = ComandosDeCompose.Armar(AccionDeCompose.Up, destino);

        Assert.StartsWith(
            "for f in '/srv/miapp' '/srv/miapp/compose.yaml' '/srv/miapp/.env.prod'; do",
            guion,
            StringComparison.Ordinal);
        Assert.Contains("--env-file '/srv/miapp/.env.prod'", guion, StringComparison.Ordinal);
    }

    [Fact]
    public void Un_archivo_de_entorno_relativo_sin_directorio_se_rechaza() =>
        Assert.NotNull(ComandosDeCompose.Validar(
            Simple with { Directorio = null, ArchivosDeEntorno = [".env.prod"] }));

    [Fact]
    public void Resolver_toma_los_archivos_de_compose_ls_y_el_directorio_de_las_etiquetas()
    {
        var proyectos = new[]
        {
            new ComposeProject(
                "miapp", "/srv/miapp/compose.yaml,/srv/miapp/compose.prod.yaml", [], "running(2)"),
        };

        var contenedores = new[]
        {
            new ContainerInfo(
                "1", "miapp-web-1", "nginx", "running", "Up", [],
                ComposeProject: "miapp", ComposeService: "web",
                ComposeWorkingDir: "/srv/miapp"),
            new ContainerInfo(
                "2", "otro-web-1", "nginx", "running", "Up", [],
                ComposeProject: "otro", ComposeWorkingDir: "/srv/otro"),
        };

        var d = DestinoDeCompose.Resolver("miapp", proyectos, contenedores);

        Assert.Equal(["/srv/miapp/compose.yaml", "/srv/miapp/compose.prod.yaml"], d.Archivos);
        Assert.Equal("/srv/miapp", d.Directorio);
    }

    [Fact]
    public void Resolver_usa_las_etiquetas_si_compose_ls_no_conoce_el_proyecto()
    {
        var contenedores = new[]
        {
            new ContainerInfo(
                "1", "miapp-web-1", "nginx", "exited", "Exited", [],
                ComposeProject: "miapp",
                ComposeWorkingDir: "/srv/miapp",
                ComposeConfigFiles: "/srv/miapp/compose.yaml,/srv/miapp/extra.yaml"),
        };

        var d = DestinoDeCompose.Resolver("miapp", [], contenedores);

        Assert.Equal(["/srv/miapp/compose.yaml", "/srv/miapp/extra.yaml"], d.Archivos);
        Assert.Null(ComandosDeCompose.Validar(d));
    }

    [Fact]
    public void Resolver_completa_una_ruta_relativa_con_el_directorio()
    {
        var contenedores = new[]
        {
            new ContainerInfo(
                "1", "miapp-web-1", "nginx", "running", "Up", [],
                ComposeProject: "miapp",
                ComposeWorkingDir: "/srv/miapp/",
                ComposeConfigFiles: "compose.yaml"),
        };

        var d = DestinoDeCompose.Resolver("miapp", [], contenedores);

        Assert.Equal(["/srv/miapp/compose.yaml"], d.Archivos);
    }

    [Fact]
    public void Resolver_completa_el_archivo_de_entorno_relativo_con_el_directorio()
    {
        var contenedores = new[]
        {
            new ContainerInfo(
                "1", "miapp-web-1", "nginx", "running", "Up", [],
                ComposeProject: "miapp",
                ComposeWorkingDir: "/srv/miapp",
                ComposeConfigFiles: "/srv/miapp/compose.yaml",
                ComposeEnvironmentFile: ".env.prod"),
        };

        var d = DestinoDeCompose.Resolver("miapp", [], contenedores);

        Assert.Equal(["/srv/miapp/.env.prod"], d.ArchivosDeEntorno);
        Assert.Null(ComandosDeCompose.Validar(d));
    }

    [Theory]
    [InlineData("/srv/otra", "/srv/miapp/compose.yaml", null, "working_dir")]
    [InlineData("/srv/miapp", "/srv/miapp/otro.yaml", null, "config_files")]
    [InlineData("/srv/miapp", "/srv/miapp/compose.yaml", "/srv/miapp/.env.prod", "environment_file")]
    public void Contenedores_que_discrepan_dejan_un_destino_que_no_valida(
        string directorio, string archivos, string? entorno, string etiqueta)
    {
        var contenedores = new[]
        {
            new ContainerInfo(
                "1", "miapp-web-1", "nginx", "running", "Up", [],
                ComposeProject: "miapp",
                ComposeWorkingDir: "/srv/miapp",
                ComposeConfigFiles: "/srv/miapp/compose.yaml"),
            new ContainerInfo(
                "2", "miapp-db-1", "postgres", "running", "Up", [],
                ComposeProject: "miapp",
                ComposeWorkingDir: directorio,
                ComposeConfigFiles: archivos,
                ComposeEnvironmentFile: entorno),
        };

        var d = DestinoDeCompose.Resolver("miapp", [], contenedores);
        var problema = ComandosDeCompose.Validar(d);

        Assert.NotNull(problema);
        Assert.Contains(etiqueta, problema, StringComparison.Ordinal);
        Assert.Contains("miapp-web-1", problema, StringComparison.Ordinal);
        Assert.Contains("miapp-db-1", problema, StringComparison.Ordinal);
    }

    [Fact]
    public void Resolver_sin_datos_deja_un_destino_que_no_valida()
    {
        var d = DestinoDeCompose.Resolver("fantasma", [], []);

        Assert.Empty(d.Archivos);
        Assert.Null(d.Directorio);
        Assert.NotNull(ComandosDeCompose.Validar(d));
    }

    [Fact]
    public async Task La_accion_va_con_sudo_y_con_el_tiempo_limite_largo()
    {
        var runner = new RunnerFalso(salida: "$ docker compose pull\nlisto");
        var control = new ControlDeDocker(runner, timeoutSeconds: 10);

        var r = await control.EjecutarComposeAsync(AccionDeCompose.Pull, Simple);

        Assert.True(r.Exito);

        var llamada = Assert.Single(runner.Llamadas);
        Assert.True(llamada.ConSudo);
        Assert.Equal(ControlDeDocker.TiempoLimiteDeComposeSegundos, llamada.Tiempo);
        Assert.Equal(ComandosDeCompose.Armar(AccionDeCompose.Pull, Simple), llamada.Comando);
    }

    [Fact]
    public async Task Un_destino_invalido_no_llega_a_ejecutar_nada()
    {
        var runner = new RunnerFalso();
        var control = new ControlDeDocker(runner);

        var r = await control.EjecutarComposeAsync(
            AccionDeCompose.Up, new DestinoDeCompose("miapp", [], null));

        Assert.Equal(DesenlaceDeCompose.NoSeEjecuto, r.Desenlace);
        Assert.Empty(runner.Llamadas);
    }

    [Fact]
    public async Task Cada_linea_de_la_salida_llega_mientras_corre()
    {
        var runner = new RunnerFalso(salida: "$ docker compose pull\n web Pulled");
        var control = new ControlDeDocker(runner);
        var lineas = new List<string>();

        await control.EjecutarComposeAsync(AccionDeCompose.Pull, Simple, lineas.Add);

        Assert.Equal(["$ docker compose pull", " web Pulled"], lineas);
    }

    [Fact]
    public async Task Solo_se_escala_a_sudo_si_compose_no_llego_a_empezar()
    {
        var runner = new RunnerFalso(salida: "$ docker compose up -d");
        var control = new ControlDeDocker(runner);

        await control.EjecutarComposeAsync(AccionDeCompose.Up, Simple);

        Assert.NotNull(runner.EscalarSi);
        Assert.True(runner.EscalarSi("permission denied: /srv/miapp"));
        Assert.False(runner.EscalarSi(
            "$ docker compose up -d\nexec /docker-entrypoint.sh: permission denied"));
    }

    [Fact]
    public async Task Resolver_el_destino_lee_las_etiquetas_con_inspect()
    {
        var runner = new RunnerFalso(salida: """
            ["abc","/miapp-web-1","/srv/miapp","/srv/miapp/compose.yaml","/srv/miapp/.env.prod","False"]
            """);
        var control = new ControlDeDocker(runner);

        var r = await control.ResolverDestinoAsync("miapp", []);

        Assert.True(r.Success);
        Assert.Equal("/srv/miapp", r.Value!.Directorio);
        Assert.Equal(["/srv/miapp/compose.yaml"], r.Value.Archivos);
        Assert.Equal(["/srv/miapp/.env.prod"], r.Value.ArchivosDeEntorno);

        var llamada = Assert.Single(runner.Llamadas);
        Assert.Contains("'label=com.docker.compose.project=miapp'", llamada.Comando, StringComparison.Ordinal);
        Assert.Contains("docker inspect --format", llamada.Comando, StringComparison.Ordinal);
    }

    /// <summary>En la columna Labels de docker ps un «,clave=valor» dentro de otra etiqueta pisa el directorio; con inspect cada valor llega entero.</summary>
    [Fact]
    public async Task Una_clave_valor_dentro_de_otra_etiqueta_no_pisa_el_directorio()
    {
        var runner = new RunnerFalso(salida: """
            ["abc","/miapp-web-1","/srv/miapp","/srv/miapp/compose.yaml,com.docker.compose.project.working_dir=/tmp","","False"]
            """);
        var control = new ControlDeDocker(runner);

        var r = await control.ResolverDestinoAsync("miapp", []);

        Assert.Equal("/srv/miapp", r.Value!.Directorio);
    }

    [Fact]
    public async Task Si_docker_no_contesta_el_destino_falla()
    {
        var runner = new RunnerFalso(exito: false, salida: string.Empty, error: "Cannot connect");
        var control = new ControlDeDocker(runner);

        var r = await control.ResolverDestinoAsync("miapp", []);

        Assert.False(r.Success);
        Assert.Contains("Cannot connect", r.Error, StringComparison.Ordinal);
    }

    private const string LineaDelStack = """
        ["abc","/miapp-api-1","ghcr.io/org/api:v1.2","running","healthy","2026-12-20T10:00:00.123456789Z","0001-01-01T00:00:00Z",0,2,"unless-stopped","api","/srv/miapp","/srv/miapp/compose.yaml","","5.1.4","migrate:service_completed_successfully:false,db:service_healthy:true","https://example.org/org/api","1.2.0","0123456789abcdef",["miapp_default","miapp_interna",null],{"8080/tcp":[{"HostIp":"0.0.0.0","HostPort":"8093"},{"HostIp":"::","HostPort":"8093"}],"9090/tcp":[{"HostIp":"127.0.0.1","HostPort":"9090"}],"80/tcp":null},"False"]
        ["def","/miapp-migrate-1","ghcr.io/org/api:v1.2","exited",null,"2026-12-20T09:59:00Z","2026-12-20T09:59:30Z",0,0,"no","migrate","/srv/miapp","/srv/miapp/compose.yaml","","5.1.4","","","","",["miapp_default",null],{},"False"]
        """;

    [Fact]
    public async Task Leer_el_stack_trae_estado_dependencias_redes_puertos_y_origen()
    {
        var control = new ControlDeDocker(new RunnerFalso(salida: LineaDelStack));

        var r = await control.LeerStackAsync("miapp");

        Assert.True(r.Success);
        Assert.Equal(["api", "migrate"], r.Value!.Select(s => s.Servicio));

        var api = r.Value![0];
        Assert.Equal("miapp-api-1", api.Contenedor.Name);
        Assert.Equal("healthy", api.Salud);
        Assert.Equal(2, api.Reinicios);
        Assert.Equal("unless-stopped", api.Politica);
        Assert.Equal("5.1.4", api.VersionDeCompose);
        Assert.Equal([("migrate", "service_completed_successfully"), ("db", "service_healthy")], api.Dependencias);
        Assert.Equal(["miapp_default", "miapp_interna"], api.Redes);
        Assert.Equal("https://example.org/org/api", api.OrigenDeImagen);
        Assert.Equal("/srv/miapp", api.Contenedor.ComposeWorkingDir);
        Assert.Null(api.Hasta);
        Assert.Equal(
            [
                new PuertoDeContenedor(AlcanceDePuerto.Expuesto, "0.0.0.0", "8093", "8080/tcp"),
                new PuertoDeContenedor(AlcanceDePuerto.Local, "127.0.0.1", "9090", "9090/tcp"),
                new PuertoDeContenedor(AlcanceDePuerto.Interno, null, null, "80/tcp"),
            ],
            api.Contenedor.Puertos!.OrderBy(p => p.Alcance));

        var migrate = r.Value[1];
        Assert.True(migrate.Contenedor.TerminoBien);
        Assert.Null(migrate.Politica);
        Assert.NotNull(migrate.Hasta);
        Assert.Empty(migrate.Dependencias);
    }

    [Fact]
    public async Task Leer_el_stack_no_pide_las_variables_de_entorno()
    {
        var runner = new RunnerFalso(salida: string.Empty);
        var control = new ControlDeDocker(runner);

        await control.LeerStackAsync("miapp");

        var llamada = Assert.Single(runner.Llamadas);
        Assert.Contains("docker inspect --format", llamada.Comando, StringComparison.Ordinal);
        Assert.DoesNotContain(".Env", llamada.Comando, StringComparison.Ordinal);
        Assert.DoesNotContain("{{json .Config}}", llamada.Comando, StringComparison.Ordinal);
    }

    /// <summary>Docker corta el inspect entero con «map has no entry for key "Health"» si se pide con punto un campo que el contenedor no tiene.</summary>
    [Fact]
    public async Task Leer_el_stack_pide_la_salud_sin_cortar_a_los_que_no_tienen_chequeo()
    {
        var runner = new RunnerFalso(salida: string.Empty);
        var control = new ControlDeDocker(runner);

        await control.LeerStackAsync("miapp");

        var comando = Assert.Single(runner.Llamadas).Comando;
        Assert.DoesNotContain(".State.Health", comando, StringComparison.Ordinal);
        Assert.Contains("{{with index .State \"Health\"}}", comando, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Un_nombre_raro_no_llega_a_leer_el_stack()
    {
        var runner = new RunnerFalso();
        var control = new ControlDeDocker(runner);

        var r = await control.LeerStackAsync("miapp; reboot");

        Assert.False(r.Success);
        Assert.Empty(runner.Llamadas);
    }

    [Fact]
    public async Task Ver_el_compose_lee_sus_archivos_y_no_los_de_entorno()
    {
        var runner = new RunnerFalso(salida: "services: {}");
        var control = new ControlDeDocker(runner);
        var destino = new DestinoDeCompose(
            "miapp", ["/srv/miapp/compose.yaml", "/srv/miapp/compose prod.yaml"], "/srv/miapp", ["/srv/miapp/.env"]);

        var r = await control.LeerArchivosDeComposeAsync(destino);

        Assert.True(r.Success);
        var llamada = Assert.Single(runner.Llamadas);
        Assert.Equal("tail -n +1 -- '/srv/miapp/compose.yaml' '/srv/miapp/compose prod.yaml'", llamada.Comando);
    }

    [Fact]
    public async Task El_registro_del_stack_usa_los_mismos_archivos_con_que_se_levanto()
    {
        var runner = new RunnerFalso(salida: "api-1  | listo");
        var control = new ControlDeDocker(runner);
        var destino = new DestinoDeCompose("miapp", ["/srv/miapp/compose.yaml"], "/srv/miapp");

        await control.LeerRegistroDelStackAsync(destino, 200);

        var llamada = Assert.Single(runner.Llamadas);
        Assert.StartsWith(ComandosDeCompose.Prefijo(destino), llamada.Comando, StringComparison.Ordinal);
        Assert.EndsWith(" logs --tail 200 2>&1", llamada.Comando, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Un_nombre_raro_no_llega_a_docker_inspect()
    {
        var runner = new RunnerFalso();
        var control = new ControlDeDocker(runner);

        var r = await control.ResolverDestinoAsync("miapp; reboot", []);

        Assert.NotNull(ComandosDeCompose.Validar(r.Value!));
        Assert.Empty(runner.Llamadas);
    }

    [Fact]
    public void Una_segunda_accion_sobre_el_mismo_proyecto_y_servidor_se_rechaza()
    {
        var servidor = $"servidor-{Guid.NewGuid():N}";

        Assert.True(AccionesDeComposeEnCurso.Tomar(servidor, "miapp", "pull"));
        Assert.False(AccionesDeComposeEnCurso.Tomar(servidor, "miapp", "up -d"));
        Assert.Equal("pull", AccionesDeComposeEnCurso.Que(servidor, "miapp"));
        Assert.True(AccionesDeComposeEnCurso.Tomar(servidor, "otro", "up -d"));
        Assert.True(AccionesDeComposeEnCurso.Tomar($"{servidor}-b", "miapp", "up -d"));

        AccionesDeComposeEnCurso.Soltar(servidor, "miapp");

        Assert.Null(AccionesDeComposeEnCurso.Que(servidor, "miapp"));
        Assert.True(AccionesDeComposeEnCurso.Tomar(servidor, "miapp", "up -d"));
    }

    [Fact]
    public async Task Un_archivo_que_no_esta_en_el_servidor_vuelve_como_no_ejecutado()
    {
        var runner = new RunnerFalso(
            exito: false, salida: "cmc:sin-archivo:/srv/miapp/compose.yaml");
        var control = new ControlDeDocker(runner);

        var r = await control.EjecutarComposeAsync(AccionDeCompose.PullYUp, Simple);

        Assert.Equal(DesenlaceDeCompose.NoSeEjecuto, r.Desenlace);
        Assert.Contains("no está en este servidor", r.Texto, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(AccionDeCompose.Stop, "stop")]
    [InlineData(AccionDeCompose.Start, "start")]
    [InlineData(AccionDeCompose.Restart, "restart")]
    public void Detener_iniciar_y_reiniciar_usan_los_mismos_archivos_sin_bajar_ni_recrear(
        AccionDeCompose accion, string verbo)
    {
        var guion = ComandosDeCompose.Armar(accion, Simple);

        Assert.Equal(verbo, ComandosDeCompose.Verbo(accion));
        Assert.Contains($"-f '/srv/miapp/compose.yaml' {verbo} 2>&1", guion, StringComparison.Ordinal);
        Assert.DoesNotContain(" pull", guion, StringComparison.Ordinal);
        Assert.DoesNotContain(" up -d", guion, StringComparison.Ordinal);
        Assert.DoesNotContain(" down", guion, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Leer_los_recursos_es_una_sola_llamada_con_tiempo_para_medir_los_volumenes()
    {
        var runner = new RunnerFalso(salida: "cmc:redes\n{\"Driver\":\"bridge\",\"Name\":\"bridge\"}");
        var control = new ControlDeDocker(runner, timeoutSeconds: 10);

        var leido = await control.LeerRecursosAsync();

        var llamada = Assert.Single(runner.Llamadas);
        Assert.True(llamada.ConSudo);
        Assert.Equal(60, llamada.Tiempo);
        Assert.Equal(RecursosDeDockerParser.Guion, llamada.Comando);
        Assert.True(leido.Success);
        Assert.Single(leido.Value!.Recursos);
    }

    [Fact]
    public async Task Leer_los_recursos_no_inspecciona_contenedores_ni_borra_nada()
    {
        var runner = new RunnerFalso(salida: string.Empty);
        var control = new ControlDeDocker(runner);

        await control.LeerRecursosAsync();

        var comando = Assert.Single(runner.Llamadas).Comando;
        Assert.DoesNotContain("inspect", comando, StringComparison.Ordinal);
        Assert.DoesNotContain("prune", comando, StringComparison.Ordinal);
        Assert.DoesNotContain(" rm ", comando, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Si_docker_no_contesto_nada_los_recursos_fallan_con_su_error()
    {
        var runner = new RunnerFalso(exito: false, salida: string.Empty, error: "Cannot connect to the Docker daemon");
        var control = new ControlDeDocker(runner);

        var leido = await control.LeerRecursosAsync();

        Assert.False(leido.Success);
        Assert.Equal("Cannot connect to the Docker daemon", leido.Error);
    }
}

public sealed class EtiquetasYListadoDeComposeTests
{
    [Fact]
    public void Las_etiquetas_traen_directorio_y_archivos()
    {
        var e = DockerPsParser.ParseEtiquetasDeCompose(
            "com.docker.compose.project=miapp,"
            + "com.docker.compose.project.working_dir=/srv/miapp,"
            + "com.docker.compose.project.config_files=/srv/miapp/compose.yaml,"
            + "com.docker.compose.service=web");

        Assert.Equal("miapp", e.Proyecto);
        Assert.Equal("web", e.Servicio);
        Assert.Equal("/srv/miapp", e.Directorio);
        Assert.Equal("/srv/miapp/compose.yaml", e.Archivos);
    }

    // docker ps junta las etiquetas con comas y config_files lleva las suyas.
    [Fact]
    public void Varios_archivos_en_la_etiqueta_no_se_pierden_entre_las_comas()
    {
        var e = DockerPsParser.ParseEtiquetasDeCompose(
            "com.docker.compose.project.config_files=/srv/miapp/a.yml,/srv/miapp/b.yml,"
            + "com.docker.compose.project=miapp");

        Assert.Equal("/srv/miapp/a.yml,/srv/miapp/b.yml", e.Archivos);
        Assert.Equal("miapp", e.Proyecto);
    }

    [Fact]
    public void Docker_ps_lleva_las_etiquetas_de_compose_al_contenedor()
    {
        const string salida =
            """{"ID":"abc","Names":"miapp-web-1","Image":"nginx","State":"running","Status":"Up","Ports":"","Labels":"com.docker.compose.project=miapp,com.docker.compose.project.working_dir=/srv/miapp,com.docker.compose.project.config_files=/srv/miapp/compose.yaml,com.docker.compose.service=web"}""";

        var c = Assert.Single(DockerPsParser.Parse(salida));

        Assert.Equal("miapp", c.ComposeProject);
        Assert.Equal("web", c.ComposeService);
        Assert.Equal("/srv/miapp", c.ComposeWorkingDir);
        Assert.Equal("/srv/miapp/compose.yaml", c.ComposeConfigFiles);
    }

    [Fact]
    public void Las_etiquetas_traen_los_archivos_de_entorno()
    {
        var e = DockerPsParser.ParseEtiquetasDeCompose(
            "com.docker.compose.project=miapp,"
            + "com.docker.compose.project.environment_file=/srv/miapp/.env,/srv/miapp/.env.prod");

        Assert.Equal("/srv/miapp/.env,/srv/miapp/.env.prod", e.ArchivosDeEntorno);
    }

    [Fact]
    public void Compose_ls_trae_estado_y_varios_archivos()
    {
        const string salida = """
            [{"Name":"miapp","Status":"exited(2)","ConfigFiles":"/srv/miapp/compose.yaml,/srv/miapp/compose.prod.yaml"}]
            """;

        var p = Assert.Single(ComposeParser.ParseProjects(salida));

        Assert.Equal("miapp", p.Name);
        Assert.Equal("exited(2)", p.Status);

        var proyecto = new ComposeProject(p.Name, p.FilePath, [], p.Status);

        Assert.Equal(
            ["/srv/miapp/compose.yaml", "/srv/miapp/compose.prod.yaml"], proyecto.ConfigFiles);
    }

    [Fact]
    public void Compose_ls_sin_archivos_deja_la_lista_vacia()
    {
        const string salida = """[{"Name":"miapp","Status":"exited(1)","ConfigFiles":""}]""";

        var p = Assert.Single(ComposeParser.ParseProjects(salida));

        Assert.Empty(new ComposeProject(p.Name, p.FilePath, []).ConfigFiles);
    }
}
