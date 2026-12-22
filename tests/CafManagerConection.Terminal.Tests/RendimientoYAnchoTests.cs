using System.Diagnostics;
using System.Text;
using CafManagerConection.Terminal;

namespace CafManagerConection.Terminal.Tests;

public class RendimientoYAnchoTests
{
    private static (VtEmulator Emu, TerminalBuffer Buf) Nuevo(int cols = 80, int rows = 24)
    {
        var buffer = new TerminalBuffer(cols, rows);
        return (new VtEmulator(buffer), buffer);
    }

    private static byte[] CuadroCompleto(int cols, int rows)
    {
        var sb = new StringBuilder();

        sb.Append("\x1b[H\x1b[2J");

        for (var fila = 1; fila <= rows; fila++)
        {
            sb.Append($"\x1b[{fila};1H");

            for (var tramo = 0; tramo < 8; tramo++)
            {
                sb.Append($"\x1b[3{tramo % 8}m");
                sb.Append(new string((char)('a' + tramo), cols / 8));
            }
        }

        sb.Append("\x1b[0m");

        return Encoding.UTF8.GetBytes(sb.ToString());
    }

    [Fact]
    public void Sostiene_al_menos_60_repintados_por_segundo_a_80x24()
    {
        const int cuadros = 60;
        var (emu, _) = Nuevo();
        var datos = CuadroCompleto(80, 24);

        emu.Write(datos);

        var reloj = Stopwatch.StartNew();

        for (var i = 0; i < cuadros; i++)
        {
            emu.Write(datos);
        }

        reloj.Stop();

        Assert.True(
            reloj.ElapsedMilliseconds < 1000,
            $"60 cuadros completos tardaron {reloj.ElapsedMilliseconds} ms; el piso es 1000 ms.");
    }

    /// <summary>1,6 MB de texto sin secuencias se procesan en menos de un segundo y sin pedir memoria de más.</summary>
    [Fact]
    public void Una_rafaga_grande_de_texto_corrido_no_se_atraganta()
    {
        // 18,5 MB medidos con el historial en anillo; el tope deja un 30 % de margen.
        const long topeDeMemoria = 24L * 1024 * 1024;
        var (emu, _) = Nuevo();
        var bloque = Encoding.UTF8.GetBytes(new string('x', 8_000) + "\r\n");

        var asignadoAntes = GC.GetAllocatedBytesForCurrentThread();
        var reloj = Stopwatch.StartNew();

        for (var i = 0; i < 200; i++)
        {
            emu.Write(bloque);
        }

        reloj.Stop();
        var asignado = GC.GetAllocatedBytesForCurrentThread() - asignadoAntes;

        Assert.True(
            asignado < topeDeMemoria,
            $"1,6 MB de texto corrido pidieron {asignado / 1048576.0:F1} MB de memoria.");
        Assert.True(
            reloj.ElapsedMilliseconds < 1000,
            $"1,6 MB de texto corrido tardaron {reloj.ElapsedMilliseconds} ms.");
    }

    /// <summary>Un par de cientos de miles de líneas en una ventana grande se procesan en segundos: desplazar cuesta por filas y no por celdas.</summary>
    [Fact]
    public void Una_salida_masiva_en_una_ventana_grande_no_se_atraganta()
    {
        const int lineas = 250_000;
        const int filas = 55;
        var (emu, buffer) = Nuevo(230, filas);
        var bloque = Encoding.UTF8.GetBytes(new string('x', 100) + "\r\n");

        var reloj = Stopwatch.StartNew();

        for (var i = 0; i < lineas; i++)
        {
            emu.Write(bloque);
        }

        reloj.Stop();

        Assert.Equal(lineas - (filas - 1), buffer.LineasArchivadas);
        Assert.True(
            reloj.ElapsedMilliseconds < 4000,
            $"{lineas} líneas en 230x{filas} tardaron {reloj.ElapsedMilliseconds} ms.");
    }

    /// <summary>Escribe líneas de un mismo largo al pie de la pantalla, una tras otra, para que cada una desplace la pantalla.</summary>
    /// <param name="buffer">El búfer.</param>
    /// <param name="largo">Caracteres de cada línea.</param>
    /// <param name="cantidad">Cuántas líneas se escriben.</param>
    private static void DesplazarConLineas(TerminalBuffer buffer, int largo, int cantidad)
    {
        var linea = new string('x', largo);

        for (var i = 0; i < cantidad; i++)
        {
            buffer.CursorX = 0;
            buffer.CursorY = buffer.Rows - 1;
            buffer.WriteAscii(linea, TerminalCell.DefaultColor, TerminalCell.DefaultColor, CellFlags.None);
            buffer.LineFeed();
        }
    }

