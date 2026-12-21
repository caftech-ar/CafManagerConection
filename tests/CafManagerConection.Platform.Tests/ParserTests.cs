using CafManagerConection.Platform;

namespace CafManagerConection.Platform.Tests;

public class DockerPsParserTests
{
    private const string Salida = """
        {"Command":"\"nginx -g 'daemon of…\"","CreatedAt":"2026-08-01 10:00:00 -0300","ID":"a1b2c3d4e5f6","Image":"nginx:alpine","Names":"web-proxy","Ports":"0.0.0.0:80->80/tcp, :::80->80/tcp","State":"running","Status":"Up 3 weeks"}
        {"Command":"docker-entrypoint.s…","CreatedAt":"2026-08-01 10:00:00 -0300","ID":"f6e5d4c3b2a1","Image":"postgres:16","Names":"app-db","Ports":"5432/tcp","State":"running","Status":"Up 3 weeks"}
        {"Command":"/bin/sh","CreatedAt":"2026-07-15 08:00:00 -0300","ID":"111222333444","Image":"busybox","Names":"viejo","Ports":"","State":"exited","Status":"Exited (0) 2 weeks ago"}
        """;

    [Fact]
    public void Lee_los_contenedores()
    {
        var c = DockerPsParser.Parse(Salida);

        Assert.Equal(3, c.Count);
        Assert.Equal("web-proxy", c[0].Name);
        Assert.Equal("nginx:alpine", c[0].Image);
    }

    [Fact]
    public void Distingue_los_que_estan_corriendo()
    {
        var c = DockerPsParser.Parse(Salida);

        Assert.True(c[0].IsRunning);
        Assert.False(c[2].IsRunning);
    }

    [Fact]
    public void Deja_solo_los_puertos_publicados_hacia_afuera()
    {
        var c = DockerPsParser.Parse(Salida);

        Assert.Single(c[0].PublishedPorts);
        Assert.Contains("80->80/tcp", c[0].PublishedPorts[0], StringComparison.Ordinal);
        Assert.Empty(c[1].PublishedPorts);
    }

    [Fact]
    public void Sin_campo_State_lo_deduce_del_Status()
    {
        const string viejo =
            """{"ID":"abc","Names":"x","Image":"y","Ports":"","Status":"Up 2 hours"}""";

        var c = DockerPsParser.Parse(viejo);

        Assert.True(c[0].IsRunning);
    }

    [Fact]
    public void Una_linea_corrupta_no_invalida_el_resto()
    {
        var conBasura = Salida + "\nesto no es json\n";

        var c = DockerPsParser.Parse(conBasura);

        Assert.Equal(3, c.Count);
    }

    [Fact]
    public void Una_salida_vacia_devuelve_lista_vacia()
    {
        Assert.Empty(DockerPsParser.Parse(string.Empty));
    }

    [Fact]
    public void Tolera_CRLF_igual_que_LF()
    {
        var crlf = Salida.ReplaceLineEndings("\n").Replace("\n", "\r\n");

        var c = DockerPsParser.Parse(crlf);
        var esperado = DockerPsParser.Parse(Salida);

        Assert.Equal(esperado.Count, c.Count);
        Assert.Equal(esperado.Select(x => x.Name), c.Select(x => x.Name));
        Assert.Equal(esperado.Select(x => x.Image), c.Select(x => x.Image));
    }

    [Fact]
    public void Separa_los_puertos_expuestos_los_locales_y_los_internos()
    {
        var puertos = DockerPsParser.ParsePuertos(
            "0.0.0.0:8093->8080/tcp, [::]:8093->8080/tcp, 127.0.0.1:8092->8080/tcp, 80/tcp, 443/udp");

        Assert.Equal(
            [
                new PuertoDeContenedor(AlcanceDePuerto.Expuesto, "0.0.0.0", "8093", "8080/tcp"),
                new PuertoDeContenedor(AlcanceDePuerto.Local, "127.0.0.1", "8092", "8080/tcp"),
                new PuertoDeContenedor(AlcanceDePuerto.Interno, null, null, "80/tcp"),
                new PuertoDeContenedor(AlcanceDePuerto.Interno, null, null, "443/udp"),
            ],
            puertos);
    }

