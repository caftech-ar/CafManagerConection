using System.Text.RegularExpressions;

namespace CafManagerConection.Domain.Tests;

// Las vistas WPF no se pueden instanciar en la suite. Lo que se vigila es lo que se olvida al
// tocarlas: un blanco fijo sobre un color de la paleta, un pincel copiado una sola vez o un aviso
// que se reutiliza sin ocultar el progreso.
public sealed class TemaYContrasteDeLaVentanaTests
{
    private static string Leer(params string[] ruta) =>
        File.ReadAllText(Path.Combine([Repositorio.Raiz(), "src", "CafManagerConection.App", .. ruta]))
            .Replace("\r\n", "\n", StringComparison.Ordinal);

    private static string Cuerpo(string codigo, string firma)
    {
        var inicio = codigo.IndexOf(firma, StringComparison.Ordinal);

        Assert.True(inicio >= 0, $"No se encontró «{firma}».");

        var fin = codigo.IndexOf("\n    }\n", inicio, StringComparison.Ordinal);

        return codigo[inicio..(fin < 0 ? codigo.Length : fin)];
    }

    [Theory]
    [InlineData("Views", "MainWindow.xaml", "TextoDeEtiqueta")]
    [InlineData("Views", "EtiquetasWindow.xaml", "TextoDeEtiqueta")]
    [InlineData("Views", "ContenedorWindow.xaml", "TextoSobreFondo")]
    public void La_sigla_y_la_insignia_eligen_su_texto_por_contraste_y_no_llevan_blanco_fijo(
        string carpeta, string archivo, string convertidor)
    {
        var xaml = Leer(carpeta, archivo);

        Assert.DoesNotContain("Foreground=\"White\"", xaml, StringComparison.Ordinal);
        Assert.Contains($"Converter={{StaticResource {convertidor}}}", xaml, StringComparison.Ordinal);
    }

    [Fact]
    public void La_insignia_de_salud_toma_su_fondo_de_la_paleta_y_no_un_texto_blanco()
    {
        var codigo = Leer("Views", "ContenedorWindow.xaml.cs");

        Assert.DoesNotContain("Brushes.White", codigo, StringComparison.Ordinal);
        Assert.Contains(
            "_marcaSalud.SetResourceReference(Border.BackgroundProperty, ColorDeGravedad(d.Gravedad));",
            codigo,
            StringComparison.Ordinal);
    }

    [Fact]
    public void El_convertidor_de_texto_sobre_fondo_esta_registrado_en_la_aplicacion()
    {
        Assert.Contains(
            "<temas:TextoSobreFondo x:Key=\"TextoSobreFondo\" />",
            Leer("App.xaml"),
            StringComparison.Ordinal);
    }

    [Fact]
    public void Las_pildoras_de_filtro_pintan_el_texto_y_el_icono_con_el_color_de_la_pildora()
    {
        var estilos = Leer("Themes", "Estilos.xaml");

        var inicio = estilos.IndexOf("<Style x:Key=\"ChipDeFiltro\"", StringComparison.Ordinal);
        var chip = estilos[inicio..estilos.IndexOf("</Style>", inicio, StringComparison.Ordinal)];

        Assert.Contains("BasedOn=\"{StaticResource TextoDeBoton}\"", chip, StringComparison.Ordinal);

        var icono = estilos[estilos.IndexOf("<Style x:Key=\"IconoDeChip\"", StringComparison.Ordinal)..];
        icono = icono[..icono.IndexOf("</Style>", StringComparison.Ordinal)];

        Assert.Contains("AncestorType=ToggleButton", icono, StringComparison.Ordinal);
        Assert.Contains("{DynamicResource PrimarioTexto}", icono, StringComparison.Ordinal);

        var principal = Leer("Views", "MainWindow.xaml");

        Assert.Equal(3, Regex.Matches(principal, @"Style=""\{StaticResource IconoDeChip\}""").Count);
        Assert.Equal(3, Regex.Matches(principal, @"Style=""\{StaticResource TextoDeBoton\}""").Count);
    }

    [Fact]
    public void Aplicar_un_tema_avisa_cuando_ya_cambiaron_los_recursos()
    {
        var temas = Leer("Services", "Temas.cs");

        Assert.Contains("public static event Action? TemaAplicado;", temas, StringComparison.Ordinal);

        var aplicar = Cuerpo(temas, "public static void Aplicar(AppTheme tema)");

        Assert.True(
            aplicar.IndexOf("TemaAplicado?.Invoke();", StringComparison.Ordinal)
            > aplicar.IndexOf("AplicarBarraDeTitulo(ventana);", StringComparison.Ordinal));
    }

