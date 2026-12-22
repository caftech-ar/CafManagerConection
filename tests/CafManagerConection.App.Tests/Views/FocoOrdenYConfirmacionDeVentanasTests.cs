using System.ComponentModel;
using System.Windows.Data;
using System.Windows.Media;
using System.Xml.Linq;
using CafManagerConection.App.Views;
using CafManagerConection.Infrastructure.Bitacora;

namespace CafManagerConection.App.Tests.Views;

public sealed class FocoOrdenYConfirmacionDeVentanasTests
{
    private const string NombresXaml = "http://schemas.microsoft.com/winfx/2006/xaml";

    private static XElement Raiz(string relativa) =>
        XDocument.Parse(FuenteDeLaAplicacion.Leer(relativa)).Root!;

    private static XElement PorNombre(XElement raiz, string nombre) =>
        raiz.Descendants().Single(e => (string?)e.Attribute(XName.Get("Name", NombresXaml)) == nombre);

    private static bool Es(XElement elemento, string atributo, string valor) =>
        string.Equals((string?)elemento.Attribute(atributo), valor, StringComparison.OrdinalIgnoreCase);

    /// <summary>Devuelve el texto de un miembro, desde su firma hasta el siguiente miembro o su documentación.</summary>
    /// <param name="fuente">El archivo entero.</param>
    /// <param name="firma">El comienzo de la firma, tal como está escrito.</param>
    /// <returns>El texto del miembro.</returns>
    private static string Cuerpo(string fuente, string firma)
    {
        var desde = fuente.IndexOf(firma, StringComparison.Ordinal);

        Assert.True(desde >= 0, $"No se encontró «{firma}».");

        var fin = new[] { "\n    private ", "\n    public ", "\n    protected ", "\n    ///" }
            .Select(marca => fuente.IndexOf(marca, desde + firma.Length, StringComparison.Ordinal))
            .Where(indice => indice >= 0)
            .DefaultIfEmpty(fuente.Length)
            .Min();

        return fuente[desde..fin];
    }

    /// <summary>Ordena las filas como lo hace la grilla al pulsar una cabecera.</summary>
    /// <param name="filas">Las filas a ordenar.</param>
    /// <param name="ruta">La propiedad por la que se ordena.</param>
    /// <param name="sentido">Ascendente o descendente.</param>
    /// <returns>Las filas en el orden que muestra la grilla.</returns>
    private static List<T> Ordenar<T>(IEnumerable<T> filas, string ruta, ListSortDirection sentido)
    {
        var vista = new ListCollectionView(filas.ToList());

        vista.SortDescriptions.Add(new SortDescription(ruta, sentido));

        return [.. vista.Cast<T>()];
    }

    /// <summary>Lee la propiedad por la que ordena una columna de una grilla.</summary>
    /// <param name="grilla">El elemento DataGrid o el que contiene las columnas.</param>
    /// <param name="cabecera">El encabezado de la columna.</param>
    /// <returns>El valor de SortMemberPath, o null si la columna no lo declara.</returns>
    private static string? OrdenDe(XElement grilla, string cabecera) =>
        (string?)grilla.Descendants()
            .Single(e => e.Name.LocalName == "DataGridTextColumn" && (string?)e.Attribute("Header") == cabecera)
            .Attribute("SortMemberPath");

    private static ConnectionHistoryWindow.Fila FilaDeHistorial(
        string cuando, DateTimeOffset momento, string duracion, int? segundos) =>
        new("Servidor de prueba", cuando, "Conectada", duracion, string.Empty, Brushes.Gray, momento, segundos);

    private static BitacorasView.Fila FilaDeBitacora(string cuando, DateTimeOffset inicio, string tamano, long bytes) =>
        new(cuando, "Servidor de prueba", tamano, new BitacoraEnDisco("sesion.log", "192.0.2.10", "Servidor de prueba", inicio, bytes));

    [Fact]
    public void El_dialogo_de_servidor_desconocido_deja_a_Cancelar_como_unico_boton_por_defecto()
    {
        var raiz = Raiz("Views/HostKeyWindow.xaml");
        var botones = raiz.Descendants().Where(e => e.Name.LocalName == "Button").ToList();

        var cancelar = botones.Single(b => (string?)b.Attribute("Content") == "Cancelar");
        var aceptar = PorNombre(raiz, "_aceptar");

        Assert.True(Es(cancelar, "IsCancel", "True"));
        Assert.True(Es(cancelar, "IsDefault", "True"));
        Assert.Null(aceptar.Attribute("IsDefault"));
        Assert.Single(botones, b => b.Attribute("IsDefault") is not null);
    }

