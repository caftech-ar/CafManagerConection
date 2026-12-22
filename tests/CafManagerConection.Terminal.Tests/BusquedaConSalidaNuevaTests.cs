using System.Text;
using CafManagerConection.Terminal;

namespace CafManagerConection.Terminal.Tests;

/// <summary>La búsqueda se rehace cuando llega salida: los resaltados y el contador siguen al texto y no se vuelve a recorrer lo que no cambió.</summary>
public sealed class BusquedaConSalidaNuevaTests
{
    private static (VtEmulator Emu, TerminalBuffer Buf) Nuevo(int columnas, int filas, int historial)
    {
        var buffer = new TerminalBuffer(columnas, filas, scrollbackLimit: historial);

        return (new VtEmulator(buffer), buffer);
    }

    private static void Escribir(VtEmulator emulador, string texto) =>
        emulador.Write(Encoding.UTF8.GetBytes(texto));

    private static string Firma(TerminalCoincidencia c) =>
        $"{c.NumeroDeLinea}:{(c.EsPantalla ? $"p{c.Fila}" : "h")}:{c.Columna}:{c.Longitud}"
        + string.Concat(c.Continuaciones.Select(k => $"+{Firma(k)}"));

    private static string[] Firmas(IReadOnlyList<TerminalCoincidencia> coincidencias) =>
        [.. coincidencias.Select(Firma)];

    private static void AfirmarQueActualizarDaLoMismoQueBuscar(
        TerminalBuffer buffer, string texto, IReadOnlyList<TerminalCoincidencia> previas, int archivadasAlBuscar)
    {
        var rehechas = BuscadorDeTerminal.Actualizar(buffer, texto, previas, archivadasAlBuscar);

        Assert.Equal(Firmas(BuscadorDeTerminal.Buscar(buffer, texto)), Firmas(rehechas));
    }

    [Fact]
    public void Las_coincidencias_llevan_el_numero_de_su_linea()
    {
        var (emulador, buffer) = Nuevo(80, 3, 100);
        Escribir(emulador, "uno error\r\ndos\r\ntres error\r\ncuatro\r\ncinco error\r\n");

        var numeros = BuscadorDeTerminal.Buscar(buffer, "error").Select(c => c.NumeroDeLinea).ToArray();

        Assert.Equal([0, 2, 4], numeros);
    }

    [Fact]
    public void Actualizar_da_lo_mismo_que_buscar_entero_cuando_llegan_lineas_nuevas()
    {
        var (emulador, buffer) = Nuevo(80, 3, 100);
        Escribir(emulador, "uno error\r\ndos\r\ntres error\r\ncuatro\r\n");

        var previas = BuscadorDeTerminal.Buscar(buffer, "error");
        var archivadas = buffer.LineasArchivadas;

        Escribir(emulador, "cinco error\r\nseis\r\nsiete error\r\nocho\r\n");

        AfirmarQueActualizarDaLoMismoQueBuscar(buffer, "error", previas, archivadas);
        Assert.Equal(4, BuscadorDeTerminal.Actualizar(buffer, "error", previas, archivadas).Count);
    }

    [Fact]
    public void Actualizar_no_vuelve_a_recorrer_las_lineas_anteriores_a_la_busqueda()
    {
        var (emulador, buffer) = Nuevo(80, 3, 100);
        Escribir(emulador, "a error\r\nb error\r\nc\r\nd\r\ne\r\n");

        var previas = BuscadorDeTerminal.Buscar(buffer, "error");
        var archivadas = buffer.LineasArchivadas;

        Array.Fill(buffer.Scrollback[0], TerminalCell.Empty);
        Escribir(emulador, "f\r\ng\r\n");

        Assert.Equal(2, BuscadorDeTerminal.Actualizar(buffer, "error", previas, archivadas).Count);
        Assert.Single(BuscadorDeTerminal.Buscar(buffer, "error"));
    }

