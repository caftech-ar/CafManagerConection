using CafManagerConection.Platform;
using CafManagerConection.UseCases.Abstractions;

namespace CafManagerConection.Platform.Tests;

public sealed class CertificadosDeNginxTests
{
    private static readonly DateTimeOffset Ahora = new(2027, 3, 1, 12, 0, 0, TimeSpan.Zero);

    private const string SalidaDeOpenssl = """
        ###CMC###
        /etc/ssl/example/a.pem
        notAfter=Mar  5 12:00:00 2027 GMT
        subject=CN = a.example.com
        X509v3 Subject Alternative Name:
            DNS:a.example.com, DNS:www.example.com
        ###CMC###
        /etc/ssl/example/b.pem
        Permission denied
        ###CMC###
        /etc/ssl/example/c.pem
        notAfter=Dec 31 23:59:59 2026 GMT
        subject=CN = c.example.com
        """;

    private sealed class RunnerGuionado(Func<string, (bool Ok, string Salida, string Error)> responder)
        : IEjecutorConPrivilegios
    {
        public List<string> Comandos { get; } = [];

        public Task<(bool Success, string Output, string Error)> RunAsync(
            string command, int timeoutSeconds, CancellationToken ct = default)
        {
            Comandos.Add(command);
            var (ok, salida, error) = responder(command);

            return Task.FromResult((ok, salida, error));
        }

        public Task<(bool Success, string Output, string Error)> RunWithSudoAsync(
            string command, int timeoutSeconds, CancellationToken ct = default) =>
            RunAsync(command, timeoutSeconds, ct);
    }

    private static NginxSite Sitio(string servidor, string http = "")
    {
        var configuracion =
            "# configuration file /etc/nginx/nginx.conf:\n"
            + $"http {{\n{http}\ninclude /etc/nginx/conf.d/*.conf;\n}}\n\n"
            + "# configuration file /etc/nginx/conf.d/a.conf:\n"
            + $"server {{\n{servidor}\n}}\n";

        return Assert.Single(NginxConfigParser.Leer(configuracion).Sitios);
    }

    private static CertificadoLeido Certificado(string ruta, TimeSpan falta, params string[] nombres) =>
        new(ruta, Ahora + falta, nombres.FirstOrDefault(), nombres);

    private static IReadOnlyDictionary<string, CertificadoLeido> Leidos(params CertificadoLeido[] certificados) =>
        certificados.ToDictionary(c => c.Ruta, StringComparer.Ordinal);

    [Fact]
    public void Un_server_lee_todos_sus_ssl_certificate_y_nunca_la_clave()
    {
        var sitio = Sitio("""
            listen 443 ssl;
            server_name a.example.com;
            ssl_certificate /etc/ssl/example/a.pem;
            ssl_certificate_key /etc/ssl/example/a.key;
            ssl_certificate /etc/ssl/example/a-ecdsa.pem;
            ssl_certificate_key /etc/ssl/example/a-ecdsa.key;
            """);

        Assert.Equal(["/etc/ssl/example/a.pem", "/etc/ssl/example/a-ecdsa.pem"], sitio.Certificados);
        Assert.DoesNotContain(sitio.Certificados, ruta => ruta.EndsWith(".key", StringComparison.Ordinal));
    }

    [Fact]
    public void Un_server_sin_certificado_propio_hereda_el_de_http()
    {
        var sitio = Sitio(
            "listen 443 ssl;\nserver_name a.example.com;",
            "ssl_certificate /etc/ssl/example/default.pem;\nssl_certificate_key /etc/ssl/example/default.key;");

        Assert.Equal(["/etc/ssl/example/default.pem"], sitio.Certificados);
    }

    [Fact]
    public void El_certificado_propio_pisa_al_de_http()
    {
        var sitio = Sitio(
            "listen 443 ssl;\nserver_name a.example.com;\nssl_certificate /etc/ssl/example/a.pem;",
            "ssl_certificate /etc/ssl/example/default.pem;");

        Assert.Equal(["/etc/ssl/example/a.pem"], sitio.Certificados);
    }

    [Fact]
    public void Una_ruta_relativa_se_resuelve_contra_la_carpeta_de_nginx()
    {
        var sitio = Sitio("listen 443 ssl;\nserver_name a.example.com;\nssl_certificate certs/a.pem;");

        Assert.Equal(["/etc/nginx/certs/a.pem"], sitio.Certificados);
    }

