using System.Text;
using CafManagerConection.Terminal;

namespace CafManagerConection.Terminal.Tests;

/// <summary>Qué texto viaja al servidor por cada carácter que llega del teclado o de un IME.</summary>
public sealed class TextoTecleadoTests
{
    private const char MitadAltaDelEmoji = '\ud83d';
    private const char MitadBajaDelEmoji = '\ude00';

    private static byte[]?[] Teclear(params char[] caracteres)
    {
        byte[]?[] resultado = [];
        Exception? fallo = null;

        var hilo = new Thread(() =>
        {
            try
            {
                using var terminal = new TerminalControl();
                resultado = caracteres.Select(terminal.TextoTecleado).ToArray();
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

        return resultado;
    }

    [Fact]
    public void Un_emoji_llega_como_sus_cuatro_bytes()
    {
        var enviado = Teclear(MitadAltaDelEmoji, MitadBajaDelEmoji);

        Assert.Null(enviado[0]);
        Assert.Equal(new byte[] { 0xF0, 0x9F, 0x98, 0x80 }, enviado[1]);
    }

    [Fact]
    public void Una_mitad_baja_sin_alta_no_se_envia()
    {
        var enviado = Teclear(MitadBajaDelEmoji);

        Assert.Null(enviado[0]);
    }

    [Fact]
    public void Una_mitad_alta_seguida_de_un_caracter_comun_se_descarta_y_el_comun_se_envia()
    {
        var enviado = Teclear(MitadAltaDelEmoji, 'a');

        Assert.Null(enviado[0]);
        Assert.Equal(Encoding.UTF8.GetBytes("a"), enviado[1]);
    }

    [Fact]
    public void Una_mitad_alta_seguida_de_otra_alta_conserva_solo_la_segunda()
    {
        var enviado = Teclear(MitadAltaDelEmoji, MitadAltaDelEmoji, MitadBajaDelEmoji);

        Assert.Null(enviado[0]);
        Assert.Null(enviado[1]);
        Assert.Equal(new byte[] { 0xF0, 0x9F, 0x98, 0x80 }, enviado[2]);
    }

    [Fact]
    public void Tras_un_par_completo_una_mitad_baja_suelta_no_se_envia()
    {
        var enviado = Teclear(MitadAltaDelEmoji, MitadBajaDelEmoji, MitadBajaDelEmoji);

        Assert.Null(enviado[2]);
    }

    [Fact]
    public void Un_caracter_del_plano_basico_se_envia_igual_que_antes()
    {
        var enviado = Teclear('ñ');

        Assert.Equal(Encoding.UTF8.GetBytes("ñ"), enviado[0]);
    }
}