    [Theory]
    [InlineData(":::80->80/tcp", AlcanceDePuerto.Expuesto, "::")]
    [InlineData("[::1]:5432->5432/tcp", AlcanceDePuerto.Local, "::1")]
    [InlineData("::1:5432->5432/tcp", AlcanceDePuerto.Local, "::1")]
    [InlineData("203.0.113.5:443->443/tcp", AlcanceDePuerto.Expuesto, "203.0.113.5")]
    public void Reconoce_la_direccion_en_IPv4_e_IPv6(string mapeo, AlcanceDePuerto alcance, string direccion)
    {
        var puerto = Assert.Single(DockerPsParser.ParsePuertos(mapeo));

        Assert.Equal(alcance, puerto.Alcance);
        Assert.Equal(direccion, puerto.Direccion);
    }

    [Fact]
    public void Los_puertos_llegan_al_contenedor_con_su_alcance()
    {
        var c = DockerPsParser.Parse(Salida);

        Assert.Equal(AlcanceDePuerto.Expuesto, Assert.Single(c[0].Puertos!).Alcance);
        Assert.Equal(AlcanceDePuerto.Interno, Assert.Single(c[1].Puertos!).Alcance);
    }

    [Theory]
    [InlineData("exited", "Exited (0) 2 weeks ago", 0, true)]
    [InlineData("exited", "Exited (1) 5 minutes ago", 1, false)]
    [InlineData("exited", "Exited (137) 1 hour ago", 137, false)]
    [InlineData("running", "Up 3 hours (healthy)", null, false)]
    [InlineData("created", "Created", null, false)]
    public void Lee_el_codigo_de_salida_del_Status(string estado, string status, int? codigo, bool terminoBien)
    {
        var c = new ContainerInfo("id", "x", "img", estado, status, []);

        Assert.Equal(codigo, c.CodigoDeSalida);
        Assert.Equal(terminoBien, c.TerminoBien);
    }
}

public class ComposeParserTests
{
    [Fact]
    public void Lee_los_proyectos_de_un_arreglo_json()
    {
        const string salida = """
            [{"Name":"miapp","Status":"running(3)","ConfigFiles":"/srv/miapp/docker-compose.yml"},
             {"Name":"monitoreo","Status":"running(2)","ConfigFiles":"/srv/monitoreo/compose.yaml"}]
            """;

        var p = ComposeParser.ParseProjects(salida);

        Assert.Equal(2, p.Count);
        Assert.Equal("miapp", p[0].Name);
        Assert.Equal("/srv/miapp/docker-compose.yml", p[0].FilePath);
    }

    [Fact]
    public void Lee_los_proyectos_en_formato_linea_por_objeto()
    {
        const string salida = """
            {"Name":"miapp","ConfigFiles":"/srv/miapp/docker-compose.yml"}
            {"Name":"otro","ConfigFiles":"/srv/otro/compose.yaml"}
            """;

        var p = ComposeParser.ParseProjects(salida);

        Assert.Equal(2, p.Count);
    }

    [Fact]
    public void Un_contenedor_con_nombre_propio_se_relaciona_por_sus_etiquetas()
    {
        var contenedores = new[]
        {
            new ContainerInfo("1", "panel-propio", "nginx", "running", "Up", [], "miapp", "panel"),
        };

        var servicio = Assert.Single(ComposeParser.Correlate("miapp", ["panel"], contenedores));

        Assert.Equal("panel-propio", servicio.ContainerName);
        Assert.True(servicio.IsRunning);
    }

    [Fact]
    public void El_nombre_no_relaciona_un_contenedor_cuyas_etiquetas_dicen_otro_servicio()
    {
        var contenedores = new[]
        {
            new ContainerInfo("1", "miapp-web-admin-1", "nginx", "running", "Up", [], "miapp", "web-admin"),
        };

        var servicio = Assert.Single(ComposeParser.Correlate("miapp", ["web"], contenedores));

        Assert.Null(servicio.ContainerName);
    }

    [Fact]
    public void Entre_varios_contenedores_del_mismo_servicio_elige_el_que_corre()
    {
        var contenedores = new[]
        {
            new ContainerInfo("1", "miapp-web-1", "nginx", "exited", "Exited (0)", [], "miapp", "web"),
            new ContainerInfo("2", "miapp-web-2", "nginx", "running", "Up", [], "miapp", "web"),
        };

        var servicio = Assert.Single(ComposeParser.Correlate("miapp", ["web"], contenedores));

        Assert.Equal("miapp-web-2", servicio.ContainerName);
    }

