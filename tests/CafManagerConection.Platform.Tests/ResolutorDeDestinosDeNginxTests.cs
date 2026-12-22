using CafManagerConection.Platform;

namespace CafManagerConection.Platform.Tests;

public sealed class ResolutorDeDestinosDeNginxTests
{
    private static ListeningPort Escucha(
        string direccion,
        int puerto,
        string? proceso = "app",
        int pid = 100,
        string usuario = "www-data",
        string protocolo = "tcp") =>
        new(protocolo, direccion, puerto, proceso, pid, usuario);

    private static PuertoDeContenedor Publica(string direccion, string puerto) =>
        new(PuertoDeContenedor.AlcanceDe(direccion), direccion, puerto, "80/tcp");

    private static ContainerInfo Contenedor(
        string nombre,
        string estado = "running",
        string status = "Up 3 minutes",
        string? servicio = null,
        params PuertoDeContenedor[] puertos) =>
        new(
            "id-" + nombre,
            nombre,
            "imagen",
            estado,
            status,
            puertos.Select(p => $"{p.Direccion}:{p.Publicado}->{p.Interno}").ToList(),
            ComposeService: servicio,
            Puertos: puertos);

    private static RutaComprobada Comprobar(
        string destino,
        IReadOnlyList<ListeningPort>? puertos = null,
        IReadOnlyList<ContainerInfo>? contenedores = null,
        bool nginxEnContenedor = false,
        IReadOnlyList<UpstreamDeNginx>? upstreams = null) =>
        ResolutorDeDestinosDeNginx.Comprobar(
            DestinoDeNginx.Resolver(destino, upstreams ?? []),
            puertos ?? [],
            contenedores ?? [],
            nginxEnContenedor);

    private static ComprobacionDeDestino Unica(RutaComprobada ruta) => Assert.Single(ruta.Destinos);

    [Fact]
    public void Una_direccion_con_alguien_escuchando_dice_proceso_pid_y_usuario()
    {
        var ruta = Comprobar(
            "http://127.0.0.1:8080",
            [Escucha("127.0.0.1", 8080, "node", 42, "app")]);

        var destino = Unica(ruta);

        Assert.Equal(EstadoDeDestino.Escucha, destino.Estado);
        Assert.Equal("escucha: node (pid 42, app)", destino.Texto);
        Assert.False(ruta.Rota);
        Assert.Equal(GravedadDeSitio.Normal, ruta.Gravedad);
    }

    [Fact]
    public void Un_destino_local_sin_escucha_ni_contenedor_es_una_ruta_rota()
    {
        var ruta = Comprobar("http://127.0.0.1:8080", [Escucha("127.0.0.1", 9090)]);

        Assert.Equal(EstadoDeDestino.SinEscucha, Unica(ruta).Estado);
        Assert.Equal("sin escucha", ruta.Texto);
        Assert.True(ruta.Rota);
        Assert.Equal(GravedadDeSitio.Falla, ruta.Gravedad);
    }

    [Fact]
    public void Se_respeta_la_direccion_de_escucha_y_un_socket_en_otra_ip_no_atiende_al_loopback()
    {
        var puertos = new[] { Escucha("192.0.2.5", 8080), Escucha("192.0.2.5", 22, "sshd") };

        Assert.Equal(EstadoDeDestino.SinEscucha, Unica(Comprobar("http://127.0.0.1:8080", puertos)).Estado);
        Assert.Equal(EstadoDeDestino.Escucha, Unica(Comprobar("http://192.0.2.5:8080", puertos)).Estado);
    }

    [Fact]
    public void Una_ip_del_servidor_sin_nadie_en_ese_puerto_no_tiene_escucha()
    {
        var puertos = new[] { Escucha("127.0.0.1", 8080), Escucha("192.0.2.5", 22, "sshd") };

        Assert.Equal(EstadoDeDestino.SinEscucha, Unica(Comprobar("http://192.0.2.5:8080", puertos)).Estado);
    }

    [Fact]
    public void Un_socket_en_todas_las_interfaces_atiende_al_loopback_y_a_las_ips_del_servidor()
    {
        var puertos = new[] { Escucha("0.0.0.0", 8080), Escucha("192.0.2.5", 22, "sshd") };

        Assert.Equal(EstadoDeDestino.Escucha, Unica(Comprobar("http://127.0.0.1:8080", puertos)).Estado);
        Assert.Equal(EstadoDeDestino.Escucha, Unica(Comprobar("http://192.0.2.5:8080", puertos)).Estado);
    }

