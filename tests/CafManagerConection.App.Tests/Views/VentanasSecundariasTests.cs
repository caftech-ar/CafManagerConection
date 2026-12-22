using System.Xml.Linq;

namespace CafManagerConection.App.Tests.Views;

// Las ventanas WPF no se pueden abrir en la suite, así que se lee el fuente como texto y como XML:
// lo que se vigila es lo que se olvida y no rompe nada al compilar —un Esc que no cierra, un botón
// de quitar marcado como de cancelación, una solapa sin desplazamiento—.
public sealed class VentanasSecundariasTests
{
    private static XElement Raiz(string relativa) =>
        XDocument.Parse(FuenteDeLaAplicacion.Leer(relativa)).Root!;

    private static IEnumerable<XElement> Botones(XElement raiz) =>
        raiz.Descendants().Where(e => e.Name.LocalName == "Button");

    private static XElement Boton(XElement raiz, string contenido) =>
        Botones(raiz).Single(b => (string?)b.Attribute("Content") == contenido);

    private static XElement PorNombre(XElement raiz, string nombre) =>
        raiz.Descendants().Single(e => (string?)e.Attribute(XName.Get("Name", NombresXaml)) == nombre);

    private const string NombresXaml = "http://schemas.microsoft.com/winfx/2006/xaml";

    private static bool Es(XElement elemento, string atributo, string valor) =>
        string.Equals((string?)elemento.Attribute(atributo), valor, StringComparison.OrdinalIgnoreCase);

    private static string Cuerpo(string fuente, string firma)
    {
        var desde = fuente.IndexOf(firma, StringComparison.Ordinal);

        Assert.True(desde >= 0, $"No se encontró «{firma}».");

        var siguiente = fuente.IndexOf("\n    private ", desde + firma.Length, StringComparison.Ordinal);

        return siguiente < 0 ? fuente[desde..] : fuente[desde..siguiente];
    }

    [Fact]
    public void El_editor_de_tuneles_se_cierra_con_Esc_y_guarda_con_Enter()
    {
        var raiz = Raiz("Views/TunnelEditorWindow.xaml");

        Assert.True(Es(Boton(raiz, "Cerrar"), "IsCancel", "True"));
        Assert.True(Es(Boton(raiz, "Agregar o actualizar"), "IsDefault", "True"));
        Assert.Null(Boton(raiz, "Quitar").Attribute("IsCancel"));
        Assert.Null(Boton(raiz, "Quitar").Attribute("IsDefault"));
    }

    [Fact]
    public void El_editor_de_tuneles_tiene_un_tamano_minimo()
    {
        var raiz = Raiz("Views/TunnelEditorWindow.xaml");

        Assert.NotNull(raiz.Attribute("MinWidth"));
        Assert.NotNull(raiz.Attribute("MinHeight"));
    }

    [Fact]
    public void Los_tres_sitios_que_abren_el_editor_de_tuneles_le_pasan_los_anfitriones()
    {
        Assert.Contains(
            "new TunnelEditorWindow(_root, _conexionId, anfitriones: [_host])",
            FuenteDeLaAplicacion.Leer("Panels/TunnelsPanel.xaml.cs"),
            StringComparison.Ordinal);

        Assert.Contains(
            "[AnfitrionDeTuneles()]",
            FuenteDeLaAplicacion.Leer("Views/SessionView.Paneles.cs"),
            StringComparison.Ordinal);

        Assert.Contains(
            "anfitriones: AnfitrionesDeTuneles(nodo.Id)",
            FuenteDeLaAplicacion.Leer("Views/MainWindow.Acciones.cs"),
            StringComparison.Ordinal);
    }

