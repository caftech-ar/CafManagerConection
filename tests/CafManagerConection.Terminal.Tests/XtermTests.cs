using System.Text;
using CafManagerConection.Terminal;

namespace CafManagerConection.Terminal.Tests;

/// <summary>Comportamientos de xterm que hacían que el terminal no se sintiera como PuTTY.</summary>
public class XtermTests
{
    private static (VtEmulator Emu, TerminalBuffer Buf, List<string> Respuestas) Nuevo(int cols = 80, int rows = 24)
    {
        var buffer = new TerminalBuffer(cols, rows);
        var emu = new VtEmulator(buffer);
        var respuestas = new List<string>();
        emu.ResponseRequested += (_, b) => respuestas.Add(Encoding.ASCII.GetString(b));
        return (emu, buffer, respuestas);
    }

    private static void W(VtEmulator emu, string texto) => emu.Write(Encoding.UTF8.GetBytes(texto));

    [Fact]
    public void Llenar_la_linea_exacta_no_salta_hasta_el_caracter_siguiente()
    {
        var (emu, buf, _) = Nuevo(10, 5);

        W(emu, "0123456789");

        Assert.Equal(0, buf.CursorY);
        Assert.Equal(9, buf.CursorX);
        Assert.True(buf.WrapPending);

        W(emu, "\r\nX");

        Assert.Equal("X", buf.LineText(1));
        Assert.Equal(string.Empty, buf.LineText(2));
    }

    [Fact]
    public void Sin_DECAWM_se_pisa_la_ultima_columna()
    {
        var (emu, buf, _) = Nuevo(5, 3);

        W(emu, "\u001b[?7labcdefg");

        Assert.Equal("abcdg", buf.LineText(0));
        Assert.Equal(string.Empty, buf.LineText(1));
    }

    [Fact]
    public void El_retroceso_en_el_borde_no_salta_una_columna()
    {
        var (emu, buf, _) = Nuevo(5, 3);

        W(emu, "abcde\bX");

        Assert.Equal("abcXe", buf.LineText(0));
    }

    [Fact]
    public void DCS_no_se_imprime()
    {
        var (emu, buf, _) = Nuevo();

        W(emu, "a\u001bP+q544e\u001b\\b\u001b_apc\u001b\\c\u001b^pm\u001b\\d");

        Assert.Equal("abcd", buf.LineText(0));
    }

    [Fact]
    public void Las_secuencias_con_prefijo_mayor_no_cambian_atributos()
    {
        var (emu, buf, _) = Nuevo();

        W(emu, "\u001b[>4;2mX\u001b[>1uY");

        Assert.Equal(CellFlags.None, buf.At(0, 0).Flags);
        Assert.Equal("XY", buf.LineText(0));
    }

    [Fact]
    public void El_DA_secundario_tiene_su_propia_respuesta()
    {
        var (emu, _, resp) = Nuevo();

        W(emu, "\u001b[>c\u001b[c");

        Assert.Equal(["\u001b[>0;136;0c", "\u001b[?6c"], resp);
    }

    [Fact]
    public void Un_ESC_en_medio_de_un_CSI_empieza_otra_secuencia()
    {
        var (emu, buf, _) = Nuevo();

        W(emu, "\u001b[12\u001b[31mX");

        Assert.Equal("X", buf.LineText(0));
        Assert.Equal(1, buf.At(0, 0).Foreground);
    }

    [Fact]
    public void Los_controles_dentro_de_un_CSI_se_ejecutan()
    {
        var (emu, buf, _) = Nuevo();

        W(emu, "abc\u001b[\r2CX");

        Assert.Equal("abX", buf.LineText(0));
    }

    [Fact]
    public void CAN_aborta_la_secuencia()
    {
        var (emu, buf, _) = Nuevo();

        W(emu, "\u001b[31\u0018X");

        Assert.Equal("X", buf.LineText(0));
        Assert.Equal(TerminalCell.DefaultColor, buf.At(0, 0).Foreground);
    }

