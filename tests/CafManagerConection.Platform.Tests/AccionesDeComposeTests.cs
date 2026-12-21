using CafManagerConection.Platform;
using CafManagerConection.UseCases.Abstractions;

namespace CafManagerConection.Platform.Tests;

public sealed class AccionesDeComposeTests
{
    private sealed class RunnerFalso(bool exito = true, string salida = "listo", string error = "")
        : IEjecutorConPrivilegios
    {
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
            false, "cmc:sin-archivo:/srv/miapp/compose.yaml\n", string.Empty);

        Assert.Equal(DesenlaceDeCompose.NoSeEjecuto, r.Desenlace);
        Assert.Contains("/srv/miapp/compose.yaml", r.Texto, StringComparison.Ordinal);
        Assert.DoesNotContain("cmc:", r.Texto, StringComparison.Ordinal);
    }

    [Fact]
    public void Si_termino_bien_devuelve_la_salida_entera()
    {
        var r = ComandosDeCompose.Interpretar(
            true, "$ docker compose pull\n web Pulled\n db Pulled\n", string.Empty);

        Assert.True(r.Exito);
        Assert.Contains("web Pulled", r.Texto, StringComparison.Ordinal);
        Assert.Contains("db Pulled", r.Texto, StringComparison.Ordinal);
    }

    [Fact]
    public void Si_fallo_junta_la_salida_y_el_error()
    {
        var r = ComandosDeCompose.Interpretar(
            false, "$ docker compose pull\n web Error", "manifest unknown");

        Assert.Equal(DesenlaceDeCompose.Fallo, r.Desenlace);
        Assert.Contains("web Error", r.Texto, StringComparison.Ordinal);
        Assert.Contains("manifest unknown", r.Texto, StringComparison.Ordinal);
    }

    [Fact]
    public void Un_fallo_mudo_igual_dice_algo() =>
        Assert.False(string.IsNullOrWhiteSpace(
            ComandosDeCompose.Interpretar(false, string.Empty, string.Empty).Texto));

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
    public async Task Un_archivo_borrado_en_el_servidor_vuelve_como_no_ejecutado()
    {
        var runner = new RunnerFalso(
            exito: false, salida: "cmc:sin-archivo:/srv/miapp/compose.yaml");
        var control = new ControlDeDocker(runner);

        var r = await control.EjecutarComposeAsync(AccionDeCompose.PullYUp, Simple);

        Assert.Equal(DesenlaceDeCompose.NoSeEjecuto, r.Desenlace);
        Assert.Contains("ya no existe", r.Texto, StringComparison.Ordinal);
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