    [Fact]
    public void Una_linea_ajustada_que_seguia_en_la_pantalla_se_rehace_entera()
    {
        var (emulador, buffer) = Nuevo(10, 3, 100);
        Escribir(emulador, "x\r\ny\r\nAAAAAAAAAABBBB\r\n\r\n");

        var previas = BuscadorDeTerminal.Buscar(buffer, "AB");
        var archivadas = buffer.LineasArchivadas;

        var union = Assert.Single(previas);
        Assert.False(union.EsPantalla);
        Assert.True(Assert.Single(union.Continuaciones).EsPantalla);

        Escribir(emulador, "otra AB\r\nzz\r\nzz\r\nzz\r\n");

        AfirmarQueActualizarDaLoMismoQueBuscar(buffer, "AB", previas, archivadas);
        Assert.Equal(2, BuscadorDeTerminal.Actualizar(buffer, "AB", previas, archivadas).Count);
    }

    [Fact]
    public void Las_filas_que_el_historial_descarta_dejan_de_contarse()
    {
        var (emulador, buffer) = Nuevo(80, 3, 5);
        Escribir(emulador, "k1 error\r\nk2 error\r\nk3 error\r\nk4 error\r\nk5 error\r\n");

        var previas = BuscadorDeTerminal.Buscar(buffer, "error");
        var archivadas = buffer.LineasArchivadas;

        Escribir(emulador, "k6 error\r\nk7 error\r\nk8 error\r\nk9 error\r\nk10 error\r\nk11 error\r\nk12 error\r\n");

        AfirmarQueActualizarDaLoMismoQueBuscar(buffer, "error", previas, archivadas);
    }

    [Fact]
    public void Borrar_el_historial_desde_el_servidor_descarta_sus_coincidencias()
    {
        var (emulador, buffer) = Nuevo(80, 3, 100);
        Escribir(emulador, "a error\r\nb error\r\nc error\r\nd error\r\ne error\r\n");

        var previas = BuscadorDeTerminal.Buscar(buffer, "error");
        var archivadas = buffer.LineasArchivadas;

        Escribir(emulador, "\u001b[3Jf error\r\ng\r\n");

        AfirmarQueActualizarDaLoMismoQueBuscar(buffer, "error", previas, archivadas);
    }

    [Fact]
    public void Si_el_contador_de_lineas_archivadas_retrocedio_se_busca_entero()
    {
        var (emulador, buffer) = Nuevo(80, 3, 100);
        Escribir(emulador, "a error\r\nb\r\nc error\r\nd\r\n");

        var previas = BuscadorDeTerminal.Buscar(buffer, "error");

        AfirmarQueActualizarDaLoMismoQueBuscar(buffer, "error", previas, buffer.LineasArchivadas + 5);
    }

    [Fact]
    public void Sin_texto_no_hay_coincidencias()
    {
        var (emulador, buffer) = Nuevo(80, 3, 100);
        Escribir(emulador, "a error\r\n");

        Assert.Empty(BuscadorDeTerminal.Actualizar(buffer, string.Empty, [], 0));
    }

    [Fact]
    public void El_navegador_conserva_la_actual_aunque_su_fila_haya_cambiado()
    {
        var navegador = new NavegadorDeBusqueda();
        var antes = TerminalCoincidencia.EnPantalla(4, 2, 3) with { NumeroDeLinea = 14 };
        var despues = TerminalCoincidencia.EnPantalla(1, 2, 3) with { NumeroDeLinea = 14 };
        var otra = TerminalCoincidencia.EnPantalla(0, 0, 3) with { NumeroDeLinea = 13 };

        navegador.Reemplazar([otra, antes], antes);
        Assert.Equal(2, navegador.Posicion);

        navegador.Reemplazar([otra, despues], antes);

        Assert.Equal(2, navegador.Posicion);
    }

    [Fact]
    public void El_navegador_vuelve_a_la_primera_si_la_actual_ya_no_esta()
    {
        var navegador = new NavegadorDeBusqueda();
        var desaparecida = TerminalCoincidencia.EnPantalla(4, 2, 3) with { NumeroDeLinea = 14 };
        var otra = TerminalCoincidencia.EnPantalla(0, 0, 3) with { NumeroDeLinea = 13 };

        navegador.Reemplazar([otra], desaparecida);
        Assert.Equal(1, navegador.Posicion);

        navegador.Reemplazar([], desaparecida);
        Assert.Equal(0, navegador.Posicion);
    }