    [Fact]
    public void El_borrado_usa_el_fondo_actual()
    {
        var (emu, buf, _) = Nuevo(10, 3);

        W(emu, "\u001b[44m\u001b[2J\u001b[K");

        Assert.Equal(4, buf.At(2, 9).Background);
        Assert.Equal(4, buf.At(0, 0).Background);
    }

    [Fact]
    public void El_color_de_24_bits_claro_conserva_sus_componentes()
    {
        var (emu, buf, _) = Nuevo();

        W(emu, "\u001b[38;2;255;255;255mX\u001b[48:2::10:20:30mY");

        Assert.Equal(TerminalCell.Rgb(255, 255, 255), buf.At(0, 0).Foreground);
        Assert.Equal(TerminalCell.Rgb(10, 20, 30), buf.At(0, 1).Background);
    }

    [Fact]
    public void El_color_256_con_dos_puntos()
    {
        var (emu, buf, _) = Nuevo();

        W(emu, "\u001b[38:5:208mX");

        Assert.Equal(208, buf.At(0, 0).Foreground);
    }

    [Fact]
    public void Los_atributos_nuevos_se_registran()
    {
        var (emu, buf, _) = Nuevo();

        W(emu, "\u001b[3;9;8mA\u001b[23;29;28mB");

        Assert.True(buf.At(0, 0).Flags.HasFlag(CellFlags.Italic));
        Assert.True(buf.At(0, 0).Flags.HasFlag(CellFlags.Strike));
        Assert.True(buf.At(0, 0).Flags.HasFlag(CellFlags.Hidden));
        Assert.Equal(CellFlags.None, buf.At(0, 1).Flags);
    }

    [Fact]
    public void El_modo_insercion_corre_el_texto()
    {
        var (emu, buf, _) = Nuevo();

        W(emu, "abc\r\u001b[4hX\u001b[4lY");

        Assert.Equal("XYbc", buf.LineText(0));
    }

    [Fact]
    public void Las_tabulaciones_se_programan()
    {
        var (emu, buf, _) = Nuevo();

        W(emu, "\u001b[3g\u001b[5G\u001bH\r\tX");

        Assert.Equal(4, buf.CursorX - 1);
    }

    [Fact]
    public void La_tabulacion_hacia_atras()
    {
        var (emu, buf, _) = Nuevo();

        W(emu, "\u001b[20G\u001b[Z");

        Assert.Equal(16, buf.CursorX);
    }

    [Fact]
    public void NEL_vuelve_y_baja()
    {
        var (emu, buf, _) = Nuevo();

        W(emu, "ab\u001bEc");

        Assert.Equal("c", buf.LineText(1));
    }

    [Fact]
    public void DECSC_guarda_los_atributos()
    {
        var (emu, buf, _) = Nuevo();

        W(emu, "\u001b[31m\u001b7\u001b[0m\u001b8X");

        Assert.Equal(1, buf.At(0, 0).Foreground);
    }

    [Fact]
    public void Salir_de_1049_restaura_el_cursor_y_la_pantalla()
    {
        var (emu, _, _) = Nuevo(20, 5);

        W(emu, "prompt$ ");
        W(emu, "\u001b[?1049h\u001b[H\u001b[2Jvim");
        W(emu, "\u001b[?1049l");

        Assert.Equal("prompt$", emu.Buffer.LineText(0));
        Assert.Equal(8, emu.Buffer.CursorX);
    }

    [Fact]
    public void Redimensionar_en_pantalla_alternativa_redimensiona_tambien_la_principal()
    {
        var (emu, buf, _) = Nuevo(80, 24);

        W(emu, "\u001b[?1049h");
        emu.Resize(100, 30);
        W(emu, "\u001b[?1049l");

        Assert.Same(buf, emu.Buffer);
        Assert.Equal(100, buf.Columns);
        Assert.Equal(30, buf.Rows);
    }

    [Fact]
    public void DECOM_cuenta_desde_la_region()
    {
        var (emu, buf, resp) = Nuevo(20, 10);

        W(emu, "\u001b[3;8r\u001b[?6h\u001b[2;1H\u001b[6n");

        Assert.Equal(3, buf.CursorY);
        Assert.Equal("\u001b[2;1R", resp[^1]);
    }

