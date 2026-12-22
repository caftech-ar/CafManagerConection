using CafManagerConection.App.ViewModels;
using CafManagerConection.App.Views;
using CafManagerConection.Domain.Connections;
using CafManagerConection.Domain.Settings;
using CafManagerConection.UseCases.Connections;

namespace CafManagerConection.App.Tests.Views;

/// <summary>Carpetas abiertas al filtrar el árbol, textos del árbol vacío y cambio de pestaña por teclado.</summary>
public sealed class MainWindowFiltrosTests
{
    private static readonly Guid Produccion = Guid.NewGuid();
    private static readonly Guid Laboratorio = Guid.NewGuid();
    private static readonly Guid Clientes = Guid.NewGuid();

    private static IReadOnlySet<Guid> Conjunto(params Guid[] ids) => new HashSet<Guid>(ids);

    [Theory]
    [InlineData("", FiltroDelArbol.Ninguno, false)]
    [InlineData("   ", FiltroDelArbol.Ninguno, false)]
    [InlineData(null, FiltroDelArbol.Ninguno, false)]
    [InlineData("web", FiltroDelArbol.Ninguno, true)]
    [InlineData("", FiltroDelArbol.Favoritas, true)]
    [InlineData("web", FiltroDelArbol.Rdp, true)]
    public void Hay_filtro_con_texto_o_con_filtro_rapido(string? texto, FiltroDelArbol filtro, bool esperado) =>
        Assert.Equal(esperado, MainWindow.HayFiltro(texto, filtro));

    [Fact]
    public void Sin_filtrar_valen_las_abiertas_que_hay_en_pantalla_y_no_se_guarda_nada()
    {
        var (abiertas, guardadas) = MainWindow.ResolverCarpetasAbiertas(
            null, Conjunto(Produccion, Laboratorio), filtrando: false);

        Assert.Equal(Conjunto(Produccion, Laboratorio), abiertas);
        Assert.Null(guardadas);
    }

    [Fact]
    public void Al_entrar_al_modo_filtrado_se_guardan_las_abiertas_del_arbol_completo()
    {
        var (abiertas, guardadas) = MainWindow.ResolverCarpetasAbiertas(
            null, Conjunto(Produccion, Laboratorio), filtrando: true);

        Assert.Equal(Conjunto(Produccion, Laboratorio), abiertas);
        Assert.Equal(Conjunto(Produccion, Laboratorio), guardadas);
    }

    [Fact]
    public void Mientras_dura_el_modo_filtrado_no_se_recalcula_con_el_arbol_podado()
    {
        var (abiertas, guardadas) = MainWindow.ResolverCarpetasAbiertas(
            Conjunto(Produccion, Laboratorio), Conjunto(Clientes), filtrando: true);

        Assert.Equal(Conjunto(Produccion, Laboratorio), abiertas);
        Assert.Equal(Conjunto(Produccion, Laboratorio), guardadas);
    }

    [Fact]
    public void Al_vaciar_el_buscador_vuelven_las_abiertas_de_antes_y_no_las_del_resultado()
    {
        var (abiertas, guardadas) = MainWindow.ResolverCarpetasAbiertas(
            Conjunto(Produccion, Laboratorio), Conjunto(Clientes), filtrando: false);

        Assert.Equal(Conjunto(Produccion, Laboratorio), abiertas);
        Assert.DoesNotContain(Clientes, abiertas);
        Assert.Null(guardadas);
    }

    [Fact]
    public void Una_busqueda_sin_resultados_no_hace_perder_lo_guardado()
    {
        var entrada = MainWindow.ResolverCarpetasAbiertas(
            null, Conjunto(Produccion, Laboratorio), filtrando: true);

        var conArbolVacio = MainWindow.ResolverCarpetasAbiertas(
            entrada.Guardadas, Conjunto(), filtrando: true);

        var salida = MainWindow.ResolverCarpetasAbiertas(
            conArbolVacio.Guardadas, Conjunto(), filtrando: false);

        Assert.Equal(Conjunto(Produccion, Laboratorio), salida.Abiertas);
        Assert.Null(salida.Guardadas);
    }

    [Fact]
    public void Un_filtro_rapido_que_se_prende_y_se_apaga_devuelve_el_estado_original()
    {
        var prendido = MainWindow.ResolverCarpetasAbiertas(
            null, Conjunto(Produccion), filtrando: true);

        var apagado = MainWindow.ResolverCarpetasAbiertas(
            prendido.Guardadas, Conjunto(Clientes), filtrando: false);

        Assert.Equal(Conjunto(Produccion), apagado.Abiertas);
    }

