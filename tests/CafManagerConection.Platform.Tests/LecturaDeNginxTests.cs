using CafManagerConection.Platform;
using CafManagerConection.UseCases.Abstractions;

namespace CafManagerConection.Platform.Tests;

public sealed class LecturaDeNginxTests
{
    private const string RutasDeSistema = "/usr/local/bin:/usr/local/sbin:/usr/sbin:/sbin:/snap/bin";

    private const string ComandoEstandar = $"PATH=\"$PATH:{RutasDeSistema}\" nginx -T 2>&1";

    private const string Volcado = """
        # configuration file /etc/nginx/nginx.conf:
        http {
            include /etc/nginx/conf.d/*.conf;
        }

        # configuration file /etc/nginx/conf.d/app.conf:
        upstream app_backend { server 192.0.2.10:8080; }

        server {
            listen 443 ssl;
            server_name app.example.com;
            location / { proxy_pass http://app_backend; }
        }
        """;

    private const string DiagnosticoDeSintaxis =
        "nginx: [emerg] unexpected \";\" in /etc/nginx/sites-enabled/app.conf:12\n"
        + "nginx: configuration file /etc/nginx/nginx.conf test failed\n";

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

    private static bool EsGuionDeLectura(string comando) => comando.Contains("principal=", StringComparison.Ordinal);

    private static bool EsVolcado(string comando) => comando.EndsWith(" -T 2>&1", StringComparison.Ordinal);

    private static (RunnerGuionado Runner, PlatformInventory Inventario) Armar(
        Func<string, (bool Ok, string Salida, string Error)> responder)
    {
        var runner = new RunnerGuionado(responder);

        return (runner, new PlatformInventory(runner));
    }

    [Fact]
    public async Task El_volcado_logrado_da_los_sitios_las_tablas_y_su_fuente()
    {
        var (runner, inventario) = Armar(_ => (true, Volcado, string.Empty));

        var resultado = await inventario.GetNginxLecturaAsync();

        Assert.True(resultado.Success);
        var lectura = resultado.Value!;
        Assert.Equal(FuenteDeLecturaDeNginx.NginxT, lectura.Fuente);
        Assert.False(lectura.Aproximada);
        Assert.Equal("app.example.com", Assert.Single(lectura.Sitios).ServerNames[0]);
        Assert.Single(lectura.Configuracion.Upstreams);
        Assert.Empty(lectura.Diagnosticos);
        Assert.True(lectura.Origen.EsHost);
        Assert.Single(runner.Comandos);
    }

    [Fact]
    public async Task El_comando_de_volcado_amplia_el_PATH_igual_que_la_deteccion()
    {
        var (runner, inventario) = Armar(_ => (true, Volcado, string.Empty));

        await inventario.GetNginxLecturaAsync();

        Assert.Equal(ComandoEstandar, runner.Comandos[0]);
    }

    [Fact]
    public async Task La_deteccion_y_el_volcado_amplian_el_PATH_con_las_mismas_carpetas()
    {
        var (runner, inventario) = Armar(_ => (true, "cmc:linux\n", string.Empty));

        await inventario.DetectAsync();
        await inventario.GetNginxLecturaAsync();

        Assert.Contains($"PATH=\"$PATH:{RutasDeSistema}\"", runner.Comandos[0]);
        Assert.Contains($"PATH=\"$PATH:{RutasDeSistema}\"", runner.Comandos[1]);
    }

    [Fact]
    public async Task Con_el_binario_y_el_archivo_del_proceso_vivo_el_volcado_los_usa()
    {
        var (runner, inventario) = Armar(c => c.Contains("echo \"cmc:linux\"", StringComparison.Ordinal)
            ? (true, "cmc:linux\ncmc:nginx=ok\ncmc:nginxbin=/usr/local/nginx/sbin/nginx\ncmc:nginxconf=/usr/local/nginx/conf/nginx.conf\n", string.Empty)
            : (true, Volcado, string.Empty));

        await inventario.DetectAsync();
        await inventario.GetNginxLecturaAsync();

        Assert.Equal(
            $"PATH=\"$PATH:{RutasDeSistema}\" '/usr/local/nginx/sbin/nginx' -c '/usr/local/nginx/conf/nginx.conf' -T 2>&1",
            runner.Comandos[1]);
    }