    [Fact]
    public void Una_ruta_con_variable_queda_como_esta_escrita_y_se_marca_dinamica()
    {
        var sitio = Sitio("listen 443 ssl;\nserver_name a.example.com;\nssl_certificate /etc/ssl/example/$ssl_server_name.pem;");

        var ruta = Assert.Single(sitio.Certificados);

        Assert.Equal("/etc/ssl/example/$ssl_server_name.pem", ruta);
        Assert.True(CertificadosDeNginx.EsDinamico(ruta));
        Assert.Equal("dinámico", CertificadosDeNginx.Evaluar(sitio, Leidos(), Ahora).Texto);
    }

    [Fact]
    public void El_comando_consulta_una_sola_vez_cada_ruta_estatica_y_cita_la_ruta()
    {
        var comando = CertificadosDeNginx.ComandoDeLectura(
        [
            "/etc/ssl/example/a.pem",
            "/etc/ssl/example/a.pem",
            "/etc/ssl/example/ex'ample.pem",
            "/etc/ssl/example/$ssl_server_name.pem",
            "certs/relativa.pem",
        ]);

        Assert.NotNull(comando);
        Assert.Equal(2, comando.Split("###CMC###").Length - 1);
        Assert.Contains("'/etc/ssl/example/ex'\\''ample.pem'", comando, StringComparison.Ordinal);
        Assert.DoesNotContain("$ssl_server_name", comando, StringComparison.Ordinal);
        Assert.DoesNotContain("relativa", comando, StringComparison.Ordinal);
        Assert.DoesNotContain("-in /etc", comando, StringComparison.Ordinal);
    }

    [Fact]
    public void El_comando_es_de_solo_lectura_y_falla_si_un_certificado_no_se_pudo_leer()
    {
        var comando = CertificadosDeNginx.ComandoDeLectura(["/etc/ssl/example/a.pem"])!;

        Assert.Contains("openssl x509 -noout", comando, StringComparison.Ordinal);
        Assert.Contains("-ext subjectAltName", comando, StringComparison.Ordinal);
        Assert.DoesNotContain("-key", comando, StringComparison.Ordinal);
        Assert.DoesNotContain(".key", comando, StringComparison.Ordinal);
        Assert.Contains("estado=1", comando, StringComparison.Ordinal);
        Assert.EndsWith("exit $estado", comando, StringComparison.Ordinal);
    }

    [Fact]
    public void Sin_rutas_consultables_no_hay_comando()
    {
        Assert.Null(CertificadosDeNginx.ComandoDeLectura([]));
        Assert.Null(CertificadosDeNginx.ComandoDeLectura(["/etc/ssl/example/$host.pem", "relativa.pem"]));
    }

    [Fact]
    public void La_salida_de_openssl_se_lee_con_vencimiento_sujeto_y_nombres()
    {
        var leidos = CertificadosDeNginx.LeerSalida(SalidaDeOpenssl);

        Assert.Equal(3, leidos.Count);

        var a = leidos["/etc/ssl/example/a.pem"];

        Assert.True(a.Legible);
        Assert.Equal(new DateTimeOffset(2027, 3, 5, 12, 0, 0, TimeSpan.Zero), a.Vence);
        Assert.Equal("a.example.com", a.Sujeto);
        Assert.Equal(["a.example.com", "www.example.com"], a.Nombres);
    }

    [Fact]
    public void Un_certificado_sin_permiso_queda_sin_vencimiento()
    {
        var leidos = CertificadosDeNginx.LeerSalida(SalidaDeOpenssl);

        Assert.False(leidos["/etc/ssl/example/b.pem"].Legible);
    }

    [Fact]
    public void Un_certificado_sin_campo_de_nombres_se_lee_con_su_nombre_comun()
    {
        var c = CertificadosDeNginx.LeerSalida(SalidaDeOpenssl)["/etc/ssl/example/c.pem"];

        Assert.Equal(new DateTimeOffset(2026, 12, 31, 23, 59, 59, TimeSpan.Zero), c.Vence);
        Assert.Empty(c.Nombres);
        Assert.Equal("c.example.com", c.Sujeto);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("openssl: command not found")]
    public void Una_salida_sin_marcas_no_da_ningun_certificado(string? salida)
    {
        Assert.Empty(CertificadosDeNginx.LeerSalida(salida));
    }

    [Theory]
    [InlineData(1080.0, "45 días", GravedadDeSitio.Normal)]
    [InlineData(720.0, "30 días", GravedadDeSitio.Advertencia)]
    [InlineData(360.0, "15 días", GravedadDeSitio.Advertencia)]
    [InlineData(336.0, "14 días", GravedadDeSitio.Falla)]
    [InlineData(24.0, "1 día", GravedadDeSitio.Falla)]
    [InlineData(5.0, "menos de 1 día", GravedadDeSitio.Falla)]
    [InlineData(-3.0, "vencido", GravedadDeSitio.Falla)]
    public void Los_dias_que_faltan_se_pintan_en_ambar_desde_30_y_en_rojo_desde_14(
        double horas, string texto, GravedadDeSitio gravedad)
    {
        var sitio = Sitio("listen 443 ssl;\nserver_name a.example.com;\nssl_certificate /etc/ssl/example/a.pem;");
        var leidos = Leidos(Certificado("/etc/ssl/example/a.pem", TimeSpan.FromHours(horas), "a.example.com"));

        var resultado = CertificadosDeNginx.Evaluar(sitio, leidos, Ahora);

        Assert.Equal(texto, resultado.Texto);
        Assert.Equal(gravedad, resultado.Gravedad);
    }

