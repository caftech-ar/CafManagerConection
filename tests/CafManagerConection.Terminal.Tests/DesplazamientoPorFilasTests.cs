using System.Text;

namespace CafManagerConection.Terminal.Tests;

/// <summary>Desplazar, insertar y borrar líneas rota filas por referencia: el resultado visible es el de siempre y ninguna fila queda compartida.</summary>
public sealed class DesplazamientoPorFilasTests
{
    private const int Columnas = 10;

    /// <summary>Crea un búfer cuyas filas empiezan con "a", "b", "c" y así, una letra por fila.</summary>
    /// <param name="filas">Alto de la pantalla.</param>
    private static TerminalBuffer ConLetras(int filas)
    {
        var buffer = new TerminalBuffer(Columnas, filas, scrollbackLimit: 50);

        for (var y = 0; y < filas; y++)
        {
            Escribir(buffer, y, (char)('a' + y));
        }

        return buffer;
    }

    /// <summary>Escribe un carácter al principio de una fila.</summary>
    /// <param name="buffer">El búfer.</param>
    /// <param name="fila">Fila de la pantalla.</param>
    /// <param name="letra">El carácter.</param>
    private static void Escribir(TerminalBuffer buffer, int fila, char letra)
    {
        buffer.CursorY = fila;
        buffer.CursorX = 0;
        buffer.Write(letra, TerminalCell.DefaultColor, TerminalCell.DefaultColor, CellFlags.None);
    }

    /// <summary>El texto de todas las filas de la pantalla, de arriba abajo.</summary>
    /// <param name="buffer">El búfer.</param>
    /// <returns>Una cadena por fila, sin los blancos del final.</returns>
    private static string[] Pantalla(TerminalBuffer buffer) =>
        [.. Enumerable.Range(0, buffer.Rows).Select(buffer.LineText)];

    /// <summary>Procesa un texto como si lo enviara el servidor.</summary>
    /// <param name="emu">El emulador.</param>
    /// <param name="texto">El texto, con sus secuencias de control.</param>
    private static void Procesar(VtEmulator emu, string texto) =>
        emu.Write(Encoding.UTF8.GetBytes(texto));

    [Fact]
    public void Desplazar_hacia_arriba_corre_las_filas_y_deja_en_blanco_las_de_abajo()
    {
        var buffer = ConLetras(6);

        buffer.ScrollUp(2);

        Assert.Equal(["c", "d", "e", "f", "", ""], Pantalla(buffer));
    }

    [Fact]
    public void Desplazar_hacia_abajo_corre_las_filas_y_deja_en_blanco_las_de_arriba()
    {
        var buffer = ConLetras(6);

        buffer.ScrollDown(2);

        Assert.Equal(["", "", "a", "b", "c", "d"], Pantalla(buffer));
    }

    [Fact]
    public void Desplazar_mas_de_la_mitad_de_la_pantalla_no_deja_filas_repetidas()
    {
        var buffer = ConLetras(6);

        buffer.ScrollUp(4);
        Escribir(buffer, 3, 'z');

        Assert.Equal(["e", "f", "", "z", "", ""], Pantalla(buffer));
    }

    [Fact]
    public void Desplazar_hacia_abajo_mas_de_la_mitad_no_deja_filas_repetidas()
    {
        var buffer = ConLetras(6);

        buffer.ScrollDown(5);
        Escribir(buffer, 2, 'z');

        Assert.Equal(["", "", "z", "", "", "a"], Pantalla(buffer));
    }

    [Fact]
    public void Desplazar_el_alto_entero_deja_la_pantalla_en_blanco()
    {
        var buffer = ConLetras(4);

        buffer.ScrollUp(40);

        Assert.All(Pantalla(buffer), fila => Assert.Equal(string.Empty, fila));
    }

    [Fact]
    public void Una_region_con_tope_mayor_que_cero_desplaza_sin_tocar_lo_de_afuera()
    {
        var buffer = ConLetras(6);
        buffer.ScrollTop = 1;
        buffer.ScrollBottom = 4;

        buffer.ScrollUp(3);

        Assert.Equal(["a", "e", "", "", "", "f"], Pantalla(buffer));
        Assert.Empty(buffer.Scrollback);
    }

    [Fact]
    public void Insertar_lineas_corre_lo_que_sigue_dentro_de_la_region()
    {
        var buffer = ConLetras(6);
        buffer.ScrollTop = 1;
        buffer.ScrollBottom = 4;
        buffer.CursorY = 2;

        buffer.InsertLines(1);

        Assert.Equal(["a", "b", "", "c", "d", "f"], Pantalla(buffer));
    }

    [Fact]
    public void Insertar_mas_lineas_que_las_que_quedan_borra_hasta_el_final_de_la_region()
    {
        var buffer = ConLetras(6);
        buffer.ScrollTop = 1;
        buffer.ScrollBottom = 4;
        buffer.CursorY = 2;

        buffer.InsertLines(9);
        Escribir(buffer, 3, 'z');

        Assert.Equal(["a", "b", "", "z", "", "f"], Pantalla(buffer));
    }

