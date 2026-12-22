using CafManagerConection.Platform;

namespace CafManagerConection.Platform.Tests;

public sealed class DestinosDeNginxTests
{
    private const string ProxyConUpstream = """
        # configuration file /etc/nginx/nginx.conf:
        http {
            include /etc/nginx/conf.d/*.conf;
        }

        # configuration file /etc/nginx/conf.d/app.conf:
        upstream app_backend {
            server 192.0.2.10:8080 weight=3;
            server 192.0.2.11:8080 backup;
            server 192.0.2.12:8080 down;
        }

        map $host $destino {
            default app_backend;
            ~^api\. api_backend;
        }

        server {
            listen 443 ssl;
            server_name app.example.com;

            location / {
                proxy_pass http://app_backend;
            }

            location /ws/ {
                proxy_pass http://$destino;
            }
        }
        """;

    private static NginxSite UnSitio(string configuracion) =>
        Assert.Single(NginxConfigParser.Leer(configuracion).Sitios);

    private static LocationDeNginx UnLocation(string location)
    {
        var sitio = UnSitio($"# configuration file /etc/nginx/conf.d/a.conf:\nserver {{ server_name a.example.com; {location} }}");

        return Assert.Single(sitio.Locations);
    }

    [Fact]
    public void Cada_location_del_server_se_lee_con_su_ruta_y_su_destino_tal_como_esta_escrito()
    {
        var sitio = UnSitio(ProxyConUpstream);

        Assert.Equal(2, sitio.Locations.Count);
        Assert.Equal(new LocationDeNginx(string.Empty, "/", "proxy_pass", "http://app_backend"), sitio.Locations[0]);
        Assert.Equal(new LocationDeNginx(string.Empty, "/ws/", "proxy_pass", "http://$destino"), sitio.Locations[1]);
    }

    [Fact]
    public void El_upstream_de_http_se_lee_con_sus_servidores_y_sus_marcas()
    {
        var upstream = Assert.Single(NginxConfigParser.Leer(ProxyConUpstream).Upstreams);

        Assert.Equal("app_backend", upstream.Nombre);
        Assert.Equal(
            new[]
            {
                new ServidorDeUpstream("192.0.2.10:8080", 3, false, false),
                new ServidorDeUpstream("192.0.2.11:8080", 1, true, false),
                new ServidorDeUpstream("192.0.2.12:8080", 1, false, true),
            },
            upstream.Servidores);
    }

    [Fact]
    public void El_map_de_http_se_lee_con_su_variable_y_sus_pares()
    {
        var mapa = Assert.Single(NginxConfigParser.Leer(ProxyConUpstream).Mapas);

        Assert.Equal("$host", mapa.Expresion);
        Assert.Equal("$destino", mapa.Variable);
        Assert.Equal(
            new[] { new EntradaDeMap("default", "app_backend"), new EntradaDeMap("~^api\\.", "api_backend") },
            mapa.Entradas);
    }

    [Fact]
    public void Un_upstream_de_stream_no_figura_entre_los_de_http()
    {
        const string Stream = """
            # configuration file /etc/nginx/nginx.conf:
            stream {
                upstream db { server 192.0.2.20:5432; }
                server { listen 5432; proxy_pass db; }
            }
            http {
                upstream web { server 192.0.2.10:8080; }
            }
            """;

        var upstream = Assert.Single(NginxConfigParser.Leer(Stream).Upstreams);

        Assert.Equal("web", upstream.Nombre);
    }

    [Fact]
    public void El_upstream_de_un_archivo_incluido_por_stream_tampoco_figura_entre_los_de_http()
    {
        const string Stream = """
            # configuration file /etc/nginx/nginx.conf:
            stream { include /etc/nginx/stream.d/*.conf; }

            # configuration file /etc/nginx/stream.d/db.conf:
            upstream db { server 192.0.2.20:5432; }
            """;

        Assert.Empty(NginxConfigParser.Leer(Stream).Upstreams);
    }

