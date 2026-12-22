using System.Xml.Linq;

namespace CafManagerConection.Domain.Tests;

// MainWindow y PaletaDeComandosWindow no se pueden instanciar en la suite. Lo que se vigila es lo
// que se olvida al tocarlas: un ScrollViewer de pestañas sin el nombre que busca el manejador de la
// rueda, una pestaña nueva que no se trae a la vista o una confirmación de cierre que se salta.
public sealed class VentanaPrincipalTests
{
    private static readonly XNamespace Xaml = "http://schemas.microsoft.com/winfx/2006/xaml";

    private static string Vista(string archivo) =>
        File.ReadAllText(Path.Combine(
            Repositorio.Raiz(), "src", "CafManagerConection.App", "Views", archivo));

    private static IEnumerable<XElement> ScrollViewersDe(string clave)
    {
        var documento = XDocument.Parse(Vista("MainWindow.xaml"));

        var plantilla = documento.Descendants()
            .Single(e => e.Name.LocalName == "ControlTemplate"
                         && (string?)e.Attribute(Xaml + "Key") == clave);

        return plantilla.Descendants().Where(e => e.Name.LocalName == "ScrollViewer");
    }

    [Theory]
    [InlineData("PlantillaPestanasLineal")]
    [InlineData("PlantillaPestanasDesplegable")]
    public void El_ScrollViewer_de_la_tira_se_llama_como_lo_busca_el_manejador_de_la_rueda(string clave)
    {
        var carril = Assert.Single(ScrollViewersDe(clave));

        Assert.Equal("_carril", (string?)carril.Attribute(Xaml + "Name"));
        Assert.Contains("sv.Name == \"_carril\"", Vista("MainWindow.xaml.cs"), StringComparison.Ordinal);
    }

    [Fact]
    public void La_pestana_activa_se_trae_a_la_vista_al_cambiar_la_seleccion_y_al_cambiar_el_modo()
    {
        var codigo = Vista("MainWindow.xaml.cs");

        Assert.Contains("_sesiones.SelectionChanged += AlTraerLaActivaALaVista;", codigo, StringComparison.Ordinal);
        Assert.Contains("DispatcherPriority.Loaded, new Action(pestana.BringIntoView)", codigo, StringComparison.Ordinal);

        var modo = codigo[codigo.IndexOf("_sesiones.Template = ", StringComparison.Ordinal)..];

        Assert.Contains("TraerALaVista(activa)", modo[..Math.Min(modo.Length, 300)], StringComparison.Ordinal);
    }

    [Fact]
    public void La_pestana_activa_lleva_una_linea_inferior_de_2_px_en_el_color_primario()
    {
        var estilos = File.ReadAllText(Path.Combine(
            Repositorio.Raiz(), "src", "CafManagerConection.App", "Themes", "Estilos.xaml"));

        var plantilla = estilos[estilos.IndexOf("<ControlTemplate TargetType=\"TabItem\">", StringComparison.Ordinal)..];
        plantilla = plantilla[..plantilla.IndexOf("</ControlTemplate>", StringComparison.Ordinal)];

        Assert.Contains("BorderThickness=\"0,0,0,2\"", plantilla, StringComparison.Ordinal);
        Assert.Contains("Property=\"BorderBrush\"", plantilla, StringComparison.Ordinal);
        Assert.Contains("{DynamicResource Primario}", plantilla, StringComparison.Ordinal);
    }

    [Fact]
    public void Cerrar_una_pestana_por_pedido_del_usuario_pasa_por_la_pregunta()
    {
        var codigo = Vista("MainWindow.xaml.cs");

        Assert.Contains("PedirCierreDePestana(pestana);", codigo, StringComparison.Ordinal);
        Assert.Contains("Agregar(\"Cerrar\", () => PedirCierreDePestana(pestana));", codigo, StringComparison.Ordinal);
        Assert.DoesNotContain("Agregar(\"Cerrar\", () => CerrarPestana(pestana));", codigo, StringComparison.Ordinal);

        var actual = codigo[codigo.IndexOf("private void CerrarPestanaActual()", StringComparison.Ordinal)..];

        Assert.Contains("PedirCierreDePestana(pestana)", actual[..Math.Min(actual.Length, 300)], StringComparison.Ordinal);
    }

    [Fact]
    public void El_menu_de_la_pestana_ofrece_reconectar_solo_a_una_sesion()
    {
        var codigo = Vista("MainWindow.xaml.cs");

        var menu = codigo[codigo.IndexOf("private ContextMenu MenuDePestana(", StringComparison.Ordinal)..];
        menu = menu[..menu.IndexOf("return menu;", StringComparison.Ordinal)];

        var condicion = menu.IndexOf("pestana.Content is SessionView vista", StringComparison.Ordinal);
        var reconectar = menu.IndexOf("Agregar(\"Reconectar\", () => ReconectarPestana(pestana, vista))", StringComparison.Ordinal);

        Assert.True(condicion >= 0 && reconectar > condicion);
    }

    [Fact]
    public void Los_botones_de_cierre_de_pestana_se_llaman_por_su_accion_y_no_por_el_glifo()
    {
        Assert.Contains("SetName(cerrar, \"Cerrar sesión\")", Vista("MainWindow.xaml.cs"), StringComparison.Ordinal);
        Assert.Contains("SetName(cerrar, \"Cerrar pestaña\")", Vista("MainWindow.Herramientas.cs"), StringComparison.Ordinal);
    }

    [Fact]
    public void La_paleta_de_comandos_no_pierde_lo_editado_sin_preguntar()
    {
        var codigo = Vista("PaletaDeComandosWindow.xaml.cs");

        Assert.Contains("Closing += AlCerrar;", codigo, StringComparison.Ordinal);

        var cierre = codigo[codigo.IndexOf("private void AlCerrar(", StringComparison.Ordinal)..];
        cierre = cierre[..cierre.IndexOf("e.Cancel = true;", StringComparison.Ordinal)];

        Assert.Contains("ConfirmarDescarte()", cierre, StringComparison.Ordinal);

        var refresco = codigo[codigo.IndexOf("private void Refrescar(", StringComparison.Ordinal)..];
        refresco = refresco[..refresco.IndexOf("private void MostrarListaVacia(", StringComparison.Ordinal)];

        Assert.DoesNotContain("Limpiar()", refresco, StringComparison.Ordinal);
    }

    [Fact]
    public void Enter_en_la_paleta_de_comandos_no_reemplaza_la_eleccion_por_el_primero()
    {
        var codigo = Vista("PaletaDeComandosWindow.xaml.cs");

        var teclas = codigo[codigo.IndexOf("private void AlPresionarTecla(", StringComparison.Ordinal)..];

        Assert.DoesNotContain("SelectedIndex = 0", teclas, StringComparison.Ordinal);
        Assert.Contains("Key.Down or Key.Up", teclas, StringComparison.Ordinal);
        Assert.Contains("ModifierKeys.Shift", teclas, StringComparison.Ordinal);
    }

    [Fact]
    public void La_lista_de_la_paleta_de_comandos_explica_por_que_esta_vacia()
    {
        var xaml = Vista("PaletaDeComandosWindow.xaml");
        var codigo = Vista("PaletaDeComandosWindow.xaml.cs");

        Assert.Contains("x:Name=\"_listaVacia\"", xaml, StringComparison.Ordinal);
        Assert.Contains("\"Todavía no hay comandos\"", codigo, StringComparison.Ordinal);
        Assert.Contains("\"Ningún comando coincide\"", codigo, StringComparison.Ordinal);
    }
}
