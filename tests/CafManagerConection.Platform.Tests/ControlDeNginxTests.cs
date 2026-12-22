using CafManagerConection.Platform;
using CafManagerConection.UseCases.Abstractions;
using NSubstitute;

namespace CafManagerConection.Platform.Tests;

public sealed class ControlDeNginxTests
{
    private const string RutasDeSistema = "/usr/local/bin:/usr/local/sbin:/usr/sbin:/sbin:/snap/bin";

    private static readonly OrigenDeNginx Host = OrigenDeNginx.DelHost(ServiceState.Available);

    private static readonly OrigenDeNginx Contenedor = OrigenDeNginx.DeContenedor("web-1");

    private sealed class RunnerFalso(bool exito = true, string salida = "", string error = "")
        : IEjecutorConPrivilegios
    {
        public List<string> Comandos { get; } = [];

        public Task<(bool Success, string Output, string Error)> RunAsync(
            string command, int timeoutSeconds, CancellationToken ct = default)
        {
            Comandos.Add(command);
            return Task.FromResult((exito, salida, error));
        }

        public Task<(bool Success, string Output, string Error)> RunWithSudoAsync(
            string command, int timeoutSeconds, CancellationToken ct = default) =>
            RunAsync(command, timeoutSeconds, ct);
    }

    [Fact]
    public async Task Validar_en_el_host_corre_nginx_t_con_el_PATH_ampliado()
    {
        var runner = new RunnerFalso();

        await new ControlDeNginx(runner, "nginx").ValidarAsync(Host);

        Assert.Equal($"PATH=\"$PATH:{RutasDeSistema}\" nginx -t 2>&1", Assert.Single(runner.Comandos));
    }

    [Fact]
    public async Task Validar_usa_el_nginx_resuelto_con_su_archivo_de_configuracion()
    {
        var runner = new RunnerFalso();
        var resuelto = "'/opt/nginx/sbin/nginx' -c '/opt/nginx/conf/nginx.conf'";

        await new ControlDeNginx(runner, resuelto).ValidarAsync(Host);

        Assert.Equal($"PATH=\"$PATH:{RutasDeSistema}\" {resuelto} -t 2>&1", Assert.Single(runner.Comandos));
    }

    [Fact]
    public async Task Validar_en_un_contenedor_usa_docker_exec()
    {
        var runner = new RunnerFalso();

        await new ControlDeNginx(runner, "nginx").ValidarAsync(Contenedor);

        Assert.Equal("docker exec web-1 nginx -t 2>&1", Assert.Single(runner.Comandos));
    }

    [Fact]
    public async Task Recargar_prueba_y_recarga_en_un_solo_comando_del_host()
    {
        var runner = new RunnerFalso();

        await new ControlDeNginx(runner, "nginx").RecargarAsync(Host);

        Assert.Equal(
            $"export PATH=\"$PATH:{RutasDeSistema}\"; nginx -t 2>&1 && nginx -s reload 2>&1",
            Assert.Single(runner.Comandos));
    }