    [Fact]
    public void Relaciona_cada_servicio_con_su_contenedor()
    {
        var contenedores = new[]
        {
            new ContainerInfo("1", "miapp-web-1", "nginx", "running", "Up", []),
            new ContainerInfo("2", "miapp-db-1", "postgres", "exited", "Exited", []),
        };

        var servicios = ComposeParser.Correlate("miapp", ["web", "db", "cache"], contenedores);

        Assert.Equal(3, servicios.Count);
        Assert.True(servicios[0].IsRunning);
        Assert.False(servicios[1].IsRunning);

        Assert.Null(servicios[2].ContainerName);
        Assert.False(servicios[2].IsRunning);
    }

    [Fact]
    public void Reconoce_tambien_la_convencion_vieja_con_guion_bajo()
    {
        var contenedores = new[]
        {
            new ContainerInfo("1", "miapp_web_1", "nginx", "running", "Up", []),
        };

        var servicios = ComposeParser.Correlate("miapp", ["web"], contenedores);

        Assert.True(servicios[0].IsRunning);
    }

    [Fact]
    public void Lee_la_lista_de_servicios_descartando_avisos()
    {
        const string salida = """
            WARN[0000] The "TAG" variable is not set. Defaulting to a blank string.
            web
            db
            cache
            """;

        var s = ComposeParser.ParseServices(salida);

        Assert.Equal(3, s.Count);
        Assert.DoesNotContain(s, x => x.StartsWith("WARN", StringComparison.Ordinal));
    }

    [Fact]
    public void ParseServices_Tolera_CRLF_igual_que_LF()
    {
        const string salida = "web\ndb\ncache";
        var crlf = salida.Replace("\n", "\r\n");

        Assert.Equal(ComposeParser.ParseServices(salida), ComposeParser.ParseServices(crlf));
    }
}

public class NginxConfigParserTests
{
    private const string Config = """
        # configuration file /etc/nginx/nginx.conf:
        http {
            include /etc/nginx/sites-enabled/*;
        }

        # configuration file /etc/nginx/sites-enabled/sitio.conf:
        server {
            listen 80;
            listen [::]:80;
            server_name ejemplo.com www.ejemplo.com;
            root /var/www/ejemplo;

            location / {
                try_files $uri $uri/ =404;
            }
        }

        server {
            listen 443 ssl http2;
            server_name api.ejemplo.com;
            root /var/www/api;
        }
        """;

    [Fact]
    public void Lee_los_bloques_server()
    {
        var sitios = NginxConfigParser.Parse(Config);

        Assert.Equal(2, sitios.Count);
    }

    [Fact]
    public void Lee_los_nombres_de_servidor()
    {
        var sitios = NginxConfigParser.Parse(Config);

        Assert.Contains("ejemplo.com", sitios[0].ServerNames);
        Assert.Contains("www.ejemplo.com", sitios[0].ServerNames);
        Assert.Contains("api.ejemplo.com", sitios[1].ServerNames);
    }

    [Fact]
    public void Lee_los_puertos_en_escucha()
    {
        var sitios = NginxConfigParser.Parse(Config);

        Assert.Contains(80, sitios[0].ListenPorts);
        Assert.Contains(443, sitios[1].ListenPorts);
    }

    [Fact]
    public void Los_modificadores_de_listen_no_se_toman_como_puertos()
    {
        var sitios = NginxConfigParser.Parse(Config);

        Assert.Single(sitios[1].ListenPorts);
    }

    [Fact]
    public void Lee_la_raiz_de_documentos()
    {
        var sitios = NginxConfigParser.Parse(Config);

        Assert.Equal("/var/www/ejemplo", sitios[0].DocumentRoot);
    }

    [Fact]
    public void Registra_de_que_archivo_viene_cada_sitio()
    {
        var sitios = NginxConfigParser.Parse(Config);

        Assert.Equal("/etc/nginx/sites-enabled/sitio.conf", sitios[0].ConfigFile);
    }

    [Fact]
    public void El_bloque_location_anidado_no_cierra_el_server_antes_de_tiempo()
    {
        var sitios = NginxConfigParser.Parse(Config);

        Assert.NotNull(sitios[0].DocumentRoot);
    }

    [Fact]
    public void Una_configuracion_sin_server_no_rompe()
    {
        Assert.Empty(NginxConfigParser.Parse("http {\n  sendfile on;\n}"));
    }