    [Fact]
    public void Un_socket_ipv4_no_atiende_al_loopback_ipv6_pero_uno_ipv6_si()
    {
        Assert.Equal(
            EstadoDeDestino.SinEscucha,
            Unica(Comprobar("http://[::1]:8080", [Escucha("0.0.0.0", 8080)])).Estado);

        Assert.Equal(
            EstadoDeDestino.Escucha,
            Unica(Comprobar("http://[::1]:8080", [Escucha("[::]", 8080)])).Estado);
    }

    [Theory]
    [InlineData("127.0.0.1")]
    [InlineData("[::1]")]
    [InlineData("0.0.0.0")]
    public void Localhost_se_atiende_por_cualquiera_de_las_dos_familias(string direccion)
    {
        Assert.Equal(
            EstadoDeDestino.Escucha,
            Unica(Comprobar("http://localhost:8080", [Escucha(direccion, 8080)])).Estado);
    }

    [Fact]
    public void Un_puerto_udp_no_cuenta_como_escucha_de_un_destino_http()
    {
        var ruta = Comprobar("http://127.0.0.1:53", [Escucha("127.0.0.1", 53, protocolo: "udp")]);

        Assert.Equal(EstadoDeDestino.SinEscucha, Unica(ruta).Estado);
    }

    [Theory]
    [InlineData("http://127.0.0.1", 80)]
    [InlineData("https://127.0.0.1", 443)]
    [InlineData("grpcs://127.0.0.1", 443)]
    public void Sin_puerto_se_usa_el_del_esquema(string destino, int puerto)
    {
        var ruta = Comprobar(destino, [Escucha("127.0.0.1", puerto)]);

        Assert.Equal(EstadoDeDestino.Escucha, Unica(ruta).Estado);
    }

    [Fact]
    public void Un_contenedor_detenido_que_publica_el_puerto_dice_su_estado()
    {
        var parado = Contenedor("api-1", "exited", "Exited (1) 2 hours ago", null, Publica("127.0.0.1", "9000"));

        var destino = Unica(Comprobar("http://127.0.0.1:9000", contenedores: [parado]));

        Assert.Equal(EstadoDeDestino.ContenedorParado, destino.Estado);
        Assert.Equal("contenedor parado: api-1 (exited)", destino.Texto);
        Assert.True(destino.EstaRoto);
    }

    [Fact]
    public void Un_contenedor_con_falla_de_salud_no_cuenta_como_que_atiende()
    {
        var enfermo = Contenedor("api-1", "running", "Up 3 minutes (unhealthy)", null, Publica("127.0.0.1", "9000"));

        var destino = Unica(Comprobar("http://127.0.0.1:9000", contenedores: [enfermo]));

        Assert.Equal(EstadoDeDestino.ContenedorParado, destino.Estado);
        Assert.Equal("contenedor parado: api-1 (con falla)", destino.Texto);
    }

    [Fact]
    public void Entre_dos_contenedores_del_mismo_puerto_gana_el_que_corre()
    {
        var viejo = Contenedor("api-viejo", "exited", "Exited (0) 1 day ago", null, Publica("127.0.0.1", "9000"));
        var nuevo = Contenedor("api-nuevo", "running", "Up 1 minute", null, Publica("127.0.0.1", "9000"));

        var destino = Unica(Comprobar("http://127.0.0.1:9000", contenedores: [viejo, nuevo]));

        Assert.Equal(EstadoDeDestino.Escucha, destino.Estado);
        Assert.Equal("api-nuevo", destino.Contenedor);
    }

    [Fact]
    public void El_reenviador_de_docker_se_dice_con_el_contenedor_que_publica_el_puerto()
    {
        var web = Contenedor("web-1", "running", "Up 3 minutes", null, Publica("127.0.0.1", "8080"));

        var destino = Unica(Comprobar(
            "http://127.0.0.1:8080",
            [Escucha("127.0.0.1", 8080, "docker-proxy", 7, "root")],
            [web]));

        Assert.Equal(EstadoDeDestino.Escucha, destino.Estado);
        Assert.Equal("escucha: contenedor web-1", destino.Texto);
    }

    [Fact]
    public void Un_proceso_del_host_en_el_puerto_que_publica_un_contenedor_conserva_su_nombre()
    {
        var web = Contenedor("web-1", "running", "Up 3 minutes", null, Publica("127.0.0.1", "8080"));

        var destino = Unica(Comprobar(
            "http://127.0.0.1:8080",
            [Escucha("127.0.0.1", 8080, "nginx", 12, "www-data")],
            [web]));

        Assert.Equal("escucha: nginx (pid 12, www-data)", destino.Texto);
    }

