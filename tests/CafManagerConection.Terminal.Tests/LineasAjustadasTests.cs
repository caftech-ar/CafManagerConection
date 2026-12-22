using System.Text;
using CafManagerConection.Terminal;

namespace CafManagerConection.Terminal.Tests;

/// <summary>Las filas que continúan por el ajuste automático se tratan como una sola línea al marcar, archivar, buscar, copiar y seleccionar.</summary>
public sealed class LineasAjustadasTests
{
    private static (VtEmulator Emu, TerminalBuffer Buf) Nuevo(int columnas = 10, int filas = 3)
    {
        var buffer = new TerminalBuffer(columnas, filas, scrollbackLimit: 50);
        return (new VtEmulator(buffer), buffer);
    }

    private static void Escribir(VtEmulator emu, string texto) =>
        emu.Write(Encoding.UTF8.GetBytes(texto));

    private static void Escribir(TerminalControl terminal, string texto) =>
        terminal.Write(Encoding.UTF8.GetBytes(texto));

    private static T EnSta<T>(Func<TerminalControl, T> accion)
    {
        T? resultado = default;
        Exception? fallo = null;

        var hilo = new Thread(() =>
        {
            try
            {
                using var terminal = new TerminalControl();
                terminal.ApplyTheme(dark: true, "Consolas", 10, scrollback: 100);
                terminal.Size = new System.Drawing.Size(400, 100);

                resultado = accion(terminal);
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

        return resultado!;
    }

    private static string Repetido(string unidad, int largo)
    {
        var sb = new StringBuilder();

        while (sb.Length < largo)
        {
            sb.Append(unidad);
        }

        return sb.ToString(0, largo);
    }

    [Fact]
    public void El_avance_automatico_marca_la_fila_que_continua()
    {
        var (emu, buf) = Nuevo();
        Escribir(emu, "AAAAAAAAAABBBB");

        Assert.Equal(9, TerminalBuffer.ColumnaDeContinuacion(buf.FilaDePantalla(0)));
        Assert.Equal(-1, TerminalBuffer.ColumnaDeContinuacion(buf.FilaDePantalla(1)));
    }

    [Fact]
    public void Un_salto_explicito_no_marca_la_fila()
    {
        var (emu, buf) = Nuevo();
        Escribir(emu, "AAAAAAAAAA\r\nBBBB");

        Assert.Equal(-1, TerminalBuffer.ColumnaDeContinuacion(buf.FilaDePantalla(0)));
    }

    [Fact]
    public void Una_fila_que_llena_el_ancho_sin_seguir_escribiendo_no_se_marca()
    {
        var (emu, buf) = Nuevo();
        Escribir(emu, "AAAAAAAAAA");

        Assert.Equal(-1, TerminalBuffer.ColumnaDeContinuacion(buf.FilaDePantalla(0)));
    }

    [Fact]
    public void Escribir_de_a_un_caracter_tambien_marca_la_fila()
    {
        var buffer = new TerminalBuffer(10, 3);

        for (var i = 0; i < 11; i++)
        {
            buffer.Write('é', TerminalCell.DefaultColor, TerminalCell.DefaultColor, CellFlags.None);
        }

        Assert.Equal(9, TerminalBuffer.ColumnaDeContinuacion(buffer.FilaDePantalla(0)));
        Assert.Equal(-1, TerminalBuffer.ColumnaDeContinuacion(buffer.FilaDePantalla(1)));
    }

    [Fact]
    public void Borrar_la_fila_quita_la_marca()
    {
        var (emu, buf) = Nuevo();
        Escribir(emu, "AAAAAAAAAABBBB");

        buf.ClearLine(0);

        Assert.Equal(-1, TerminalBuffer.ColumnaDeContinuacion(buf.FilaDePantalla(0)));
    }

    [Fact]
    public void Un_ancho_que_no_entra_deja_un_hueco_marcado_que_no_se_copia()
    {
        var (emu, buf) = Nuevo();
        Escribir(emu, "abcdefghi漢");

        Assert.True(buf.At(0, 9).EsHuecoDeSalto);

        var linea = new StringBuilder();

        Assert.False(TerminalBuffer.AgregarFilaALinea(linea, buf.FilaDePantalla(0)));
        Assert.True(TerminalBuffer.AgregarFilaALinea(linea, buf.FilaDePantalla(1)));
        Assert.Equal("abcdefghi漢", linea.ToString().TrimEnd());
    }

    [Fact]
    public void Borrar_caracteres_en_una_fila_marcada_conserva_la_marca()
    {
        var (emu, buf) = Nuevo();
        Escribir(emu, "AAAAAAAAAABBBB");
        buf.CursorX = 2;
        buf.CursorY = 0;

        buf.DeleteChars(3);

        Assert.True(TerminalBuffer.ColumnaDeContinuacion(buf.FilaDePantalla(0)) >= 0);
    }

    [Fact]
    public void Insertar_caracteres_en_una_fila_marcada_conserva_la_marca()
    {
        var (emu, buf) = Nuevo();
        Escribir(emu, "AAAAAAAAAABBBB");
        buf.CursorX = 2;
        buf.CursorY = 0;

        buf.InsertChars(3);

        Assert.Equal(9, TerminalBuffer.ColumnaDeContinuacion(buf.FilaDePantalla(0)));
    }

    [Fact]
    public void La_marca_viaja_con_la_fila_al_historial()
    {
        var (emu, buf) = Nuevo();
        Escribir(emu, "AAAAAAAAAABBBB\r\n\r\n\r\n");

        Assert.Equal(9, TerminalBuffer.ColumnaDeContinuacion(buf.Scrollback[0]));
    }

    [Fact]
    public void La_linea_ajustada_se_avisa_una_sola_vez_y_entera()
    {
        var (emu, buf) = Nuevo();
        var avisadas = new List<string>();
        buf.LineaArchivada += (_, linea) => avisadas.Add(linea.TrimEnd());

        Escribir(emu, "AAAAAAAAAABBBB\r\nfin\r\n\r\n\r\n\r\n\r\n");

        Assert.Contains("AAAAAAAAAABBBB", avisadas);
        Assert.DoesNotContain("AAAAAAAAAA", avisadas);
        Assert.DoesNotContain("BBBB", avisadas);
        Assert.Equal(avisadas.IndexOf("AAAAAAAAAABBBB") + 1, avisadas.IndexOf("fin"));
    }

    [Fact]
    public void Una_linea_a_caballo_entre_historial_y_pantalla_espera_a_su_ultima_fila()
    {
        var (emu, buf) = Nuevo();
        var avisadas = new List<string>();
        buf.LineaArchivada += (_, linea) => avisadas.Add(linea.TrimEnd());

        Escribir(emu, "x\r\ny\r\nAAAAAAAAAABBBB\r\n\r\n");

        Assert.Equal(["x", "y"], avisadas);
        Assert.Equal("AAAAAAAAAA", buf.TextoPendienteDelHistorial());

        Escribir(emu, "\r\n");

        Assert.Equal(["x", "y", "AAAAAAAAAABBBB"], avisadas);
        Assert.Equal(string.Empty, buf.TextoPendienteDelHistorial());
    }

    [Fact]
    public void Un_texto_cortado_por_el_ajuste_se_encuentra_con_sus_dos_partes()
    {
        var (emu, buf) = Nuevo();
        Escribir(emu, "xxxxxxabcdefgh");

        var coincidencia = Assert.Single(BuscadorDeTerminal.Buscar(buf, "abcdefg"));

        Assert.Equal((0, 6, 4), (coincidencia.Fila, coincidencia.Columna, coincidencia.Longitud));

        var continuacion = Assert.Single(coincidencia.Continuaciones);

        Assert.Equal((1, 0, 3), (continuacion.Fila, continuacion.Columna, continuacion.Longitud));
    }

    [Fact]
    public void Un_salto_explicito_en_el_ancho_exacto_no_une_las_filas_al_buscar()
    {
        var (emu, buf) = Nuevo();
        Escribir(emu, "xxxxxxxxxA\r\nBxxx");

        Assert.Empty(BuscadorDeTerminal.Buscar(buf, "AB"));
    }

    [Fact]
    public void Una_coincidencia_entre_historial_y_pantalla_es_una_sola()
    {
        var (emu, buf) = Nuevo();
        Escribir(emu, "x\r\ny\r\nAAAAAAAAAABBBB\r\n\r\n");

        var coincidencia = Assert.Single(BuscadorDeTerminal.Buscar(buf, "AB"));

        Assert.False(coincidencia.EsPantalla);
        Assert.Same(buf.Scrollback[^1], coincidencia.LineaHistorial);
        Assert.Equal((9, 1), (coincidencia.Columna, coincidencia.Longitud));

        var continuacion = Assert.Single(coincidencia.Continuaciones);

        Assert.True(continuacion.EsPantalla);
        Assert.Equal((0, 0, 1), (continuacion.Fila, continuacion.Columna, continuacion.Longitud));
    }

    [Fact]
    public void Una_coincidencia_se_reconoce_aunque_cambien_sus_continuaciones()
    {
        var sola = TerminalCoincidencia.EnPantalla(0, 6, 4);
        var unida = sola with { Continuaciones = [TerminalCoincidencia.EnPantalla(1, 0, 3)] };

        Assert.Equal(sola, unida);
        Assert.Equal(sola.GetHashCode(), unida.GetHashCode());
        Assert.Empty(sola.Continuaciones);
    }

    [Fact]
    public void Copiar_una_linea_ajustada_no_deja_salto_en_medio()
    {
        var (copiado, esperado) = EnSta(t =>
        {
            var texto = Repetido("abcdefghij", t.Columns + 30);
            Escribir(t, texto);
            t.SelectAll();

            return (t.SelectedText, texto);
        });

        Assert.Equal(esperado, copiado);
    }

    [Fact]
    public void Un_salto_explicito_en_el_ancho_exacto_si_deja_salto_al_copiar()
    {
        var (copiado, esperado) = EnSta(t =>
        {
            var primera = Repetido("abcdefghij", t.Columns);
            Escribir(t, primera + "\r\nsegunda");
            t.SelectAll();

            return (t.SelectedText, primera + Environment.NewLine + "segunda");
        });

        Assert.Equal(esperado, copiado);
    }

    [Fact]
    public void Triple_clic_toma_la_linea_entera_desde_cualquiera_de_sus_filas()
    {
        var (desdeArriba, desdeAbajo, esperado) = EnSta(t =>
        {
            var texto = Repetido("abcdefghij", t.Columns + 10);
            Escribir(t, texto);

            t.SeleccionarLinea(new System.Drawing.Point(3, 0));
            var arriba = t.SelectedText;

            t.SeleccionarLinea(new System.Drawing.Point(3, 1));

            return (arriba, t.SelectedText, texto);
        });

        Assert.Equal(esperado, desdeArriba);
        Assert.Equal(esperado, desdeAbajo);
    }

    [Fact]
    public void Doble_clic_en_una_palabra_cortada_por_el_borde_la_toma_entera()
    {
        var (desdeArriba, desdeAbajo) = EnSta(t =>
        {
            Escribir(t, new string(' ', t.Columns - 3) + "abcdef fin");

            t.SeleccionarPalabra(new System.Drawing.Point(t.Columns - 2, 0));
            var arriba = t.SelectedText;

            t.SeleccionarPalabra(new System.Drawing.Point(1, 1));

            return (arriba, t.SelectedText);
        });

        Assert.Equal("abcdef", desdeArriba);
        Assert.Equal("abcdef", desdeAbajo);
    }

    [Fact]
    public void Doble_clic_en_otra_palabra_de_la_fila_siguiente_no_se_estira_hacia_atras()
    {
        var seleccion = EnSta(t =>
        {
            Escribir(t, new string(' ', t.Columns - 3) + "abcdef fin");
            t.SeleccionarPalabra(new System.Drawing.Point(5, 1));

            return t.SelectedText;
        });

        Assert.Equal("fin", seleccion);
    }

    [Fact]
    public void Doble_clic_sobre_un_separador_no_cruza_el_borde()
    {
        var seleccion = EnSta(t =>
        {
            Escribir(t, "abc" + new string(' ', t.Columns - 3) + "def");
            t.SeleccionarPalabra(new System.Drawing.Point(t.Columns - 1, 0));

            return t.SelectedText;
        });

        Assert.Equal(string.Empty, seleccion);
    }

    [Fact]
    public void Las_lineas_de_pantalla_y_el_texto_completo_unen_las_filas_a_caballo_del_historial()
    {
        var (primera, completo, esperado, lineaCortada) = EnSta(t =>
        {
            var texto = Repetido("A", t.Columns) + "BBBBB";
            Escribir(t, texto);

            for (var i = 0; i < t.Rows - 1; i++)
            {
                Escribir(t, "\r\n");
            }

            return (t.LineasEnPantalla.First(), t.TextoCompleto, texto, Repetido("A", t.Columns) + Environment.NewLine);
        });

        Assert.Equal(esperado, primera);
        Assert.StartsWith(esperado + Environment.NewLine, completo, StringComparison.Ordinal);
        Assert.DoesNotContain(lineaCortada, completo, StringComparison.Ordinal);
    }
}
