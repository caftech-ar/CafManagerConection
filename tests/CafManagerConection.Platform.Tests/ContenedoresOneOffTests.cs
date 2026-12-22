using CafManagerConection.Platform;

namespace CafManagerConection.Platform.Tests;

public sealed class ContenedoresOneOffTests
{
    private static string LineaDeServicio(string id, string nombre, string servicio, string oneoff) =>
        $"[\"{id}\",\"/{nombre}\",\"img:1\",\"running\",null,\"2026-12-20T10:00:00Z\",\"0001-01-01T00:00:00Z\",0,0,\"no\","
        + $"\"{servicio}\",\"/srv/miapp\",\"/srv/miapp/compose.yaml\",\"\",\"5.1.4\",\"\",\"\",\"\",\"\","
        + $"[\"miapp_default\",null],{{}},\"{oneoff}\"]";

    private static ContainerInfo Contenedor(
        string id, string nombre, string servicio, string directorio, bool oneOff = false) =>
        new(
            id, nombre, "img:1", "running", "Up", [],
            ComposeProject: "miapp",
            ComposeService: servicio,
            ComposeWorkingDir: directorio,
            ComposeConfigFiles: $"{directorio}/compose.yaml",
            ComposeOneOff: oneOff);

    [Theory]
    [InlineData("com.docker.compose.oneoff=True", true)]
    [InlineData("com.docker.compose.oneoff=true", true)]
    [InlineData("com.docker.compose.oneoff=False", false)]
    [InlineData("com.docker.compose.project=miapp", false)]
    public void La_etiqueta_oneoff_marca_los_contenedores_de_docker_compose_run(string etiquetas, bool esperado) =>
        Assert.Equal(esperado, DockerPsParser.ParseEtiquetasDeCompose(etiquetas).OneOff);

    [Fact]
    public void Docker_ps_lleva_la_marca_oneoff_al_contenedor()
    {
        const string salida =
            """{"ID":"abc","Names":"miapp-web-run-1","Image":"nginx","State":"exited","Status":"Exited (0)","Ports":"","Labels":"com.docker.compose.project=miapp,com.docker.compose.service=web,com.docker.compose.oneoff=True"}""";

        var c = Assert.Single(DockerPsParser.Parse(salida));

        Assert.True(c.ComposeOneOff);
        Assert.Equal("web", c.ComposeService);
    }

    [Fact]
    public void La_lectura_de_etiquetas_pide_y_lee_seis_valores()
    {
        const string salida = """
            ["abc","/miapp-web-1","/srv/miapp","/srv/miapp/compose.yaml","","False"]
            ["def","/miapp-web-run-1","/srv/otro","/srv/otro/compose.yaml","","True"]
            ["ghi","/miapp-db-1","/srv/miapp","/srv/miapp/compose.yaml",""]
            """;

        var leidos = ControlDeDocker.LeerEtiquetas("miapp", salida);

        Assert.Equal(["miapp-web-1", "miapp-web-run-1"], leidos.Select(c => c.Name));
        Assert.False(leidos[0].ComposeOneOff);
        Assert.True(leidos[1].ComposeOneOff);
    }

    [Fact]
    public async Task El_formato_de_las_etiquetas_incluye_oneoff()
    {
        var runner = new EjecutorQueAnota();
        var control = new ControlDeDocker(runner);

        await control.ResolverDestinoAsync("miapp", []);

        Assert.Contains("com.docker.compose.oneoff", Assert.Single(runner.Comandos), StringComparison.Ordinal);
    }

    [Fact]
    public void Un_oneoff_no_es_un_servicio_de_la_ficha_del_stack()
    {
        var salida = string.Join(
            '\n',
            LineaDeServicio("a", "miapp-web-1", "web", "False"),
            LineaDeServicio("b", "miapp-web-run-1", "web", "True"),
            LineaDeServicio("c", "miapp-db-1", "db", "False"));

        var servicios = ControlDeDocker.LeerServicios("miapp", salida);

        Assert.Equal(["db", "web"], servicios.Select(s => s.Servicio));
        Assert.DoesNotContain(servicios, s => s.Contenedor.ComposeOneOff);
        Assert.Equal(["miapp-db-1", "miapp-web-1"], servicios.Select(s => s.Contenedor.Name));
    }

