using System.Text;
using CafManagerConection.Terminal;

namespace CafManagerConection.Terminal.Tests;

/// <summary>Con vim, less o htop en pantalla alternativa la búsqueda opera sólo sobre lo que se ve.</summary>
public sealed class BusquedaEnPantallaAlternativaTests
{
    private const string EntrarAlternativa = "\u001b[?1049h\u001b[H";

    private const string SalirAlternativa = "\u001b[?1049l";

    private static T EnSta<T>(Func<TerminalControl, T> accion)
    {
        T? resultado = default;
        Exception? fallo = null;

        var hilo = new Thread(() =>
        {
            try
            {
                using var terminal = new TerminalControl();
                terminal.ApplyTheme(dark: true, "Consolas", 10, scrollback: 100);
                terminal.Size = new System.Drawing.Size(400, 100);

                resultado = accion(terminal);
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

    private static void Escribir(TerminalControl terminal, string texto) =>
        terminal.Write(Encoding.UTF8.GetBytes(texto));

    [Fact]
    public void Dentro_de_la_alternativa_no_se_cuentan_las_coincidencias_de_la_principal_oculta()
    {
        var total = EnSta(t =>
        {
            Escribir(t, "objetivo en la salida del shell\r\n");
            Escribir(t, EntrarAlternativa + "otra cosa en el editor");

            t.Buscar("objetivo");

            return t.TotalCoincidencias;
        });

        Assert.Equal(0, total);
    }

    [Fact]
    public void Una_coincidencia_visible_en_la_alternativa_se_cuenta_sola()
    {
        var (total, actual) = EnSta(t =>
        {
            Escribir(t, "dato en el shell\r\n");
            Escribir(t, EntrarAlternativa + "un dato visible");

            t.Buscar("dato");

            return (t.TotalCoincidencias, t.CoincidenciaActual);
        });

        Assert.Equal(1, total);
        Assert.Equal(1, actual);
    }

    [Fact]
    public void Entrar_a_la_alternativa_con_la_busqueda_abierta_la_rehace_y_avisa()
    {
        var (antes, dentro, avisosDentro, fuera, avisosFuera) = EnSta(t =>
        {
            var avisos = 0;
            t.BusquedaActualizada += (_, _) => avisos++;

            Escribir(t, "dato uno\r\ndato dos\r\n");
            t.Buscar("dato");
            var totalAntes = t.TotalCoincidencias;

            Escribir(t, EntrarAlternativa + "nada que ver");
            var totalDentro = t.TotalCoincidencias;
            var avisadoDentro = avisos;

            Escribir(t, SalirAlternativa);

            return (totalAntes, totalDentro, avisadoDentro, t.TotalCoincidencias, avisos);
        });

        Assert.Equal(2, antes);
        Assert.Equal(0, dentro);
        Assert.Equal(1, avisosDentro);
        Assert.Equal(2, fuera);
        Assert.Equal(2, avisosFuera);
    }

    [Fact]
    public void Sin_busqueda_abierta_el_cambio_de_pantalla_no_avisa()
    {
        var avisos = EnSta(t =>
        {
            var cuenta = 0;
            t.BusquedaActualizada += (_, _) => cuenta++;

            Escribir(t, "texto\r\n");
            Escribir(t, EntrarAlternativa + "editor");
            Escribir(t, SalirAlternativa);

            return cuenta;
        });

        Assert.Equal(0, avisos);
    }

    [Fact]
    public void Escribir_sin_cambiar_de_pantalla_no_avisa()
    {
        var avisos = EnSta(t =>
        {
            var cuenta = 0;
            t.BusquedaActualizada += (_, _) => cuenta++;

            Escribir(t, "dato\r\n");
            t.Buscar("dato");
            Escribir(t, "mas texto\r\n");

            return cuenta;
        });

        Assert.Equal(0, avisos);
    }

    [Fact]
    public void Restablecer_desde_la_alternativa_rehace_la_busqueda_sobre_la_principal()
    {
        var (dentro, fuera, avisos) = EnSta(t =>
        {
            var cuenta = 0;
            t.BusquedaActualizada += (_, _) => cuenta++;

            Escribir(t, "dato en el shell\r\n");
            Escribir(t, EntrarAlternativa + "otra cosa");
            t.Buscar("dato");
            var totalDentro = t.TotalCoincidencias;

            t.Restablecer();

            return (totalDentro, t.TotalCoincidencias, cuenta);
        });

        Assert.Equal(0, dentro);
        Assert.Equal(1, fuera);
        Assert.Equal(1, avisos);
    }
}
