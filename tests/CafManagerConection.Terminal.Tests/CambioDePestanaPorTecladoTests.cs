using System.Windows.Forms;
using CafManagerConection.Terminal;

using Accion = CafManagerConection.Terminal.TerminalControl.AccionDeTeclado;

namespace CafManagerConection.Terminal.Tests;

/// <summary>Con el foco en el terminal, Ctrl+Tab cambia de pestaña y el resto de los atajos de la ventana llega al servidor.</summary>
public sealed class CambioDePestanaPorTecladoTests
{
    private static Accion Decidir(Keys tecla, bool control = false, bool shift = false, bool alt = false) =>
        TerminalControl.DecidirTeclado(tecla, control, shift, alt);

    [Fact]
    public void Ctrl_Tab_pasa_a_la_pestana_siguiente() =>
        Assert.Equal(Accion.PestanaSiguiente, Decidir(Keys.Tab, control: true));

    [Fact]
    public void Ctrl_Shift_Tab_pasa_a_la_pestana_anterior() =>
        Assert.Equal(Accion.PestanaAnterior, Decidir(Keys.Tab, control: true, shift: true));

    [Fact]
    public void Tab_sola_va_al_servidor() =>
        Assert.Equal(Accion.AlServidor, Decidir(Keys.Tab));

    [Fact]
    public void Shift_Tab_sola_va_al_servidor() =>
        Assert.Equal(Accion.AlServidor, Decidir(Keys.Tab, shift: true));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Con_Alt_Ctrl_Tab_va_al_servidor(bool shift) =>
        Assert.Equal(Accion.AlServidor, Decidir(Keys.Tab, control: true, shift: shift, alt: true));

    [Theory]
    [InlineData(Keys.W)]
    [InlineData(Keys.B)]
    [InlineData(Keys.N)]
    [InlineData(Keys.K)]
    public void Los_atajos_de_readline_y_tmux_llegan_al_servidor(Keys tecla) =>
        Assert.Equal(Accion.AlServidor, Decidir(tecla, control: true));

    [Theory]
    [InlineData(Keys.W, 0x17)]
    [InlineData(Keys.B, 0x02)]
    [InlineData(Keys.N, 0x0E)]
    [InlineData(Keys.K, 0x0B)]
    public void Y_viajan_como_el_caracter_de_control_que_esperan_readline_y_tmux(Keys tecla, int esperado)
    {
        var bytes = KeyboardMapper.Map(tecla, control: true, alt: false, shift: false, applicationCursor: false);

        Assert.NotNull(bytes);
        Assert.Equal([(byte)esperado], bytes);
    }
}