    [Fact]
    public void Las_flechas_respetan_la_region_solo_si_el_cursor_esta_adentro()
    {
        var (emu, buf, _) = Nuevo(20, 10);

        W(emu, "\u001b[3;8r\u001b[10;1H\u001b[5A");

        Assert.Equal(4, buf.CursorY);
    }

    [Fact]
    public void REP_repite_el_ultimo_caracter()
    {
        var (emu, buf, _) = Nuevo();

        W(emu, "-\u001b[4b");

        Assert.Equal("-----", buf.LineText(0));
    }

    [Fact]
    public void Los_caracteres_anchos_ocupan_dos_columnas()
    {
        var (emu, buf, _) = Nuevo();

        W(emu, "日本x");

        Assert.Equal(5, buf.CursorX);
        Assert.True(buf.At(0, 0).Flags.HasFlag(CellFlags.Wide));
        Assert.True(buf.At(0, 1).Flags.HasFlag(CellFlags.WideTail));
        Assert.Equal("日本x", buf.LineText(0));
    }

    [Fact]
    public void Un_emoji_fuera_del_plano_basico_es_una_sola_celda_ancha()
    {
        var (emu, buf, _) = Nuevo();

        W(emu, "🚀a");

        Assert.Equal(3, buf.CursorX);
        Assert.Equal("🚀a", buf.LineText(0));
    }

    [Fact]
    public void Una_marca_combinante_se_suma_al_caracter_anterior()
    {
        var (emu, buf, _) = Nuevo();

        W(emu, "e\u0301x");

        Assert.Equal(2, buf.CursorX);
        Assert.Equal("e\u0301x", buf.LineText(0));
    }

    [Fact]
    public void Un_ancho_que_no_entra_salta_entero()
    {
        var (emu, buf, _) = Nuevo(5, 3);

        W(emu, "abcd日");

        Assert.Equal("abcd", buf.LineText(0));
        Assert.Equal("日", buf.LineText(1));
    }

    [Fact]
    public void Pisar_media_celda_ancha_borra_la_otra_mitad()
    {
        var (emu, buf, _) = Nuevo();

        W(emu, "日\u001b[2GX");

        Assert.Equal(" X", buf.LineText(0));
    }

    [Fact]
    public void DCH_no_trae_texto_oculto_al_angostar()
    {
        var (emu, buf, _) = Nuevo(10, 3);

        W(emu, "0123456789");
        buf.Resize(5, 3);
        W(emu, "\u001b[1;1H\u001b[2P");

        Assert.Equal("234", buf.LineText(0));
    }

    [Fact]
    public void Los_modos_de_mouse_combinan_modo_y_codificacion()
    {
        var (emu, _, _) = Nuevo();

        W(emu, "\u001b[?1003h\u001b[?1006h");
        Assert.Equal(ModoDeMouse.Todo, emu.ModoDeMouse);
        Assert.Equal(CodificacionDeMouse.Sgr, emu.CodificacionDeMouse);

        W(emu, "\u001b[?1003l\u001b[?1006l\u001b[?9h");
        Assert.Equal(ModoDeMouse.X10, emu.ModoDeMouse);
        Assert.Equal(CodificacionDeMouse.X10, emu.CodificacionDeMouse);
    }

    [Fact]
    public void El_reporte_de_foco_se_registra()
    {
        var (emu, _, _) = Nuevo();

        W(emu, "\u001b[?1004h");

        Assert.True(emu.ReportarFoco);
    }

    [Theory]
    [InlineData("\u001b[2 q", FormaDeCursor.Bloque)]
    [InlineData("\u001b[4 q", FormaDeCursor.Subrayado)]
    [InlineData("\u001b[6 q", FormaDeCursor.Barra)]
    public void DECSCUSR_cambia_la_forma_del_cursor(string secuencia, FormaDeCursor forma)
    {
        var (emu, buf, _) = Nuevo();

        W(emu, secuencia);

        Assert.Equal(forma, emu.FormaDeCursor);
        Assert.Equal(string.Empty, buf.LineText(0));
    }

