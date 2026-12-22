using System.Text;
using CafManagerConection.Terminal;

namespace CafManagerConection.Terminal.Tests;

/// <summary>El historial del búfer tiene un tope: un valor mayor queda acotado y no impide abrir la sesión.</summary>
public sealed class TopeDelHistorialTests
{
    [Fact]
    public void El_tope_es_de_doscientas_mil_lineas() =>
        Assert.Equal(200_000, TerminalBuffer.MaximoDeHistorial);

    [Theory]
    [InlineData(200_001)]
    [InlineData(100_000_000)]
    [InlineData(2_000_000_000)]
    [InlineData(int.MaxValue)]
    public void Un_valor_mayor_al_tope_queda_acotado_al_asignarlo(int pedido)
    {
        var buffer = new TerminalBuffer(80, 24, scrollbackLimit: 10)
        {
            ScrollbackLimit = pedido,
        };

        Assert.Equal(TerminalBuffer.MaximoDeHistorial, buffer.ScrollbackLimit);
    }

    [Fact]
    public void Un_buffer_creado_con_un_valor_absurdo_nace_acotado()
    {
        var buffer = new TerminalBuffer(80, 24, scrollbackLimit: 2_000_000_000);

        Assert.Equal(TerminalBuffer.MaximoDeHistorial, buffer.ScrollbackLimit);
    }

    [Fact]
    public void El_tope_exacto_se_acepta()
    {
        var buffer = new TerminalBuffer(80, 24)
        {
            ScrollbackLimit = TerminalBuffer.MaximoDeHistorial,
        };

        Assert.Equal(TerminalBuffer.MaximoDeHistorial, buffer.ScrollbackLimit);
    }

    [Fact]
    public void Un_valor_negativo_queda_en_cero()
    {
        var buffer = new TerminalBuffer(80, 24, scrollbackLimit: 10)
        {
            ScrollbackLimit = -5,
        };

        Assert.Equal(0, buffer.ScrollbackLimit);
    }

    [Fact]
    public void Con_un_valor_absurdo_el_historial_guarda_lo_que_se_escribe()
    {
        var buffer = new TerminalBuffer(80, 5, scrollbackLimit: 2_000_000_000);
        var emu = new VtEmulator(buffer);

        for (var i = 0; i < 300; i++)
        {
            emu.Write(Encoding.UTF8.GetBytes($"linea {i}\r\n"));
        }

        Assert.Equal(296, buffer.Scrollback.Count);
        Assert.Equal("linea 0", TerminalBuffer.Texto(buffer.Scrollback[0]).TrimEnd());
    }

    [Fact]
    public void Aplicar_un_historial_absurdo_al_control_no_falla()
    {
        Exception? fallo = null;
        var lineas = -1;

        var hilo = new Thread(() =>
        {
            try
            {
                using var terminal = new TerminalControl();
                terminal.Size = new System.Drawing.Size(400, 100);
                terminal.ApplyTheme(dark: true, "Consolas", 10, scrollback: 2_000_000_000);

                for (var i = 0; i < 500; i++)
                {
                    terminal.Write(Encoding.UTF8.GetBytes($"linea {i}\r\n"));
                }

                lineas = terminal.LineasDeHistorial;
            }
            catch (Exception ex)
            {
                fallo = ex;
            }
        });

        hilo.SetApartmentState(ApartmentState.STA);
        hilo.Start();

        Assert.True(hilo.Join(TimeSpan.FromSeconds(30)), "El hilo STA no terminó.");
        Assert.Null(fallo);
        Assert.True(lineas > 400, $"el historial guardó {lineas} líneas.");
    }
}