    [Fact]
    public async Task Una_marca_con_ruta_relativa_no_cambia_el_comando()
    {
        var (runner, inventario) = Armar(c => c.Contains("echo \"cmc:linux\"", StringComparison.Ordinal)
            ? (true, "cmc:linux\ncmc:nginx=ok\ncmc:nginxbin=nginx\ncmc:nginxconf=conf/nginx.conf\n", string.Empty)
            : (true, Volcado, string.Empty));

        await inventario.DetectAsync();
        await inventario.GetNginxLecturaAsync();

        Assert.Equal(ComandoEstandar, runner.Comandos[1]);
    }

    private const string ArchivosLeidos = """
        # configuration file /etc/nginx/nginx.conf:
        http { include /etc/nginx/sites-enabled/*; }

        # configuration file /etc/nginx/sites-enabled/app.conf:
        server { listen 80; server_name app.example.com; }
        """;

    [Fact]
    public async Task Si_el_volcado_falla_se_leen_los_archivos_y_la_lectura_queda_marcada_como_aproximada()
    {
        var (runner, inventario) = Armar(c => EsGuionDeLectura(c)
            ? (true, ArchivosLeidos, string.Empty)
            : (false, DiagnosticoDeSintaxis, string.Empty));

        var resultado = await inventario.GetNginxLecturaAsync();

        Assert.True(resultado.Success);
        var lectura = resultado.Value!;
        Assert.True(lectura.Aproximada);
        Assert.Equal(2, lectura.ArchivosLeidos);
        Assert.Single(lectura.Sitios);
        Assert.Equal(2, runner.Comandos.Count);
    }

    [Fact]
    public async Task Los_diagnosticos_del_volcado_fallido_llegan_junto_con_los_sitios_del_respaldo()
    {
        var (_, inventario) = Armar(c => EsGuionDeLectura(c)
            ? (true, ArchivosLeidos, string.Empty)
            : (false, DiagnosticoDeSintaxis, string.Empty));

        var lectura = (await inventario.GetNginxLecturaAsync()).Value!;

        Assert.Equal(2, lectura.Diagnosticos.Count);
        Assert.Equal("/etc/nginx/sites-enabled/app.conf", lectura.Diagnosticos[0].Archivo);
        Assert.Equal(12, lectura.Diagnosticos[0].Linea);
        Assert.Contains("no pasa nginx -t", AvisosDeNginx.Armar([(lectura.Origen, InventoryResult<LecturaDeNginx>.Ok(lectura))]));
    }

    [Fact]
    public async Task El_guion_de_respaldo_sigue_los_include_y_no_agrega_rutas_fijas()
    {
        var (runner, inventario) = Armar(c => EsGuionDeLectura(c)
            ? (true, ArchivosLeidos, string.Empty)
            : (false, string.Empty, string.Empty));

        await inventario.GetNginxLecturaAsync();

        var guion = runner.Comandos.Single(EsGuionDeLectura);
        Assert.DoesNotContain("sites-enabled", guion, StringComparison.Ordinal);
        Assert.DoesNotContain("conf.d", guion, StringComparison.Ordinal);
        Assert.Contains("--conf-path", guion, StringComparison.Ordinal);
        Assert.Contains($"-lt {VolcadoDeNginx.ProfundidadDeInclude} ", guion, StringComparison.Ordinal);
        Assert.Contains($"PATH=\"$PATH:{RutasDeSistema}\"", guion, StringComparison.Ordinal);
        Assert.DoesNotContain('\r', guion);
    }

