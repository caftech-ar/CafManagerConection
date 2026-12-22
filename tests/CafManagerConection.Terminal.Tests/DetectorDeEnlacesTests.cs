using System.Text;
using CafManagerConection.Terminal;

namespace CafManagerConection.Terminal.Tests;

/// <summary>Las direcciones web del terminal se reconocen enteras y sólo se abren las http y https.</summary>
public sealed class DetectorDeEnlacesTests
{
    private static string? Enlace(string texto, int indice) =>
        DetectorDeEnlaces.EnlaceEn(texto, indice) is { } enlace
            ? texto.Substring(enlace.Inicio, enlace.Largo)
            : null;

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

    [Theory]
    [InlineData(5)]
    [InlineData(20)]
    [InlineData(36)]
    public void Una_direccion_se_reconoce_entera_desde_cualquiera_de_sus_caracteres(int indice) =>
        Assert.Equal("https://example.com/ruta?x=1&y=2", Enlace("abrí https://example.com/ruta?x=1&y=2 ya", indice));

    [Fact]
    public void Fuera_de_la_direccion_no_hay_enlace()
    {
        Assert.Null(Enlace("abrí https://example.com/ruta ya", 1));
        Assert.Null(Enlace("abrí https://example.com/ruta ya", 30));
    }

    [Theory]
    [InlineData("ver https://example.com/a.")]
    [InlineData("ver https://example.com/a,")]
    [InlineData("¿viste https://example.com/a?")]
    [InlineData("(ver https://example.com/a)")]
    [InlineData("\"https://example.com/a\"")]
    [InlineData("<https://example.com/a>")]
    [InlineData("│https://example.com/a│")]
    public void La_puntuacion_y_los_cierres_que_la_rodean_quedan_afuera(string texto) =>
        Assert.Equal("https://example.com/a", Enlace(texto, texto.IndexOf('h', StringComparison.Ordinal) + 3));

    [Fact]
    public void Un_parentesis_que_abre_dentro_de_la_direccion_conserva_su_cierre() =>
        Assert.Equal("https://example.com/wiki/Algo_(dato)", Enlace("https://example.com/wiki/Algo_(dato)", 0));

    [Theory]
    [InlineData("file:///c:/Windows/win.ini")]
    [InlineData("javascript:alert(1)")]
    [InlineData("ftp://example.com/archivo")]
    [InlineData("xhttps://example.com/a")]
    [InlineData("https://")]
    public void Lo_que_no_es_una_direccion_http_o_https_no_es_enlace(string texto) =>
        Assert.Null(Enlace(texto, 2));

    [Fact]
    public void Las_mayusculas_del_esquema_no_impiden_reconocerla() =>
        Assert.Equal("HTTPS://example.com/A", Enlace("HTTPS://example.com/A", 0));

    [Fact]
    public void El_terminal_reconoce_la_direccion_bajo_una_celda() => EnSta(t =>
    {
        t.Write(Encoding.UTF8.GetBytes("ir a https://example.com/ruta ya\r\n"));

        var enlace = t.EnlaceEnCelda(new System.Drawing.Point(10, 0));

        Assert.NotNull(enlace);
        Assert.Equal("https://example.com/ruta", enlace.Value.Url);
        Assert.Equal(new System.Drawing.Point(5, 0), enlace.Value.Inicio);
        Assert.Equal(new System.Drawing.Point(28, 0), enlace.Value.Fin);
        Assert.Null(t.EnlaceEnCelda(new System.Drawing.Point(1, 0)));
    });

    [Fact]
    public void Una_direccion_partida_por_el_ajuste_automatico_se_toma_entera() => EnSta(t =>
    {
        var direccion = "https://example.com/" + new string('a', t.Columns);
        t.Write(Encoding.UTF8.GetBytes(direccion + "\r\n"));

        var desdeLaSegundaFila = t.EnlaceEnCelda(new System.Drawing.Point(2, 1));

        Assert.NotNull(desdeLaSegundaFila);
        Assert.Equal(direccion, desdeLaSegundaFila.Value.Url);
        Assert.Equal(new System.Drawing.Point(0, 0), desdeLaSegundaFila.Value.Inicio);
        Assert.Equal(1, desdeLaSegundaFila.Value.Fin.Y);
    });

    [Fact]
    public void Abrir_un_enlace_solo_lanza_direcciones_http_o_https() => EnSta(t =>
    {
        var abiertas = new List<string>();
        t.AbrirEnElNavegador = abiertas.Add;

        t.AbrirEnlace("https://example.com/a");
        t.AbrirEnlace("file:///c:/Windows/win.ini");
        t.AbrirEnlace("javascript:alert(1)");

        Assert.Equal(new[] { "https://example.com/a" }, abiertas);
    });
}