    [Theory]
    [InlineData("location = /health { return 200 ok; }", "=", "/health", "return", "200 ok")]
    [InlineData("location ~* \\.php$ { fastcgi_pass unix:/run/php/php-fpm.sock; }", "~*", "\\.php$", "fastcgi_pass", "unix:/run/php/php-fpm.sock")]
    [InlineData("location ^~ /static/ { alias /var/www/static/; }", "^~", "/static/", "alias", "/var/www/static/")]
    [InlineData("location /api/ { grpc_pass grpc://192.0.2.10:50051; }", "", "/api/", "grpc_pass", "grpc://192.0.2.10:50051")]
    [InlineData("location /files/ { root /var/www/files; }", "", "/files/", "root", "/var/www/files")]
    public void La_accion_del_location_se_lee_segun_su_directiva(
        string location, string modificador, string ruta, string directiva, string destino)
    {
        Assert.Equal(new LocationDeNginx(modificador, ruta, directiva, destino), UnLocation(location));
    }

    [Fact]
    public void Un_location_sin_accion_queda_sin_directiva_ni_destino()
    {
        var location = UnLocation("location / { try_files $uri =404; }");

        Assert.Null(location.Directiva);
        Assert.Null(location.Destino);
    }

    [Fact]
    public void La_accion_del_location_se_busca_en_su_nivel_y_no_dentro_de_un_if()
    {
        var location = UnLocation(
            "location / { if ($bloqueado) { return 403; } proxy_pass http://192.0.2.10:3000; }");

        Assert.Equal("proxy_pass", location.Directiva);
        Assert.Equal("http://192.0.2.10:3000", location.Destino);
    }

    [Fact]
    public void Un_location_de_un_snippet_del_server_figura_en_el_server()
    {
        const string ConSnippet = """
            # configuration file /etc/nginx/nginx.conf:
            http { include /etc/nginx/sites-enabled/*; }

            # configuration file /etc/nginx/sites-enabled/app:
            server {
                server_name app.example.com;
                include snippets/proxy.conf;
            }

            # configuration file /etc/nginx/snippets/proxy.conf:
            location / { proxy_pass http://192.0.2.10:3000; }
            """;

        var location = Assert.Single(UnSitio(ConSnippet).Locations);

        Assert.Equal("http://192.0.2.10:3000", location.Destino);
    }

    [Fact]
    public void El_return_del_server_se_lee_aparte_de_sus_locations()
    {
        var sitio = UnSitio(
            "# configuration file /etc/nginx/conf.d/a.conf:\n"
            + "server { listen 80; server_name a.example.com; return 301 https://$host$request_uri; }");

        Assert.Equal("301 https://$host$request_uri", sitio.Retorno);
        Assert.Empty(sitio.Locations);
    }

    [Fact]
    public void Un_server_sin_return_propio_no_toma_el_de_su_location()
    {
        var sitio = UnSitio(
            "# configuration file /etc/nginx/conf.d/a.conf:\n"
            + "server { server_name a.example.com; location / { return 404; } }");

        Assert.Null(sitio.Retorno);
    }

    private const string TresServidores = """
        # configuration file /etc/nginx/conf.d/app.conf:
        upstream app_backend {
            server 192.0.2.10:8080 weight=3;
        }

        server {
            listen 443 ssl;
            server_name app.example.com;
        }

        server {
            listen 80;
            server_name www.example.com;
        }

        server {
            listen 80;
            server_name api.example.com;
        }
        """;

    [Fact]
    public void Cada_server_guarda_la_linea_donde_empieza_dentro_de_su_archivo()
    {
        var sitios = NginxConfigParser.Leer(TresServidores).Sitios;

        Assert.Equal(new[] { 5, 10, 15 }, sitios.Select(s => s.LineaDeInicio));
    }

    [Fact]
    public void La_linea_se_cuenta_desde_la_cabecera_de_cada_archivo()
    {
        const string DosArchivos = """
            # configuration file /etc/nginx/nginx.conf:
            http {
                include /etc/nginx/conf.d/*.conf;
            }

            # configuration file /etc/nginx/conf.d/a.conf:
            server { server_name a.example.com; }

            # configuration file /etc/nginx/conf.d/b.conf:

            # comentario

            server { server_name b.example.com; }
            """;

        var sitios = NginxConfigParser.Leer(DosArchivos).Sitios;

        Assert.Equal(1, sitios[0].LineaDeInicio);
        Assert.Equal(4, sitios[1].LineaDeInicio);
    }

