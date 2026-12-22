using CafManagerConection.App.Panels;
using CafManagerConection.Platform;
using CafManagerConection.UseCases.Abstractions;

namespace CafManagerConection.App.Tests.Panels;

public sealed class RegistroDeContenedorYOneOffTests
{
    private static readonly DestinoDeCompose Destino = new(
        "miapp", ["/srv/miapp/compose.yaml"], "/srv/miapp");

    /// <summary>Un ejecutor que contesta siempre lo mismo y, si se pide, también sigue registros anotando el comando.</summary>
    private class EjecutorFalso(string salida = "") : IEjecutorConPrivilegios
    {
        public List<string> Seguimientos { get; } = [];

        /// <inheritdoc />
        public Task<(bool Success, string Output, string Error)> RunAsync(
            string command, int timeoutSeconds, CancellationToken ct = default) =>
            Task.FromResult((true, salida, string.Empty));

        /// <inheritdoc />
        public Task<(bool Success, string Output, string Error)> RunWithSudoAsync(
            string command, int timeoutSeconds, CancellationToken ct = default) =>
            RunAsync(command, timeoutSeconds, ct);
    }

    private sealed class EjecutorConCanal(string salida = "") : EjecutorFalso(salida), ISeguidorDeRegistro
    {
        /// <inheritdoc />
        public Task<IAsyncDisposable> SeguirAsync(
            string command, Action<string> onLinea, Action<string?> onCerrado, CancellationToken ct = default)
        {
            Seguimientos.Add(command);

            return Task.FromResult<IAsyncDisposable>(new CanalFalso());
        }
    }

    private sealed class CanalFalso : IAsyncDisposable
    {
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private static ContainerInfo Contenedor(
        string nombre, string estado, string servicio, bool oneOff = false) =>
        new("id-" + nombre, nombre, "img", estado, estado, [], "miapp", servicio, ComposeOneOff: oneOff);

    private static string LineaDeServicio(string nombre, string servicio, string oneoff) =>
        $"[\"id-{nombre}\",\"/{nombre}\",\"img:1\",\"running\",null,\"2026-12-20T10:00:00Z\",\"0001-01-01T00:00:00Z\",0,0,\"no\","
        + $"\"{servicio}\",\"/srv/miapp\",\"/srv/miapp/compose.yaml\",\"\",\"5.1.4\",\"\",\"\",\"\",\"\","
        + $"[\"miapp_default\",null],{{}},\"{oneoff}\"]";

    [Fact]
    public void Los_contenedores_one_off_no_son_servicios_del_grupo()
    {
        var todos = new List<ContainerInfo>
        {
            Contenedor("miapp-web-1", "running", "web"),
            Contenedor("miapp-db-1", "running", "db"),
            Contenedor("miapp-web-run-1", "exited", "web", oneOff: true),
        };

        var grupo = Assert.Single(DockerPanel.Agrupar(todos, []));

        Assert.Equal(3, grupo.Contenedores.Count);
        Assert.Equal(["miapp-db-1", "miapp-web-1"], grupo.Servicios.Select(c => c.Name).Order());
    }

    [Fact]
    public void Un_one_off_detenido_no_se_ofrece_como_servicio_que_arranca()
    {
        var todos = new List<ContainerInfo>
        {
            Contenedor("miapp-web-1", "running", "web"),
            Contenedor("miapp-db-1", "exited", "db"),
            Contenedor("miapp-web-run-1", "exited", "web", oneOff: true),
        };

        Assert.Equal(["db"], DockerPanel.ServiciosQueArrancan("miapp", todos, []));
    }

    [Fact]
    public void Buscar_un_dominio_encuentra_al_contenedor_que_lo_publica()
    {
        var c = new ContainerInfo(
            "id-1", "miapp-web-1", "nginx", "running", "Up", [],
            ReglasDeTraefik: ["Host(`app.example.com`) && PathPrefix(`/api`)"]);

        Assert.True(DockerPanel.Coincide(c, "app.example.com"));
        Assert.False(DockerPanel.Coincide(c, "otro.example.org"));
    }

    [Fact]
    public void La_fuente_de_un_contenedor_se_titula_con_su_nombre_y_pide_doscientas_lineas()
    {
        var fuente = new RegistroDeContenedor(new ControlDeDocker(new EjecutorFalso()), "miapp-web-1");

        Assert.Equal("Registro de miapp-web-1", fuente.Titulo);
        Assert.Equal(ComandosDeRegistro.LineasPorOmision, fuente.Opciones.Lineas);
    }

    [Fact]
    public async Task La_fuente_de_un_contenedor_declara_docker_logs_y_no_ofrece_servicios()
    {
        var fuente = new RegistroDeContenedor(new ControlDeDocker(new EjecutorFalso()), "miapp-web-1");

        var archivos = await fuente.ArchivosAsync();

        Assert.Equal("docker logs · miapp-web-1", Assert.Single(archivos).Ruta);
        Assert.Empty(await fuente.ServiciosAsync());
    }

    [Fact]
    public async Task Sin_canal_en_vivo_la_fuente_no_sigue_y_dice_por_que()
    {
        var fuente = new RegistroDeContenedor(new ControlDeDocker(new EjecutorFalso()), "miapp-web-1");

        var canal = await fuente.SeguirAsync(_ => { }, _ => { });

        Assert.False(fuente.SeguirIncluyeLoPrevio);
        Assert.Null(canal);
        Assert.False(string.IsNullOrEmpty(fuente.PorQueNoSigue));
    }

    [Fact]
    public async Task Con_canal_en_vivo_la_fuente_sigue_con_las_opciones_elegidas()
    {
        var ejecutor = new EjecutorConCanal();
        var fuente = new RegistroDeContenedor(new ControlDeDocker(ejecutor), "miapp-web-1")
        {
            Opciones = new OpcionesDeRegistro(100, "1h", ConHora: true),
        };

        await using var canal = await fuente.SeguirAsync(_ => { }, _ => { });

        Assert.True(fuente.SeguirIncluyeLoPrevio);
        Assert.NotNull(canal);
        Assert.Contains(
            "exec $s docker logs -f --tail 100 --since 1h -t", Assert.Single(ejecutor.Seguimientos), StringComparison.Ordinal);
    }

    [Fact]
    public async Task La_fuente_del_stack_ofrece_sus_servicios_sin_los_one_off()
    {
        var salida = string.Join(
            '\n',
            LineaDeServicio("miapp-web-1", "web", "False"),
            LineaDeServicio("miapp-web-run-1", "web", "True"),
            LineaDeServicio("miapp-db-1", "db", "False"));

        var fuente = new RegistroDelStack(new ControlDeDocker(new EjecutorFalso(salida)), Destino);

        Assert.Equal(["db", "web"], await fuente.ServiciosAsync());
    }

    [Fact]
    public async Task La_fuente_del_stack_declara_lo_que_mira_y_sigue_con_las_opciones_elegidas()
    {
        var ejecutor = new EjecutorConCanal();
        var fuente = new RegistroDelStack(new ControlDeDocker(ejecutor), Destino)
        {
            Opciones = new OpcionesDeRegistro(Servicio: "api"),
        };

        var archivos = await fuente.ArchivosAsync();
        await using var canal = await fuente.SeguirAsync(_ => { }, _ => { });

        Assert.Equal("docker compose logs · miapp", Assert.Single(archivos).Ruta);
        Assert.True(fuente.SeguirIncluyeLoPrevio);
        Assert.Contains(" logs -f --tail 200 ", Assert.Single(ejecutor.Seguimientos), StringComparison.Ordinal);
    }
}
