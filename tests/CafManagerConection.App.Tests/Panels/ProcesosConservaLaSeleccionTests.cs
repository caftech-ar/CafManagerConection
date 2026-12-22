using System.Xml.Linq;
using CafManagerConection.App.Panels;

namespace CafManagerConection.App.Tests.Panels;

public sealed class ProcesosConservaLaSeleccionTests
{
    private const string Contenedor = "ContenedorDeProceso";

    /// <summary>Arma una fila de proceso con datos de prueba y los avisos que se le pasen.</summary>
    /// <param name="pid">El PID de la fila.</param>
    /// <param name="hijos">Las filas hijas; ninguna si se omite.</param>
    /// <param name="seleccionado">Si la fila nace marcada como elegida.</param>
    /// <param name="elegir">El aviso de que la fila se eligió; ninguno si se omite.</param>
    /// <returns>La fila armada.</returns>
    private static ProcesosPanel.FilaDeProceso Fila(
        int pid,
        IReadOnlyList<ProcesosPanel.FilaDeProceso>? hijos = null,
        bool seleccionado = false,
        Action<int>? elegir = null) =>
        new(
            pid,
            $"proceso{pid}",
            "usuario",
            "0%",
            "1 MB",
            "—",
            null!,
            string.Empty,
            $"/opt/proceso{pid}",
            hijos ?? new List<ProcesosPanel.FilaDeProceso>(),
            false,
            (_, _) => { },
            seleccionado,
            elegir ?? (_ => { }));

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

    /// <summary>Devuelve los estilos de un archivo XAML que apuntan a TreeViewItem.</summary>
    /// <param name="relativa">Ruta del XAML dentro del proyecto de la aplicación.</param>
    /// <returns>Los elementos Style cuyo TargetType es TreeViewItem.</returns>
    private static List<XElement> EstilosDeFila(string relativa) =>
        XDocument.Parse(FuenteDeLaAplicacion.Leer(relativa)).Descendants()
            .Where(e => e.Name.LocalName == "Style" && (string?)e.Attribute("TargetType") == "TreeViewItem")
            .ToList();

    [Fact]
    public void El_camino_hasta_una_raiz_es_ella_sola()
    {
        var raices = new[] { Fila(100), Fila(200) };

        var camino = ProcesosPanel.CaminoHasta(raices, 200);

        Assert.Equal(new[] { 200 }, camino.Select(f => f.Pid));
    }

    [Fact]
    public void El_camino_hasta_un_nieto_recorre_los_padres_de_arriba_hacia_abajo()
    {
        var raices = new[]
        {
            Fila(100),
            Fila(200, [Fila(210, [Fila(211), Fila(212)]), Fila(220)]),
        };

        var camino = ProcesosPanel.CaminoHasta(raices, 212);

        Assert.Equal(new[] { 200, 210, 212 }, camino.Select(f => f.Pid));
    }

    [Fact]
    public void El_camino_hasta_un_proceso_que_ya_no_esta_es_vacio()
    {
        var raices = new[] { Fila(100, [Fila(110)]) };

        Assert.Empty(ProcesosPanel.CaminoHasta(raices, 999));
    }

    [Fact]
    public void Marcar_una_fila_avisa_su_PID()
    {
        var avisados = new List<int>();
        var fila = Fila(4521, elegir: avisados.Add);

        fila.Seleccionado = true;

        Assert.Equal(new[] { 4521 }, avisados);
        Assert.True(fila.Seleccionado);
    }

    [Fact]
    public void Desmarcar_una_fila_no_avisa_para_que_un_contenedor_descartado_no_borre_lo_elegido()
    {
        var avisados = new List<int>();
        var fila = Fila(4521, seleccionado: true, elegir: avisados.Add);

        fila.Seleccionado = false;

        Assert.Empty(avisados);
        Assert.False(fila.Seleccionado);
    }

    [Fact]
    public void Una_fila_nace_con_la_marca_que_se_le_da_sin_avisar()
    {
        var avisados = new List<int>();

        var fila = Fila(4521, seleccionado: true, elegir: avisados.Add);

        Assert.True(fila.Seleccionado);
        Assert.Empty(avisados);
    }

    [Fact]
    public void El_arbol_y_su_plantilla_jerarquica_usan_el_contenedor_propio_del_panel()
    {
        var raiz = XDocument.Parse(FuenteDeLaAplicacion.Leer("Panels/ProcesosPanel.xaml")).Root!;
        var esperado = "{StaticResource " + Contenedor + "}";

        var arbol = raiz.Descendants().Single(e => e.Name.LocalName == "TreeView");
        var plantilla = raiz.Descendants().Single(e => e.Name.LocalName == "HierarchicalDataTemplate");

        Assert.Equal(esperado, (string?)arbol.Attribute("ItemContainerStyle"));
        Assert.Equal(esperado, (string?)plantilla.Attribute("ItemContainerStyle"));
    }