    private const string ConfigRepartida = """
        # configuration file /etc/nginx/nginx.conf:
        user www-data;
        http {
            include /etc/nginx/conf.d/*.conf;
            include otros/*.conf;
        }

        # configuration file /etc/nginx/otros/capa.conf:
        server {
            listen 8443 ssl;
            server_name capa.interno;
            root /srv/capa;
        }

        # configuration file /etc/nginx/sites-enabled/api:
        server {
            listen 443 ssl;
            server_name api.example.com;
            location / { proxy_pass http://127.0.0.1:8080; }
        }
        """;

    [Fact]
    public void Lee_una_configuracion_repartida_en_varios_archivos()
    {
        var sitios = NginxConfigParser.Parse(ConfigRepartida);

        Assert.Equal(2, sitios.Count);
        Assert.Contains("capa.interno", sitios[0].ServerNames);
        Assert.Contains("api.example.com", sitios[1].ServerNames);
    }

    [Fact]
    public void Cada_sitio_repartido_recuerda_su_archivo()
    {
        var sitios = NginxConfigParser.Parse(ConfigRepartida);

        Assert.Equal("/etc/nginx/otros/capa.conf", sitios[0].ConfigFile);
        Assert.Equal("/etc/nginx/sites-enabled/api", sitios[1].ConfigFile);
    }

    [Fact]
    public void El_nginx_conf_sin_bloques_server_no_aporta_sitios()
    {
        var sitios = NginxConfigParser.Parse(ConfigRepartida);

        Assert.DoesNotContain(sitios, s => s.ConfigFile == "/etc/nginx/nginx.conf");
    }

    [Fact]
    public void Tolera_CRLF_igual_que_LF()
    {
        var crlf = Config.ReplaceLineEndings("\n").Replace("\n", "\r\n");

        var sitios = NginxConfigParser.Parse(crlf);
        var esperado = NginxConfigParser.Parse(Config);

        Assert.Equal(esperado.Count, sitios.Count);
        Assert.Equal(esperado[0].ConfigFile, sitios[0].ConfigFile);
        Assert.Equal(esperado[0].ServerNames, sitios[0].ServerNames);
        Assert.Equal(esperado[0].ListenPorts, sitios[0].ListenPorts);
        Assert.Equal(esperado[0].DocumentRoot, sitios[0].DocumentRoot);
    }
}

public class SupervisorStatusParserTests
{
    private const string Salida = """
        celery-worker                    RUNNING   pid 1234, uptime 3 days, 2:15:30
        gunicorn                         RUNNING   pid 1235, uptime 3 days, 2:15:29
        scraper                          FATAL     Exited too quickly (process log may have details)
        backup                           STOPPED   Aug 20 03:00 AM
        flaky                            BACKOFF   Exited too quickly
        """;

    [Fact]
    public void Lee_todos_los_procesos()
    {
        var p = SupervisorStatusParser.Parse(Salida);

        Assert.Equal(5, p.Count);
    }

    [Fact]
    public void Distingue_los_que_corren()
    {
        var p = SupervisorStatusParser.Parse(Salida);

        Assert.True(p[0].IsRunning);
        Assert.False(p[2].IsRunning);
    }

    [Fact]
    public void Marca_como_fallidos_los_estados_que_lo_ameritan()
    {
        var p = SupervisorStatusParser.Parse(Salida);

        Assert.True(p.First(x => x.Name == "scraper").HasFailed); 
        Assert.True(p.First(x => x.Name == "flaky").HasFailed); 
        Assert.False(p.First(x => x.Name == "backup").HasFailed); 
        Assert.False(p.First(x => x.Name == "gunicorn").HasFailed);
    }

    [Fact]
    public void Conserva_el_detalle_del_estado()
    {
        var p = SupervisorStatusParser.Parse(Salida);

        Assert.Contains("uptime", p[0].Detail!, StringComparison.Ordinal);
        Assert.Contains("Exited too quickly", p[2].Detail!, StringComparison.Ordinal);
    }

    [Fact]
    public void Una_salida_vacia_devuelve_lista_vacia()
    {
        Assert.Empty(SupervisorStatusParser.Parse(string.Empty));
    }