    [Fact]
    public void El_dialogo_de_servidor_desconocido_no_vuelve_predeterminado_a_Aceptar_en_ningun_caso() =>
        Assert.DoesNotContain(
            "IsDefault",
            FuenteDeLaAplicacion.Leer("Views/HostKeyWindow.xaml.cs"),
            StringComparison.Ordinal);

    [Fact]
    public void La_busqueda_del_visor_de_texto_no_le_da_el_foco_al_documento()
    {
        var codigo = FuenteDeLaAplicacion.Leer("Views/TextViewerWindow.xaml.cs");

        Assert.DoesNotContain(".Focus()", codigo, StringComparison.Ordinal);
        Assert.Contains("LlevarALaVista(inicio);", Cuerpo(codigo, "private void AlBuscar("), StringComparison.Ordinal);
    }

    [Fact]
    public void El_visor_de_texto_muestra_la_seleccion_aunque_el_documento_no_tenga_el_foco()
    {
        var raiz = Raiz("Views/TextViewerWindow.xaml");

        Assert.True(Es(PorNombre(raiz, "_codigo"), "IsInactiveSelectionHighlightEnabled", "True"));
        Assert.True(Es(PorNombre(raiz, "_salida"), "IsInactiveSelectionHighlightEnabled", "True"));
    }

    [Fact]
    public void Enter_en_el_campo_de_busqueda_del_visor_de_texto_no_cierra_la_ventana()
    {
        var raiz = Raiz("Views/TextViewerWindow.xaml");
        var cuerpo = Cuerpo(
            FuenteDeLaAplicacion.Leer("Views/TextViewerWindow.xaml.cs"),
            "private void AlTeclearEnBusqueda(");

        Assert.Equal("AlTeclearEnBusqueda", (string?)PorNombre(raiz, "_buscar").Attribute("KeyDown"));
        Assert.Contains("Key.Enter", cuerpo, StringComparison.Ordinal);
        Assert.Contains("e.Handled = true;", cuerpo, StringComparison.Ordinal);
    }

    [Fact]
    public void Sin_coincidencias_el_visor_de_texto_quita_lo_que_habia_resaltado()
    {
        var cuerpo = Cuerpo(
            FuenteDeLaAplicacion.Leer("Views/TextViewerWindow.xaml.cs"),
            "private void AlBuscar(");

        var sinCoincidencias = cuerpo.IndexOf("\"sin coincidencias\"", StringComparison.Ordinal);
        var limpieza = cuerpo.LastIndexOf("QuitarSeleccionDelCodigo();", sinCoincidencias, StringComparison.Ordinal);

        Assert.True(sinCoincidencias > 0 && limpieza > 0, "Al no haber coincidencias queda resaltada la anterior.");
    }

    [Theory]
    [InlineData("Views/ConnectionHistoryWindow.xaml", "Cuándo", "Momento")]
    [InlineData("Views/ConnectionHistoryWindow.xaml", "Duración", "Segundos")]
    [InlineData("Views/BitacorasView.xaml", "Cuándo", "Inicio")]
    [InlineData("Views/BitacorasView.xaml", "Tamaño", "Bytes")]
    [InlineData("Views/PreferenciasWindow.xaml", "Cuándo", "Momento")]
    [InlineData("Views/PreferenciasWindow.xaml", "Tamaño", "Bytes")]
    public void Las_columnas_de_fecha_duracion_y_tamano_ordenan_por_el_valor_crudo(
        string relativa, string cabecera, string propiedad)
    {
        var raiz = Raiz(relativa);

        var grilla = relativa.EndsWith("PreferenciasWindow.xaml", StringComparison.Ordinal)
            ? PorNombre(raiz, "_copias")
            : raiz;

        Assert.Equal(propiedad, OrdenDe(grilla, cabecera));
    }

    [Fact]
    public void Las_propiedades_de_orden_existen_en_las_filas_con_el_tipo_crudo()
    {
        Assert.Equal(typeof(DateTimeOffset), typeof(ConnectionHistoryWindow.Fila).GetProperty("Momento")?.PropertyType);
        Assert.Equal(typeof(int?), typeof(ConnectionHistoryWindow.Fila).GetProperty("Segundos")?.PropertyType);
        Assert.Equal(typeof(DateTimeOffset), typeof(BitacorasView.Fila).GetProperty("Inicio")?.PropertyType);
        Assert.Equal(typeof(long), typeof(BitacorasView.Fila).GetProperty("Bytes")?.PropertyType);
        Assert.Equal(typeof(DateTimeOffset), typeof(PreferenciasWindow.Fila).GetProperty("Momento")?.PropertyType);
        Assert.Equal(typeof(long), typeof(PreferenciasWindow.Fila).GetProperty("Bytes")?.PropertyType);
    }

