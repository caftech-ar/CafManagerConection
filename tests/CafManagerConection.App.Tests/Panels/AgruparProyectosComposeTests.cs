using CafManagerConection.App.Panels;
using CafManagerConection.App.Views;
using CafManagerConection.Platform;

namespace CafManagerConection.App.Tests.Panels;

public sealed class AgruparProyectosComposeTests
{
    private static ContainerInfo Contenedor(
        string nombre, string estado, string proyecto, string servicio) =>
        new("id-" + nombre, nombre, "img", estado, estado, [], proyecto, servicio);

    [Fact]
    public void Un_proyecto_sin_ningun_contenedor_igual_aparece_con_sus_servicios()
    {
        var todos = new List<ContainerInfo>();

        var proyectos = new List<ComposeProject>
        {
            new("miapp", "/srv/miapp/docker-compose.yml",
                [
                    new ComposeService("web", null, false),
                    new ComposeService("db", null, false),
                ]),
        };

        var agrupados = DockerPanel.Agrupar(todos, proyectos);

        var grupo = Assert.Single(agrupados);
        Assert.Equal("miapp", grupo.Nombre);
        Assert.Empty(grupo.Contenedores);
        Assert.Equal(["db", "web"], grupo.ServiciosSinContenedor.OrderBy(s => s));
    }

    [Fact]
    public void Un_servicio_borrado_aparece_junto_a_los_que_si_corren()
    {
        var todos = new List<ContainerInfo>
        {
            Contenedor("miapp-web-1", "running", "miapp", "web"),
        };

        var proyectos = new List<ComposeProject>
        {
            new("miapp", "/srv/miapp/docker-compose.yml",
                [
                    new ComposeService("web", "miapp-web-1", true),
                    new ComposeService("db", null, false),
                ]),
        };

        var agrupados = DockerPanel.Agrupar(todos, proyectos);

        var grupo = Assert.Single(agrupados);
        Assert.Single(grupo.Contenedores);
        Assert.Equal("db", Assert.Single(grupo.ServiciosSinContenedor));
    }

    [Fact]
    public void Sin_informacion_de_compose_agrupa_solo_por_contenedor_como_antes()
    {
        var todos = new List<ContainerInfo>
        {
            Contenedor("miapp-web-1", "running", "miapp", "web"),
            Contenedor("miapp-db-1", "exited", "miapp", "db"),
        };

        var agrupados = DockerPanel.Agrupar(todos, []);

        var grupo = Assert.Single(agrupados);
        Assert.Equal(2, grupo.Contenedores.Count);
        Assert.Empty(grupo.ServiciosSinContenedor);
    }

    [Fact]
    public void Los_contenedores_sueltos_no_forman_grupo()
    {
        var todos = new List<ContainerInfo>
        {
            new("id-1", "suelto", "img", "running", "running", []),
        };

        Assert.Empty(DockerPanel.Agrupar(todos, []));
    }

    [Fact]
    public void Los_proyectos_salen_ordenados_por_nombre()
    {
        var proyectos = new List<ComposeProject>
        {
            new("zeta", "/srv/zeta/compose.yml", [new ComposeService("web", null, false)]),
            new("alfa", "/srv/alfa/compose.yml", [new ComposeService("web", null, false)]),
        };

        var agrupados = DockerPanel.Agrupar([], proyectos);

        Assert.Equal(["alfa", "zeta"], agrupados.Select(g => g.Nombre));
    }

    [Fact]
    public void Un_up_arranca_los_detenidos_y_los_que_nunca_tuvieron_contenedor()
    {
        var todos = new List<ContainerInfo>
        {
            Contenedor("miapp-web-1", "running", "miapp", "web"),
            Contenedor("miapp-worker-1", "exited", "miapp", "worker"),
            Contenedor("otro-db-1", "exited", "otro", "db"),
        };

        var proyectos = new List<ComposeProject>
        {
            new("miapp", "/srv/miapp/docker-compose.yml",
                [
                    new ComposeService("web", "miapp-web-1", true),
                    new ComposeService("worker", "miapp-worker-1", false),
                    new ComposeService("cache", null, false),
                ]),
        };

        Assert.Equal(
            ["cache", "worker"], DockerPanel.ServiciosQueArrancan("miapp", todos, proyectos));
    }

    [Fact]
    public void Si_todo_corre_un_up_no_arranca_nada_nuevo()
    {
        var todos = new List<ContainerInfo> { Contenedor("miapp-web-1", "running", "miapp", "web") };

        Assert.Empty(DockerPanel.ServiciosQueArrancan("miapp", todos, []));
    }

