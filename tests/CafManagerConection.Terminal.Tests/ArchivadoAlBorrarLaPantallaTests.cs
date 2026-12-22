using System.Text;
using CafManagerConection.Terminal;

namespace CafManagerConection.Terminal.Tests;

/// <summary>Lo que borran clear y reset pasa al historial y a la bitácora antes de borrarse, y una región que empieza en la primera fila archiva lo que sale.</summary>
public sealed class ArchivadoAlBorrarLaPantallaTests
{
    private static (VtEmulator Emu, TerminalBuffer Buf, List<string> Avisadas) Nuevo(int columnas = 20, int filas = 5)
    {
        var buffer = new TerminalBuffer(columnas, filas, scrollbackLimit: 100);
        var avisadas = new List<string>();
        buffer.LineaArchivada += (_, linea) => avisadas.Add(linea.TrimEnd());

        return (new VtEmulator(buffer), buffer, avisadas);
    }

    private static void Escribir(VtEmulator emu, string texto) =>
        emu.Write(Encoding.UTF8.GetBytes(texto));

    [Fact]
    public void Borrar_la_pantalla_archiva_las_filas_hasta_la_ultima_con_texto()
    {
        var (emu, buf, avisadas) = Nuevo();
        Escribir(emu, "docker ps\r\nCONTAINER ID\r\n$ clear");

        Escribir(emu, "\u001b[2J");

        Assert.Equal(["docker ps", "CONTAINER ID", "$ clear"], avisadas);
        Assert.Equal(3, buf.Scrollback.Count);
        Assert.Equal(3, buf.LineasArchivadas);
    }

    [Fact]
    public void Las_filas_vacias_de_abajo_no_se_archivan()
    {
        var (emu, buf, avisadas) = Nuevo(filas: 8);
        Escribir(emu, "una sola");

        Escribir(emu, "\u001b[2J");

        Assert.Equal(["una sola"], avisadas);
        Assert.Equal(1, buf.LineasArchivadas);
    }

    [Fact]
    public void Una_pantalla_sin_texto_no_archiva_nada()
    {
        var (emu, buf, avisadas) = Nuevo();

        Escribir(emu, "\u001b[2J");

        Assert.Empty(avisadas);
        Assert.Equal(0, buf.LineasArchivadas);
    }

    [Fact]
    public void Despues_de_borrar_la_pantalla_queda_vacia()
    {
        var (emu, buf, _) = Nuevo();
        Escribir(emu, "algo");

        Escribir(emu, "\u001b[2J");

        Assert.Equal(string.Empty, buf.LineText(0));
    }

    [Fact]
    public void El_numero_de_las_lineas_sigue_apuntando_al_mismo_texto()
    {
        var (emu, buf, _) = Nuevo();
        Escribir(emu, "primera\r\nsegunda");
        var antes = buf.LineasArchivadas;

        Escribir(emu, "\u001b[2J");

        Assert.Equal("primera", TerminalBuffer.Texto(buf.PorNumero(antes)!).TrimEnd());
        Assert.Equal("segunda", TerminalBuffer.Texto(buf.PorNumero(antes + 1)!).TrimEnd());
    }

    [Fact]
    public void Un_reset_archiva_la_pantalla_antes_de_limpiarla()
    {
        var (emu, buf, avisadas) = Nuevo();
        Escribir(emu, "salida previa\r\notra linea");

        Escribir(emu, "\u001bc");

        Assert.Equal(["salida previa", "otra linea"], avisadas);
        Assert.Equal(string.Empty, buf.LineText(0));
    }

    [Fact]
    public void Restablecer_desde_el_emulador_archiva_la_pantalla_principal()
    {
        var (emu, _, avisadas) = Nuevo();
        Escribir(emu, "contenido");

        emu.Reset();

        Assert.Equal(["contenido"], avisadas);
    }

    [Fact]
    public void Un_reset_con_la_pantalla_alternativa_activa_archiva_la_principal_oculta()
    {
        var (emu, _, avisadas) = Nuevo();
        Escribir(emu, "del shell\u001b[?1049h\u001b[Hdel editor");

        Escribir(emu, "\u001bc");

        Assert.Equal(["del shell"], avisadas);
    }

