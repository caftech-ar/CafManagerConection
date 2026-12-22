using System.Text;
using CafManagerConection.Terminal;

namespace CafManagerConection.Terminal.Tests;

/// <summary>Lo que la aplicación remota copia con OSC 52 llega al portapapeles; el portapapeles nunca se le lee.</summary>
public sealed class CopiaPorOscTests
{
    private static string Pedido(string texto, string terminador = "\a") =>
        "\u001b]52;c;" + Convert.ToBase64String(Encoding.UTF8.GetBytes(texto)) + terminador;

    private static List<string> Copiados(params string[] salidas)
    {
        var emulador = new VtEmulator(new TerminalBuffer(80, 24));
        var copiados = new List<string>();
        emulador.CopiaPedida += (_, texto) => copiados.Add(texto);

        foreach (var salida in salidas)
        {
            emulador.Write(Encoding.UTF8.GetBytes(salida));
        }

        return copiados;
    }

    [Fact]
    public void El_texto_en_base64_se_pide_copiar_decodificado() =>
        Assert.Equal(new[] { "hola mundo" }, Copiados(Pedido("hola mundo")));

    [Fact]
    public void Tambien_termina_con_ESC_y_barra_invertida() =>
        Assert.Equal(new[] { "hola" }, Copiados(Pedido("hola", "\u001b\\")));

    [Fact]
    public void Los_acentos_y_las_enes_llegan_enteros() =>
        Assert.Equal(new[] { "año, acción y ñandú" }, Copiados(Pedido("año, acción y ñandú")));

    [Fact]
    public void Un_texto_mas_largo_que_un_titulo_se_copia_entero()
    {
        var largo = string.Concat(Enumerable.Repeat("línea de prueba 0123456789\n", 400));

        Assert.Equal(new[] { largo }, Copiados(Pedido(largo)));
    }

    [Fact]
    public void La_consulta_del_portapapeles_no_se_responde_ni_se_copia()
    {
        var emulador = new VtEmulator(new TerminalBuffer(80, 24));
        var copiados = new List<string>();
        var respuestas = new List<byte[]>();
        emulador.CopiaPedida += (_, texto) => copiados.Add(texto);
        emulador.ResponseRequested += (_, bytes) => respuestas.Add(bytes);

        emulador.Write("\u001b]52;c;?\a"u8);

        Assert.Empty(copiados);
        Assert.Empty(respuestas);
    }

    [Theory]
    [InlineData("\u001b]52;c;\a")]
    [InlineData("\u001b]52;c;%%%no-es-base64\a")]
    [InlineData("\u001b]52;sin-destinos\a")]
    public void Un_pedido_vacio_o_invalido_no_copia_nada(string salida) =>
        Assert.Empty(Copiados(salida));

    [Fact]
    public void El_pedido_no_deja_texto_en_la_pantalla()
    {
        var buffer = new TerminalBuffer(80, 24);
        var emulador = new VtEmulator(buffer);

        emulador.Write(Encoding.UTF8.GetBytes(Pedido("oculto") + "visible"));

        Assert.Equal("visible", TerminalBuffer.Texto(buffer.FilaDePantalla(0)).TrimEnd());
    }

    [Fact]
    public void El_terminal_deja_en_el_portapapeles_lo_que_pidio_la_aplicacion()
    {
        string? copiado = null;
        Exception? fallo = null;

        var hilo = new Thread(() =>
        {
            try
            {
                using var terminal = new TerminalControl();
                terminal.EscribirEnPortapapeles = texto => copiado = texto;
                terminal.Write(Encoding.UTF8.GetBytes(Pedido("https://example.com/ingreso?codigo=123")));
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
        Assert.Equal("https://example.com/ingreso?codigo=123", copiado);
    }
}
