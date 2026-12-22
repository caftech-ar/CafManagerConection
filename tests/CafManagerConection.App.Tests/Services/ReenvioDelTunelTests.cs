using CafManagerConection.App.Services;
using CafManagerConection.Domain.Connections;
using CafManagerConection.Ssh;

namespace CafManagerConection.App.Tests.Services;

public sealed class ReenvioDelTunelTests
{
    private static SshTunnel Tunel(string nombre = "db", int local = 15432) =>
        new(Guid.NewGuid(), Guid.NewGuid(), nombre, local, "localhost", 5432);

    private static TunnelHost AnfitrionDetenido() => new(
        new SshSessionRequest(
            Guid.NewGuid(), "192.0.2.10", 22, "prueba", SshAuthMethod.Password,
            null, null, 0, 80, 24, 5),
        new VerificadorQueAcepta(),
        null);

    private sealed class VerificadorQueAcepta : IHostKeyVerifier
    {
        public HostKeyDecision Verify(
            Guid connectionId, string host, string fingerprint, string? known) =>
            HostKeyDecision.Accept;
    }

    [Fact]
    public void Un_tunel_activo_se_confirma_diciendo_que_primero_se_baja_y_que_puerto_se_libera()
    {
        var texto = ReenvioDelTunel.TextoDeBaja("db", 15432, activo: true);

        Assert.Contains("«db»", texto, StringComparison.Ordinal);
        Assert.Contains("Está activo", texto, StringComparison.Ordinal);
        Assert.Contains("15432", texto, StringComparison.Ordinal);
    }

    [Fact]
    public void Un_tunel_detenido_se_confirma_sin_hablar_de_bajarlo()
    {
        var texto = ReenvioDelTunel.TextoDeBaja("db", 15432, activo: false);

        Assert.Contains("No está activo", texto, StringComparison.Ordinal);
        Assert.DoesNotContain("primero se lo baja", texto, StringComparison.Ordinal);
    }

    [Fact]
    public void El_aviso_de_cambio_nombra_al_tunel_y_dice_que_se_aplica_al_volver_a_levantarlo()
    {
        var aviso = ReenvioDelTunel.AvisoDeCambio("db");

        Assert.Contains("«db»", aviso, StringComparison.Ordinal);
        Assert.Contains("volver a levantarlo", aviso, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(15432, "localhost", 5432, false)]
    [InlineData(15433, "localhost", 5432, true)]
    [InlineData(15432, "198.51.100.7", 5432, true)]
    [InlineData(15432, "localhost", 5433, true)]
    [InlineData(15432, "LOCALHOST", 5432, false)]
    public void Solo_cambia_el_reenvio_lo_que_el_reenvio_usa(
        int puertoLocal, string hostRemoto, int puertoRemoto, bool esperado)
    {
        Assert.Equal(
            esperado,
            ReenvioDelTunel.CambiaElReenvio(Tunel(), puertoLocal, hostRemoto, puertoRemoto));
    }

    [Fact]
    public void Sin_anfitriones_ningun_tunel_esta_activo()
    {
        Assert.False(ReenvioDelTunel.EstaActivo(null, Guid.NewGuid()));
        Assert.False(ReenvioDelTunel.EstaActivo([], Guid.NewGuid()));
    }

    [Fact]
    public void Un_anfitrion_sin_reenvios_no_tiene_activo_ningun_tunel()
    {
        Assert.False(ReenvioDelTunel.EstaActivo([AnfitrionDetenido()], Guid.NewGuid()));
    }

    [Fact]
    public async Task Quitar_sin_sesion_abierta_borra_la_definicion_por_su_id()
    {
        var tunel = Tunel();
        var borrados = new List<Guid>();

        await ReenvioDelTunel.BorrarYBajarAsync(
            tunel,
            null,
            id =>
            {
                borrados.Add(id);
                return Task.CompletedTask;
            });

        Assert.Equal(tunel.Id, Assert.Single(borrados));
    }

    [Fact]
    public async Task Quitar_con_un_anfitrion_donde_no_esta_activo_tambien_borra_la_definicion()
    {
        var tunel = Tunel();
        var borrados = 0;

        await ReenvioDelTunel.BorrarYBajarAsync(
            tunel,
            [AnfitrionDetenido()],
            _ =>
            {
                borrados++;
                return Task.CompletedTask;
            });

        Assert.Equal(1, borrados);
    }

    [Fact]
    public async Task Si_el_borrado_falla_la_excepcion_llega_a_quien_llamo()
    {
        var tunel = Tunel();

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            ReenvioDelTunel.BorrarYBajarAsync(
                tunel,
                [AnfitrionDetenido()],
                _ => throw new InvalidOperationException("sin acceso a la base")));
    }
}