    [Fact]
    public void Una_linea_de_servicio_con_menos_valores_se_descarta()
    {
        var corta = LineaDeServicio("a", "miapp-web-1", "web", "False").Replace(",\"False\"]", "]", StringComparison.Ordinal);

        Assert.Empty(ControlDeDocker.LeerServicios("miapp", corta));
    }

    [Fact]
    public void El_destino_ignora_un_oneoff_detenido_con_otro_directorio()
    {
        var contenedores = new[]
        {
            Contenedor("1", "miapp-web-1", "web", "/srv/miapp"),
            Contenedor("2", "miapp-db-1", "db", "/srv/miapp"),
            Contenedor("3", "miapp-web-run-1", "web", "/srv/otro", oneOff: true),
        };

        var destino = DestinoDeCompose.Resolver("miapp", [], contenedores);

        Assert.Equal("/srv/miapp", destino.Directorio);
        Assert.Equal(["/srv/miapp/compose.yaml"], destino.Archivos);
        Assert.Null(ComandosDeCompose.Validar(destino));
    }

    [Fact]
    public void La_discrepancia_entre_contenedores_normales_nombra_al_distinto_y_como_quitarlo()
    {
        var contenedores = new[]
        {
            Contenedor("1", "miapp-web-1", "web", "/srv/miapp"),
            Contenedor("2", "miapp-db-1", "db", "/srv/miapp"),
            Contenedor("3", "miapp-cache-1", "cache", "/srv/viejo"),
        };

        var problema = ComandosDeCompose.Validar(DestinoDeCompose.Resolver("miapp", [], contenedores));

        Assert.NotNull(problema);
        Assert.Contains("El distinto es «miapp-cache-1»", problema, StringComparison.Ordinal);
        Assert.Contains("docker rm miapp-cache-1", problema, StringComparison.Ordinal);
        Assert.Contains("docker stop", problema, StringComparison.Ordinal);
    }

    [Fact]
    public void Si_ningun_valor_se_repite_mas_que_otro_todos_son_candidatos()
    {
        var contenedores = new[]
        {
            Contenedor("1", "miapp-web-1", "web", "/srv/miapp"),
            Contenedor("2", "miapp-db-1", "db", "/srv/viejo"),
        };

        var problema = ComandosDeCompose.Validar(DestinoDeCompose.Resolver("miapp", [], contenedores));

        Assert.NotNull(problema);
        Assert.Contains("Los distintos son", problema, StringComparison.Ordinal);
        Assert.Contains("docker rm miapp-web-1", problema, StringComparison.Ordinal);
        Assert.Contains("docker rm miapp-db-1", problema, StringComparison.Ordinal);
    }

    [Fact]
    public void Un_oneoff_no_ocupa_el_lugar_del_servicio_en_la_correlacion()
    {
        var contenedores = new[]
        {
            Contenedor("1", "miapp-web-run-1", "web", "/srv/miapp", oneOff: true),
            Contenedor("2", "miapp-web-1", "web", "/srv/miapp"),
        };

        var servicio = Assert.Single(ComposeParser.Correlate("miapp", ["web"], contenedores));

        Assert.Equal("miapp-web-1", servicio.ContainerName);
    }

    [Fact]
    public void Si_solo_hay_un_oneoff_el_servicio_queda_sin_contenedor()
    {
        var contenedores = new[]
        {
            Contenedor("1", "miapp-web-run-1", "web", "/srv/miapp", oneOff: true),
        };

        var servicio = Assert.Single(ComposeParser.Correlate("miapp", ["web"], contenedores));

        Assert.Null(servicio.ContainerName);
        Assert.False(servicio.IsRunning);
    }

    /// <summary>Un ejecutor que anota cada comando y contesta vacío.</summary>
    private sealed class EjecutorQueAnota : CafManagerConection.UseCases.Abstractions.IEjecutorConPrivilegios
    {
        public List<string> Comandos { get; } = [];

        /// <inheritdoc />
        public Task<(bool Success, string Output, string Error)> RunAsync(
            string command, int timeoutSeconds, CancellationToken ct = default)
        {
            Comandos.Add(command);
            return Task.FromResult((true, string.Empty, string.Empty));
        }

        /// <inheritdoc />
        public Task<(bool Success, string Output, string Error)> RunWithSudoAsync(
            string command, int timeoutSeconds, CancellationToken ct = default) =>
            RunAsync(command, timeoutSeconds, ct);
    }
}