    [Fact]
    public void Tolera_CRLF_igual_que_LF()
    {
        var crlf = Salida.ReplaceLineEndings("\n").Replace("\n", "\r\n");

        var p = SupervisorStatusParser.Parse(crlf);
        var esperado = SupervisorStatusParser.Parse(Salida);

        Assert.Equal(esperado.Count, p.Count);
        Assert.Equal(esperado.Select(x => (x.Name, x.State, x.Detail)), p.Select(x => (x.Name, x.State, x.Detail)));
    }
}

public class RecursosDeDockerParserTests
{
    private const string Anonimo = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";

    private const string Salida = """
        cmc:disco
        /var/lib/docker
        /dev/sda1 102400000 51200000 46080000 53% /
        cmc:redes
        {"Driver":"bridge","ID":"a1","Name":"bridge","Scope":"local"}
        {"Driver":"host","ID":"a2","Name":"host","Scope":"local"}
        {"Driver":"null","ID":"a3","Name":"none","Scope":"local"}
        {"Driver":"bridge","ID":"a4","Name":"miapp_default","Scope":"local"}
        {"Driver":"bridge","ID":"a5","Name":"vieja_default","Scope":"local"}
        cmc:uso-de-redes
        miapp-web-1|running|miapp_default
        miapp-job-1|exited|miapp_default
        suelto|running|bridge
        cmc:totales
        {"Active":"2","Reclaimable":"120MB (25%)","Size":"480MB","TotalCount":"2","Type":"Images"}
        {"Active":"1","Reclaimable":"0B (0%)","Size":"12.3kB","TotalCount":"2","Type":"Containers"}
        {"Active":"1","Reclaimable":"1.5GB (60%)","Size":"2.5GB","TotalCount":"2","Type":"Local Volumes"}
        {"Active":"0","Reclaimable":"300MB","Size":"300MB","TotalCount":"5","Type":"Build Cache"}
        cmc:detalle
        {"Images":[{"Containers":"2","CreatedAt":"2026-11-02 10:00:00 -0300 -03","ID":"sha256:aaaaaaaaaaaa1111","Repository":"miapp/web","Size":"360MB","Tag":"v1"},{"Containers":"0","CreatedAt":"2026-10-01 09:00:00 -0300 -03","ID":"sha256:bbbbbbbbbbbb2222","Repository":"<none>","Size":"120MB","Tag":"<none>"}],"Containers":[{"Names":"miapp-web-1","State":"running","Status":"Up 2 days","Size":"12.3kB (virtual 360MB)","Image":"miapp/web:v1"},{"Names":"miapp-job-1","State":"exited","Status":"Exited (0) 1 day ago","Size":"0B (virtual 360MB)","Image":"miapp/web:v1"}],"Volumes":[{"Name":"miapp_datos","Links":"1","Size":"1GB","Labels":"com.docker.compose.project=miapp,com.docker.compose.volume=datos"},{"Name":"0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef","Links":"0","Size":"1.5GB","Labels":""}],"BuildCache":[]}
        """;

    [Fact]
    public void Lee_el_disco_de_la_raiz_de_docker_en_bytes()
    {
        var disco = RecursosDeDockerParser.Parse(Salida, string.Empty).Disco;

        Assert.NotNull(disco);
        Assert.Equal("/var/lib/docker", disco.Raiz);
        Assert.Equal(102400000L * 1024, disco.Total);
        Assert.Equal(51200000L * 1024, disco.Usado);
        Assert.Equal(46080000L * 1024, disco.Libre);
    }

    [Fact]
    public void Las_imagenes_sin_contenedores_quedan_sin_uso_y_las_sin_etiqueta_se_nombran_por_id()
    {
        var imagenes = RecursosDeDockerParser.Parse(Salida, string.Empty).Recursos
            .Where(r => r.Clase == ClaseDeRecurso.Imagen)
            .ToList();

        Assert.Equal(2, imagenes.Count);

        var web = imagenes.Single(i => i.Nombre == "miapp/web:v1");
        Assert.Equal(UsoDeRecurso.EnUso, web.Uso);
        Assert.Equal(360_000_000L, web.Bytes);
        Assert.Equal("2 contenedor(es) · creada el 2026-11-02", web.Detalle);

        var huerfana = imagenes.Single(i => i.Nombre == "sin etiqueta bbbbbbbbbbbb");
        Assert.Equal(UsoDeRecurso.SinUso, huerfana.Uso);
    }