    [Fact]
    public void Quitar_un_tunel_pasa_por_el_mismo_camino_en_el_editor_y_en_el_panel()
    {
        var editor = FuenteDeLaAplicacion.Leer("Views/TunnelEditorWindow.xaml.cs");
        var panel = FuenteDeLaAplicacion.Leer("Panels/TunnelsPanel.xaml.cs");

        Assert.Contains("ReenvioDelTunel.QuitarAsync", editor, StringComparison.Ordinal);
        Assert.Contains("ReenvioDelTunel.QuitarAsync", panel, StringComparison.Ordinal);
        Assert.DoesNotContain("Tunnels.DeleteAsync(tunel.Id)", editor, StringComparison.Ordinal);
        Assert.DoesNotContain("Tunnels.DeleteAsync(tunel.Id)", panel, StringComparison.Ordinal);
    }

    [Fact]
    public void Quitar_un_tunel_desde_el_editor_no_deja_escapar_la_excepcion()
    {
        var cuerpo = Cuerpo(
            FuenteDeLaAplicacion.Leer("Views/TunnelEditorWindow.xaml.cs"),
            "private async void AlQuitar(");

        Assert.Contains("catch (Exception ex)", cuerpo, StringComparison.Ordinal);
        Assert.Contains("Logger.TechnicalError", cuerpo, StringComparison.Ordinal);
    }

    [Fact]
    public void Guardar_un_tunel_activo_avisa_antes_de_tocar_la_entidad()
    {
        var cuerpo = Cuerpo(
            FuenteDeLaAplicacion.Leer("Views/TunnelEditorWindow.xaml.cs"),
            "private async void AlGuardar(");

        var aviso = cuerpo.IndexOf("ReenvioDelTunel.CambiaElReenvio", StringComparison.Ordinal);
        var cambio = cuerpo.IndexOf("existente.Name = nombre", StringComparison.Ordinal);

        Assert.True(aviso >= 0 && cambio > aviso, "El aviso se decide después de mutar el túnel.");
    }

    [Fact]
    public void La_clave_maestra_se_cierra_con_Esc_en_los_tres_modos_sin_quitar_la_clave()
    {
        var raiz = Raiz("Views/ClaveMaestraWindow.xaml");
        var codigo = FuenteDeLaAplicacion.Leer("Views/ClaveMaestraWindow.xaml.cs");

        Assert.True(Es(PorNombre(raiz, "_botonCancelar"), "IsCancel", "True"));
        Assert.Equal("Collapsed", (string?)PorNombre(raiz, "_botonCerrar").Attribute("Visibility"));
        Assert.Contains("_botonCancelar.IsCancel = false;", codigo, StringComparison.Ordinal);
        Assert.Contains("_botonCerrar.IsCancel = true;", codigo, StringComparison.Ordinal);
    }

    [Fact]
    public void El_boton_neutro_de_cambiar_la_clave_cierra_sin_marcar_que_se_quita()
    {
        var cuerpo = Cuerpo(
            FuenteDeLaAplicacion.Leer("Views/ClaveMaestraWindow.xaml.cs"),
            "private void AlCerrar(");

        Assert.DoesNotContain("SinClaveMaestra", cuerpo, StringComparison.Ordinal);
        Assert.Contains("DialogResult = false", cuerpo, StringComparison.Ordinal);
    }

    [Fact]
    public void El_desbloqueo_y_el_cambio_vuelven_a_pedir_la_clave_con_el_motivo()
    {
        Assert.Contains(
            "new ClaveMaestraWindow(ModoDeClaveMaestra.Desbloquear, rechazo)",
            FuenteDeLaAplicacion.Leer("Services/AperturaDelVault.cs"),
            StringComparison.Ordinal);

        var preferencias = FuenteDeLaAplicacion.Leer("Views/PreferenciasWindow.xaml.cs");

        Assert.Contains("CambiarClaveMaestraAsync(rechazo: null)", preferencias, StringComparison.Ordinal);
        Assert.Contains(
            "ClaveMaestraWindow.MotivoDeClaveIncorrecta(ModoDeClaveMaestra.Cambiar)",
            preferencias,
            StringComparison.Ordinal);
    }