    [Fact]
    public void Con_varios_certificados_cuenta_el_que_vence_primero()
    {
        var sitio = Sitio("""
            listen 443 ssl;
            server_name a.example.com;
            ssl_certificate /etc/ssl/example/a.pem;
            ssl_certificate /etc/ssl/example/a-ecdsa.pem;
            """);

        var leidos = Leidos(
            Certificado("/etc/ssl/example/a.pem", TimeSpan.FromDays(45), "a.example.com"),
            Certificado("/etc/ssl/example/a-ecdsa.pem", TimeSpan.FromDays(20), "a.example.com"));

        var resultado = CertificadosDeNginx.Evaluar(sitio, leidos, Ahora);

        Assert.Equal("20 días", resultado.Texto);
        Assert.Equal(GravedadDeSitio.Advertencia, resultado.Gravedad);
    }

    [Fact]
    public void Un_dominio_que_no_figura_en_el_certificado_se_avisa_y_sube_a_ambar()
    {
        var sitio = Sitio("listen 443 ssl;\nserver_name a.example.com www.example.com;\nssl_certificate /etc/ssl/example/a.pem;");
        var leidos = Leidos(Certificado("/etc/ssl/example/a.pem", TimeSpan.FromDays(45), "a.example.com"));

        var resultado = CertificadosDeNginx.Evaluar(sitio, leidos, Ahora);

        Assert.Equal("45 días · www.example.com no figura en el certificado", resultado.Texto);
        Assert.Equal(GravedadDeSitio.Advertencia, resultado.Gravedad);
    }

    [Fact]
    public void El_aviso_de_nombre_no_baja_la_gravedad_de_un_vencimiento_cercano()
    {
        var sitio = Sitio("listen 443 ssl;\nserver_name a.example.com www.example.com;\nssl_certificate /etc/ssl/example/a.pem;");
        var leidos = Leidos(Certificado("/etc/ssl/example/a.pem", TimeSpan.FromDays(10), "a.example.com"));

        var resultado = CertificadosDeNginx.Evaluar(sitio, leidos, Ahora);

        Assert.Equal("10 días · www.example.com no figura en el certificado", resultado.Texto);
        Assert.Equal(GravedadDeSitio.Falla, resultado.Gravedad);
    }

    [Fact]
    public void Varios_dominios_que_no_figuran_se_cuentan()
    {
        var sitio = Sitio("listen 443 ssl;\nserver_name a.example.com b.example.com c.example.com;\nssl_certificate /etc/ssl/example/a.pem;");
        var leidos = Leidos(Certificado("/etc/ssl/example/a.pem", TimeSpan.FromDays(45), "otro.example.org"));

        var resultado = CertificadosDeNginx.Evaluar(sitio, leidos, Ahora);

        Assert.Equal("45 días · 3 dominios no figuran en el certificado", resultado.Texto);
    }

    [Fact]
    public void Un_server_que_no_atiende_tls_o_no_declara_certificado_muestra_un_guion()
    {
        var sinTls = Sitio("listen 80;\nserver_name a.example.com;", "ssl_certificate /etc/ssl/example/default.pem;");
        var sinCertificado = Sitio("listen 443 ssl;\nserver_name a.example.com;");

        Assert.Equal("—", CertificadosDeNginx.Evaluar(sinTls, Leidos(), Ahora).Texto);
        Assert.Equal("—", CertificadosDeNginx.Evaluar(sinCertificado, Leidos(), Ahora).Texto);
    }

    [Fact]
    public void Sin_consulta_se_muestra_un_guion_y_con_una_consulta_vacia_no_se_pudo_leer()
    {
        var sitio = Sitio("listen 443 ssl;\nserver_name a.example.com;\nssl_certificate /etc/ssl/example/a.pem;");
        var ilegible = new CertificadoLeido("/etc/ssl/example/a.pem", null, null, []);

        Assert.Equal("—", CertificadosDeNginx.Evaluar(sitio, null, Ahora).Texto);
        Assert.Equal("no se pudo leer", CertificadosDeNginx.Evaluar(sitio, Leidos(), Ahora).Texto);
        Assert.Equal("no se pudo leer", CertificadosDeNginx.Evaluar(sitio, Leidos(ilegible), Ahora).Texto);
    }

