using System.Text;

namespace CafManagerConection.Terminal.Tests;

/// <summary>Al agrandar el alto de la pantalla principal vuelven las últimas filas del historial, con el cursor y la numeración de las líneas intactos.</summary>
public sealed class RecuperaHistorialAlAgrandarTests
{
    private const int Columnas = 20;

    /// <summary>Crea un emulador cuyo historial guarda las líneas "linea 0" a "linea N-1" y cuya pantalla muestra las últimas.</summary>
    /// <param name="lineas">Cuántas líneas se escriben, sin salto final.</param>
    /// <param name="filas">Alto de la pantalla.</param>
    /// <param name="avisadas">Recibe el texto de cada línea que se avisa a la bitácora.</param>
    private static (VtEmulator Emu, TerminalBuffer Buf) ConHistorial(int lineas, int filas, List<string>? avisadas = null)
    {
        var buffer = new TerminalBuffer(Columnas, filas, scrollbackLimit: 100);

        if (avisadas is not null)
        {
            buffer.LineaArchivada += (_, linea) => avisadas.Add(linea.TrimEnd());
        }

        var emu = new VtEmulator(buffer);
        Escribir(emu, string.Join("\r\n", Enumerable.Range(0, lineas).Select(n => $"linea {n}")));

        return (emu, buffer);
    }

    /// <summary>Procesa un texto como si lo enviara el servidor.</summary>
    /// <param name="emu">El emulador.</param>
    /// <param name="texto">El texto, con sus secuencias de control.</param>
    private static void Escribir(VtEmulator emu, string texto) =>
        emu.Write(Encoding.UTF8.GetBytes(texto));

    /// <summary>El texto de todas las filas de la pantalla, de arriba abajo.</summary>
    /// <param name="buffer">El búfer.</param>
    /// <returns>Una cadena por fila, sin los blancos del final.</returns>
    private static string[] Pantalla(TerminalBuffer buffer) =>
        [.. Enumerable.Range(0, buffer.Rows).Select(buffer.LineText)];

    /// <summary>El texto de todas las líneas del historial, de la más vieja a la más nueva.</summary>
    /// <param name="buffer">El búfer.</param>
    /// <returns>Una cadena por línea, sin los blancos del final.</returns>
    private static string[] Historial(TerminalBuffer buffer) =>
        [.. buffer.Scrollback.Select(f => TerminalBuffer.Texto(f).TrimEnd())];

    [Fact]
    public void Al_agrandar_vuelven_las_ultimas_filas_del_historial_arriba_de_la_pantalla()
    {
        var (_, buf) = ConHistorial(lineas: 10, filas: 3);

        buf.Resize(Columnas, 6);

        Assert.Equal(
            ["linea 4", "linea 5", "linea 6", "linea 7", "linea 8", "linea 9"],
            Pantalla(buf));
        Assert.Equal(["linea 0", "linea 1", "linea 2", "linea 3"], Historial(buf));
    }

    [Fact]
    public void Al_agrandar_el_cursor_baja_tanto_como_las_filas_recuperadas()
    {
        var (_, buf) = ConHistorial(lineas: 10, filas: 3);
        var columna = buf.CursorX;

        buf.Resize(Columnas, 6);

        Assert.Equal(5, buf.CursorY);
        Assert.Equal(columna, buf.CursorX);
    }

    [Fact]
    public void Achicar_y_agrandar_deja_la_pantalla_como_estaba()
    {
        var (_, buf) = ConHistorial(lineas: 10, filas: 8);
        var antes = Pantalla(buf);
        var historialAntes = Historial(buf);
        var cursorAntes = buf.CursorY;

        buf.Resize(Columnas, 3);
        buf.Resize(Columnas, 8);

        Assert.Equal(antes, Pantalla(buf));
        Assert.Equal(historialAntes, Historial(buf));
        Assert.Equal(cursorAntes, buf.CursorY);
    }

    [Fact]
    public void Con_menos_historial_que_filas_nuevas_se_traen_las_que_hay_y_el_resto_queda_en_blanco()
    {
        var (_, buf) = ConHistorial(lineas: 5, filas: 3);

        buf.Resize(Columnas, 8);

        Assert.Equal(
            ["linea 0", "linea 1", "linea 2", "linea 3", "linea 4", "", "", ""],
            Pantalla(buf));
        Assert.Empty(buf.Scrollback);
        Assert.Equal(4, buf.CursorY);
    }

    [Fact]
    public void Las_filas_que_vuelven_del_historial_no_se_repiten_en_las_lineas_de_pantalla_sin_avisar()
    {
        var avisadas = new List<string>();
        var (_, buf) = ConHistorial(lineas: 10, filas: 8, avisadas);

        buf.Resize(Columnas, 3);
        buf.Resize(Columnas, 8);

        var pendientes = buf.LineasDePantallaSinAvisar();

        Assert.Equal(["linea 7", "linea 8", "linea 9"], pendientes);
        Assert.Equal(
            Enumerable.Range(0, 10).Select(n => $"linea {n}"),
            avisadas.Concat(pendientes));
    }

    [Fact]
    public void Sin_historial_la_pantalla_agrandada_no_mueve_el_cursor()
    {
        var (_, buf) = ConHistorial(lineas: 2, filas: 5);

        buf.Resize(Columnas, 9);

        Assert.Equal(1, buf.CursorY);
        Assert.Equal(["linea 0", "linea 1"], Pantalla(buf)[..2]);
    }

