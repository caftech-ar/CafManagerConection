using System.Text;
using CafManagerConection.Terminal;

namespace CafManagerConection.Terminal.Tests;

/// <summary>La grilla de texto no llega hasta el borde derecho: ese ancho es de la barra de desplazamiento, haya o no historial.</summary>
public sealed class ReservaDeLaBarraTests
{
    private static T EnSta<T>(Func<TerminalControl, T> accion)
    {
        T? resultado = default;
        Exception? fallo = null;

        var hilo = new Thread(() =>
        {
            try
            {
                using var terminal = new TerminalControl();
                terminal.ApplyTheme(dark: true, "Consolas", 10, scrollback: 500);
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

    private static void Escribir(TerminalControl terminal, int lineas)
    {
        var sb = new StringBuilder();

        for (var i = 1; i <= lineas; i++)
        {
            sb.Append($"linea{i}\r\n");
        }

        terminal.Write(Encoding.UTF8.GetBytes(sb.ToString()));
    }

    [Fact]
    public void La_ultima_columna_queda_antes_del_canal_sin_historial()
    {
        var (finDelTexto, inicioDelCanal) = EnSta(t =>
            (t.Columns * t.AnchoDeCelda, t.CanalDeDesplazamiento.Left));

        Assert.True(finDelTexto <= inicioDelCanal, $"El texto llega a {finDelTexto} y el canal empieza en {inicioDelCanal}.");
    }

    [Fact]
    public void La_ultima_columna_queda_antes_del_canal_con_historial()
    {
        var (hayBarra, finDelTexto, inicioDelCanal) = EnSta(t =>
        {
            Escribir(t, 100);

            return (t.HayBarraDeDesplazamiento, t.Columns * t.AnchoDeCelda, t.CanalDeDesplazamiento.Left);
        });

        Assert.True(hayBarra);
        Assert.True(finDelTexto <= inicioDelCanal, $"El texto llega a {finDelTexto} y el canal empieza en {inicioDelCanal}.");
    }

    [Fact]
    public void Cuando_aparece_el_primer_historial_las_columnas_no_cambian_ni_se_avisa_al_servidor()
    {
        var (antes, despues, avisos, historial) = EnSta(t =>
        {
            var avisos = 0;
            var antes = t.Columns;

            t.SizeChangedInCells += (_, _) => avisos++;
            Escribir(t, 100);

            return (antes, t.Columns, avisos, t.LineasDeHistorial);
        });

        Assert.True(historial > 0);
        Assert.Equal(antes, despues);
        Assert.Equal(0, avisos);
    }

    [Fact]
    public void El_ancho_reservado_es_el_de_la_barra()
    {
        var (columnas, ancho, celda, canal) = EnSta(t =>
            (t.Columns, t.Width, t.AnchoDeCelda, t.CanalDeDesplazamiento.Width));

        Assert.Equal(Math.Max(20, (ancho - canal) / celda), columnas);
    }
}