    [Theory]
    [InlineData("*.example.com", "a.example.com", true)]
    [InlineData("*.example.com", "a.b.example.com", false)]
    [InlineData("*.example.com", "example.com", false)]
    [InlineData("A.Example.com", "a.example.com", true)]
    [InlineData("b.example.com", "a.example.com", false)]
    public void Un_nombre_del_certificado_cubre_el_dominio_exacto_o_un_comodin_de_un_tramo(
        string nombreDelCertificado, string dominio, bool cubre)
    {
        var certificado = new CertificadoLeido("/etc/ssl/example/a.pem", Ahora, null, [nombreDelCertificado]);

        Assert.Equal(cubre, CertificadosDeNginx.Cubre(certificado, dominio));
    }

    [Fact]
    public void Sin_nombres_alternativos_vale_el_nombre_comun()
    {
        var certificado = new CertificadoLeido("/etc/ssl/example/a.pem", Ahora, "a.example.com", []);

        Assert.True(CertificadosDeNginx.Cubre(certificado, "a.example.com"));
        Assert.False(CertificadosDeNginx.Cubre(certificado, "b.example.com"));
    }

    [Fact]
    public async Task El_inventario_consulta_los_certificados_con_un_solo_comando_y_los_devuelve_por_ruta()
    {
        var runner = new RunnerGuionado(_ => (true, SalidaDeOpenssl, string.Empty));
        var inventario = new PlatformInventory(runner);

        var resultado = await inventario.GetCertificadosAsync(
            ["/etc/ssl/example/a.pem", "/etc/ssl/example/b.pem", "/etc/ssl/example/c.pem"]);

        Assert.True(resultado.Success);
        Assert.Equal(3, resultado.Value!.Count);
        Assert.Single(runner.Comandos);
        Assert.Equal(
            CertificadosDeNginx.ComandoDeLectura(
                ["/etc/ssl/example/a.pem", "/etc/ssl/example/b.pem", "/etc/ssl/example/c.pem"]),
            runner.Comandos[0]);
    }

    [Fact]
    public async Task Un_certificado_ilegible_no_hace_fallar_la_consulta_de_los_demas()
    {
        var runner = new RunnerGuionado(_ => (false, SalidaDeOpenssl, string.Empty));

        var resultado = await new PlatformInventory(runner)
            .GetCertificadosAsync(["/etc/ssl/example/a.pem", "/etc/ssl/example/b.pem"]);

        Assert.True(resultado.Success);
        Assert.True(resultado.Value!["/etc/ssl/example/a.pem"].Legible);
    }

    [Fact]
    public async Task Sin_rutas_consultables_no_se_ejecuta_ningun_comando()
    {
        var runner = new RunnerGuionado(_ => (true, string.Empty, string.Empty));

        var resultado = await new PlatformInventory(runner).GetCertificadosAsync(["/etc/ssl/example/$host.pem"]);

        Assert.True(resultado.Success);
        Assert.Empty(resultado.Value!);
        Assert.Empty(runner.Comandos);
    }

    [Fact]
    public async Task Si_el_comando_falla_sin_decir_nada_util_se_informa_el_error()
    {
        var runner = new RunnerGuionado(_ => (false, string.Empty, "sudo: a password is required"));

        var resultado = await new PlatformInventory(runner).GetCertificadosAsync(["/etc/ssl/example/a.pem"]);

        Assert.False(resultado.Success);
        Assert.Contains("sudo: a password is required", resultado.Error, StringComparison.Ordinal);
    }

    [Fact]
    public void Sin_deteccion_el_nginx_resuelto_es_nginx_a_secas()
    {
        var inventario = new PlatformInventory(new RunnerGuionado(_ => (true, string.Empty, string.Empty)));

        Assert.Equal("nginx", inventario.NginxResuelto);
    }

    [Fact]
    public async Task Con_el_binario_y_el_archivo_del_proceso_vivo_el_nginx_resuelto_los_lleva_citados()
    {
        var runner = new RunnerGuionado(_ => (
            true,
            "cmc:linux\ncmc:nginx=ok\ncmc:nginxbin=/usr/local/nginx/sbin/nginx\ncmc:nginxconf=/usr/local/nginx/conf/nginx.conf\n",
            string.Empty));

        var inventario = new PlatformInventory(runner);

        await inventario.DetectAsync();

        Assert.Equal(
            "'/usr/local/nginx/sbin/nginx' -c '/usr/local/nginx/conf/nginx.conf'", inventario.NginxResuelto);
    }
}