    [Fact]
    public void Una_pantalla_repetida_no_se_vuelve_a_archivar()
    {
        var (emu, buf, avisadas) = Nuevo();

        for (var vuelta = 0; vuelta < 3; vuelta++)
        {
            Escribir(emu, "\u001b[Hhora 10:00\r\nestado: ok");
            Escribir(emu, "\u001b[2J");
        }

        Assert.Equal(["hora 10:00", "estado: ok"], avisadas);
        Assert.Equal(2, buf.LineasArchivadas);
    }

    [Fact]
    public void Una_pantalla_distinta_si_se_archiva()
    {
        var (emu, _, avisadas) = Nuevo();

        Escribir(emu, "\u001b[Hhora 10:00\u001b[2J");
        Escribir(emu, "\u001b[Hhora 10:01\u001b[2J");

        Assert.Equal(["hora 10:00", "hora 10:01"], avisadas);
    }

    [Fact]
    public void La_pantalla_alternativa_no_archiva_al_borrarse()
    {
        var (emu, buf, avisadas) = Nuevo();

        Escribir(emu, "\u001b[?1049h\u001b[Hen el editor\u001b[2J");

        Assert.Empty(avisadas);
        Assert.Equal(0, buf.LineasArchivadas);
    }

    [Fact]
    public void Borrar_desde_el_cursor_no_archiva()
    {
        var (emu, _, avisadas) = Nuevo();
        Escribir(emu, "linea uno\r\nlinea dos");

        Escribir(emu, "\u001b[H\u001b[J");

        Assert.Empty(avisadas);
    }

    [Fact]
    public void Una_linea_ajustada_en_la_pantalla_se_archiva_entera()
    {
        var (emu, _, avisadas) = Nuevo(columnas: 10, filas: 4);
        Escribir(emu, "AAAAAAAAAABBBB");

        Escribir(emu, "\u001b[2J");

        Assert.Equal(["AAAAAAAAAABBBB"], avisadas);
    }

    [Fact]
    public void Una_linea_que_seguia_desde_el_historial_se_une_al_archivar_la_pantalla()
    {
        var (emu, buf, avisadas) = Nuevo(columnas: 10, filas: 3);
        Escribir(emu, "x\r\ny\r\nAAAAAAAAAABBBB\r\n\r\n");

        Assert.Equal("AAAAAAAAAA", buf.TextoPendienteDelHistorial());

        Escribir(emu, "\u001b[2J");

        Assert.Equal(["x", "y", "AAAAAAAAAABBBB"], avisadas);
    }

    [Fact]
    public void Una_region_que_empieza_en_la_primera_fila_archiva_lo_que_sale_por_arriba()
    {
        var (emu, buf, avisadas) = Nuevo();
        Escribir(emu, "\u001b[5;1HESTADO");
        Escribir(emu, "\u001b[1;4r");

        Escribir(emu, "l0\r\nl1\r\nl2\r\nl3\r\nl4\r\nl5\r\n");

        Assert.Equal(["l0", "l1", "l2"], avisadas);
        Assert.Equal(3, buf.LineasArchivadas);
        Assert.Equal(3, buf.Scrollback.Count);
        Assert.Equal("ESTADO", buf.LineText(4));
    }

    [Fact]
    public void Una_region_con_el_tope_en_una_fila_mayor_que_cero_no_archiva()
    {
        var (emu, buf, avisadas) = Nuevo();
        Escribir(emu, "\u001b[2;4r\u001b[4;1H");

        Escribir(emu, "l0\r\nl1\r\nl2\r\nl3\r\nl4\r\n");

        Assert.Empty(avisadas);
        Assert.Equal(0, buf.LineasArchivadas);
        Assert.Empty(buf.Scrollback);
    }

    [Fact]
    public void Una_region_que_empieza_en_la_primera_fila_no_archiva_en_la_pantalla_alternativa()
    {
        var (emu, buf, avisadas) = Nuevo();

        Escribir(emu, "\u001b[?1049h\u001b[1;4r\u001b[4;1Hl0\r\nl1\r\nl2\r\n");

        Assert.Empty(avisadas);
        Assert.Equal(0, buf.LineasArchivadas);
    }

    [Fact]
    public void La_region_completa_sigue_archivando_como_antes()
    {
        var (emu, _, avisadas) = Nuevo(filas: 3);

        Escribir(emu, "a\r\nb\r\nc\r\nd\r\n");

        Assert.Equal(["a", "b"], avisadas);
    }
}