    [Fact]
    public void La_linea_de_un_bloque_se_cuenta_con_salto_de_linea_de_windows()
    {
        var sitios = NginxConfigParser.Leer(TresServidores.ReplaceLineEndings("\r\n")).Sitios;

        Assert.Equal(new[] { 5, 10, 15 }, sitios.Select(s => s.LineaDeInicio));
    }

    [Fact]
    public void El_lector_numera_las_lineas_de_cada_bloque_desde_uno()
    {
        var sentencias = LectorDeNginx.Leer("listen 80;\n\nserver {\n}\nhttp\n{\n}");

        Assert.Equal(0, sentencias[0].Linea);
        Assert.Equal(3, sentencias[1].Linea);
        Assert.Equal(5, sentencias[2].Linea);
    }

    [Fact]
    public void Un_destino_con_el_nombre_de_un_upstream_se_resuelve_a_sus_servidores()
    {
        var configuracion = NginxConfigParser.Leer(ProxyConUpstream);
        var destino = DestinoDeNginx.Resolver("http://app_backend", configuracion.Upstreams);

        Assert.Equal("app_backend", destino.Upstream?.Nombre);
        Assert.Equal(
            "app_backend → 192.0.2.10:8080 weight=3, 192.0.2.11:8080 backup, 192.0.2.12:8080 down",
            destino.Texto);
    }

    [Fact]
    public void El_nombre_del_upstream_se_compara_sin_distinguir_mayusculas()
    {
        var configuracion = NginxConfigParser.Leer(ProxyConUpstream);

        Assert.NotNull(DestinoDeNginx.Resolver("HTTP://APP_BACKEND/api/", configuracion.Upstreams).Upstream);
    }

    [Fact]
    public void Un_destino_con_variable_se_muestra_dinamico_y_no_se_resuelve()
    {
        var configuracion = NginxConfigParser.Leer(ProxyConUpstream);
        var destino = DestinoDeNginx.Resolver("http://$destino", configuracion.Upstreams);

        Assert.Equal("$destino", destino.Variable);
        Assert.Null(destino.Upstream);
        Assert.Equal("dinámico: $destino", destino.Texto);
    }

    [Fact]
    public void Una_variable_entre_llaves_tambien_es_dinamica()
    {
        var destino = DestinoDeNginx.Resolver("http://${destino}:8080", []);

        Assert.Equal("dinámico: ${destino}", destino.Texto);
    }

    [Fact]
    public void Un_nombre_con_puerto_es_un_host_y_no_un_upstream()
    {
        var configuracion = NginxConfigParser.Leer(ProxyConUpstream);
        var destino = DestinoDeNginx.Resolver("http://app_backend:8080", configuracion.Upstreams);

        Assert.Null(destino.Upstream);
        Assert.Equal("app_backend", destino.Host);
        Assert.Equal(8080, destino.Puerto);
    }

    [Fact]
    public void Un_nombre_sin_upstream_definido_queda_como_esta_escrito()
    {
        var destino = DestinoDeNginx.Resolver("http://no_existe", []);

        Assert.Null(destino.Upstream);
        Assert.Equal("no_existe", destino.Host);
        Assert.Equal("http://no_existe", destino.Texto);
    }

    [Theory]
    [InlineData("http://192.0.2.10:3000/api/", "http", "192.0.2.10", 3000)]
    [InlineData("192.0.2.10:9000", null, "192.0.2.10", 9000)]
    [InlineData("https://app.example.com", "https", "app.example.com", null)]
    [InlineData("http://[2001:db8::10]:8080", "http", "[2001:db8::10]", 8080)]
    public void El_destino_directo_se_separa_en_esquema_host_y_puerto(
        string crudo, string? esquema, string host, int? puerto)
    {
        var destino = DestinoDeNginx.Resolver(crudo, []);

        Assert.Equal(esquema, destino.Esquema);
        Assert.Equal(host, destino.Host);
        Assert.Equal(puerto, destino.Puerto);
        Assert.False(destino.EsSocketUnix);
    }

