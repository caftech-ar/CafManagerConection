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

    /// <summary>CAN corta también una cadena OSC sin aplicarla, y SUB una DCS.</summary>
    [Fact]
    public void CAN_y_SUB_cortan_las_cadenas()
    {
        var (emu, buf, _) = Nuevo();

        W(emu, "\u001b]0;titulo\u0018A\u001bPdatos\u001aB");

        Assert.Equal("AB", buf.LineText(0));
        Assert.Null(emu.Title);
    }

    /// <summary>ESC seguido de CAN dentro de una cadena no deja al parser esperando una secuencia.</summary>
    [Fact]
    public void ESC_y_CAN_dentro_de_una_cadena_no_se_comen_lo_que_sigue()
    {
        var (emu, buf, _) = Nuevo();

        W(emu, "\u001bPdatos\u001b\u0018XY");

        Assert.Equal("XY", buf.LineText(0));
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

        Assert.Equal("    X", buf.LineText(0));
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

    /// <summary>DECRC sin un DECSC previo repone los atributos por omisión, como xterm.</summary>
    [Fact]
    public void DECRC_sin_guardado_repone_los_atributos()
    {
        var (emu, buf, _) = Nuevo();

        W(emu, "\u001b[5;5H\u001b[31;1m\u001b(0\u001b8q");

        Assert.Equal('q', buf.At(0, 0).Char);
        Assert.Equal(TerminalCell.DefaultColor, buf.At(0, 0).Foreground);
        Assert.Equal(CellFlags.None, buf.At(0, 0).Flags);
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

    /// <summary>Las marcas que pasan del tope por celda se descartan y no corren el cursor.</summary>
    [Fact]
    public void Las_marcas_combinantes_tienen_tope_por_celda()
    {
        var (emu, buf, _) = Nuevo();

        W(emu, "e" + new string('\u0301', 40) + "x");

        Assert.Equal("e" + new string('\u0301', TerminalBuffer.MaximoDeMarcasPorCelda) + "x", buf.LineText(0));
        Assert.Equal(2, buf.CursorX);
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

    /// <summary>Un programa que sale sin apagar el formato SGR no se lo deja a screen 4, que sólo lee el formato viejo.</summary>
    [Theory]
    [InlineData("1049")]
    [InlineData("1047")]
    [InlineData("47")]
    public void Al_salir_de_la_pantalla_alternativa_se_apaga_el_mouse(string modo)
    {
        var (emu, _, _) = Nuevo();

        W(emu, $"\u001b[?{modo}h\u001b[?1003h\u001b[?1006h");
        W(emu, $"\u001b[?{modo}l");

        Assert.Equal(ModoDeMouse.Ninguno, emu.ModoDeMouse);
        Assert.Equal(CodificacionDeMouse.X10, emu.CodificacionDeMouse);
    }

    [Fact]
    public void El_mouse_pedido_en_la_pantalla_principal_sigue_si_no_se_sale_de_la_alternativa()
    {
        var (emu, _, _) = Nuevo();

        W(emu, "\u001b[?1002h\u001b[?1006h\u001b[?1049l");

        Assert.Equal(ModoDeMouse.Arrastre, emu.ModoDeMouse);
        Assert.Equal(CodificacionDeMouse.Sgr, emu.CodificacionDeMouse);
    }

    [Fact]
    public void El_mouse_que_se_pide_despues_de_salir_vuelve_a_funcionar()
    {
        var (emu, _, _) = Nuevo();

        W(emu, "\u001b[?1049h\u001b[?1003h\u001b[?1006h\u001b[?1049l\u001b[?1000h");

        Assert.Equal(ModoDeMouse.Normal, emu.ModoDeMouse);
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
    [InlineData("\u001b[1 q", FormaDeCursor.Bloque, true)]
    [InlineData("\u001b[2 q", FormaDeCursor.Bloque, false)]
    [InlineData("\u001b[3 q", FormaDeCursor.Subrayado, true)]
    [InlineData("\u001b[4 q", FormaDeCursor.Subrayado, false)]
    [InlineData("\u001b[5 q", FormaDeCursor.Barra, true)]
    [InlineData("\u001b[6 q", FormaDeCursor.Barra, false)]
    public void DECSCUSR_cambia_la_forma_del_cursor(string secuencia, FormaDeCursor forma, bool parpadea)
    {
        var (emu, buf, _) = Nuevo();

        W(emu, secuencia);

        Assert.Equal(forma, emu.FormaDeCursor);
        Assert.Equal(parpadea, emu.CursorParpadea);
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

    /// <summary>DECRQM contesta 1 si el modo está activo, 2 si está apagado y 0 si no lo conoce.</summary>
    [Fact]
    public void DECRQM_informa_el_estado_de_cada_modo()
    {
        var (emu, _, respuestas) = Nuevo();

        W(emu, "\u001b[?25$p\u001b[?25l\u001b[?25$p\u001b[?9999$p");

        Assert.Equal(["\u001b[?25;1$y", "\u001b[?25;2$y", "\u001b[?9999;0$y"], respuestas);
    }

    /// <summary>DECSTR repone modos y atributos y deja el texto que había en pantalla.</summary>
    [Fact]
    public void DECSTR_repone_modos_y_atributos_sin_borrar()
    {
        var (emu, buf, _) = Nuevo(10, 3);

        W(emu, "abc\u001b[?7l\u001b[?25l\u001b[4h\u001b[31;1m\u001b[!p\r\nX");

        Assert.Equal("abc", buf.LineText(0));
        Assert.True(buf.AutoWrap);
        Assert.True(buf.CursorVisible);
        Assert.False(buf.InsertMode);
        Assert.Equal(TerminalCell.DefaultColor, buf.At(1, 0).Foreground);
        Assert.Equal(CellFlags.None, buf.At(1, 0).Flags);
    }

    /// <summary>XTWINOPS 18 contesta el tamaño del área de texto en filas y columnas.</summary>
    [Fact]
    public void XTWINOPS_18_informa_filas_y_columnas()
    {
        var (emu, _, respuestas) = Nuevo(100, 30);

        W(emu, "\u001b[18t");

        Assert.Equal(["\u001b[8;30;100t"], respuestas);
    }

    /// <summary>CSI ?6n contesta la posición del cursor con el signo de pregunta.</summary>
    [Fact]
    public void DECXCPR_informa_la_posicion_del_cursor()
    {
        var (emu, _, respuestas) = Nuevo();

        W(emu, "\u001b[3;5H\u001b[?6n");

        Assert.Equal(["\u001b[?3;5R"], respuestas);
    }

    /// <summary>Los modos 47 y 1047 entran y salen de la pantalla alternativa sin tocar la principal.</summary>
    [Theory]
    [InlineData(47)]
    [InlineData(1047)]
    public void Los_modos_47_y_1047_usan_la_pantalla_alternativa(int modo)
    {
        var (emu, _, _) = Nuevo(10, 3);

        W(emu, $"abc\u001b[?{modo}hxyz");

        Assert.True(emu.EnPantallaAlternativa);
        Assert.Equal("   xyz", emu.Buffer.LineText(0));

        W(emu, $"\u001b[?{modo}l");

        Assert.False(emu.EnPantallaAlternativa);
        Assert.Equal("abc", emu.Buffer.LineText(0));
    }

    /// <summary>Pedir 1047 estando ya en la alternativa la limpia; 47 la deja como está.</summary>
    [Theory]
    [InlineData(47, "x")]
    [InlineData(1047, "")]
    public void Repetir_la_entrada_a_la_alternativa(int modo, string queda)
    {
        var (emu, _, _) = Nuevo(10, 3);

        W(emu, $"\u001b[?{modo}hx\u001b[?{modo}h");

        Assert.Equal(queda, emu.Buffer.LineText(0));
    }

    /// <summary>El modo 1048 guarda el cursor al activarse y lo repone al apagarse.</summary>
    [Fact]
    public void El_modo_1048_guarda_y_repone_el_cursor()
    {
        var (emu, buf, _) = Nuevo();

        W(emu, "\u001b[3;5H\u001b[?1048h\u001b[1;1H\u001b[?1048l");

        Assert.Equal((4, 2), (buf.CursorX, buf.CursorY));
    }

    /// <summary>Los C1 de 8 bits valen igual que su forma con ESC: CSI posiciona y OSC pone el título.</summary>
    [Fact]
    public void Los_C1_de_8_bits_actuan_como_su_forma_con_ESC()
    {
        var (emu, buf, _) = Nuevo();

        W(emu, "\u009b3;5HX\u009d0;titulo\u009c");

        Assert.Equal('X', buf.At(2, 4).Char);
        Assert.Equal("titulo", emu.Title);
    }

    /// <summary>Un ESC dentro de un DCS corta la cadena y lo que sigue se interpreta como secuencia nueva.</summary>
    [Fact]
    public void Un_ESC_dentro_de_un_DCS_empieza_otra_secuencia()
    {
        var (emu, buf, _) = Nuevo();

        W(emu, "\u001bPdatos\u001b[31mX");

        Assert.Equal("X", buf.LineText(0));
        Assert.Equal(1, buf.At(0, 0).Foreground);
    }

    /// <summary>ICH que empuja un carácter ancho contra el borde lo borra entero en vez de dejar media celda.</summary>
    [Fact]
    public void ICH_no_deja_medio_caracter_ancho_en_el_borde()
    {
        var (emu, buf, _) = Nuevo(5, 2);

        W(emu, "ab漢\r\u001b[C\u001b[2@");

        Assert.Equal("a  b", buf.LineText(0));
        Assert.Equal(CellFlags.None, buf.At(0, 4).Flags & (CellFlags.Wide | CellFlags.WideTail));
    }

    /// <summary>DCH sobre la cola de un carácter ancho borra las dos mitades y corre lo que sigue.</summary>
    [Fact]
    public void DCH_sobre_la_cola_de_un_ancho_borra_las_dos_mitades()
    {
        var (emu, buf, _) = Nuevo(5, 2);

        W(emu, "a漢b\r\u001b[2C\u001b[P");

        Assert.Equal("a b", buf.LineText(0));
        Assert.All(
            Enumerable.Range(0, 5),
            x => Assert.Equal(CellFlags.None, buf.At(0, x).Flags & (CellFlags.Wide | CellFlags.WideTail)));
    }

    /// <summary>ECH que alcanza cualquiera de las dos mitades de un carácter ancho lo borra entero.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void ECH_sobre_medio_ancho_borra_el_caracter_entero(int columna)
    {
        var (emu, buf, _) = Nuevo(5, 2);

        W(emu, $"a漢b\r\u001b[{columna}C\u001b[X");

        Assert.Equal("a  b", buf.LineText(0));
    }
}

public class ReporteDeMouseTests
{
    /// <summary>Un touchpad junta fracciones hasta completar la muesca y deja el resto para después.</summary>
    [Fact]
    public void La_rueda_junta_fracciones_hasta_completar_una_muesca()
    {
        var rueda = new AcumuladorDeRueda();

        Assert.Equal([0, 0, 1, 2], new[] { 40, 40, 40, 250 }.Select(rueda.Sumar));
    }

    /// <summary>Girar al revés descarta lo que había quedado a medias.</summary>
    [Fact]
    public void Girar_al_reves_descarta_el_resto()
    {
        var rueda = new AcumuladorDeRueda();

        rueda.Sumar(100);

        Assert.Equal(0, rueda.Sumar(-60));
        Assert.Equal(-1, rueda.Sumar(-60));
    }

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