    /// <summary>Con el historial lleno, desplazar reusa las filas y no pide memoria por línea, ni con filas cortas ni con filas que llenan el ancho.</summary>
    [Theory]
    [InlineData(100)]
    [InlineData(230)]
    public void Desplazar_con_el_historial_lleno_no_pide_memoria_por_linea(int largo)
    {
        const int topeDeMemoria = 100_000;
        var buffer = new TerminalBuffer(230, 55, scrollbackLimit: 500);

        DesplazarConLineas(buffer, largo, 1_000);

        var asignadoAntes = GC.GetAllocatedBytesForCurrentThread();
        DesplazarConLineas(buffer, largo, 20_000);
        var asignado = GC.GetAllocatedBytesForCurrentThread() - asignadoAntes;

        Assert.True(
            asignado < topeDeMemoria,
            $"20.000 líneas de {largo} caracteres pidieron {asignado} bytes.");
        Assert.Equal(500, buffer.Scrollback.Count);
    }

    /// <summary>El historial lleno conserva exactamente las últimas líneas, en orden, por más texto que llegue.</summary>
    [Fact]
    public void El_historial_no_crece_sin_limite_por_mas_que_llueva_texto()
    {
        const int tope = 100;
        var buffer = new TerminalBuffer(80, 24, scrollbackLimit: tope);
        var emu = new VtEmulator(buffer);

        for (var i = 0; i < 500; i++)
        {
            emu.Write(Encoding.UTF8.GetBytes($"linea {i}\r\n"));
        }

        Assert.Equal(tope, buffer.Scrollback.Count);
        Assert.Equal("linea 377", TerminalBuffer.Texto(buffer.Scrollback[0]).TrimEnd());
        Assert.Equal("linea 476", TerminalBuffer.Texto(buffer.Scrollback[tope - 1]).TrimEnd());
    }

    /// <summary>Bajar el tope descarta las más viejas y subirlo deja lugar sin perder las que quedaron.</summary>
    [Fact]
    public void Cambiar_el_tope_conserva_las_lineas_mas_nuevas()
    {
        var buffer = new TerminalBuffer(80, 3, scrollbackLimit: 10);
        var emu = new VtEmulator(buffer);

        for (var i = 0; i < 20; i++)
        {
            emu.Write(Encoding.UTF8.GetBytes($"linea {i}\r\n"));
        }

        buffer.ScrollbackLimit = 4;
        buffer.ScrollbackLimit = 50;
        emu.Write(Encoding.UTF8.GetBytes("otra\r\n"));

        Assert.Equal(
            ["linea 14", "linea 15", "linea 16", "linea 17", "linea 18"],
            buffer.Scrollback.Select(f => TerminalBuffer.Texto(f).TrimEnd()));
    }

    /// <remarks>
    /// Con 220 columnas y TerminalCell de 24 bytes, archivar la fila entera pesaría ~5,2 KB
    /// aunque sólo tuviera "hola"; recortada a la última columna con contenido pesa ~96 bytes.
    /// </remarks>
    [Fact]
    public void Una_linea_corta_archivada_en_una_grilla_ancha_no_ocupa_el_ancho_entero()
    {
        const int columnas = 220;
        var buffer = new TerminalBuffer(columnas, 5);
        var emu = new VtEmulator(buffer);

        emu.Write(Encoding.UTF8.GetBytes("hola\r\n\r\n\r\n\r\n\r\n"));

        Assert.NotEmpty(buffer.Scrollback);

        var archivada = buffer.Scrollback[0];

        Assert.Equal(4, archivada.Length);
        Assert.Equal("hola", new string(archivada.Select(c => c.Char).ToArray()));

        Assert.True(
            archivada.Length < columnas / 2,
            $"la línea archivada mide {archivada.Length} celdas en una grilla de {columnas} "
            + "columnas: no se está recortando el relleno.");
    }

