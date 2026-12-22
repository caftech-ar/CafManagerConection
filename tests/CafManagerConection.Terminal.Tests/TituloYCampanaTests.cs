using System.Text;
using CafManagerConection.Terminal;

namespace CafManagerConection.Terminal.Tests;

/// <summary>El título que fija el servidor y la campana llegan a quien los muestra.</summary>
public sealed class TituloYCampanaTests
{
    private static VtEmulator NuevoEmulador() => new(new TerminalBuffer(80, 24));

    private static void Escribir(VtEmulator emulador, string texto) =>
        emulador.Write(Encoding.UTF8.GetBytes(texto));

    private static void EnSta(Action<TerminalControl> accion)
    {
        Exception? fallo = null;

        var hilo = new Thread(() =>
        {
            try
            {
                using var terminal = new TerminalControl();
                terminal.Size = new System.Drawing.Size(400, 100);
                terminal.ApplyTheme(dark: true, "Consolas", 10, scrollback: 100);
                accion(terminal);
            }
            catch (Exception ex)
            {
                fallo = ex;
            }
        });

        hilo.SetApartmentState(ApartmentState.STA);
        hilo.Start();

        Assert.True(hilo.Join(TimeSpan.FromSeconds(60)), "El hilo STA no terminó.");

        if (fallo is not null)
        {
            throw new Xunit.Sdk.XunitException($"{fallo.GetType().Name}: {fallo.Message}");
        }
    }

    [Fact]
    public void El_emulador_avisa_cada_titulo_distinto_una_sola_vez()
    {
        var emulador = NuevoEmulador();
        var avisados = new List<string>();
        emulador.TituloCambiado += (_, titulo) => avisados.Add(titulo);

        Escribir(emulador, "\u001b]0;usuario@servidor: ~\a");
        Escribir(emulador, "\u001b]0;usuario@servidor: ~\a");
        Escribir(emulador, "\u001b]2;otro titulo\a");

        Assert.Equal(new[] { "usuario@servidor: ~", "otro titulo" }, avisados);
    }

    [Fact]
    public void El_emulador_avisa_el_titulo_vacio()
    {
        var emulador = NuevoEmulador();
        var avisados = new List<string>();
        emulador.TituloCambiado += (_, titulo) => avisados.Add(titulo);

        Escribir(emulador, "\u001b]0;algo\a");
        Escribir(emulador, "\u001b]0;\a");

        Assert.Equal(new[] { "algo", string.Empty }, avisados);
    }

    [Fact]
    public void El_emulador_no_avisa_titulo_con_otros_comandos_OSC()
    {
        var emulador = NuevoEmulador();
        var avisos = 0;
        emulador.TituloCambiado += (_, _) => avisos++;

        Escribir(emulador, "\u001b]52;c;aGVsbG8=\a");

        Assert.Equal(0, avisos);
    }

    [Fact]
    public void El_emulador_avisa_la_campana_con_BEL()
    {
        var emulador = NuevoEmulador();
        var campanas = 0;
        emulador.Campana += (_, _) => campanas++;

        Escribir(emulador, "ls\a");

        Assert.Equal(1, campanas);
    }

    [Theory]
    [InlineData("ab\u001bc\u0007d\u0085e\u007f", "abcde")]
    [InlineData("a\u202eb\u200bc", "abc")]
    [InlineData("  usuario@servidor: ~  ", "usuario@servidor: ~")]
    [InlineData("", "")]
    [InlineData("\u001b\u0007", "")]
    public void El_titulo_se_limpia_de_controles_y_espacios(string crudo, string esperado) =>
        Assert.Equal(esperado, TerminalControl.LimpiarTitulo(crudo));

    [Fact]
    public void Un_titulo_corto_queda_igual()
    {
        var titulo = new string('x', TerminalControl.LargoMaximoDeTitulo);

        Assert.Equal(titulo, TerminalControl.LimpiarTitulo(titulo));
    }

    [Fact]
    public void Un_titulo_largo_se_acota_con_puntos_suspensivos()
    {
        var limpio = TerminalControl.LimpiarTitulo(new string('x', 500));

        Assert.Equal(TerminalControl.LargoMaximoDeTitulo, limpio.Length);
        Assert.EndsWith("…", limpio, StringComparison.Ordinal);
    }

    [Fact]
    public void El_corte_no_parte_un_par_suplente()
    {
        var titulo = new string('x', TerminalControl.LargoMaximoDeTitulo - 2) + "\U0001F600" + new string('y', 10);

        var limpio = TerminalControl.LimpiarTitulo(titulo);

        Assert.All(limpio, c => Assert.False(char.IsSurrogate(c)));
        Assert.True(limpio.Length <= TerminalControl.LargoMaximoDeTitulo);
    }

    [Fact]
    public void El_control_reenvia_el_titulo_ya_limpio()
    {
        EnSta(terminal =>
        {
            var recibidos = new List<string>();
            terminal.TituloCambiado += (_, titulo) => recibidos.Add(titulo);

            terminal.Write(Encoding.UTF8.GetBytes("\u001b]0;  usuario@servidor: ~\u0085  \a"));

            Assert.Equal(new[] { "usuario@servidor: ~" }, recibidos);
        });
    }

    [Fact]
    public void La_campana_enciende_un_destello_que_se_apaga_solo()
    {
        EnSta(terminal =>
        {
            Assert.False(terminal.DestelloActivo);

            terminal.Write(Encoding.UTF8.GetBytes("\a"));

            Assert.True(terminal.DestelloActivo);

            var limite = DateTime.UtcNow.AddSeconds(10);

            while (terminal.DestelloActivo && DateTime.UtcNow < limite)
            {
                Application.DoEvents();
                Thread.Sleep(10);
            }

            Assert.False(terminal.DestelloActivo);
        });
    }
}