    private static NodoArbol CarpetaAbierta(Guid id, string nombre)
    {
        var nodo = NodoArbol.Carpeta(new Folder(id, nombre));
        nodo.Expandido = true;

        return nodo;
    }

    [Fact]
    public void El_primer_arranque_sin_estado_guardado_abre_las_de_primer_nivel()
    {
        var raices = new[]
        {
            CarpetaAbierta(Produccion, "Carpeta A"),
            CarpetaAbierta(Laboratorio, "Carpeta B"),
        };

        Assert.Equal(Conjunto(Produccion, Laboratorio), MainWindow.AbiertasAlArrancar(null, raices));
    }

    [Fact]
    public void El_primer_arranque_con_estado_guardado_abre_las_guardadas()
    {
        var raices = new[] { CarpetaAbierta(Produccion, "Carpeta A") };
        var guardado = new EstadoDelArbol([Laboratorio], null);

        Assert.Equal(Conjunto(Laboratorio), MainWindow.AbiertasAlArrancar(guardado, raices));
    }

    [Fact]
    public void Al_cerrar_sin_filtro_se_guardan_las_carpetas_expandidas_del_arbol_en_pantalla()
    {
        var abierta = CarpetaAbierta(Produccion, "Carpeta A");
        var cerrada = NodoArbol.Carpeta(new Folder(Laboratorio, "Carpeta B"));

        var guardadas = MainWindow.CarpetasAbiertasAlCerrar(null, [abierta, cerrada], _ => false);

        Assert.Equal(new[] { Produccion }, guardadas.ToArray());
    }

    [Fact]
    public void Al_cerrar_con_el_arbol_filtrado_se_guardan_las_del_arbol_completo()
    {
        var podado = CarpetaAbierta(Clientes, "Carpeta C");

        var guardadas = MainWindow.CarpetasAbiertasAlCerrar(
            Conjunto(Produccion, Laboratorio), [podado], _ => false);

        Assert.Equal(Conjunto(Produccion, Laboratorio), guardadas.ToHashSet());
        Assert.DoesNotContain(Clientes, guardadas);
    }

    [Fact]
    public void Al_cerrar_con_el_arbol_filtrado_no_se_guardan_los_identificadores_de_conexion()
    {
        var conexion = Guid.NewGuid();

        var guardadas = MainWindow.CarpetasAbiertasAlCerrar(
            Conjunto(Produccion, conexion), [], id => id == conexion);

        Assert.Equal(new[] { Produccion }, guardadas.ToArray());
    }

    [Theory]
    [InlineData(0, false, "", "Sin conexiones guardadas")]
    [InlineData(0, true, "", "Sin resultados")]
    [InlineData(0, false, "favoritas", "Ninguna con el filtro: favoritas")]
    [InlineData(0, true, "favoritas", "Sin resultados · favoritas")]
    [InlineData(1, false, "", "1 conexión")]
    [InlineData(1, true, "sólo SSH", "1 conexión · sólo SSH")]
    [InlineData(5, false, "", "5 conexiones")]
    [InlineData(5, true, "sólo RDP", "5 conexiones · sólo RDP")]
    public void El_contador_dice_el_motivo_cuando_no_hay_filas(
        int conexiones, bool buscando, string filtro, string esperado) =>
        Assert.Equal(esperado, MainWindow.TextoDelContador(conexiones, buscando, filtro));

    [Fact]
    public void El_panel_derecho_vacio_no_pide_elegir_un_servidor_si_no_hay_ninguno()
    {
        Assert.DoesNotContain("Elegí", MainWindow.TextoDelPanelVacio(hayConexiones: false), StringComparison.Ordinal);
        Assert.Contains("Nueva conexión", MainWindow.TextoDelPanelVacio(hayConexiones: false), StringComparison.Ordinal);
    }

    [Fact]
    public void El_panel_derecho_vacio_pide_elegir_un_servidor_si_hay_conexiones() =>
        Assert.Contains("Elegí un servidor", MainWindow.TextoDelPanelVacio(hayConexiones: true), StringComparison.Ordinal);

    [Theory]
    [InlineData(0, 3, 1, 1)]
    [InlineData(2, 3, 1, 0)]
    [InlineData(1, 3, -1, 0)]
    [InlineData(0, 3, -1, 2)]
    [InlineData(2, 3, -1, 1)]
    [InlineData(0, 2, 1, 1)]
    [InlineData(1, 2, 1, 0)]
    [InlineData(0, 0, 1, -1)]
    public void El_cambio_de_pestana_da_la_vuelta_en_los_extremos(
        int actual, int cantidad, int desplazamiento, int esperado) =>
        Assert.Equal(esperado, MainWindow.IndiceDePestanaVecina(actual, cantidad, desplazamiento));
}