    [Fact]
    public void DSR_5_contesta_que_esta_bien()
    {
        var (emu, _, resp) = Nuevo();

        W(emu, "\u001b[5n");

        Assert.Equal(["\u001b[0n"], resp);
    }

    [Fact]
    public void El_titulo_con_terminador_C1_y_con_ST()
    {
        var (emu, buf, _) = Nuevo();

        W(emu, "\u001b]2;uno\u001b\\a\u001b]0;dos\aB");

        Assert.Equal("dos", emu.Title);
        Assert.Equal("aB", buf.LineText(0));
    }

    [Fact]
    public void LNM_hace_que_el_salto_vuelva_al_principio()
    {
        var (emu, buf, _) = Nuevo();

        W(emu, "\u001b[20habc\ndef");

        Assert.Equal("def", buf.LineText(1));
    }

    [Fact]
    public void IL_fuera_de_la_region_no_hace_nada()
    {
        var (emu, buf, _) = Nuevo(10, 6);

        W(emu, "a\r\nb\r\nc\u001b[2;4r\u001b[1;1H\u001b[L");

        Assert.Equal("a", buf.LineText(0));
        Assert.Equal("b", buf.LineText(1));
    }
}

public class ReporteDeMouseTests
{
    private static string? Armar(
        ModoDeMouse modo, CodificacionDeMouse cod, EventoDeMouse ev, BotonDeMouse b, int x, int y,
        bool shift = false, bool alt = false, bool control = false)
    {
        var bytes = ReporteDeMouse.Armar(modo, cod, ev, b, x, y, shift, alt, control);
        return bytes is null ? null : Encoding.UTF8.GetString(bytes);
    }

    [Fact]
    public void SGR_distingue_presion_y_suelte()
    {
        Assert.Equal("\u001b[<0;5;3M", Armar(ModoDeMouse.Normal, CodificacionDeMouse.Sgr, EventoDeMouse.Presion, BotonDeMouse.Izquierdo, 4, 2));
        Assert.Equal("\u001b[<0;5;3m", Armar(ModoDeMouse.Normal, CodificacionDeMouse.Sgr, EventoDeMouse.Suelte, BotonDeMouse.Izquierdo, 4, 2));
    }

    [Fact]
    public void X10_manda_suelte_como_boton_3()
    {
        Assert.Equal("\u001b[M#%#", Armar(ModoDeMouse.Normal, CodificacionDeMouse.X10, EventoDeMouse.Suelte, BotonDeMouse.Izquierdo, 4, 2));
    }

    [Fact]
    public void La_rueda_y_las_modificadoras()
    {
        Assert.Equal("\u001b[<64;1;1M", Armar(ModoDeMouse.Normal, CodificacionDeMouse.Sgr, EventoDeMouse.Presion, BotonDeMouse.RuedaArriba, 0, 0));
        Assert.Equal("\u001b[<18;1;1M", Armar(ModoDeMouse.Normal, CodificacionDeMouse.Sgr, EventoDeMouse.Presion, BotonDeMouse.Derecho, 0, 0, control: true));
    }

    [Fact]
    public void El_arrastre_solo_con_1002_o_1003()
    {
        Assert.Null(Armar(ModoDeMouse.Normal, CodificacionDeMouse.Sgr, EventoDeMouse.Movimiento, BotonDeMouse.Izquierdo, 1, 1));
        Assert.Equal("\u001b[<32;2;2M", Armar(ModoDeMouse.Arrastre, CodificacionDeMouse.Sgr, EventoDeMouse.Movimiento, BotonDeMouse.Izquierdo, 1, 1));
        Assert.Null(Armar(ModoDeMouse.Arrastre, CodificacionDeMouse.Sgr, EventoDeMouse.Movimiento, BotonDeMouse.Ninguno, 1, 1));
        Assert.Equal("\u001b[<35;2;2M", Armar(ModoDeMouse.Todo, CodificacionDeMouse.Sgr, EventoDeMouse.Movimiento, BotonDeMouse.Ninguno, 1, 1));
    }