    [Fact]
    public void Un_socket_unix_no_tiene_host_ni_puerto()
    {
        var destino = DestinoDeNginx.Resolver("unix:/run/php/php-fpm.sock", []);

        Assert.True(destino.EsSocketUnix);
        Assert.Null(destino.Host);
        Assert.Null(destino.Puerto);
    }

    [Fact]
    public void Un_destino_vacio_no_rompe_nada()
    {
        var destino = DestinoDeNginx.Resolver(null, []);

        Assert.Equal(string.Empty, destino.Texto);
        Assert.Null(destino.Upstream);
    }

    [Theory]
    [InlineData("location / { proxy_pass http://192.0.2.10:3000; }", "http://192.0.2.10:3000")]
    [InlineData("location / { fastcgi_pass unix:/run/php/php-fpm.sock; }", "fastcgi: unix:/run/php/php-fpm.sock")]
    [InlineData("location / { grpc_pass grpc://192.0.2.10:50051; }", "grpc: grpc://192.0.2.10:50051")]
    [InlineData("location / { return 301 https://example.com/; }", "301 → https://example.com/")]
    [InlineData("location / { return 444; }", "return 444")]
    [InlineData("location / { alias /var/www/static/; }", "alias /var/www/static/")]
    [InlineData("location / { try_files $uri =404; }", "—")]
    public void El_texto_del_destino_depende_de_la_accion(string location, string esperado)
    {
        Assert.Equal(esperado, DominiosDeNginx.TextoDeDestino(UnLocation(location), []));
    }

    [Theory]
    [InlineData("location / { return 404; }", "/")]
    [InlineData("location = /health { return 200; }", "= /health")]
    [InlineData("location ~* \\.php$ { return 404; }", "~* \\.php$")]
    public void El_texto_de_la_ruta_lleva_el_modificador_delante(string location, string esperado)
    {
        Assert.Equal(esperado, DominiosDeNginx.TextoDeRuta(UnLocation(location)));
    }

    [Theory]
    [InlineData("301 https://example.com", true)]
    [InlineData("302 https://$host$request_uri", true)]
    [InlineData("308 https://example.com", true)]
    [InlineData("301 http://example.com", false)]
    [InlineData("200 https://example.com", false)]
    [InlineData("444", false)]
    [InlineData(null, false)]
    public void Un_return_redirige_a_https_si_es_una_redireccion_con_destino_https(string? retorno, bool esperado)
    {
        Assert.Equal(esperado, DominiosDeNginx.RedirigeAHttps(retorno));
    }

    private const string RedireccionYHttps = """
        # configuration file /etc/nginx/conf.d/app.conf:
        server {
            listen 80;
            server_name app.example.com;
            return 301 https://$host$request_uri;
        }

        server {
            listen 443 ssl;
            server_name app.example.com;

            location / {
                proxy_pass http://192.0.2.10:3000;
            }
        }
        """;

    [Fact]
    public void El_server_de_http_que_solo_redirige_va_al_dominio_del_server_https_antes_que_el()
    {
        var dominio = Assert.Single(DominiosDeNginx.Agrupar(NginxConfigParser.Leer(RedireccionYHttps).Sitios));

        Assert.Equal(new[] { "app.example.com" }, dominio.Nombres);
        Assert.Equal(new[] { 80, 443 }, dominio.Sitios.Select(s => s.ListenPorts.Single()));
        Assert.True(DominiosDeNginx.RedirigeAHttps(dominio.Sitios[0]));
        Assert.Equal("301 → https://$host$request_uri", DominiosDeNginx.TextoDeRedireccion(dominio.Sitios[0]));
    }

