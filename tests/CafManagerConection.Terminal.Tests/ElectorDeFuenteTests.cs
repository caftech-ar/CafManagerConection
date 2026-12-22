using CafManagerConection.Terminal;

namespace CafManagerConection.Terminal.Tests;

/// <summary>El terminal sólo usa fuentes de ancho fijo: una ausente o proporcional se reemplaza por Consolas o Courier New.</summary>
public sealed class ElectorDeFuenteTests
{
    private static Func<string, SondaDeFuente?> Instaladas(params SondaDeFuente[] sondas) =>
        nombre => sondas
            .Where(s => string.Equals(s.NombreResuelto, nombre, StringComparison.OrdinalIgnoreCase))
            .Select(s => (SondaDeFuente?)s)
            .FirstOrDefault();

    private static SondaDeFuente FijaCon(string nombre) => new(nombre, 80, 80);

    private static SondaDeFuente ProporcionalCon(string nombre) => new(nombre, 40, 100);

    [Fact]
    public void Una_fuente_instalada_de_ancho_fijo_se_usa_tal_cual()
    {
        var elegida = ElectorDeFuente.Elegir("Cascadia Mono", Instaladas(FijaCon("Cascadia Mono"), FijaCon("Consolas")));

        Assert.Equal("Cascadia Mono", elegida);
    }

    [Fact]
    public void Una_fuente_no_instalada_se_reemplaza_por_Consolas()
    {
        var elegida = ElectorDeFuente.Elegir("Cascadia Mono", Instaladas(FijaCon("Consolas"), FijaCon("Courier New")));

        Assert.Equal("Consolas", elegida);
    }

    [Fact]
    public void Una_fuente_que_el_sistema_sustituyo_se_descarta()
    {
        Func<string, SondaDeFuente?> sondar = nombre => nombre switch
        {
            "Cascadia Mono" => new SondaDeFuente("Microsoft Sans Serif", 80, 80),
            "Consolas" => FijaCon("Consolas"),
            _ => null,
        };

        Assert.Equal("Consolas", ElectorDeFuente.Elegir("Cascadia Mono", sondar));
    }

    [Fact]
    public void Una_fuente_proporcional_se_descarta()
    {
        var elegida = ElectorDeFuente.Elegir("Segoe UI", Instaladas(ProporcionalCon("Segoe UI"), FijaCon("Consolas")));

        Assert.Equal("Consolas", elegida);
    }

    [Fact]
    public void Sin_Consolas_se_usa_Courier_New()
    {
        var elegida = ElectorDeFuente.Elegir("Cascadia Mono", Instaladas(FijaCon("Courier New")));

        Assert.Equal("Courier New", elegida);
    }

    [Fact]
    public void Una_alternativa_proporcional_tampoco_sirve()
    {
        var elegida = ElectorDeFuente.Elegir("Segoe UI", Instaladas(ProporcionalCon("Segoe UI"), ProporcionalCon("Consolas")));

        Assert.Equal("Courier New", elegida);
    }

    [Fact]
    public void Las_mayusculas_del_nombre_no_descartan_la_fuente()
    {
        var elegida = ElectorDeFuente.Elegir("cascadia mono", Instaladas(FijaCon("Cascadia Mono"), FijaCon("Consolas")));

        Assert.Equal("cascadia mono", elegida);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Un_nombre_vacio_da_Consolas(string? pedida)
    {
        var elegida = ElectorDeFuente.Elegir(pedida, Instaladas(FijaCon("Consolas")));

        Assert.Equal("Consolas", elegida);
    }

    [Fact]
    public void Una_fuente_de_medida_nula_no_sirve()
    {
        var elegida = ElectorDeFuente.Elegir("Cascadia Mono", Instaladas(new SondaDeFuente("Cascadia Mono", 0, 0), FijaCon("Consolas")));

        Assert.Equal("Consolas", elegida);
    }

    [Fact]
    public void Consolas_medida_en_el_equipo_es_de_ancho_fijo()
    {
        var sonda = EnSta(() => ElectorDeFuente.Sondear("Consolas", 10f));

        Assert.NotNull(sonda);
        Assert.Equal("Consolas", sonda!.Value.NombreResuelto);
        Assert.Equal(sonda.Value.AnchoDeI, sonda.Value.AnchoDeM);
    }

    [Fact]
    public void Segoe_UI_medida_en_el_equipo_es_proporcional()
    {
        var sonda = EnSta(() => ElectorDeFuente.Sondear("Segoe UI", 10f));

        Assert.NotNull(sonda);
        Assert.NotEqual(sonda!.Value.AnchoDeI, sonda.Value.AnchoDeM);
    }

    [Fact]
    public void El_control_reemplaza_una_fuente_inexistente_por_una_de_ancho_fijo()
    {
        var nombre = EnSta(() =>
        {
            using var terminal = new TerminalControl();
            terminal.ApplyTheme(dark: true, "Fuente Inexistente Example", 10, scrollback: 100);

            return terminal.NombreDeLaFuente;
        });

        Assert.Contains(nombre, new[] { "Consolas", "Courier New" });
    }

    [Fact]
    public void El_control_reemplaza_una_fuente_proporcional_por_una_de_ancho_fijo()
    {
        var nombre = EnSta(() =>
        {
            using var terminal = new TerminalControl();
            terminal.ApplyTheme(dark: true, "Segoe UI", 10, scrollback: 100);

            return terminal.NombreDeLaFuente;
        });

        Assert.Contains(nombre, new[] { "Consolas", "Courier New" });
    }

    [Fact]
    public void Una_fuente_valida_se_conserva_al_hacer_zoom()
    {
        var (antes, despues, cambio) = EnSta(() =>
        {
            using var terminal = new TerminalControl();
            terminal.ApplyTheme(dark: true, "Consolas", 10, scrollback: 100);

            var antes = terminal.NombreDeLaFuente;
            var cambio = terminal.Zoom(2f);

            return (antes, terminal.NombreDeLaFuente, cambio);
        });

        Assert.Equal("Consolas", antes);
        Assert.Equal("Consolas", despues);
        Assert.True(cambio);
    }

    [Fact]
    public void Sin_ninguna_preferencia_el_control_arranca_con_una_fuente_de_ancho_fijo()
    {
        var sonda = EnSta(() =>
        {
            using var terminal = new TerminalControl();

            return ElectorDeFuente.Sondear(terminal.NombreDeLaFuente, 10f);
        });

        Assert.NotNull(sonda);
        Assert.Equal(sonda!.Value.AnchoDeI, sonda.Value.AnchoDeM);
    }

    private static T EnSta<T>(Func<T> accion)
    {
        T? resultado = default;
        Exception? fallo = null;

        var hilo = new Thread(() =>
        {
            try
            {
                resultado = accion();
            }
            catch (Exception ex)
            {
                fallo = ex;
            }
        });

        hilo.SetApartmentState(ApartmentState.STA);
        hilo.Start();

        Assert.True(hilo.Join(TimeSpan.FromSeconds(30)), "El hilo STA no terminó.");

        if (fallo is not null)
        {
            throw new Xunit.Sdk.XunitException($"{fallo.GetType().Name}: {fallo.Message}");
        }

        return resultado!;
    }
}