    [Fact]
    public void Cada_linea_conserva_su_numero_al_agrandar()
    {
        var (_, buf) = ConHistorial(lineas: 10, filas: 3);
        var antes = Enumerable.Range(buf.PrimeraLineaViva, 10 - buf.PrimeraLineaViva)
            .Select(n => TerminalBuffer.Texto(buf.PorNumero(n)!).TrimEnd())
            .ToArray();

        buf.Resize(Columnas, 6);

        var despues = Enumerable.Range(buf.PrimeraLineaViva, 10 - buf.PrimeraLineaViva)
            .Select(n => TerminalBuffer.Texto(buf.PorNumero(n)!).TrimEnd())
            .ToArray();

        Assert.Equal(antes, despues);
        Assert.Equal(4, buf.LineasArchivadas);
        Assert.Equal(0, buf.PrimeraLineaViva);
    }

    [Fact]
    public void La_primera_linea_viva_no_cambia_si_el_historial_estaba_recortado()
    {
        var buffer = new TerminalBuffer(Columnas, 3, scrollbackLimit: 4);
        var emu = new VtEmulator(buffer);
        Escribir(emu, string.Join("\r\n", Enumerable.Range(0, 12).Select(n => $"linea {n}")));
        var primeraAntes = buffer.PrimeraLineaViva;

        buffer.Resize(Columnas, 5);

        Assert.Equal(primeraAntes, buffer.PrimeraLineaViva);
        Assert.Equal("linea 7", TerminalBuffer.Texto(buffer.PorNumero(7)!).TrimEnd());
        Assert.Equal("linea 11", TerminalBuffer.Texto(buffer.PorNumero(11)!).TrimEnd());
    }

    [Fact]
    public void Una_linea_ya_avisada_a_la_bitacora_no_se_avisa_de_nuevo_al_volver_a_archivarse()
    {
        var avisadas = new List<string>();
        var (_, buf) = ConHistorial(lineas: 10, filas: 3, avisadas);
        var primeras = avisadas.ToArray();

        buf.Resize(Columnas, 6);
        buf.Resize(Columnas, 3);

        Assert.Equal(primeras, avisadas);
        Assert.Equal(["linea 0", "linea 1", "linea 2", "linea 3", "linea 4", "linea 5", "linea 6"], avisadas);
        Assert.Equal(7, buf.LineasArchivadas);
    }

    [Fact]
    public void Las_lineas_nuevas_que_salen_despues_de_agrandar_si_se_avisan_una_sola_vez()
    {
        var avisadas = new List<string>();
        var (emu, buf) = ConHistorial(lineas: 10, filas: 3, avisadas);

        buf.Resize(Columnas, 6);
        Escribir(emu, "\r\nlinea 10\r\nlinea 11\r\nlinea 12\r\nlinea 13");
        buf.Resize(Columnas, 3);

        Assert.Equal(
            Enumerable.Range(0, 11).Select(n => $"linea {n}"),
            avisadas);
    }

    [Fact]
    public void El_cursor_guardado_baja_con_el_cursor()
    {
        var (emu, buf) = ConHistorial(lineas: 10, filas: 3);
        Escribir(emu, "\u001b7");
        var guardadoAntes = buf.Guardado!.Y;

        buf.Resize(Columnas, 6);

        Assert.Equal(guardadoAntes + 3, buf.Guardado!.Y);
    }

    [Fact]
    public void La_pantalla_alternativa_no_trae_nada_y_la_principal_si()
    {
        var (emu, principal) = ConHistorial(lineas: 10, filas: 3);
        Escribir(emu, "\u001b[?1049h");
        var alternativa = emu.Buffer;

        emu.Resize(Columnas, 6);

        Assert.NotSame(principal, alternativa);
        Assert.All(Pantalla(alternativa), fila => Assert.Equal(string.Empty, fila));
        Assert.Empty(alternativa.Scrollback);
        Assert.Equal(["linea 0", "linea 1", "linea 2", "linea 3"], Historial(principal));
        Assert.Equal("linea 4", principal.LineText(0));
    }

    [Fact]
    public void Una_region_de_desplazamiento_se_reinicia_al_agrandar()
    {
        var (emu, buf) = ConHistorial(lineas: 10, filas: 3);
        Escribir(emu, "\u001b[1;2r");

        buf.Resize(Columnas, 6);

        Assert.Equal(0, buf.ScrollTop);
        Assert.Equal(5, buf.ScrollBottom);
    }

    [Fact]
    public void Una_linea_ajustada_partida_entre_el_historial_y_la_pantalla_vuelve_con_su_marca_de_continuacion()
    {
        var buffer = new TerminalBuffer(10, 3, scrollbackLimit: 50);
        var emu = new VtEmulator(buffer);
        Escribir(emu, "0123456789ABCDE\r\nsegunda\r\ntercera\r\ncuarta");

        buffer.Resize(10, 5);

        Assert.Equal(["0123456789", "ABCDE", "segunda", "tercera", "cuarta"], Pantalla(buffer));
        Assert.Empty(buffer.Scrollback);
        Assert.True(TerminalBuffer.ColumnaDeContinuacion(buffer.FilaDePantalla(0)) >= 0);
    }
}