    [Fact]
    public void El_contenedor_propio_parte_del_estilo_implicito_y_ata_IsSelected_en_las_dos_direcciones()
    {
        var estilo = XDocument.Parse(FuenteDeLaAplicacion.Leer("Panels/ProcesosPanel.xaml")).Descendants()
            .Single(e => e.Name.LocalName == "Style"
                         && (string?)e.Attribute(XName.Get("Key", "http://schemas.microsoft.com/winfx/2006/xaml")) == Contenedor);

        var ata = estilo.Elements().Single(s => (string?)s.Attribute("Property") == "IsSelected");

        Assert.Equal("TreeViewItem", (string?)estilo.Attribute("TargetType"));
        Assert.Contains("{x:Type TreeViewItem}", (string?)estilo.Attribute("BasedOn"), StringComparison.Ordinal);
        Assert.Contains("Seleccionado", (string?)ata.Attribute("Value"), StringComparison.Ordinal);
        Assert.Contains("Mode=TwoWay", (string?)ata.Attribute("Value"), StringComparison.Ordinal);
    }

    [Fact]
    public void El_estilo_global_de_los_arboles_no_ata_IsSelected()
    {
        var global = EstilosDeFila("Themes/Estilos.xaml")
            .Where(e => e.Attribute(XName.Get("Key", "http://schemas.microsoft.com/winfx/2006/xaml")) is null)
            .ToList();

        Assert.NotEmpty(global);

        foreach (var estilo in global)
        {
            Assert.DoesNotContain(
                estilo.Elements().Where(s => s.Name.LocalName == "Setter"),
                s => (string?)s.Attribute("Property") == "IsSelected");
        }
    }

    [Fact]
    public void Una_lectura_que_ya_no_trae_al_elegido_borra_la_eleccion_antes_de_pintar()
    {
        var cuerpo = Cuerpo(
            FuenteDeLaAplicacion.Leer("Panels/ProcesosPanel.xaml.cs"),
            "private void Pintar(IReadOnlyList<ProcesoMedido> filas)");

        var descarta = cuerpo.IndexOf("!filas.Any(p => p.Pid == pid)", StringComparison.Ordinal);
        var pinta = cuerpo.IndexOf("ReemplazarFilas(", StringComparison.Ordinal);

        Assert.True(descarta >= 0, "No se descarta la elección de un proceso que ya no está.");
        Assert.True(pinta > descarta, "El árbol se pinta antes de descartar la elección vieja.");
    }

    [Fact]
    public void Reemplazar_las_filas_guarda_foco_y_desplazamiento_antes_y_los_restaura_despues()
    {
        var cuerpo = Cuerpo(
            FuenteDeLaAplicacion.Leer("Panels/ProcesosPanel.xaml.cs"),
            "private void ReemplazarFilas(IReadOnlyList<FilaDeProceso> raices)");

        var foco = cuerpo.IndexOf("_arbol.IsKeyboardFocusWithin", StringComparison.Ordinal);
        var posicion = cuerpo.IndexOf("desplazador?.VerticalOffset", StringComparison.Ordinal);
        var fuente = cuerpo.IndexOf("_arbol.ItemsSource = raices;", StringComparison.Ordinal);
        var devuelveFoco = cuerpo.IndexOf("ContenedorDelElegido(raices)?.Focus()", StringComparison.Ordinal);
        var devuelvePosicion = cuerpo.IndexOf("ScrollToVerticalOffset(desplazamiento)", StringComparison.Ordinal);

        Assert.True(foco >= 0 && foco < fuente, "El foco no se mide antes de reemplazar las filas.");
        Assert.True(posicion >= 0 && posicion < fuente, "El desplazamiento no se mide antes de reemplazar las filas.");
        Assert.True(devuelveFoco > fuente, "El foco no se devuelve después de reemplazar las filas.");
        Assert.True(devuelvePosicion > devuelveFoco, "El desplazamiento se restaura antes de devolver el foco, que lo puede mover.");
    }

    [Fact]
    public void Cada_fila_nueva_nace_marcada_si_es_la_elegida()
    {
        var cuerpo = Cuerpo(
            FuenteDeLaAplicacion.Leer("Panels/ProcesosPanel.xaml.cs"),
            "private FilaDeProceso Nodo(NodoDeProceso nodo)");

        Assert.Contains("_elegido == p.Pid", cuerpo, StringComparison.Ordinal);
        Assert.Contains("Elegir)", cuerpo, StringComparison.Ordinal);
    }
}
