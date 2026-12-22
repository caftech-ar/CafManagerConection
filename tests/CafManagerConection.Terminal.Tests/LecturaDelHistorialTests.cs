using System.Text;
using CafManagerConection.Terminal;

namespace CafManagerConection.Terminal.Tests;

/// <summary>La vista no vuelve al final mientras el usuario lee el historial y llega salida nueva.</summary>
public sealed class LecturaDelHistorialTests
{
    private static T EnSta<T>(int historial, Func<TerminalControl, T> accion)
    {
        T? resultado = default;
        Exception? fallo = null;

        var hilo = new Thread(() =>
        {
            try
            {
                using var terminal = new TerminalControl();
                terminal.ApplyTheme(dark: true, "Consolas", 10, scrollback: historial);
                terminal.Size = new System.Drawing.Size(400, 200);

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

    private static void Escribir(TerminalControl terminal, int desde, int hasta)
    {
        var sb = new StringBuilder();

        for (var i = desde; i <= hasta; i++)
        {
            sb.Append($"linea{i}\r\n");
        }

        Escribir(terminal, sb.ToString());
    }

    private static void Escribir(TerminalControl terminal, string texto) =>
        terminal.Write(Encoding.UTF8.GetBytes(texto));

    private static string LoVisible(TerminalControl terminal)
    {
        terminal.SelectAll();

        return terminal.SelectedText;
    }

    /// <summary>El desplazamiento se conserva sin que nadie lo pida: es el comportamiento de todo terminal que se usa para leer registros.</summary>
    [Fact]
    public void Por_omision_se_conserva_el_desplazamiento()
    {
        var conservar = EnSta(100, t => t.ConservarDesplazamiento);

        Assert.True(conservar);
    }

    [Fact]
    public void Las_lineas_que_se_leen_no_se_corren_cuando_llega_salida()
    {
        var (antes, despues) = EnSta(500, t =>
        {
            Escribir(t, 1, 200);
            t.ScrollBy(40);

            var antes = LoVisible(t);
            Escribir(t, 201, 230);

            return (antes, LoVisible(t));
        });

        Assert.Contains("linea", antes, StringComparison.Ordinal);
        Assert.Equal(antes, despues);
    }

    [Fact]
    public void Quien_esta_al_final_sigue_la_salida_nueva()
    {
        var desplazado = EnSta(500, t =>
        {
            Escribir(t, 1, 200);
            Escribir(t, 201, 260);

            return t.FilasDesplazadas;
        });

        Assert.Equal(0, desplazado);
    }

    [Fact]
    public void Llegar_al_final_con_el_atajo_vuelve_a_seguir_la_salida()
    {
        var (alVolver, trasLaSalida) = EnSta(500, t =>
        {
            Escribir(t, 1, 200);
            t.ScrollBy(40);
            t.DesplazarElHistorial(int.MinValue / 2);

            var alVolver = t.FilasDesplazadas;
            Escribir(t, 201, 230);

            return (alVolver, t.FilasDesplazadas);
        });

        Assert.Equal(0, alVolver);
        Assert.Equal(0, trasLaSalida);
    }

    [Fact]
    public void Pegar_vuelve_al_final_para_ver_lo_que_se_pega()
    {
        var desplazado = EnSta(500, t =>
        {
            t.LeerDelPortapapeles = () => "ls -l";
            Escribir(t, 1, 200);
            t.ScrollBy(40);

            t.Paste();

            return t.FilasDesplazadas;
        });

        Assert.Equal(0, desplazado);
    }

    [Fact]
    public void Con_el_historial_lleno_el_desplazamiento_se_acota_al_historial()
    {
        var (desplazado, historial) = EnSta(50, t =>
        {
            Escribir(t, 1, 300);
            t.ScrollBy(10);
            Escribir(t, 301, 400);

            return (t.FilasDesplazadas, t.LineasDeHistorial);
        });

        Assert.Equal(50, historial);
        Assert.Equal(historial, desplazado);
    }

    [Fact]
    public void Al_pasar_a_la_pantalla_alternativa_el_desplazamiento_vuelve_a_cero()
    {
        var desplazado = EnSta(500, t =>
        {
            Escribir(t, 1, 200);
            t.ScrollBy(40);

            Escribir(t, "\u001b[?1049h");
            Escribir(t, "\u001b[?1049l");

            return t.FilasDesplazadas;
        });

        Assert.Equal(0, desplazado);
    }

    [Fact]
    public void Un_reinicio_del_servidor_vuelve_al_final()
    {
        var desplazado = EnSta(500, t =>
        {
            Escribir(t, 1, 200);
            t.ScrollBy(40);

            Escribir(t, "\u001bc");

            return t.FilasDesplazadas;
        });

        Assert.Equal(0, desplazado);
    }

    [Fact]
    public void Restablecer_desde_el_menu_vuelve_al_final()
    {
        var desplazado = EnSta(500, t =>
        {
            Escribir(t, 1, 200);
            t.ScrollBy(40);

            t.Restablecer();

            return t.FilasDesplazadas;
        });

        Assert.Equal(0, desplazado);
    }

    [Fact]
    public void Borrar_el_historial_vuelve_al_final()
    {
        var (desplazado, historial) = EnSta(500, t =>
        {
            Escribir(t, 1, 200);
            t.ScrollBy(40);

            t.BorrarHistorial();

            return (t.FilasDesplazadas, t.LineasDeHistorial);
        });

        Assert.Equal(0, historial);
        Assert.Equal(0, desplazado);
    }

    [Fact]
    public void Borrar_el_historial_desde_el_servidor_no_deja_la_vista_arriba()
    {
        var desplazado = EnSta(500, t =>
        {
            Escribir(t, 1, 200);
            t.ScrollBy(40);

            Escribir(t, "\u001b[3J");
            Escribir(t, 201, 260);

            return t.FilasDesplazadas;
        });

        Assert.Equal(0, desplazado);
    }

    /// <summary>Al achicar el historial el desplazamiento guardado se recorta: si no, reaparecería cuando el historial volviera a crecer.</summary>
    [Fact]
    public void Achicar_el_historial_recorta_el_desplazamiento_guardado()
    {
        var (antes, despues) = EnSta(500, t =>
        {
            Escribir(t, 1, 40);
            t.ScrollBy(10_000);

            t.ApplyTheme(dark: true, "Consolas", 10, scrollback: 15);
            t.ApplyTheme(dark: true, "Consolas", 10, scrollback: 500);

            var antes = t.FilasDesplazadas;
            t.Size = new System.Drawing.Size(400, 100);

            return (antes, t.FilasDesplazadas);
        });

        Assert.Equal(15, antes);
        Assert.Equal(antes, despues);
    }
}