    [Theory]
    [InlineData("ghcr.io/org/equipo/api:v0.3.4", "api:v0.3.4")]
    [InlineData("registro.example.com:5000/api:latest", "api:latest")]
    [InlineData("nginx:alpine", "nginx:alpine")]
    [InlineData("ghcr.io/org/api@sha256:0123456789abcdef0123", "api@0123456789ab")]
    [InlineData("sha256:0123456789abcdef0123", "0123456789ab")]
    public void La_imagen_se_abrevia_al_nombre_con_su_etiqueta(string imagen, string esperada)
    {
        Assert.Equal(esperada, DockerPanel.ImagenCorta(imagen));
    }

    [Theory]
    [InlineData(AlcanceDePuerto.Expuesto, "0.0.0.0", "8093", "8080/tcp", "8093→8080")]
    [InlineData(AlcanceDePuerto.Expuesto, "0.0.0.0", "80", "80/tcp", "80")]
    [InlineData(AlcanceDePuerto.Local, "127.0.0.1", "5353", "53/udp", "5353→53/udp")]
    [InlineData(AlcanceDePuerto.Interno, null, null, "443/tcp", "443")]
    public void El_puerto_se_muestra_corto(
        AlcanceDePuerto alcance, string? direccion, string? publicado, string interno, string esperado)
    {
        Assert.Equal(
            esperado, DockerPanel.PuertoCorto(new PuertoDeContenedor(alcance, direccion, publicado, interno)));
    }

