using System.Text;
using CafManagerConection.Terminal;

namespace CafManagerConection.Terminal.Tests;

/// <summary>Con <see cref="TerminalControl.ConservarDesplazamiento"/> encendido la vista no vuelve al final cuando llega salida mientras el usuario lee lo anterior.</summary>
public sealed class DesplazamientoConservadoTests
{
    private static T EnSta<T>(bool conservar, Func<TerminalControl, T> accion)
    {
        T? resultado = default;
        Exception? fallo = null;

        var hilo = new Thread(() =>
        {
            try
            {
                using var terminal = new TerminalControl();
                terminal.Size = new System.Drawing.Size(400, 200);
                terminal.ApplyTheme(dark: true, "Consolas", 10, scrollback: 500);
                terminal.ConservarDesplazamiento = conservar;
                Escribir(terminal, 1, 200);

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

        terminal.Write(Encoding.UTF8.GetBytes(sb.ToString()));
    }

    /// <summary>Sin conservar el desplazamiento cada línea nueva devuelve la vista al final, como en un terminal.</summary>
    [Fact]
    public void Sin_conservar_el_desplazamiento_la_salida_nueva_vuelve_al_final()
    {
        var (pulgar, alto) = EnSta(false, t =>
        {
            t.ScrollBy(40);
            Escribir(t, 201, 210);
            return (t.PulgarDeDesplazamiento, t.Height);
        });

        Assert.Equal(alto, pulgar.Bottom);
    }

    /// <summary>Si el usuario subió a leer, la salida nueva no lo baja.</summary>
    [Fact]
    public void Conservando_el_desplazamiento_la_salida_nueva_no_baja_la_vista()
    {
        var (pulgar, alto) = EnSta(true, t =>
        {
            t.ScrollBy(40);
            Escribir(t, 201, 210);
            return (t.PulgarDeDesplazamiento, t.Height);
        });

        Assert.True(pulgar.Bottom < alto, $"La vista volvió al final: {pulgar.Bottom} de {alto}");
    }

    /// <summary>Quien no subió sigue pegado al final mientras llega salida.</summary>
    [Fact]
    public void Conservando_el_desplazamiento_quien_esta_al_final_se_queda_al_final()
    {
        var (pulgar, alto) = EnSta(true, t =>
        {
            Escribir(t, 201, 260);
            return (t.PulgarDeDesplazamiento, t.Height);
        });

        Assert.Equal(alto, pulgar.Bottom);
    }

    /// <summary>La salida nueva mueve el pulgar hacia arriba en proporción: la vista sigue sobre las mismas líneas.</summary>
    [Fact]
    public void Conservando_el_desplazamiento_el_pulgar_se_corre_hacia_arriba_al_crecer_el_historial()
    {
        var (antes, despues) = EnSta(true, t =>
        {
            t.ScrollBy(40);
            var a = t.PulgarDeDesplazamiento.Y;
            Escribir(t, 201, 260);
            return (a, t.PulgarDeDesplazamiento.Y);
        });

        Assert.True(despues <= antes, $"El pulgar bajó: {antes} → {despues}");
    }
}