    [Fact]
    public void La_ventana_principal_repinta_arbol_logo_y_boton_con_cualquier_cambio_de_tema_y_deja_de_escuchar_al_cerrarse()
    {
        var codigo = Leer("Views", "MainWindow.xaml.cs");

        Assert.Contains("Temas.TemaAplicado += AlAplicarElTema;", codigo, StringComparison.Ordinal);
        Assert.Contains("Temas.TemaAplicado -= AlAplicarElTema;", codigo, StringComparison.Ordinal);

        var manejador = Cuerpo(codigo, "private void AlAplicarElTema()");

        Assert.Contains("RepintarIconos();", manejador, StringComparison.Ordinal);
        Assert.Contains("AjustarLogoAlTema();", manejador, StringComparison.Ordinal);
        Assert.Contains("_botonTema.Content = Temas.Glifo(Temas.Actual);", manejador, StringComparison.Ordinal);
    }

    [Fact]
    public void El_punto_de_estado_de_la_pestana_sigue_al_tema_porque_es_una_referencia_a_la_paleta()
    {
        var cabecera = Cuerpo(Leer("Views", "MainWindow.xaml.cs"), "private object CabeceraDePestana(");

        Assert.Contains("Shape.FillProperty, Themes.ColorDeEstado.ClaveDelPincel(estado)", cabecera, StringComparison.Ordinal);
        Assert.DoesNotContain("new Themes.ColorDeEstado()", cabecera, StringComparison.Ordinal);
    }

    [Fact]
    public void Los_iconos_de_la_barra_de_paneles_siguen_al_tema_porque_son_una_referencia_a_la_paleta()
    {
        var registrar = Cuerpo(Leer("Views", "SessionView.Paneles.cs"), "private void Registrar(");

        Assert.Contains(
            "dibujo.SetResourceReference(IconoVectorial.PincelProperty, \"TextoTenue\");",
            registrar,
            StringComparison.Ordinal);

        Assert.DoesNotContain("FindResource(\"TextoTenue\")", registrar, StringComparison.Ordinal);
    }

    [Fact]
    public void El_grafico_del_panel_de_estado_recalcula_sus_colores_mientras_esta_en_pantalla()
    {
        var codigo = Leer("Panels", "StatusPanel.xaml.cs");

        Assert.Contains("Loaded += AlEnlazarElTema;", codigo, StringComparison.Ordinal);
        Assert.Contains("Unloaded += AlSoltarElTema;", codigo, StringComparison.Ordinal);
        Assert.Contains("Services.Temas.TemaAplicado += AplicarColoresDelGrafico;", codigo, StringComparison.Ordinal);
        Assert.Contains("Services.Temas.TemaAplicado -= AplicarColoresDelGrafico;", codigo, StringComparison.Ordinal);

        var armado = Cuerpo(codigo, "private void ArmarGrafico()");

        Assert.DoesNotContain("ColorDeRecurso(", armado, StringComparison.Ordinal);
        Assert.Contains("AplicarColoresDelGrafico();", armado, StringComparison.Ordinal);
    }

    [Fact]
    public void Preferencias_ajusta_el_logo_de_acerca_de_al_cambiar_el_tema()
    {
        var cambio = Cuerpo(Leer("Views", "PreferenciasWindow.xaml.cs"), "private async void AlCambiarTema(");

        Assert.Contains("AjustarLogoDeAcercaDe();", cambio, StringComparison.Ordinal);
    }

    [Fact]
    public void La_franja_de_metricas_dibuja_critico_y_advertencia_con_los_colores_de_la_consola()
    {
        var escribir = Cuerpo(Leer("Views", "SessionView.Franja.cs"), "private void Escribir(");

        Assert.Contains("NivelDeMedida.Critico => \"ConsolaError\"", escribir, StringComparison.Ordinal);
        Assert.Contains("NivelDeMedida.Advertencia => \"ConsolaAdvertencia\"", escribir, StringComparison.Ordinal);
        Assert.DoesNotContain("\"EstadoError\"", escribir, StringComparison.Ordinal);
        Assert.DoesNotContain("\"MedidaAdvertencia\"", escribir, StringComparison.Ordinal);
    }

    [Fact]
    public void El_aviso_de_conexion_muestra_un_progreso_de_160_solo_mientras_la_sesion_conecta()
    {
        var xaml = Leer("Views", "SessionView.xaml");
        var progreso = Regex.Match(xaml, "<ProgressBar x:Name=\"_progreso\"[^>]*>", RegexOptions.Singleline).Value;

        Assert.Contains("Width=\"160\"", progreso, StringComparison.Ordinal);
        Assert.Contains("Visibility=\"Collapsed\"", progreso, StringComparison.Ordinal);
        Assert.True(
            xaml.IndexOf("x:Name=\"_progreso\"", StringComparison.Ordinal)
            > xaml.IndexOf("x:Name=\"_mensaje\"", StringComparison.Ordinal));

        var codigo = Leer("Views", "SessionView.xaml.cs");

        Assert.Contains(
            "MostrarElProgreso(estado == SessionState.Connecting);",
            Cuerpo(codigo, "private void CambiarEstado("),
            StringComparison.Ordinal);

        Assert.Contains("MostrarElProgreso(false);", Cuerpo(codigo, "private void MostrarError("), StringComparison.Ordinal);
    }
}