    private static T EnSta<T>(Func<TerminalControl, T> accion)
    {
        T? resultado = default;
        Exception? fallo = null;

        var hilo = new Thread(() =>
        {
            try
            {
                using var terminal = new TerminalControl();
                terminal.ApplyTheme(dark: true, "Consolas", 10, scrollback: 200);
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

    private static void Escribir(TerminalControl terminal, string texto) =>
        terminal.Write(Encoding.UTF8.GetBytes(texto));

    [Fact]
    public void La_salida_nueva_no_rehace_la_busqueda_hasta_que_termina_la_demora()
    {
        var (antes, durante, pendiente, avisos) = EnSta(t =>
        {
            var avisos = 0;
            t.BusquedaActualizada += (_, _) => avisos++;

            Escribir(t, "error 1\r\n");
            t.Buscar("error");
            var antes = t.TotalCoincidencias;

            Escribir(t, "error 2\r\nerror 3\r\n");

            return (antes, t.TotalCoincidencias, t.BusquedaPendiente, avisos);
        });

        Assert.Equal(1, antes);
        Assert.Equal(1, durante);
        Assert.True(pendiente);
        Assert.Equal(0, avisos);
    }

    [Fact]
    public void Al_terminar_la_demora_el_contador_cuenta_la_salida_nueva_y_se_avisa()
    {
        var (total, pendiente, avisos) = EnSta(t =>
        {
            var avisos = 0;
            t.BusquedaActualizada += (_, _) => avisos++;

            Escribir(t, "error 1\r\n");
            t.Buscar("error");
            Escribir(t, "error 2\r\nerror 3\r\n");

            t.ActualizarBusquedaPendiente();

            return (t.TotalCoincidencias, t.BusquedaPendiente, avisos);
        });

        Assert.Equal(3, total);
        Assert.False(pendiente);
        Assert.Equal(1, avisos);
    }

    [Fact]
    public void Una_rafaga_de_trozos_se_rehace_una_sola_vez()
    {
        var (total, avisos) = EnSta(t =>
        {
            var avisos = 0;
            t.BusquedaActualizada += (_, _) => avisos++;

            Escribir(t, "error 0\r\n");
            t.Buscar("error");

            for (var i = 1; i <= 40; i++)
            {
                Escribir(t, $"error {i}\r\n");
            }

            var antesDeLaDemora = avisos;
            t.ActualizarBusquedaPendiente();

            Assert.Equal(0, antesDeLaDemora);

            return (t.TotalCoincidencias, avisos);
        });

        Assert.Equal(41, total);
        Assert.Equal(1, avisos);
    }

    [Fact]
    public void Una_fila_reescrita_que_ya_no_coincide_deja_de_contarse()
    {
        var (antes, despues) = EnSta(t =>
        {
            Escribir(t, "progreso error 10%");
            t.Buscar("error");
            var antes = t.TotalCoincidencias;

            Escribir(t, "\rprogreso listo 100%");
            t.ActualizarBusquedaPendiente();

            return (antes, t.TotalCoincidencias);
        });

        Assert.Equal(1, antes);
        Assert.Equal(0, despues);
    }

    [Fact]
    public void La_coincidencia_actual_sigue_al_texto_cuando_la_pantalla_se_desplaza()
    {
        var (antes, despues, total) = EnSta(t =>
        {
            Escribir(t, "marca 1\r\nrelleno\r\nmarca 2\r\n");
            t.Buscar("marca");
            t.BusquedaSiguiente();
            var antes = t.CoincidenciaActual;

            for (var i = 0; i < 30; i++)
            {
                Escribir(t, "relleno\r\n");
            }

            t.ActualizarBusquedaPendiente();

            return (antes, t.CoincidenciaActual, t.TotalCoincidencias);
        });

        Assert.Equal(2, antes);
        Assert.Equal(2, despues);
        Assert.Equal(2, total);
    }

    [Fact]
    public void Sin_texto_buscado_la_salida_no_programa_nada()
    {
        var pendiente = EnSta(t =>
        {
            Escribir(t, "error 1\r\n");

            return t.BusquedaPendiente;
        });

        Assert.False(pendiente);
    }

    [Fact]
    public void Si_se_limpia_la_busqueda_la_actualizacion_pendiente_no_avisa()
    {
        var avisos = EnSta(t =>
        {
            var avisos = 0;
            t.BusquedaActualizada += (_, _) => avisos++;

            Escribir(t, "error 1\r\n");
            t.Buscar("error");
            Escribir(t, "error 2\r\n");
            t.Buscar(string.Empty);

            t.ActualizarBusquedaPendiente();

            return avisos;
        });

        Assert.Equal(0, avisos);
    }
}