    [Fact]
    public void Un_server_que_redirige_sin_server_https_para_su_nombre_queda_en_su_propio_dominio()
    {
        const string SoloRedireccion = """
            # configuration file /etc/nginx/conf.d/a.conf:
            server { listen 80; server_name a.example.com; return 301 https://$host$request_uri; }
            server { listen 443 ssl; server_name otro.example.com; }
            """;

        var dominios = DominiosDeNginx.Agrupar(NginxConfigParser.Leer(SoloRedireccion).Sitios);

        Assert.Equal(new[] { "a.example.com", "otro.example.com" }, dominios.Select(d => d.Nombres.Single()));
    }

    [Fact]
    public void El_server_de_http_con_el_desafio_acme_y_una_redireccion_tambien_solo_redirige()
    {
        const string ConAcme = """
            # configuration file /etc/nginx/conf.d/a.conf:
            server {
                listen 80;
                server_name app.example.com;
                location /.well-known/acme-challenge/ { root /var/www/letsencrypt; }
                location / { return 301 https://$host$request_uri; }
            }
            server { listen 443 ssl; server_name app.example.com; }
            """;

        var http = NginxConfigParser.Leer(ConAcme).Sitios[0];

        Assert.True(DominiosDeNginx.RedirigeAHttps(http));
        Assert.Equal("301 → https://$host$request_uri", DominiosDeNginx.TextoDeRedireccion(http));
    }

    [Fact]
    public void Un_server_de_http_que_ademas_hace_proxy_no_cuenta_como_redireccion()
    {
        const string ConProxy = """
            # configuration file /etc/nginx/conf.d/a.conf:
            server {
                listen 80;
                server_name app.example.com;
                location /api/ { proxy_pass http://192.0.2.10:3000; }
                location / { return 301 https://$host$request_uri; }
            }
            server { listen 443 ssl; server_name app.example.com; }
            """;

        var sitios = NginxConfigParser.Leer(ConProxy).Sitios;

        Assert.False(DominiosDeNginx.RedirigeAHttps(sitios[0]));
        Assert.Equal(2, Assert.Single(DominiosDeNginx.Agrupar(sitios)).Sitios.Count);
    }

    [Fact]
    public void Un_server_con_nombres_de_dos_dominios_los_junta_en_uno_solo()
    {
        const string Puente = """
            # configuration file /etc/nginx/conf.d/a.conf:
            server { listen 443 ssl; server_name a.example.com; }
            server { listen 8443 ssl; server_name b.example.com; }
            server { listen 80; server_name A.example.com b.example.com; return 301 https://$host$request_uri; }
            """;

        var dominio = Assert.Single(DominiosDeNginx.Agrupar(NginxConfigParser.Leer(Puente).Sitios));

        Assert.Equal(new[] { "a.example.com", "b.example.com" }, dominio.Nombres);
        Assert.Equal(new[] { 80, 443, 8443 }, dominio.Sitios.Select(s => s.ListenPorts.Single()));
    }

    [Fact]
    public void Los_dominios_van_por_nombre_y_los_server_sin_nombre_juntos_al_final()
    {
        const string Varios = """
            # configuration file /etc/nginx/conf.d/a.conf:
            server { listen 8080; }
            server { listen 443 ssl; server_name z.example.com; }
            server { listen 81; }
            server { listen 443 ssl; server_name b.example.com; }
            """;

        var dominios = DominiosDeNginx.Agrupar(NginxConfigParser.Leer(Varios).Sitios);

        Assert.Equal(3, dominios.Count);
        Assert.Equal("b.example.com", dominios[0].Nombres.Single());
        Assert.Equal("z.example.com", dominios[1].Nombres.Single());
        Assert.Empty(dominios[2].Nombres);
        Assert.Equal(new[] { 81, 8080 }, dominios[2].Sitios.Select(s => s.ListenPorts.Single()));
    }

    [Fact]
    public void Un_server_con_tls_nunca_cuenta_como_redireccion()
    {
        var sitio = UnSitio(
            "# configuration file /etc/nginx/conf.d/a.conf:\n"
            + "server { listen 443 ssl; server_name a.example.com; return 301 https://www.example.com$request_uri; }");

        Assert.False(DominiosDeNginx.RedirigeAHttps(sitio));
    }
}
