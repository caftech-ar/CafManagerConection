using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace CafManagerConection.Domain.Tests;

// MainWindow no se puede instanciar en la suite. Lo que se vigila es lo que se olvida al tocarla:
// el teclado del buscador, el texto del árbol vacío, el reparto de la barra de estado y la
// aclaración de los atajos que sólo valen con el foco fuera del terminal.
public sealed partial class BuscadorYArbolDeLaVentanaTests
{
    private static readonly XNamespace Xaml = "http://schemas.microsoft.com/winfx/2006/xaml";

    private static string Vista(string archivo) =>
        File.ReadAllText(Path.Combine(
            Repositorio.Raiz(), "src", "CafManagerConection.App", "Views", archivo));

    private static readonly Lazy<XDocument> VentanaPrincipal = new(() => XDocument.Parse(Vista("MainWindow.xaml")));

    /// <summary>El elemento de la ventana principal con ese x:Name, siempre del mismo documento para poder comparar padres.</summary>
    /// <param name="nombre">El x:Name buscado.</param>
    /// <returns>El único elemento con ese nombre.</returns>
    private static XElement Elemento(string nombre) =>
        VentanaPrincipal.Value.Descendants()
            .Single(e => (string?)e.Attribute(Xaml + "Name") == nombre);

    private static string? Atributo(XElement elemento, string nombre) =>
        elemento.Attributes().FirstOrDefault(a => a.Name.LocalName == nombre)?.Value;

    [Fact]
    public void El_buscador_atiende_el_teclado_antes_que_el_campo()
    {
        var busqueda = Elemento("_busqueda");

        Assert.Equal("AlPresionarTeclaEnBusqueda", Atributo(busqueda, "PreviewKeyDown"));

        var codigo = Vista("MainWindow.Filtros.cs");

        Assert.Contains("case Key.Down:", codigo, StringComparison.Ordinal);
        Assert.Contains("case Key.Enter:", codigo, StringComparison.Ordinal);
        Assert.Contains("case Key.Escape:", codigo, StringComparison.Ordinal);
    }

    [Fact]
    public void Enter_abre_la_conexion_solo_cuando_el_filtro_dejo_una()
    {
        var codigo = Vista("MainWindow.Filtros.cs");

        Assert.Contains("conectables is [{ Conexion: { } unica }]", codigo, StringComparison.Ordinal);
        Assert.Contains("HayFiltro(_busqueda.Text, _filtroRapido)", codigo, StringComparison.Ordinal);
    }

    [Fact]
    public void La_pista_sigue_a_la_vista_con_el_foco_y_el_campo_ofrece_borrar_el_texto()
    {
        var busqueda = Elemento("_busqueda");
        var pista = Elemento("_pistaDelBuscador");
        var borrar = Elemento("_botonBorrarBusqueda");

        Assert.Null(Atributo(busqueda, "Tag"));
        Assert.Equal("Buscar servidor…", Atributo(pista, "Text"));
        Assert.Equal("False", Atributo(pista, "IsHitTestVisible"));
        Assert.Equal("AlBorrarBusqueda", Atributo(borrar, "Click"));
        Assert.Equal("False", Atributo(borrar, "Focusable"));
    }

    [Fact]
    public void El_mensaje_de_estado_y_los_indicadores_viven_en_columnas_distintas()
    {
        var estado = Elemento("_estado");

        var izquierda = Assert.IsType<XElement>(estado.Parent);
        var barra = Assert.IsType<XElement>(izquierda.Parent);

        Assert.Equal("DockPanel", izquierda.Name.LocalName);
        Assert.Equal("0", Atributo(izquierda, "Grid.Column"));

        var columnas = barra.Elements()
            .Single(e => e.Name.LocalName == "Grid.ColumnDefinitions")
            .Elements()
            .Select(c => Atributo(c, "Width"))
            .ToArray();

        Assert.Equal(new[] { "*", "Auto" }, columnas);

        var indicadores = Elemento("_sesionesAbiertas").Parent!;

        Assert.Equal("1", Atributo(indicadores, "Grid.Column"));
        Assert.Same(barra, indicadores.Parent);
    }

    [Fact]
    public void El_mensaje_de_estado_recorta_y_muestra_el_texto_completo_en_una_ayuda()
    {
        var estado = Elemento("_estado");

        Assert.Equal("CharacterEllipsis", Atributo(estado, "TextTrimming"));
        Assert.Equal("True", Atributo(estado, "AyudaDeTextoRecortado.Activa"));
    }