    [Fact]
    public void X10_no_reporta_mas_alla_de_la_columna_223()
    {
        Assert.Null(Armar(ModoDeMouse.Normal, CodificacionDeMouse.X10, EventoDeMouse.Presion, BotonDeMouse.Izquierdo, 300, 1));
        Assert.NotNull(Armar(ModoDeMouse.Normal, CodificacionDeMouse.Sgr, EventoDeMouse.Presion, BotonDeMouse.Izquierdo, 300, 1));
    }

    [Fact]
    public void Sin_modo_no_hay_reporte() =>
        Assert.Null(Armar(ModoDeMouse.Ninguno, CodificacionDeMouse.Sgr, EventoDeMouse.Presion, BotonDeMouse.Izquierdo, 1, 1));
}

public class TecladoXtermTests
{
    private static string? Map(Keys k, bool control = false, bool alt = false, bool shift = false, bool app = false)
    {
        var b = KeyboardMapper.Map(k, control, alt, shift, app);
        return b is null ? null : Encoding.ASCII.GetString(b);
    }

    [Theory]
    [InlineData(Keys.Left, true, false, false, "\u001b[1;5D")]
    [InlineData(Keys.Right, true, false, false, "\u001b[1;5C")]
    [InlineData(Keys.Up, false, false, true, "\u001b[1;2A")]
    [InlineData(Keys.Left, false, true, false, "\u001b[1;3D")]
    [InlineData(Keys.Home, true, false, true, "\u001b[1;6H")]
    [InlineData(Keys.Delete, true, false, false, "\u001b[3;5~")]
    [InlineData(Keys.F5, false, false, true, "\u001b[15;2~")]
    [InlineData(Keys.F1, true, false, false, "\u001b[1;5P")]
    public void Las_modificadoras_viajan_como_en_xterm(Keys k, bool control, bool alt, bool shift, string esperado) =>
        Assert.Equal(esperado, Map(k, control, alt, shift));

    [Fact]
    public void Con_modificadoras_las_flechas_ignoran_el_modo_aplicacion() =>
        Assert.Equal("\u001b[1;5A", Map(Keys.Up, control: true, app: true));

    [Fact]
    public void Home_y_End_en_modo_aplicacion() =>
        Assert.Equal("\u001bOH", Map(Keys.Home, app: true));

    [Fact]
    public void Ctrl_Retroceso_manda_control_H() =>
        Assert.Equal("\b", Map(Keys.Back, control: true));

    [Fact]
    public void Alt_Retroceso_manda_meta_DEL() =>
        Assert.Equal("\u001b\u007f", Map(Keys.Back, alt: true));

    [Theory]
    [InlineData(Keys.D2, 0)]
    [InlineData(Keys.D6, 30)]
    [InlineData(Keys.Oem2, 31)]
    [InlineData(Keys.D8, 127)]
    public void Los_controles_con_numeros(Keys k, int esperado) =>
        Assert.Equal([(byte)esperado], KeyboardMapper.Map(k, true, false, false, false)!);

    [Fact]
    public void Ctrl_Alt_letra_se_deja_para_AltGr() =>
        Assert.Null(Map(Keys.Q, control: true, alt: true));

    [Fact]
    public void La_rueda_en_pantalla_alternativa_manda_flechas()
    {
        Assert.Equal("\u001b[A\u001b[A\u001b[A", Encoding.ASCII.GetString(KeyboardMapper.FlechasDeRueda(true, 3, false)));
        Assert.Equal("\u001bOB", Encoding.ASCII.GetString(KeyboardMapper.FlechasDeRueda(false, 1, true)));
    }

    [Fact]
    public void Alt_con_texto_compuesto() =>
        Assert.Equal("\u001bñ", Encoding.UTF8.GetString(KeyboardMapper.MapText("ñ", alt: true)));
}