    [Fact]
    public void Los_contenedores_detenidos_quedan_sin_uso_con_la_capa_escribible()
    {
        var contenedores = RecursosDeDockerParser.Parse(Salida, string.Empty).Recursos
            .Where(r => r.Clase == ClaseDeRecurso.Contenedor)
            .ToDictionary(r => r.Nombre);

        Assert.Equal(UsoDeRecurso.EnUso, contenedores["miapp-web-1"].Uso);
        Assert.Equal(12_300L, contenedores["miapp-web-1"].Bytes);
        Assert.Equal(UsoDeRecurso.SinUso, contenedores["miapp-job-1"].Uso);
        Assert.Equal(0L, contenedores["miapp-job-1"].Bytes);
    }

    [Fact]
    public void Los_volumenes_anonimos_se_acortan_y_los_de_compose_dicen_su_stack()
    {
        var volumenes = RecursosDeDockerParser.Parse(Salida, string.Empty).Recursos
            .Where(r => r.Clase == ClaseDeRecurso.Volumen)
            .ToDictionary(r => r.Nombre);

        Assert.Equal(UsoDeRecurso.EnUso, volumenes["miapp_datos"].Uso);
        Assert.Equal("1 contenedor(es) · stack miapp", volumenes["miapp_datos"].Detalle);

        var anonimo = volumenes[$"{Anonimo[..12]}… (anónimo)"];
        Assert.Equal(UsoDeRecurso.SinUso, anonimo.Uso);
        Assert.Equal(1_500_000_000L, anonimo.Bytes);
    }

    [Fact]
    public void Las_redes_se_marcan_del_sistema_en_uso_o_sin_uso_segun_sus_contenedores()
    {
        var redes = RecursosDeDockerParser.Parse(Salida, string.Empty).Recursos
            .Where(r => r.Clase == ClaseDeRecurso.Red)
            .ToDictionary(r => r.Nombre);

        Assert.Equal(5, redes.Count);
        Assert.Equal(UsoDeRecurso.Sistema, redes["bridge"].Uso);
        Assert.Equal(UsoDeRecurso.Sistema, redes["none"].Uso);
        Assert.Equal(UsoDeRecurso.EnUso, redes["miapp_default"].Uso);
        Assert.Contains("2 contenedor(es), 1 corriendo", redes["miapp_default"].Detalle, StringComparison.Ordinal);
        Assert.Equal(UsoDeRecurso.SinUso, redes["vieja_default"].Uso);
    }

    [Fact]
    public void Los_totales_toman_lo_recuperable_sin_el_porcentaje()
    {
        var totales = RecursosDeDockerParser.Parse(Salida, string.Empty).Totales
            .ToDictionary(t => t.Clase);

        Assert.Equal(4, totales.Count);
        Assert.Equal(480_000_000L, totales[ClaseDeRecurso.Imagen].Bytes);
        Assert.Equal(120_000_000L, totales[ClaseDeRecurso.Imagen].Recuperable);
        Assert.Equal(1_500_000_000L, totales[ClaseDeRecurso.Volumen].Recuperable);
        Assert.Equal(5, totales[ClaseDeRecurso.Cache].Cantidad);
    }

    [Fact]
    public void Una_salida_completa_no_deja_fallas()
    {
        Assert.Empty(RecursosDeDockerParser.Parse(Salida, string.Empty).Fallas);
    }

    [Fact]
    public void Lo_que_falta_queda_como_falla_con_lo_que_dijo_docker()
    {
        const string sinDetalle = """
            cmc:disco
            cmc:redes
            {"Driver":"bridge","Name":"bridge"}
            cmc:uso-de-redes
            cmc:totales
            cmc:detalle
            """;

        var r = RecursosDeDockerParser.Parse(sinDetalle, "permission denied while trying to connect\nmás");

        Assert.Null(r.Disco);
        Assert.Single(r.Recursos);
        Assert.Equal(3, r.Fallas.Count);
        Assert.All(r.Fallas, f => Assert.EndsWith("Docker dijo: permission denied while trying to connect", f, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("360MB", 360_000_000L)]
    [InlineData("12.3kB (virtual 360MB)", 12_300L)]
    [InlineData("2.1GB (25%)", 2_100_000_000L)]
    [InlineData("0B", 0L)]
    [InlineData("N/A", null)]
    [InlineData("", null)]
    public void Los_tamanos_de_docker_se_leen_antes_del_parentesis(string texto, long? esperado)
    {
        Assert.Equal(esperado, RecursosDeDockerParser.Bytes(texto));
    }
}