    [Fact]
    public void Un_destino_loopback_con_el_puerto_publicado_en_todas_las_interfaces_se_marca_en_ambar()
    {
        var web = Contenedor("web-1", "running", "Up 3 minutes", null, Publica("0.0.0.0", "8080"));

        var ruta = Comprobar(
            "http://127.0.0.1:8080",
            [Escucha("0.0.0.0", 8080, "docker-proxy", 7, "root")],
            [web]);

        var destino = Unica(ruta);

        Assert.True(destino.PublicadoEnTodasLasInterfaces);
        Assert.Equal("escucha: contenedor web-1 · publicado en todas las interfaces", destino.Texto);
        Assert.False(ruta.Rota);
        Assert.Equal(GravedadDeSitio.Advertencia, ruta.Gravedad);
    }

    [Fact]
    public void Un_puerto_publicado_sólo_en_loopback_no_se_marca()
    {
        var web = Contenedor("web-1", "running", "Up 3 minutes", null, Publica("127.0.0.1", "8080"));

        var ruta = Comprobar(
            "http://127.0.0.1:8080",
            [Escucha("127.0.0.1", 8080, "docker-proxy", 7, "root")],
            [web]);

        Assert.False(Unica(ruta).PublicadoEnTodasLasInterfaces);
        Assert.Equal(GravedadDeSitio.Normal, ruta.Gravedad);
    }

    [Fact]
    public void Un_upstream_comprueba_cada_servidor_activo_y_deja_afuera_los_down()
    {
        var upstream = new UpstreamDeNginx(
            "app_backend",
            [
                new ServidorDeUpstream("127.0.0.1:8081", 1, false, false),
                new ServidorDeUpstream("127.0.0.1:8082", 1, false, false),
                new ServidorDeUpstream("127.0.0.1:8083", 1, false, true),
            ]);

        var ruta = Comprobar("http://app_backend", [Escucha("127.0.0.1", 8081)], upstreams: [upstream]);

        Assert.Equal(2, ruta.Destinos.Count);
        Assert.Equal(EstadoDeDestino.Escucha, ruta.Destinos[0].Estado);
        Assert.Equal(EstadoDeDestino.SinEscucha, ruta.Destinos[1].Estado);
        Assert.False(ruta.Rota);
        Assert.Equal(GravedadDeSitio.Advertencia, ruta.Gravedad);
        Assert.Contains("127.0.0.1:8082 sin escucha", ruta.Texto, StringComparison.Ordinal);
    }

    [Fact]
    public void Un_upstream_sin_ningun_servidor_que_escuche_es_una_ruta_rota()
    {
        var upstream = new UpstreamDeNginx(
            "app_backend",
            [
                new ServidorDeUpstream("127.0.0.1:8081", 1, false, false),
                new ServidorDeUpstream("127.0.0.1:8082", 1, false, false),
            ]);

        var ruta = Comprobar("http://app_backend", upstreams: [upstream]);

        Assert.True(ruta.Rota);
        Assert.Equal(GravedadDeSitio.Falla, ruta.Gravedad);
    }

    [Fact]
    public void Un_upstream_con_todos_los_servidores_en_down_queda_sin_escucha()
    {
        var upstream = new UpstreamDeNginx(
            "app_backend", [new ServidorDeUpstream("127.0.0.1:8081", 1, false, true)]);

        var ruta = Comprobar("http://app_backend", [Escucha("127.0.0.1", 8081)], upstreams: [upstream]);

        Assert.True(ruta.Rota);
        Assert.Equal("app_backend", Unica(ruta).Direccion);
    }

    [Fact]
    public void Un_nombre_sin_puntos_que_ningun_upstream_define_queda_como_upstream_sin_definir()
    {
        var destino = Unica(Comprobar("http://backend"));

        Assert.Equal(EstadoDeDestino.UpstreamSinDefinir, destino.Estado);
        Assert.Equal("upstream sin definir", destino.Texto);
        Assert.True(destino.EstaRoto);
    }

    [Fact]
    public void Un_nombre_sin_puntos_con_puerto_que_no_es_un_contenedor_queda_sin_comprobar()
    {
        var destino = Unica(Comprobar("http://backend:8080", nginxEnContenedor: true));

        Assert.Equal(EstadoDeDestino.RemotoSinComprobar, destino.Estado);
        Assert.False(destino.EstaRoto);
    }

    [Fact]
    public void Un_servidor_de_upstream_con_nombre_sin_puntos_nunca_queda_como_upstream_sin_definir()
    {
        var upstream = new UpstreamDeNginx(
            "app_backend",
            [
                new ServidorDeUpstream("app-1:8080", 1, false, false),
                new ServidorDeUpstream("app-2", 1, false, false),
            ]);

        var ruta = Comprobar("http://app_backend", upstreams: [upstream]);

        Assert.All(ruta.Destinos, d => Assert.Equal(EstadoDeDestino.RemotoSinComprobar, d.Estado));
        Assert.False(ruta.Rota);
    }