    [Fact]
    public void El_arbol_vacio_explica_el_motivo_y_ofrece_una_accion_sin_tapar_el_menu_contextual()
    {
        var vacio = Elemento("_arbolVacio");
        var arbol = Elemento("_arbol");

        Assert.Same(arbol.Parent, vacio.Parent);

        var texto = Elemento("_textoDelArbolVacio");
        var nueva = Elemento("_botonNuevaDesdeElVacio");
        var quitar = Elemento("_botonQuitarFiltros");

        Assert.Equal("Cargando…", Atributo(texto, "Text"));
        Assert.Equal("False", Atributo(texto, "IsHitTestVisible"));
        Assert.Equal("Nueva conexión", Atributo(nueva, "Content"));
        Assert.Equal("Quitar filtros", Atributo(quitar, "Content"));
        Assert.Equal("Collapsed", Atributo(nueva, "Visibility"));
        Assert.Equal("Collapsed", Atributo(quitar, "Visibility"));
        Assert.Equal("AlQuitarFiltros", Atributo(quitar, "Click"));
    }

    [Fact]
    public void El_panel_derecho_vacio_no_pide_elegir_un_servidor_mientras_carga()
    {
        var vacio = Elemento("_vacio");

        Assert.DoesNotContain("Elegí", Atributo(vacio, "Text"), StringComparison.Ordinal);
    }

    [Fact]
    public void Quitar_los_filtros_limpia_el_buscador_y_refresca_una_sola_vez()
    {
        var codigo = Vista("MainWindow.Filtros.cs");
        var metodo = codigo[codigo.IndexOf("private void AlQuitarFiltros(", StringComparison.Ordinal)..];
        metodo = metodo[..metodo.IndexOf("/// <summary>Borra el texto", StringComparison.Ordinal)];

        Assert.Contains("_busqueda.Clear();", metodo, StringComparison.Ordinal);
        Assert.Contains("_esperaBusqueda?.Stop();", metodo, StringComparison.Ordinal);
        Assert.Single(Regex.Matches(metodo, @"RefrescarArbolAsync\("));
        Assert.True(
            metodo.IndexOf("_busqueda.Clear();", StringComparison.Ordinal)
            < metodo.IndexOf("_esperaBusqueda?.Stop();", StringComparison.Ordinal));
    }

    [Fact]
    public void El_arbol_deja_de_usar_que_este_vacio_como_senal_de_primera_carga()
    {
        var codigo = Vista("MainWindow.xaml.cs");

        Assert.DoesNotContain("primeraCarga = _raiz.Count == 0", codigo, StringComparison.Ordinal);
        Assert.Contains("var primeraCarga = !_arbolCargado;", codigo, StringComparison.Ordinal);
    }

    [Fact]
    public void El_estado_que_se_guarda_al_cerrar_sale_del_arbol_completo_cuando_se_esta_filtrando()
    {
        var codigo = Vista("MainWindow.xaml.cs");

        Assert.Contains(
            "CarpetasAbiertasAlCerrar(_abiertasDelArbolCompleto, _raiz, _resumenes.ContainsKey)",
            codigo,
            StringComparison.Ordinal);
    }

    [Fact]
    public void Ctrl_Shift_Tab_retrocede_con_el_foco_fuera_del_terminal_y_el_terminal_avisa_a_la_ventana()
    {
        var ventana = Vista("MainWindow.xaml.cs");
        var sesion = Vista("SessionView.xaml.cs");

        Assert.Contains(
            "CambiarDePestana(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? -1 : 1);",
            ventana,
            StringComparison.Ordinal);

        Assert.Contains(
            "vista.PidioCambiarDePestana += (_, desplazamiento) => CambiarDePestana(desplazamiento);",
            ventana,
            StringComparison.Ordinal);

        Assert.Contains("_terminal.PidioCambiarDePestana +=", sesion, StringComparison.Ordinal);
    }

    [Fact]
    public void Todo_tooltip_con_Ctrl_W_o_Ctrl_N_aclara_que_vale_con_el_foco_fuera_de_la_sesion()
    {
        var textos = new[] { "MainWindow.xaml", "MainWindow.xaml.cs", "MainWindow.Herramientas.cs" }
            .SelectMany(archivo => AyudasConAtajo().Matches(Vista(archivo)).Select(m => m.Value))
            .ToList();

        Assert.True(textos.Count >= 3, $"Se esperaban al menos 3 ayudas con Ctrl+W o Ctrl+N y hay {textos.Count}.");

        foreach (var texto in textos)
        {
            Assert.Contains("con el foco fuera de la sesión", texto, StringComparison.Ordinal);
        }
    }

    [GeneratedRegex("ToolTip\\s*=\\s*\"[^\"]*Ctrl\\+[WN][^\"]*\"")]
    private static partial Regex AyudasConAtajo();
}