    [Fact]
    public async Task Recargar_en_un_contenedor_encadena_la_prueba_y_la_recarga_con_docker_exec()
    {
        var runner = new RunnerFalso();

        await new ControlDeNginx(runner, "nginx").RecargarAsync(Contenedor);

        Assert.Equal(
            "docker exec web-1 nginx -t 2>&1 && docker exec web-1 nginx -s reload 2>&1",
            Assert.Single(runner.Comandos));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Ningun_comando_reinicia_nginx(bool enContenedor)
    {
        var origen = enContenedor ? Contenedor : Host;

        foreach (var comando in new[]
                 {
                     ControlDeNginx.ComandoDeValidacion(origen, "nginx"),
                     ControlDeNginx.ComandoDeRecarga(origen, "nginx"),
                 })
        {
            Assert.DoesNotContain("restart", comando, StringComparison.Ordinal);
            Assert.DoesNotContain("systemctl", comando, StringComparison.Ordinal);
            Assert.DoesNotContain("-s stop", comando, StringComparison.Ordinal);
            Assert.DoesNotContain("-s quit", comando, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData("web; reboot")]
    [InlineData("-f")]
    [InlineData("web 1")]
    [InlineData("$(id)")]
    [InlineData("web`id`")]
    [InlineData("")]
    public async Task Un_nombre_de_contenedor_invalido_no_ejecuta_nada(string nombre)
    {
        var runner = new RunnerFalso();
        var control = new ControlDeNginx(runner, "nginx");
        var origen = new OrigenDeNginx(nombre, ServiceState.Available);

        var validacion = await control.ValidarAsync(origen);
        var recarga = await control.RecargarAsync(origen);

        Assert.Empty(runner.Comandos);
        Assert.False(validacion.Correcto);
        Assert.False(recarga.Correcto);
        Assert.Contains("no se envió nada", recarga.Salida, StringComparison.Ordinal);
    }

    [Fact]
    public void Un_origen_se_puede_enviar_si_es_el_host_o_su_contenedor_tiene_un_nombre_valido()
    {
        Assert.True(ControlDeNginx.PuedeEnviarse(Host));
        Assert.True(ControlDeNginx.PuedeEnviarse(Contenedor));
        Assert.False(ControlDeNginx.PuedeEnviarse(new OrigenDeNginx("web;id", ServiceState.Available)));
    }

    [Fact]
    public async Task El_registro_lleva_el_verbo_y_nunca_el_nombre_del_contenedor()
    {
        var logger = Substitute.For<IAppLogger>();
        var conexion = Guid.NewGuid();
        var control = new ControlDeNginx(new RunnerFalso(), "nginx", 30, logger, conexion);

        await control.ValidarAsync(Contenedor);
        await control.RecargarAsync(Contenedor);

        logger.Received(1).PlatformActionPerformed(conexion, "nginx -t");
        logger.Received(1).PlatformActionPerformed(conexion, "nginx -s reload");
        logger.DidNotReceive().PlatformActionPerformed(
            Arg.Any<Guid>(), Arg.Is<string>(accion => accion.Contains("web-1", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task Un_nombre_invalido_no_deja_ningun_registro()
    {
        var logger = Substitute.For<IAppLogger>();
        var control = new ControlDeNginx(new RunnerFalso(), "nginx", 30, logger);

        await control.RecargarAsync(new OrigenDeNginx("web;id", ServiceState.Available));

        logger.DidNotReceiveWithAnyArgs().PlatformActionPerformed(default, default!);
    }

    [Fact]
    public async Task Una_configuracion_invalida_devuelve_el_error_de_nginx_sin_recargar()
    {
        const string salida = "nginx: [emerg] unexpected \"}\" in /etc/nginx/conf.d/a.conf:3\n"
                              + "nginx: configuration file /etc/nginx/nginx.conf test failed\n";

        var resultado = await new ControlDeNginx(new RunnerFalso(exito: false, salida: salida), "nginx")
            .RecargarAsync(Host);

        Assert.False(resultado.Correcto);
        Assert.Contains("test failed", resultado.Salida, StringComparison.Ordinal);
        Assert.DoesNotContain("reload", resultado.Salida, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Una_validacion_correcta_devuelve_lo_que_imprimio_nginx()
    {
        const string salida = "nginx: the configuration file /etc/nginx/nginx.conf syntax is ok\n"
                              + "nginx: configuration file /etc/nginx/nginx.conf test is successful\n";

        var resultado = await new ControlDeNginx(new RunnerFalso(salida: salida), "nginx").ValidarAsync(Host);

        Assert.True(resultado.Correcto);
        Assert.Equal(salida.Trim(), resultado.Salida);
    }

    [Fact]
    public async Task Si_la_salida_va_por_el_canal_de_error_se_devuelve_ese_texto()
    {
        var resultado = await new ControlDeNginx(
                new RunnerFalso(exito: false, error: "sudo: a password is required"), "nginx")
            .ValidarAsync(Host);

        Assert.False(resultado.Correcto);
        Assert.Equal("sudo: a password is required", resultado.Salida);
    }

    [Fact]
    public async Task Una_salida_vacia_dice_listo()
    {
        var resultado = await new ControlDeNginx(new RunnerFalso(), "nginx").RecargarAsync(Host);

        Assert.True(resultado.Correcto);
        Assert.Equal("Listo.", resultado.Salida);
    }
}