    [Fact]
    public void Un_nombre_de_dominio_o_una_ip_de_otra_maquina_queda_sin_comprobar()
    {
        var dominio = Unica(Comprobar("http://api.example.com:8080"));
        var remota = Unica(Comprobar("http://198.51.100.20:8080", [Escucha("127.0.0.1", 8080)]));

        Assert.Equal(EstadoDeDestino.RemotoSinComprobar, dominio.Estado);
        Assert.Equal(EstadoDeDestino.RemotoSinComprobar, remota.Estado);
        Assert.Equal("remoto sin comprobar", remota.Texto);
        Assert.False(remota.EstaRoto);
    }

    [Fact]
    public void Un_destino_con_variable_o_un_socket_unix_no_se_comprueba()
    {
        var conVariable = Comprobar("http://$destino");
        var socket = Comprobar("unix:/run/app.sock");

        Assert.Equal(EstadoDeDestino.NoComprobable, Unica(conVariable).Estado);
        Assert.Equal(EstadoDeDestino.NoComprobable, Unica(socket).Estado);
        Assert.Equal("no se comprueba", Unica(socket).Texto);
        Assert.False(conVariable.Rota);
    }

    [Fact]
    public void Con_nginx_en_un_contenedor_un_nombre_se_resuelve_por_el_nombre_del_contenedor()
    {
        var corriendo = Contenedor("api-1", "running", "Up 3 minutes");
        var parado = Contenedor("worker-1", "exited", "Exited (0) 1 hour ago");

        var activo = Unica(Comprobar("http://api-1:8080", contenedores: [corriendo, parado], nginxEnContenedor: true));
        var detenido = Unica(Comprobar("http://worker-1:8080", contenedores: [corriendo, parado], nginxEnContenedor: true));

        Assert.Equal("escucha: contenedor api-1", activo.Texto);
        Assert.Equal("contenedor parado: worker-1 (exited)", detenido.Texto);
    }

    [Fact]
    public void Con_nginx_en_un_contenedor_un_nombre_se_resuelve_por_el_servicio_de_compose()
    {
        var web = Contenedor("proyecto-web-1", "running", "Up 3 minutes", "web");

        var destino = Unica(Comprobar("http://web:8080", contenedores: [web], nginxEnContenedor: true));

        Assert.Equal(EstadoDeDestino.Escucha, destino.Estado);
        Assert.Equal("proyecto-web-1", destino.Contenedor);
    }

    [Fact]
    public void Con_nginx_en_el_host_un_nombre_con_puerto_no_se_busca_entre_los_contenedores_y_queda_sin_comprobar()
    {
        var web = Contenedor("web", "running", "Up 3 minutes", "web");

        var destino = Unica(Comprobar("http://web:8080", contenedores: [web], nginxEnContenedor: false));

        Assert.Equal(EstadoDeDestino.RemotoSinComprobar, destino.Estado);
    }

    [Fact]
    public void Con_nginx_en_un_contenedor_el_loopback_es_el_del_contenedor_y_no_se_comprueba()
    {
        var destino = Unica(Comprobar(
            "http://127.0.0.1:8080", [Escucha("127.0.0.1", 8080)], nginxEnContenedor: true));

        Assert.Equal(EstadoDeDestino.NoComprobable, destino.Estado);
    }

    [Fact]
    public void El_resumen_cuenta_las_rutas_y_las_rotas_con_su_singular_y_su_plural()
    {
        var rota = new RutaComprobada([new ComprobacionDeDestino("a", EstadoDeDestino.SinEscucha)]);
        var sana = new RutaComprobada([new ComprobacionDeDestino("b", EstadoDeDestino.Escucha)]);

        Assert.Equal("3 rutas, 1 rota", ResolutorDeDestinosDeNginx.Resumen([rota, sana, sana]));
        Assert.Equal("2 rutas, 2 rotas", ResolutorDeDestinosDeNginx.Resumen([rota, rota]));
        Assert.Equal("1 ruta, 0 rotas", ResolutorDeDestinosDeNginx.Resumen([sana]));
        Assert.Equal("0 rutas, 0 rotas", ResolutorDeDestinosDeNginx.Resumen([]));
    }

    [Fact]
    public void Una_ruta_con_un_servidor_sin_comprobar_y_otro_sano_no_esta_rota()
    {
        var ruta = new RutaComprobada(
        [
            new ComprobacionDeDestino("198.51.100.20:8080", EstadoDeDestino.RemotoSinComprobar),
            new ComprobacionDeDestino("127.0.0.1:8081", EstadoDeDestino.SinEscucha),
        ]);

        Assert.False(ruta.Rota);
        Assert.Equal(GravedadDeSitio.Advertencia, ruta.Gravedad);
    }
}