    [Fact]
    public void Ordenar_por_fecha_sigue_el_calendario_y_no_el_texto_del_dia()
    {
        var finDeEnero = FilaDeHistorial(
            "31/01/2026 10:00", new DateTimeOffset(2026, 1, 31, 10, 0, 0, TimeSpan.Zero), "1 min", 60);
        var principioDeFebrero = FilaDeHistorial(
            "02/02/2026 10:00", new DateTimeOffset(2026, 2, 2, 10, 0, 0, TimeSpan.Zero), "1 min", 60);

        var ascendente = Ordenar(new[] { principioDeFebrero, finDeEnero }, "Momento", ListSortDirection.Ascending);

        Assert.Equal(["31/01/2026 10:00", "02/02/2026 10:00"], ascendente.Select(f => f.Cuando));
    }

    [Fact]
    public void Ordenar_por_duracion_pone_2_min_antes_que_10_min_y_agrupa_las_nulas()
    {
        var momento = new DateTimeOffset(2026, 3, 1, 10, 0, 0, TimeSpan.Zero);
        var dosMinutos = FilaDeHistorial("a", momento, "2 min", 120);
        var diezMinutos = FilaDeHistorial("b", momento, "10 min", 600);
        var sinDato = FilaDeHistorial("c", momento, "—", null);
        var otraSinDato = FilaDeHistorial("d", momento, "—", null);

        var filas = new[] { diezMinutos, sinDato, dosMinutos, otraSinDato };

        var ascendente = Ordenar(filas, "Segundos", ListSortDirection.Ascending);
        var descendente = Ordenar(filas, "Segundos", ListSortDirection.Descending);

        Assert.Equal(["—", "—", "2 min", "10 min"], ascendente.Select(f => f.Duracion));
        Assert.Equal(["10 min", "2 min", "—", "—"], descendente.Select(f => f.Duracion));
    }

    [Fact]
    public void Ordenar_bitacoras_por_tamano_y_por_fecha_sigue_los_valores_crudos()
    {
        var chica = FilaDeBitacora(
            "31/01/2026 10:00", new DateTimeOffset(2026, 1, 31, 10, 0, 0, TimeSpan.Zero), "900 KB", 900 * 1024);
        var grande = FilaDeBitacora(
            "02/02/2026 10:00", new DateTimeOffset(2026, 2, 2, 10, 0, 0, TimeSpan.Zero), "1.2 MB", 1_258_291);

        var porTamano = Ordenar(new[] { grande, chica }, "Bytes", ListSortDirection.Ascending);
        var porFecha = Ordenar(new[] { grande, chica }, "Inicio", ListSortDirection.Ascending);

        Assert.Equal(["900 KB", "1.2 MB"], porTamano.Select(f => f.Tamano));
        Assert.Equal(["31/01/2026 10:00", "02/02/2026 10:00"], porFecha.Select(f => f.Cuando));
    }

    [Fact]
    public void Ordenar_las_copias_por_tamano_y_por_fecha_sigue_los_valores_crudos()
    {
        var chica = new PreferenciasWindow.Fila(
            "31/01/2026 10:00", "900 KB", "a.db", new DateTimeOffset(2026, 1, 31, 10, 0, 0, TimeSpan.Zero), 900 * 1024);
        var grande = new PreferenciasWindow.Fila(
            "02/02/2026 10:00", "1.2 MB", "b.db", new DateTimeOffset(2026, 2, 2, 10, 0, 0, TimeSpan.Zero), 1_258_291);

        var porTamano = Ordenar(new[] { grande, chica }, "Bytes", ListSortDirection.Ascending);
        var porFecha = Ordenar(new[] { grande, chica }, "Momento", ListSortDirection.Ascending);

        Assert.Equal(["a.db", "b.db"], porTamano.Select(f => f.Archivo));
        Assert.Equal(["a.db", "b.db"], porFecha.Select(f => f.Archivo));
    }

    [Fact]
    public void Quitar_la_clave_maestra_usa_la_confirmacion_destructiva_de_la_aplicacion()
    {
        var codigo = FuenteDeLaAplicacion.Leer("Views/PreferenciasWindow.xaml.cs");
        var cuerpo = Cuerpo(codigo, "private bool ConfirmaQuitarLaClaveMaestra()");

        Assert.DoesNotContain("MessageBox.", codigo, StringComparison.Ordinal);
        Assert.Contains("Dialogos.Confirmar(", cuerpo, StringComparison.Ordinal);
        Assert.Contains("destructivo: true", cuerpo, StringComparison.Ordinal);
    }

