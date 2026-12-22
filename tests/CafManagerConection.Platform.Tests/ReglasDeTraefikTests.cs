using CafManagerConection.Platform;

namespace CafManagerConection.Platform.Tests;

public sealed class ReglasDeTraefikTests
{
    private const string Regla = "Host(`app.example.com`) && PathPrefix(`/api`)";

    [Fact]
    public void Las_etiquetas_como_json_traen_la_regla_completa()
    {
        const string json = """
            {"com.docker.compose.project":"miapp","traefik.enable":"true","traefik.http.routers.web.rule":"Host(`app.example.com`) && PathPrefix(`/api`)"}
            """;

        Assert.Equal([Regla], DockerPsParser.ParseReglasDeTraefikDeJson(json));
    }

    [Fact]
    public void La_coma_y_el_signo_igual_de_la_regla_no_la_cortan()
    {
        const string json = """
            {"traefik.http.routers.web.rule":"Host(`a.example.com`, `b.example.com`) && Query(`x=1`)"}
            """;

        Assert.Equal(
            ["Host(`a.example.com`, `b.example.com`) && Query(`x=1`)"],
            DockerPsParser.ParseReglasDeTraefikDeJson(json));
    }

    [Fact]
    public void Las_reglas_salen_ordenadas_por_router_y_sin_repetir()
    {
        const string json = """
            {"traefik.http.routers.web-secure.rule":"Host(`app.example.com`)","traefik.http.routers.admin.rule":"Host(`admin.example.org`)","traefik.http.routers.web.rule":"Host(`app.example.com`)"}
            """;

        Assert.Equal(
            ["Host(`admin.example.org`)", "Host(`app.example.com`)"],
            DockerPsParser.ParseReglasDeTraefikDeJson(json));
    }

    [Theory]
    [InlineData("null")]
    [InlineData("")]
    [InlineData("<no value>")]
    [InlineData("{}")]
    [InlineData("{\"traefik.enable\":\"true\"}")]
    [InlineData("{\"traefik.tcp.routers.db.rule\":\"HostSNI(`db.example.com`)\"}")]
    [InlineData("{\"traefik.http.routers..rule\":\"Host(`app.example.com`)\"}")]
    [InlineData("{\"traefik.http.routers.web.rule.extra\":\"Host(`app.example.com`)\"}")]
    [InlineData("{\"traefik.http.routers.web.rule\":\"   \"}")]
    [InlineData("{\"traefik.http.routers.web.rule\":5}")]
    [InlineData("{no es json")]
    public void Sin_una_regla_http_no_hay_dominio(string json) =>
        Assert.Empty(DockerPsParser.ParseReglasDeTraefikDeJson(json));

    [Fact]
    public void La_columna_labels_de_docker_ps_trae_la_regla_aunque_lleve_comas_y_signos_igual()
    {
        const string etiquetas =
            "com.docker.compose.project=miapp,traefik.enable=true,"
            + "traefik.http.routers.web.rule=Host(`a.example.com`, `b.example.com`) && Query(`k=v`),"
            + "traefik.http.routers.web.tls=true";

        Assert.Equal(
            ["Host(`a.example.com`, `b.example.com`) && Query(`k=v`)"],
            DockerPsParser.ParseReglasDeTraefik(etiquetas));
    }

    [Fact]
    public void Sin_etiquetas_la_columna_no_trae_reglas() =>
        Assert.Empty(DockerPsParser.ParseReglasDeTraefik(string.Empty));

    [Fact]
    public void Docker_ps_lleva_el_dominio_y_la_ruta_al_contenedor()
    {
        const string salida = """
            {"ID":"abc","Names":"miapp-web-1","Image":"nginx","State":"running","Status":"Up","Ports":"","Labels":"com.docker.compose.project=miapp,traefik.http.routers.web.rule=Host(`app.example.com`) && PathPrefix(`/api`),traefik.http.routers.web.tls=true"}
            """;

        var c = Assert.Single(DockerPsParser.Parse(salida));

        Assert.Equal([Regla], c.ReglasDeTraefik);
        Assert.Equal(Regla, c.DominioYRuta);
    }

    [Fact]
    public void Un_contenedor_sin_etiquetas_de_proxy_no_tiene_dominio()
    {
        const string salida = """
            {"ID":"abc","Names":"miapp-db-1","Image":"postgres","State":"running","Status":"Up","Ports":"","Labels":"com.docker.compose.project=miapp"}
            """;

        var c = Assert.Single(DockerPsParser.Parse(salida));

        Assert.Equal(string.Empty, c.DominioYRuta);
    }

    [Fact]
    public void Varias_reglas_se_juntan_en_una_sola_celda()
    {
        var c = new ContainerInfo(
            "abc", "miapp-web-1", "nginx", "running", "Up", [],
            ReglasDeTraefik: ["Host(`app.example.com`)", "Host(`admin.example.org`)"]);

        Assert.Equal("Host(`app.example.com`) · Host(`admin.example.org`)", c.DominioYRuta);
    }

    [Fact]
    public void La_ficha_lee_las_reglas_de_la_seccion_de_etiquetas()
    {
        var salida =
            "cmc:resumen\n/miapp-web-1|nginx|running|0|2026-08-23T11:04:18Z|no|/|nginx\n"
            + "cmc:etiquetas\n"
            + "{\"traefik.http.routers.web.rule\":\"Host(`app.example.com`) && PathPrefix(`/api`)\"}\n"
            + "cmc:registro\ninfo: listo";

        var d = DetalleDeContenedor.Interpretar("miapp-web-1", salida);

        Assert.Equal([Regla], d.ReglasDeTraefik);
    }

    [Fact]
    public void La_ficha_sin_etiquetas_no_trae_reglas()
    {
        var d = DetalleDeContenedor.Interpretar(
            "miapp-web-1", "cmc:resumen\n/miapp-web-1|nginx|running|0|2026-08-23T11:04:18Z|no|/|nginx\ncmc:etiquetas\nnull\n");

        Assert.Empty(d.ReglasDeTraefik);
    }

    [Fact]
    public async Task La_ficha_pide_las_etiquetas_como_json_y_no_el_entorno()
    {
        var ejecutor = new EjecutorQueAnota();
        var control = new ControlDeDocker(ejecutor);

        await control.GetDetalleAsync("miapp-web-1");

        var comando = Assert.Single(ejecutor.Comandos);
        Assert.Contains("cmc:etiquetas", comando, StringComparison.Ordinal);
        Assert.Contains("{{json .Config.Labels}}", comando, StringComparison.Ordinal);
        Assert.DoesNotContain(".Env", comando, StringComparison.Ordinal);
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
