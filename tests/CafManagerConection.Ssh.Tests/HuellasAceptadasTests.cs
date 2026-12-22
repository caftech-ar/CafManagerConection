namespace CafManagerConection.Ssh.Tests;

public sealed class HuellasAceptadasTests
{
    private const string HuellaA = "SHA256:CWssi821D0fiPfWBwerVnZKDHwiGni/kzdyXdPzTyE8";
    private const string HuellaB = "SHA256:PRJO4wILjxSeTcS4DyKudjXQNwjXelQMys1uqlTA6CI";

    [Fact]
    public void Una_huella_nueva_pregunta()
    {
        var memoria = new HuellasAceptadas();
        var preguntas = 0;

        var decision = memoria.Resolver(
            HuellaA,
            () =>
            {
                preguntas++;
                return HostKeyDecision.Accept;
            });

        Assert.Equal(HostKeyDecision.Accept, decision);
        Assert.Equal(1, preguntas);
    }

    [Theory]
    [InlineData(HostKeyDecision.Accept)]
    [InlineData(HostKeyDecision.AcceptAndRemember)]
    public void Una_huella_aceptada_no_vuelve_a_preguntar(HostKeyDecision aceptada)
    {
        var memoria = new HuellasAceptadas();
        var preguntas = 0;

        HostKeyDecision Preguntar()
        {
            preguntas++;
            return aceptada;
        }

        memoria.Resolver(HuellaA, Preguntar);
        var segunda = memoria.Resolver(HuellaA, Preguntar);

        Assert.Equal(aceptada, segunda);
        Assert.Equal(1, preguntas);
    }

    [Fact]
    public void Un_rechazo_no_se_recuerda_y_el_reintento_vuelve_a_preguntar()
    {
        var memoria = new HuellasAceptadas();
        var preguntas = 0;

        var primera = memoria.Resolver(
            HuellaA,
            () =>
            {
                preguntas++;
                return HostKeyDecision.Reject;
            });

        var segunda = memoria.Resolver(
            HuellaA,
            () =>
            {
                preguntas++;
                return HostKeyDecision.Accept;
            });

        Assert.Equal(HostKeyDecision.Reject, primera);
        Assert.Equal(HostKeyDecision.Accept, segunda);
        Assert.Equal(2, preguntas);
    }

    [Fact]
    public void Un_rechazo_posterior_no_borra_una_aceptacion_de_otra_huella()
    {
        var memoria = new HuellasAceptadas();

        memoria.Resolver(HuellaA, () => HostKeyDecision.Accept);
        memoria.Resolver(HuellaB, () => HostKeyDecision.Reject);

        var preguntas = 0;

        var decision = memoria.Resolver(
            HuellaA,
            () =>
            {
                preguntas++;
                return HostKeyDecision.Reject;
            });

        Assert.Equal(HostKeyDecision.Accept, decision);
        Assert.Equal(0, preguntas);
    }

    [Fact]
    public void Una_huella_distinta_de_la_aceptada_pregunta()
    {
        var memoria = new HuellasAceptadas();
        memoria.Resolver(HuellaA, () => HostKeyDecision.AcceptAndRemember);

        var preguntas = 0;

        memoria.Resolver(
            HuellaB,
            () =>
            {
                preguntas++;
                return HostKeyDecision.Reject;
            });

        Assert.Equal(1, preguntas);
    }

    [Fact]
    public void La_comparacion_de_la_huella_distingue_mayusculas()
    {
        var memoria = new HuellasAceptadas();
        memoria.Resolver(HuellaA, () => HostKeyDecision.Accept);

        var preguntas = 0;

        memoria.Resolver(
            HuellaA.ToLowerInvariant(),
            () =>
            {
                preguntas++;
                return HostKeyDecision.Accept;
            });

        Assert.Equal(1, preguntas);
    }

    [Fact]
    public void La_huella_conocida_vigente_gana_sobre_la_copiada_al_armar_el_pedido()
    {
        Assert.Equal(HuellaA, HuellasAceptadas.Conocida(HuellaA, null));
        Assert.Equal(HuellaA, HuellasAceptadas.Conocida(HuellaA, HuellaB));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Sin_huella_vigente_se_usa_la_del_pedido(string? vigente)
    {
        Assert.Equal(HuellaB, HuellasAceptadas.Conocida(vigente, HuellaB));
        Assert.Null(HuellasAceptadas.Conocida(vigente, null));
    }

    [Fact]
    public async Task Las_consultas_concurrentes_no_pierden_una_aceptacion()
    {
        var memoria = new HuellasAceptadas();

        var tareas = Enumerable.Range(0, 32)
            .Select(i => Task.Run(() => memoria.Resolver(
                i % 2 == 0 ? HuellaA : HuellaB,
                () => HostKeyDecision.Accept)))
            .ToArray();

        await Task.WhenAll(tareas);

        var preguntas = 0;

        foreach (var huella in new[] { HuellaA, HuellaB })
        {
            memoria.Resolver(
                huella,
                () =>
                {
                    preguntas++;
                    return HostKeyDecision.Reject;
                });
        }

        Assert.Equal(0, preguntas);
    }
}