    [Fact]
    public void Cancelar_la_confirmacion_de_quitar_la_clave_borra_de_memoria_la_clave_actual()
    {
        var codigo = FuenteDeLaAplicacion.Leer("Views/PreferenciasWindow.xaml.cs");
        var llamada = codigo.IndexOf("!ConfirmaQuitarLaClaveMaestra()", StringComparison.Ordinal);

        Assert.True(llamada >= 0, "No se encontró la confirmación de quitar la clave maestra.");

        var salida = codigo[llamada..Math.Min(codigo.Length, llamada + 200)];

        Assert.Contains("Array.Clear(ventana.ClaveActual", salida, StringComparison.Ordinal);
        Assert.Contains("return;", salida, StringComparison.Ordinal);
    }

    [Fact]
    public void El_editor_de_conexion_da_el_foco_al_nombre_despues_de_cargar_los_datos()
    {
        var cuerpo = Cuerpo(
            FuenteDeLaAplicacion.Leer("Views/ConnectionEditorWindow.xaml.cs"),
            "private async Task CargarAsync()");

        var volcado = cuerpo.IndexOf("Volcar(_registro);", StringComparison.Ordinal);
        var foco = cuerpo.IndexOf("_nombre.Focus();", StringComparison.Ordinal);
        var seleccion = cuerpo.IndexOf("_nombre.SelectAll();", StringComparison.Ordinal);

        Assert.True(volcado >= 0 && foco > volcado, "El foco se da antes de rellenar el formulario.");
        Assert.True(seleccion > foco, "Al editar, el texto del nombre tiene que quedar seleccionado.");
    }

    [Fact]
    public void El_editor_de_carpeta_da_el_foco_a_la_descripcion_despues_de_cargar_los_datos()
    {
        var cuerpo = Cuerpo(
            FuenteDeLaAplicacion.Leer("Views/FolderSettingsWindow.xaml.cs"),
            "private async Task CargarAsync()");

        var relleno = cuerpo.IndexOf("_descripcion.Text = ", StringComparison.Ordinal);
        var foco = cuerpo.IndexOf("_descripcion.Focus();", StringComparison.Ordinal);

        Assert.True(relleno >= 0 && foco > relleno, "El foco se da antes de rellenar el formulario.");
        Assert.Contains("_descripcion.SelectAll();", cuerpo, StringComparison.Ordinal);
    }

    [Fact]
    public void La_ventana_de_pegar_la_clave_da_el_foco_al_area_donde_se_pega()
    {
        var raiz = Raiz("Views/PastePrivateKeyWindow.xaml");
        var cuerpo = Cuerpo(
            FuenteDeLaAplicacion.Leer("Views/PastePrivateKeyWindow.xaml.cs"),
            "private PastePrivateKeyWindow(");

        Assert.Equal("TextBox", PorNombre(raiz, "_pegado").Name.LocalName);
        Assert.Contains("Loaded += (_, _) => _pegado.Focus();", cuerpo, StringComparison.Ordinal);
    }

    [Fact]
    public void El_editor_de_tuneles_da_el_foco_al_nombre_siempre_y_no_solo_al_prellenar()
    {
        var codigo = FuenteDeLaAplicacion.Leer("Views/TunnelEditorWindow.xaml.cs");
        var constructor = Cuerpo(codigo, "public TunnelEditorWindow(");
        var prellenar = Cuerpo(codigo, "private void Prellenar()");

        var carga = constructor.IndexOf("await CargarAsync()", StringComparison.Ordinal);
        var foco = constructor.IndexOf("_nombre.Focus();", StringComparison.Ordinal);

        Assert.True(carga >= 0 && foco > carga, "El foco no se da después de cargar la lista.");
        Assert.Contains("_nombre.SelectAll();", constructor, StringComparison.Ordinal);
        Assert.DoesNotContain("Focus()", prellenar, StringComparison.Ordinal);
    }

    [Fact]
    public void El_visor_de_registro_da_el_foco_al_campo_de_busqueda()
    {
        var cuerpo = Cuerpo(
            FuenteDeLaAplicacion.Leer("Views/VisorDeRegistroWindow.xaml.cs"),
            "private VisorDeRegistroWindow(");

        Assert.Contains("Loaded += (_, _) => _buscar.Focus();", cuerpo, StringComparison.Ordinal);
    }
}