    [Fact]
    public void La_muestra_de_iconos_se_cierra_con_Esc()
    {
        var raiz = Raiz("Views/MuestraDeIconosWindow.xaml");
        var codigo = FuenteDeLaAplicacion.Leer("Views/MuestraDeIconosWindow.xaml.cs");

        Assert.Equal("AlTeclear", (string?)raiz.Attribute("KeyDown"));
        Assert.Contains("Key.Escape", codigo, StringComparison.Ordinal);
        Assert.Contains("Close();", codigo, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Views/ConnectionEditorWindow.xaml")]
    [InlineData("Views/FolderSettingsWindow.xaml")]
    public void Cada_solapa_de_un_editor_se_desplaza_y_el_alto_lo_toma_el_control_de_solapas(string relativa)
    {
        var raiz = Raiz(relativa);

        var solapas = raiz.Descendants().Where(e => e.Name.LocalName == "TabItem").ToList();

        Assert.NotEmpty(solapas);

        foreach (var solapa in solapas)
        {
            Assert.Contains(
                solapa.Elements(),
                hijo => hijo.Name.LocalName == "ScrollViewer"
                        && Es(hijo, "VerticalScrollBarVisibility", "Auto"));
        }

        var filas = raiz.Descendants().Where(e => e.Name.LocalName == "RowDefinition").ToList();

        Assert.Contains(filas, f => (string?)f.Attribute("Height") == "*");
    }

    [Theory]
    [InlineData("Views/ConnectionEditorWindow.xaml.cs")]
    [InlineData("Views/FolderSettingsWindow.xaml.cs")]
    public void Los_editores_acotan_su_altura_al_area_de_trabajo(string relativa)
    {
        Assert.Contains(
            "AlturaDeVentana.Acotar(this);",
            FuenteDeLaAplicacion.Leer(relativa),
            StringComparison.Ordinal);
    }

    [Fact]
    public void El_mensaje_de_los_avisos_se_desplaza_y_se_puede_copiar()
    {
        var raiz = Raiz("Views/MessageWindow.xaml");

        var mensaje = PorNombre(raiz, "_mensaje");

        Assert.Equal("TextBox", mensaje.Name.LocalName);
        Assert.True(Es(mensaje, "IsReadOnly", "True"));
        Assert.True(Es(mensaje, "VerticalScrollBarVisibility", "Auto"));
        Assert.True(Es(mensaje, "Height", "Auto"));
        Assert.Equal("320", (string?)mensaje.Attribute("MaxHeight"));
    }

    [Fact]
    public void El_aviso_conserva_el_cierre_con_Esc_y_el_foco_en_el_boton_por_defecto()
    {
        var codigo = FuenteDeLaAplicacion.Leer("Views/MessageWindow.xaml.cs");

        Assert.Contains("_primario.IsCancel = true;", codigo, StringComparison.Ordinal);
        Assert.Contains("_primario.IsDefault = true;", codigo, StringComparison.Ordinal);
        Assert.Contains("Loaded += (_, _) => _primario.Focus();", codigo, StringComparison.Ordinal);
        Assert.Contains("var predeterminado = destructivo ? _secundario : _primario;", codigo, StringComparison.Ordinal);
    }

    [Fact]
    public void La_confirmacion_destructiva_usa_el_estilo_destructivo_en_el_boton_que_confirma()
    {
        var codigo = FuenteDeLaAplicacion.Leer("Views/MessageWindow.xaml.cs");

        Assert.Contains("_primario.Style = (Style)FindResource(\"BotonDestructivo\");", codigo, StringComparison.Ordinal);
    }

    [Fact]
    public void Advertir_se_distingue_de_Informar()
    {
        var dialogos = FuenteDeLaAplicacion.Leer("Services/Dialogos.cs");

        Assert.Contains("Views.MessageWindow.Advertir(owner, titulo, mensaje)", dialogos, StringComparison.Ordinal);
        Assert.Contains("Views.MessageWindow.Avisar(owner, titulo, mensaje)", dialogos, StringComparison.Ordinal);
    }
}