    [Fact]
    public void La_ayuda_del_puerto_dice_desde_donde_se_llega()
    {
        Assert.Equal(
            "Sólo local: 127.0.0.1:8092 → 8080/tcp",
            DockerPanel.DescribirPuerto(new PuertoDeContenedor(AlcanceDePuerto.Local, "127.0.0.1", "8092", "8080/tcp")));
        Assert.StartsWith(
            "Interno: 80/tcp",
            DockerPanel.DescribirPuerto(new PuertoDeContenedor(AlcanceDePuerto.Interno, null, null, "80/tcp")),
            StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("", true)]
    [InlineData("API", true)]
    [InlineData("postgres", true)]
    [InlineData("miapp-api", true)]
    [InlineData("redis", false)]
    public void El_buscador_mira_el_servicio_el_nombre_y_la_imagen(string buscado, bool coincide)
    {
        var c = new ContainerInfo("1", "miapp-api-1", "postgres:16", "running", "Up", [], "miapp", "api");

        Assert.Equal(coincide, DockerPanel.Coincide(c, buscado));
    }

    [Theory]
    [InlineData("service_completed_successfully", "api espera a que migrate termine bien")]
    [InlineData("service_healthy", "api espera a que migrate esté sano")]
    [InlineData("service_started", "api espera a que migrate arranque")]
    [InlineData("otra_cosa", "api espera a migrate (otra_cosa)")]
    public void Cada_dependencia_se_dice_en_castellano(string condicion, string esperada)
    {
        Assert.Equal(esperada, StackWindow.QueEspera("api", "migrate", condicion));
    }

    private static ServicioDelStack Servicio(
        string estado, string status, string? salud = null, int codigo = 0,
        string? origen = null, string? version = null, string? revision = null) =>
        new(
            new ContainerInfo("1", "miapp-api-1", "img", estado, status, [], "miapp", "api"),
            salud, null, null, codigo, 0, null, null, [], [], origen, version, revision);

    [Theory]
    [InlineData("running", "Up (healthy)", "healthy", 0, "corriendo · sano")]
    [InlineData("running", "Up", null, 0, "corriendo")]
    [InlineData("exited", "Exited (0)", null, 0, "terminó bien")]
    [InlineData("exited", "Exited (1)", null, 1, "detenido con código 1")]
    [InlineData("created", "created", null, 0, "created")]
    public void El_estado_del_servicio_se_dice_en_una_frase(
        string estado, string status, string? salud, int codigo, string esperado)
    {
        Assert.Equal(esperado, StackWindow.EstadoDe(Servicio(estado, status, salud, codigo)));
    }

    [Fact]
    public void El_origen_de_la_imagen_junta_repositorio_version_y_commit_corto()
    {
        var s = Servicio("running", "Up", origen: "https://example.org/org/api", version: "1.2.0",
            revision: "0123456789abcdef0123");

        Assert.Equal(
            "https://example.org/org/api · versión 1.2.0 · commit 0123456789ab", StackWindow.Origen(s));
        Assert.Null(StackWindow.Origen(Servicio("running", "Up")));
    }

    private static RecursoDeDocker Recurso(ClaseDeRecurso clase, string nombre, long? bytes, UsoDeRecurso uso) =>
        new(clase, nombre, string.Empty, bytes, uso);

    [Fact]
    public void Una_clase_toma_los_totales_de_docker_y_cuenta_lo_que_no_se_usa()
    {
        var recursos = new RecursosDeDocker(
            null,
            [
                Recurso(ClaseDeRecurso.Imagen, "a", 300, UsoDeRecurso.EnUso),
                Recurso(ClaseDeRecurso.Imagen, "b", 200, UsoDeRecurso.SinUso),
                Recurso(ClaseDeRecurso.Red, "bridge", null, UsoDeRecurso.Sistema),
                Recurso(ClaseDeRecurso.Red, "miapp_default", null, UsoDeRecurso.EnUso),
            ],
            [new TotalDeRecurso(ClaseDeRecurso.Imagen, 2, 1, 450, 200)],
            []);

        var imagenes = RecursosDeDockerPanel.Resumir(ClaseDeRecurso.Imagen, recursos);
        Assert.Equal(new RecursosDeDockerPanel.ResumenDeClase(ClaseDeRecurso.Imagen, 2, 1, 450, 200), imagenes);
        Assert.False(imagenes.EstaBien);

        var redes = RecursosDeDockerPanel.Resumir(ClaseDeRecurso.Red, recursos);
        Assert.Equal(new RecursosDeDockerPanel.ResumenDeClase(ClaseDeRecurso.Red, 2, 0, 0, 0), redes);
        Assert.True(redes.EstaBien);
    }

    [Fact]
    public void Primero_va_lo_que_no_se_usa_despues_lo_mas_grande_y_al_final_lo_del_sistema()
    {
        RecursoDeDocker[] recursos =
        [
            Recurso(ClaseDeRecurso.Volumen, "chico", 10, UsoDeRecurso.EnUso),
            Recurso(ClaseDeRecurso.Volumen, "sistema", 99, UsoDeRecurso.Sistema),
            Recurso(ClaseDeRecurso.Volumen, "grande", 500, UsoDeRecurso.EnUso),
            Recurso(ClaseDeRecurso.Volumen, "huerfano", 1, UsoDeRecurso.SinUso),
            Recurso(ClaseDeRecurso.Imagen, "otra-clase", 1000, UsoDeRecurso.SinUso),
        ];

        Assert.Equal(
            ["huerfano", "grande", "chico", "sistema"],
            RecursosDeDockerPanel.EnOrden(recursos, ClaseDeRecurso.Volumen).Select(r => r.Nombre));
    }

    [Theory]
    [InlineData(ClaseDeRecurso.Contenedor, UsoDeRecurso.EnUso, "corriendo")]
    [InlineData(ClaseDeRecurso.Contenedor, UsoDeRecurso.SinUso, "detenido")]
    [InlineData(ClaseDeRecurso.Imagen, UsoDeRecurso.EnUso, "en uso")]
    [InlineData(ClaseDeRecurso.Volumen, UsoDeRecurso.SinUso, "sin uso")]
    [InlineData(ClaseDeRecurso.Red, UsoDeRecurso.Sistema, "del sistema")]
    public void El_uso_se_dice_segun_la_clase(ClaseDeRecurso clase, UsoDeRecurso uso, string esperado)
    {
        Assert.Equal(esperado, RecursosDeDockerPanel.EstadoDe(clase, uso));
    }

    [Theory]
    [InlineData(ClaseDeRecurso.Contenedor, 2, 0L, "2 detenido(s)")]
    [InlineData(ClaseDeRecurso.Imagen, 3, 0L, "3 sin uso")]
    [InlineData(ClaseDeRecurso.Cache, 0, 500L, "se puede liberar")]
    [InlineData(ClaseDeRecurso.Volumen, 0, 0L, "todo en uso")]
    public void El_estado_de_una_clase_dice_que_sobra(ClaseDeRecurso clase, int sinUso, long recuperable, string esperado)
    {
        var resumen = new RecursosDeDockerPanel.ResumenDeClase(clase, 5, sinUso, 1000, recuperable);

        Assert.Equal(esperado, RecursosDeDockerPanel.EstadoDeClase(resumen));
    }
}
