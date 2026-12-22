using CafManagerConection.Platform;
using CafManagerConection.UseCases.Abstractions;

namespace CafManagerConection.Platform.Tests;

public sealed class GuionDeLaFichaDelContenedorTests
{
    private static async Task<(string Guion, int Tiempo)> PedirAsync()
    {
        var ejecutor = new Ejecutor();

        await new ControlDeDocker(ejecutor).GetDetalleAsync("miapp-web-1");

        var llamada = Assert.Single(ejecutor.Llamadas);

        return llamada;
    }

    [Fact]
    public async Task El_resumen_se_pide_como_un_arreglo_json_con_la_ruta_y_los_argumentos_por_separado()
    {
        var (guion, _) = await PedirAsync();

        Assert.Contains("cmc:resumen", guion, StringComparison.Ordinal);
        Assert.Contains(ControlDeDocker.FormatoDelResumen, guion, StringComparison.Ordinal);
        Assert.Contains("{{json .Path}},{{json .Args}}", guion, StringComparison.Ordinal);
        Assert.DoesNotContain("{{range .Args}}", guion, StringComparison.Ordinal);
        Assert.DoesNotContain("{{.Path}}", guion, StringComparison.Ordinal);
    }

    [Fact]
    public void Cada_campo_del_resumen_es_un_valor_json_propio()
    {
        var campos = ControlDeDocker.FormatoDelResumen.Split("},{{", StringSplitOptions.None);

        Assert.Equal(12, campos.Length);
        Assert.All(campos, c => Assert.Contains("json ", c, StringComparison.Ordinal));
    }

    [Fact]
    public async Task La_ficha_pide_como_termino_el_contenedor_y_sus_limites()
    {
        var (guion, _) = await PedirAsync();

        Assert.Contains("cmc:terminacion", guion, StringComparison.Ordinal);
        Assert.Contains("{{json .State.ExitCode}}", guion, StringComparison.Ordinal);
        Assert.Contains("{{json .State.OOMKilled}}", guion, StringComparison.Ordinal);
        Assert.Contains("{{json .State.FinishedAt}}", guion, StringComparison.Ordinal);
        Assert.Contains("{{json .State.Error}}", guion, StringComparison.Ordinal);
        Assert.Contains("cmc:limites", guion, StringComparison.Ordinal);
        Assert.Contains("{{json .HostConfig.Memory}}", guion, StringComparison.Ordinal);
        Assert.Contains("{{json .HostConfig.NanoCpus}}", guion, StringComparison.Ordinal);
    }

    [Fact]
    public async Task El_chequeo_de_salud_se_pide_bajo_la_proteccion_de_un_contenedor_sin_chequeo_y_acotado()
    {
        var (guion, _) = await PedirAsync();

        Assert.Contains("cmc:chequeo", guion, StringComparison.Ordinal);
        Assert.Contains("{{with index .State \"Health\"}}", ControlDeDocker.FormatoDelChequeo, StringComparison.Ordinal);
        Assert.Contains("printf \"%.300s\" .Output", ControlDeDocker.FormatoDelChequeo, StringComparison.Ordinal);
        Assert.Contains("| tail -n 1", guion, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Las_consultas_nuevas_no_abortan_la_ficha_si_fallan()
    {
        var (guion, _) = await PedirAsync();

        foreach (var marca in new[] { "cmc:chequeo", "cmc:terminacion", "cmc:limites" })
        {
            var desde = guion.IndexOf(marca, StringComparison.Ordinal);
            var hasta = guion.IndexOf("echo ", desde + marca.Length, StringComparison.Ordinal);
            var comando = guion[desde..hasta];

            Assert.Contains("2>/dev/null", comando, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task La_ficha_sigue_sin_pedir_el_entorno_del_contenedor()
    {
        var (guion, _) = await PedirAsync();

        Assert.DoesNotContain(".Config.Env", guion, StringComparison.Ordinal);
        Assert.DoesNotContain("{{json .Config}}", guion, StringComparison.Ordinal);
    }

    /// <summary>Un ejecutor que anota cada guion y contesta vacío.</summary>
    private sealed class Ejecutor : IEjecutorConPrivilegios
    {
        public List<(string Guion, int Tiempo)> Llamadas { get; } = [];

        /// <inheritdoc />
        public Task<(bool Success, string Output, string Error)> RunAsync(
            string command, int timeoutSeconds, CancellationToken ct = default)
        {
            Llamadas.Add((command, timeoutSeconds));
            return Task.FromResult((true, string.Empty, string.Empty));
        }

        /// <inheritdoc />
        public Task<(bool Success, string Output, string Error)> RunWithSudoAsync(
            string command, int timeoutSeconds, CancellationToken ct = default) =>
            RunAsync(command, timeoutSeconds, ct);
    }
}