    [Fact]
    public void Una_linea_en_blanco_archivada_ocupa_una_sola_celda()
    {
        var buffer = new TerminalBuffer(220, 5);
        var emu = new VtEmulator(buffer);

        emu.Write(Encoding.UTF8.GetBytes("\r\n\r\n\r\n\r\n\r\n"));

        Assert.NotEmpty(buffer.Scrollback);
        Assert.Single(buffer.Scrollback[0]);
    }

    [Fact]
    public void Un_espacio_con_color_de_fondo_propio_no_se_recorta_como_relleno()
    {
        var buffer = new TerminalBuffer(220, 5);
        var emu = new VtEmulator(buffer);

        emu.Write(Encoding.UTF8.GetBytes("hola\x1b[7m \x1b[0m"));
        emu.Write(Encoding.UTF8.GetBytes("\r\n\r\n\r\n\r\n\r\n"));

        var archivada = buffer.Scrollback[0];

        Assert.Equal(5, archivada.Length);
        Assert.Equal(' ', archivada[4].Char);
        Assert.NotEqual(CellFlags.None, archivada[4].Flags);
    }

    [Fact]
    public void Un_espacio_de_relleno_al_final_si_se_recorta()
    {
        var buffer = new TerminalBuffer(220, 5);
        var emu = new VtEmulator(buffer);

        emu.Write(Encoding.UTF8.GetBytes("hola "));
        emu.Write(Encoding.UTF8.GetBytes("\r\n\r\n\r\n\r\n\r\n"));

        Assert.Equal(4, buffer.Scrollback[0].Length);
    }

    [Fact]
    public void Un_caracter_cjk_ocupa_dos_celdas_como_cuenta_wcwidth()
    {
        var (emu, buf) = Nuevo();

        emu.Write(Encoding.UTF8.GetBytes("日本語"));

        Assert.Equal(6, buf.CursorX);
        Assert.Equal('日', buf.At(0, 0).Char);
        Assert.True(buf.At(0, 1).Flags.HasFlag(CellFlags.WideTail));
        Assert.Equal('本', buf.At(0, 2).Char);
        Assert.Equal('語', buf.At(0, 4).Char);
    }

    [Fact]
    public void Un_acento_no_rompe_el_conteo_de_columnas()
    {
        var (emu, buf) = Nuevo();

        emu.Write(Encoding.UTF8.GetBytes("configuración"));

        Assert.Equal(13, buf.CursorX);
        Assert.Equal("configuración", buf.LineText(0).TrimEnd());
    }

    [Fact]
    public void Un_emoji_fuera_del_plano_basico_no_descoloca_el_resto_de_la_linea()
    {
        var (emu, buf) = Nuevo();

        emu.Write(Encoding.UTF8.GetBytes("ok \U0001F600 listo"));

        Assert.Contains("listo", buf.LineText(0), StringComparison.Ordinal);
    }

    /// <summary>Escribir un tramo de una vez deja las mismas celdas, el mismo cursor y el mismo historial que escribirlo de a uno.</summary>
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public void Escribir_un_tramo_equivale_a_escribir_de_a_uno(bool autoWrap, bool insercion)
    {
        const string texto = "abcdefghijklmnopqrstuvwxy";

        TerminalBuffer Preparar()
        {
            var b = new TerminalBuffer(10, 3, scrollbackLimit: 10) { AutoWrap = autoWrap };
            b.Write('漢', null, 2, TerminalCell.DefaultColor, TerminalCell.DefaultColor, CellFlags.None);
            b.CursorX = 5;
            b.Write('字', null, 2, TerminalCell.DefaultColor, TerminalCell.DefaultColor, CellFlags.None);
            b.CursorX = 1;
            b.InsertMode = insercion;
            return b;
        }

        var deUno = Preparar();
        var deTramo = Preparar();

        foreach (var c in texto)
        {
            deUno.Write(c, null, 1, 3, 4, CellFlags.Bold);
        }

        deTramo.WriteAscii(texto, 3, 4, CellFlags.Bold);

        Assert.Equal((deUno.CursorX, deUno.CursorY, deUno.WrapPending), (deTramo.CursorX, deTramo.CursorY, deTramo.WrapPending));
        Assert.Equal(deUno.Scrollback.Count, deTramo.Scrollback.Count);

        for (var fila = 0; fila < 3; fila++)
        {
            for (var columna = 0; columna < 10; columna++)
            {
                Assert.Equal(deUno.At(fila, columna), deTramo.At(fila, columna));
            }
        }
    }
}
