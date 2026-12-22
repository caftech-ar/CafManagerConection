using CafManagerConection.Platform;
using CafManagerConection.UseCases.Abstractions;

namespace CafManagerConection.Platform.Tests;

public sealed class ComandoDeSupervisorctlTests
{
    private sealed class RunnerDeDeteccion(string deteccion) : IEjecutorConPrivilegios
    {
        public List<string> Comandos { get; } = [];

        public Task<(bool Success, string Output, string Error)> RunAsync(
            string command, int timeoutSeconds, CancellationToken ct = default)
        {
            Comandos.Add(command);

            return Task.FromResult(
                (true, Comandos.Count == 1 ? deteccion : string.Empty, string.Empty));
        }

        public Task<(bool Success, string Output, string Error)> RunWithSudoAsync(
            string command, int timeoutSeconds, CancellationToken ct = default) =>
            RunAsync(command, timeoutSeconds, ct);
    }

    private static async Task<(PlatformInventory Inventario, RunnerDeDeteccion Runner)> Detectar(
        string marcas)
    {
        var runner = new RunnerDeDeteccion("cmc:linux\n" + marcas + "cmc:supervisord=ok\n");
        var inventario = new PlatformInventory(runner);
        await inventario.DetectAsync();

        return (inventario, runner);
    }

    [Theory]
    [InlineData("/usr/bin/supervisorctl")]
    [InlineData("/opt/app/venv/bin/supervisorctl")]
    [InlineData("/opt/mi app/supervisord.conf")]
    [InlineData("/etc/supervisor/conf.d/app-1_b.conf")]
    public void Una_ruta_absoluta_sin_caracteres_de_shell_es_valida(string ruta) =>
        Assert.True(ControlDeSupervisor.EsRutaValida(ruta));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("/")]
    [InlineData("supervisorctl")]
    [InlineData("conf/supervisord.conf")]
    [InlineData("/tmp/x$(id>/tmp/pwn)")]
    [InlineData("/tmp/x$HOME")]
    [InlineData("/tmp/x`id`")]
    [InlineData("/tmp/x\"y")]
    [InlineData("/tmp/x'y")]
    [InlineData("/tmp/x\\y")]
    [InlineData("/tmp/x\ty")]
    [InlineData("/tmp/x\u0085y")]
    [InlineData("/tmp/x\u007Fy")]
    public void Una_ruta_con_sintaxis_de_shell_o_relativa_se_rechaza(string? ruta) =>
        Assert.False(ControlDeSupervisor.EsRutaValida(ruta));

    [Fact]
    public void Una_ruta_de_mas_de_4096_caracteres_se_rechaza() =>
        Assert.False(ControlDeSupervisor.EsRutaValida("/" + new string('a', 4096)));

    [Fact]
    public void Cada_ruta_valida_se_cita_por_separado()
    {
        var comando = ControlDeSupervisor.ArmarSupervisorctl(
            "/opt/mi app/venv/bin/supervisorctl", "/opt/mi app/supervisord.conf");

        Assert.Equal(
            "'/opt/mi app/venv/bin/supervisorctl' -c '/opt/mi app/supervisord.conf'", comando);
    }

    [Fact]
    public void Sin_rutas_el_comando_es_supervisorctl_a_secas() =>
        Assert.Equal("supervisorctl", ControlDeSupervisor.ArmarSupervisorctl(null, null));

    [Fact]
    public void Un_binario_invalido_se_descarta_y_la_configuracion_valida_se_conserva() =>
        Assert.Equal(
            "supervisorctl -c '/etc/supervisor/supervisord.conf'",
            ControlDeSupervisor.ArmarSupervisorctl(
                "/tmp/x$(id)/supervisorctl", "/etc/supervisor/supervisord.conf"));

    [Fact]
    public void Una_configuracion_invalida_se_descarta_y_el_binario_valido_se_conserva() =>
        Assert.Equal(
            "'/opt/app/venv/bin/supervisorctl'",
            ControlDeSupervisor.ArmarSupervisorctl(
                "/opt/app/venv/bin/supervisorctl", "/tmp/x`id`"));

    [Fact]
    public async Task Una_configuracion_con_sustitucion_de_comandos_no_llega_al_comando()
    {
        var (inventario, runner) = await Detectar("cmc:supconf=/tmp/x$(id>/tmp/pwn)\n");

        await inventario.GetSupervisorAsync();

        Assert.Equal("supervisorctl status", runner.Comandos[^1]);
        Assert.Equal("supervisorctl", inventario.SupervisorctlResuelto);
    }

    [Fact]
    public async Task Un_binario_con_acento_grave_no_llega_al_comando()
    {
        var (inventario, runner) = await Detectar(
            "cmc:supbin=/tmp/`id`/supervisorctl\ncmc:supconf=/etc/supervisor/supervisord.conf\n");

        await inventario.GetSupervisorAsync();

        Assert.Equal(
            "supervisorctl -c '/etc/supervisor/supervisord.conf' status", runner.Comandos[^1]);
        Assert.DoesNotContain('`', runner.Comandos[^1]);
    }

    [Fact]
    public async Task Las_rutas_con_espacios_viajan_citadas_en_la_consulta_y_en_la_accion()
    {
        var (inventario, runner) = await Detectar(
            "cmc:supbin=/opt/mi app/bin/supervisorctl\ncmc:supconf=/opt/mi app/supervisord.conf\n");

        await inventario.GetSupervisorAsync();
        await new ControlDeSupervisor(runner, inventario.SupervisorctlResuelto)
            .EjecutarAsync(AccionDeProceso.Reiniciar, "api");

        Assert.Equal(
            "'/opt/mi app/bin/supervisorctl' -c '/opt/mi app/supervisord.conf' restart api",
            runner.Comandos[^1]);
    }

    [Fact]
    public async Task Sin_marcas_de_supervisorctl_se_usa_supervisorctl_a_secas()
    {
        var (inventario, runner) = await Detectar(string.Empty);

        await inventario.GetSupervisorAsync();

        Assert.Equal("supervisorctl status", runner.Comandos[^1]);
    }

    [Fact]
    public async Task Una_marca_vieja_con_el_comando_armado_se_ignora()
    {
        var (inventario, runner) = await Detectar("cmc:supctl=/tmp/x$(id) -c \"/tmp/y\"\n");

        await inventario.GetSupervisorAsync();

        Assert.Equal("supervisorctl status", runner.Comandos[^1]);
    }

    [Fact]
    public async Task El_guion_publica_las_dos_rutas_por_separado_y_no_arma_comillas_dobles()
    {
        var (_, runner) = await Detectar(string.Empty);
        var guion = runner.Comandos[0];

        Assert.Contains("cmc:supbin=", guion, StringComparison.Ordinal);
        Assert.Contains("cmc:supconf=", guion, StringComparison.Ordinal);
        Assert.DoesNotContain("cmc:supctl=", guion, StringComparison.Ordinal);
        Assert.DoesNotContain("comando=\"$sup", guion, StringComparison.Ordinal);
    }
}