    [Fact]
    public async Task El_guion_de_respaldo_parte_del_archivo_de_configuracion_del_proceso_vivo()
    {
        var (runner, inventario) = Armar(c =>
            c.Contains("echo \"cmc:linux\"", StringComparison.Ordinal)
                ? (true, "cmc:linux\ncmc:nginx=ok\ncmc:nginxbin=/usr/local/nginx/sbin/nginx\ncmc:nginxconf=/usr/local/nginx/conf/nginx.conf\n", string.Empty)
                : EsGuionDeLectura(c)
                    ? (true, ArchivosLeidos, string.Empty)
                    : (false, string.Empty, string.Empty));

        await inventario.DetectAsync();
        await inventario.GetNginxLecturaAsync();

        var guion = runner.Comandos.Single(EsGuionDeLectura);
        Assert.Contains("principal='/usr/local/nginx/conf/nginx.conf'", guion, StringComparison.Ordinal);
        Assert.Contains("'/usr/local/nginx/sbin/nginx' -V", guion, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Un_volcado_logrado_sin_ningun_server_no_se_reemplaza_por_la_lectura_de_archivos()
    {
        var (runner, inventario) = Armar(_ => (true, "# configuration file /etc/nginx/nginx.conf:\nhttp {\n}\n", string.Empty));

        var resultado = await inventario.GetNginxLecturaAsync();

        Assert.True(resultado.Success);
        Assert.Empty(resultado.Value!.Sitios);
        Assert.False(resultado.Value.Aproximada);
        Assert.Single(runner.Comandos);
    }

    [Fact]
    public async Task Si_el_volcado_falla_sin_permiso_de_por_medio_el_mensaje_trae_la_salida_recortada_y_no_habla_de_root()
    {
        var (_, inventario) = Armar(c => EsGuionDeLectura(c)
            ? (true, string.Empty, string.Empty)
            : (false, "nginx: [emerg] bind() to 0.0.0.0:80 failed (98: Address already in use)\n", string.Empty));

        var resultado = await inventario.GetNginxLecturaAsync();

        Assert.False(resultado.Success);
        Assert.Contains("bind() to 0.0.0.0:80 failed", resultado.Error);
        Assert.DoesNotContain("root", resultado.Error, StringComparison.Ordinal);
        Assert.DoesNotContain("permisos", resultado.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task La_salida_recortada_del_mensaje_no_pasa_de_la_longitud_maxima()
    {
        var (_, inventario) = Armar(c => EsGuionDeLectura(c)
            ? (true, string.Empty, string.Empty)
            : (false, new string('x', 2000), string.Empty));

        var resultado = await inventario.GetNginxLecturaAsync();

        Assert.True(resultado.Error!.Length < 600);
    }

    [Fact]
    public async Task Si_la_salida_dice_permission_denied_el_mensaje_habla_de_permisos()
    {
        var (_, inventario) = Armar(c => EsGuionDeLectura(c)
            ? (true, string.Empty, string.Empty)
            : (false, "nginx: [alert] could not open error log file: open() \"/var/log/nginx/error.log\" failed (13: Permission denied)\n", string.Empty));

        var resultado = await inventario.GetNginxLecturaAsync();

        Assert.False(resultado.Success);
        Assert.Contains("permisos", resultado.Error);
    }

    [Fact]
    public async Task Sin_ninguna_salida_el_mensaje_no_culpa_a_los_permisos()
    {
        var (_, inventario) = Armar(_ => (true, string.Empty, string.Empty));

        var resultado = await inventario.GetNginxLecturaAsync();

        Assert.False(resultado.Success);
        Assert.Contains("no devolvió ningún server", resultado.Error);
        Assert.DoesNotContain("root", resultado.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task El_nginx_de_un_contenedor_se_lee_con_docker_exec_y_se_rotula_con_su_nombre()
    {
        var (runner, inventario) = Armar(_ => (true, Volcado, string.Empty));

        var resultado = await inventario.GetNginxLecturaAsync(OrigenDeNginx.DeContenedor("proxy-1"));

        Assert.Equal("docker exec proxy-1 nginx -T 2>&1", Assert.Single(runner.Comandos));
        Assert.Equal("contenedor proxy-1", resultado.Value!.Origen.Rotulo);
        Assert.Single(resultado.Value.Sitios);
    }

    [Fact]
    public async Task Si_docker_exec_falla_el_aviso_dice_el_motivo_y_no_se_leen_archivos_del_host()
    {
        var (runner, inventario) = Armar(_ => (false, "OCI runtime exec failed: exec: \"nginx\": executable file not found in $PATH\n", string.Empty));

        var resultado = await inventario.GetNginxLecturaAsync(OrigenDeNginx.DeContenedor("proxy-1"));

        Assert.False(resultado.Success);
        Assert.Contains("en el contenedor proxy-1", resultado.Error);
        Assert.Contains("executable file not found", resultado.Error);
        Assert.Single(runner.Comandos);
    }

    [Theory]
    [InlineData("proxy;rm -rf /")]
    [InlineData("$(id)")]
    [InlineData("")]
    [InlineData("-malo")]
    public async Task Un_nombre_de_contenedor_invalido_no_se_envia(string nombre)
    {
        var (runner, inventario) = Armar(_ => (true, Volcado, string.Empty));

        var lectura = await inventario.GetNginxLecturaAsync(OrigenDeNginx.DeContenedor(nombre));
        var archivo = await inventario.GetNginxConfigAsync("/etc/nginx/nginx.conf", OrigenDeNginx.DeContenedor(nombre));

        Assert.False(lectura.Success);
        Assert.False(archivo.Success);
        Assert.Empty(runner.Comandos);
    }

    [Fact]
    public async Task El_archivo_del_host_se_lee_con_cat_y_el_del_contenedor_con_docker_exec()
    {
        var (runner, inventario) = Armar(_ => (true, "server {}", string.Empty));

        await inventario.GetNginxConfigAsync("/etc/nginx/conf.d/app.conf");
        await inventario.GetNginxConfigAsync("/etc/nginx/conf.d/app.conf", OrigenDeNginx.DeContenedor("proxy-1"));

        Assert.Equal("cat '/etc/nginx/conf.d/app.conf'", runner.Comandos[0]);
        Assert.Equal("docker exec proxy-1 cat '/etc/nginx/conf.d/app.conf'", runner.Comandos[1]);
    }

    [Fact]
    public async Task Los_sitios_del_host_siguen_disponibles_sin_pasar_por_la_lectura_completa()
    {
        var (_, inventario) = Armar(_ => (true, Volcado, string.Empty));

        var resultado = await inventario.GetNginxSitesAsync();

        Assert.Equal("app.example.com", Assert.Single(resultado.Value!).ServerNames[0]);
    }

    private static string Contenedor(string nombre, string imagen, string estado) =>
        $"{{\"ID\":\"{nombre}\",\"Image\":\"{imagen}\",\"Names\":\"{nombre}\","
        + $"\"Ports\":\"0.0.0.0:80->80/tcp, 0.0.0.0:443->443/tcp\",\"State\":\"{estado}\",\"Status\":\"Up\"}}";

    private static Func<string, (bool Ok, string Salida, string Error)> ServidorConDocker(
        string nginx, params string[] contenedores) =>
        c => c.Contains("echo \"cmc:linux\"", StringComparison.Ordinal)
            ? (true, $"cmc:linux\ncmc:docker=ok\ncmc:nginx={nginx}\n", string.Empty)
            : c.StartsWith("docker ps -a", StringComparison.Ordinal)
                ? (true, string.Join("\n", contenedores) + "\n", string.Empty)
                : (true, string.Empty, string.Empty);

    [Fact]
    public async Task Un_proxy_en_un_contenedor_sin_nginx_en_el_host_hace_aparecer_el_panel()
    {
        var (_, inventario) = Armar(ServidorConDocker("no", Contenedor("proxy-1", "nginx:alpine", "running")));

        var capacidades = await inventario.DetectAsync();

        Assert.True(capacidades.HasNginx);
        Assert.Equal(ServiceState.Available, capacidades.Nginx);
        var origen = Assert.Single(inventario.OrigenesDeNginx);
        Assert.Equal("proxy-1", origen.Contenedor);
    }

    [Fact]
    public async Task Un_nginx_del_host_parado_y_un_contenedor_con_nginx_figuran_los_dos()
    {
        var (_, inventario) = Armar(ServidorConDocker("parado", Contenedor("proxy-1", "nginx:alpine", "running")));

        var capacidades = await inventario.DetectAsync();

        Assert.Equal(ServiceState.NotRunning, capacidades.Nginx);
        Assert.Equal(2, inventario.OrigenesDeNginx.Count);
        Assert.True(inventario.OrigenesDeNginx[0].EsHost);
        Assert.Equal(ServiceState.NotRunning, inventario.OrigenesDeNginx[0].Estado);
        Assert.Equal("proxy-1", inventario.OrigenesDeNginx[1].Contenedor);
    }

    [Fact]
    public async Task Un_contenedor_que_publica_80_y_443_sin_imagen_de_nginx_no_cuenta()
    {
        var (_, inventario) = Armar(ServidorConDocker("no", Contenedor("borde", "traefik:v3", "running")));

        var capacidades = await inventario.DetectAsync();

        Assert.False(capacidades.HasNginx);
        Assert.Empty(inventario.OrigenesDeNginx);
    }

    [Fact]
    public async Task Un_contenedor_de_nginx_detenido_no_cuenta()
    {
        var (_, inventario) = Armar(ServidorConDocker("no", Contenedor("proxy-1", "nginx:alpine", "exited")));

        var capacidades = await inventario.DetectAsync();

        Assert.False(capacidades.HasNginx);
    }

    [Fact]
    public async Task Sin_docker_corriendo_no_se_buscan_contenedores()
    {
        var (runner, inventario) = Armar(_ => (true, "cmc:linux\ncmc:docker=parado\ncmc:nginx=no\n", string.Empty));

        await inventario.DetectAsync();

        Assert.Single(runner.Comandos);
        Assert.Empty(inventario.OrigenesDeNginx);
    }

    [Fact]
    public async Task Un_docker_ps_que_falla_no_rompe_la_deteccion()
    {
        var (_, inventario) = Armar(c => c.Contains("echo \"cmc:linux\"", StringComparison.Ordinal)
            ? (true, "cmc:linux\ncmc:docker=ok\ncmc:nginx=ok\n", string.Empty)
            : (false, string.Empty, "permission denied while trying to connect to the Docker daemon socket"));

        var capacidades = await inventario.DetectAsync();

        Assert.Equal(ServiceState.Available, capacidades.Nginx);
        Assert.Single(inventario.OrigenesDeNginx);
        Assert.True(inventario.OrigenesDeNginx[0].EsHost);
    }

    [Theory]
    [InlineData("nginx", true)]
    [InlineData("nginx:alpine", true)]
    [InlineData("docker.io/library/nginx:1.27", true)]
    [InlineData("nginxinc/nginx-unprivileged:stable", true)]
    [InlineData("registry.example.com:5000/tools/nginx@sha256:abc123", true)]
    [InlineData("traefik:v3", false)]
    [InlineData("caddy", false)]
    [InlineData("ghcr.io/example/app:1", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void La_imagen_se_reconoce_como_nginx_por_su_nombre(string? imagen, bool esperado)
    {
        Assert.Equal(esperado, ContenedoresDeNginx.EsImagenDeNginx(imagen));
    }

    [Fact]
    public void Un_nombre_de_contenedor_que_no_sirve_para_docker_exec_no_figura_entre_los_origenes()
    {
        var contenedores = new[]
        {
            new ContainerInfo("1", "proxy-1", "nginx:alpine", "running", "Up", []),
            new ContainerInfo("2", "a,b", "nginx:alpine", "running", "Up", []),
            new ContainerInfo("3", "proxy-3", "nginx:alpine", "exited", "Exited (0)", []),
        };

        var origen = Assert.Single(ContenedoresDeNginx.Origenes(contenedores));

        Assert.Equal("proxy-1", origen.Contenedor);
    }

    [Fact]
    public async Task El_guion_de_deteccion_descarta_los_procesos_de_un_contenedor_y_publica_el_binario_y_el_archivo()
    {
        var (runner, inventario) = Armar(_ => (true, "cmc:linux\n", string.Empty));

        await inventario.DetectAsync();

        var guion = runner.Comandos[0];
        Assert.Contains("/proc/$pid/cgroup", guion, StringComparison.Ordinal);
        Assert.Contains("cmc:nginxbin=", guion, StringComparison.Ordinal);
        Assert.Contains("cmc:nginxconf=", guion, StringComparison.Ordinal);
    }
}