    [Fact]
    public void Borrar_lineas_sube_lo_que_sigue_y_deja_en_blanco_el_final_de_la_region()
    {
        var buffer = ConLetras(6);
        buffer.ScrollTop = 1;
        buffer.ScrollBottom = 4;
        buffer.CursorY = 1;

        buffer.DeleteLines(2);

        Assert.Equal(["a", "d", "e", "", "", "f"], Pantalla(buffer));
    }

    [Fact]
    public void Insertar_y_borrar_fuera_de_la_region_no_hace_nada()
    {
        var buffer = ConLetras(6);
        buffer.ScrollTop = 1;
        buffer.ScrollBottom = 4;
        buffer.CursorY = 5;

        buffer.InsertLines(1);
        buffer.DeleteLines(1);

        Assert.Equal(["a", "b", "c", "d", "e", "f"], Pantalla(buffer));
    }

    [Fact]
    public void Una_fila_llena_pasa_al_historial_y_lo_que_se_escribe_despues_no_la_modifica()
    {
        var buffer = new TerminalBuffer(Columnas, 3, scrollbackLimit: 5);
        var emu = new VtEmulator(buffer);

        Procesar(emu, "0123456789\r\nabc\r\ndef\r\nghi");
        Procesar(emu, "\u001b[Hzzzzzzzzzz\r\nzzzzzzzzzz\r\nzzzzzzzzzz");

        Assert.Equal("0123456789", TerminalBuffer.Texto(buffer.Scrollback[0]));
        Assert.Equal(["zzzzzzzzzz", "zzzzzzzzzz", "zzzzzzzzzz"], Pantalla(buffer));
    }

    [Fact]
    public void Con_el_historial_lleno_de_filas_llenas_se_conservan_las_ultimas_en_orden()
    {
        var buffer = new TerminalBuffer(Columnas, 3, scrollbackLimit: 5);
        var emu = new VtEmulator(buffer);

        Procesar(emu, string.Join("\r\n", Enumerable.Range(0, 30).Select(n => $"{n:D10}")));

        Assert.Equal(
            Enumerable.Range(22, 5).Select(n => $"{n:D10}"),
            buffer.Scrollback.Select(f => TerminalBuffer.Texto(f)));
        Assert.Equal(["0000000027", "0000000028", "0000000029"], Pantalla(buffer));
        Assert.Equal(27, buffer.LineasArchivadas);
    }

    [Fact]
    public void Las_filas_llenas_se_avisan_a_la_bitacora_con_su_texto_completo()
    {
        var buffer = new TerminalBuffer(Columnas, 3, scrollbackLimit: 5);
        var avisadas = new List<string>();
        buffer.LineaArchivada += (_, linea) => avisadas.Add(linea);
        var emu = new VtEmulator(buffer);

        Procesar(emu, string.Join("\r\n", Enumerable.Range(0, 6).Select(n => $"{n:D10}")));

        Assert.Equal(Enumerable.Range(0, 3).Select(n => $"{n:D10}"), avisadas);
    }

    [Fact]
    public void Una_linea_ajustada_de_filas_llenas_se_avisa_como_una_sola()
    {
        var buffer = new TerminalBuffer(Columnas, 3, scrollbackLimit: 5);
        var avisadas = new List<string>();
        buffer.LineaArchivada += (_, linea) => avisadas.Add(linea.TrimEnd());
        var emu = new VtEmulator(buffer);

        Procesar(emu, "0123456789ABCDEFGHIJ12345\r\nuno\r\ndos\r\ntres\r\ncuatro");

        Assert.Equal(["0123456789ABCDEFGHIJ12345", "uno"], avisadas);
    }

    [Fact]
    public void Tras_achicar_la_ventana_las_filas_vuelven_a_medir_el_ancho_actual()
    {
        var buffer = new TerminalBuffer(40, 12, scrollbackLimit: 50);
        buffer.Resize(15, 6);

        for (var i = 0; i < 20; i++)
        {
            buffer.CursorY = buffer.Rows - 1;
            buffer.LineFeed();
        }

        for (var fila = 0; fila < buffer.Rows; fila++)
        {
            Assert.Equal(15, buffer.AnchoGuardadoDeLaFila(fila));
        }
    }

    [Fact]
    public void Al_ensanchar_las_filas_que_eran_mas_angostas_se_completan()
    {
        var buffer = new TerminalBuffer(10, 3, scrollbackLimit: 50);

        buffer.Resize(25, 3);

        for (var fila = 0; fila < buffer.Rows; fila++)
        {
            Assert.True(buffer.AnchoGuardadoDeLaFila(fila) >= 25);
            Assert.Equal(25, buffer.FilaDePantalla(fila).Length);
        }
    }
}
