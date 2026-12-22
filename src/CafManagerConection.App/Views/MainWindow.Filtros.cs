using System.Runtime.Versioning;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using CafManagerConection.App.ViewModels;
using CafManagerConection.Domain.Connections;
using CafManagerConection.Domain.Settings;

namespace CafManagerConection.App.Views;

/// <summary>Buscador y filtros rápidos del árbol: teclado, carpetas abiertas, textos y estado vacío.</summary>
[SupportedOSPlatform("windows")]
public partial class MainWindow
{
    /// <summary>Carpetas abiertas del árbol completo mientras el árbol está filtrado; <c>null</c> cuando no hay filtro puesto.</summary>
    private IReadOnlySet<Guid>? _abiertasDelArbolCompleto;

    /// <summary>Si el árbol ya se armó al menos una vez en esta ventana.</summary>
    private bool _arbolCargado;

    /// <summary>Si hay alguna conexión guardada, según la última carga hecha sin filtros.</summary>
    private bool _hayConexiones;

    /// <summary>Dice si el árbol se arma con texto de búsqueda o con un filtro rápido.</summary>
    /// <param name="texto">El texto del buscador.</param>
    /// <param name="filtroRapido">El filtro rápido vigente.</param>
    /// <returns>Verdadero si hay texto o hay un filtro rápido puesto.</returns>
    public static bool HayFiltro(string? texto, FiltroDelArbol filtroRapido) =>
        !string.IsNullOrWhiteSpace(texto) || filtroRapido.Activo();

    /// <summary>Decide qué carpetas valen como abiertas al rearmar el árbol y qué conjunto del árbol completo hay que seguir guardando.</summary>
    /// <param name="guardadas">Carpetas abiertas del árbol completo guardadas al entrar al modo filtrado, o <c>null</c> si no se venía filtrando.</param>
    /// <param name="enPantalla">Carpetas abiertas del árbol que hay en pantalla antes de rearmarlo.</param>
    /// <param name="filtrando">Si el árbol nuevo se arma con texto o con filtro rápido.</param>
    /// <returns>Las carpetas abiertas del árbol completo y el conjunto a seguir guardando, que es <c>null</c> cuando ya no se filtra.</returns>
    public static (IReadOnlySet<Guid> Abiertas, IReadOnlySet<Guid>? Guardadas) ResolverCarpetasAbiertas(
        IReadOnlySet<Guid>? guardadas, IReadOnlySet<Guid> enPantalla, bool filtrando)
    {
        var abiertas = guardadas ?? enPantalla;

        return (abiertas, filtrando ? abiertas : null);
    }

    /// <summary>Las carpetas abiertas del primer armado del árbol: las guardadas al cerrar la vez anterior o, sin estado guardado, las de primer nivel.</summary>
    /// <param name="guardado">El estado guardado al cerrar, o <c>null</c> si no hay.</param>
    /// <param name="raices">Los nodos de primer nivel del árbol recién armado.</param>
    /// <returns>Los identificadores que arrancan abiertos.</returns>
    public static HashSet<Guid> AbiertasAlArrancar(EstadoDelArbol? guardado, IEnumerable<NodoArbol> raices) =>
        guardado is null
            ? new HashSet<Guid>(raices.Select(n => n.Id))
            : new HashSet<Guid>(guardado.CarpetasAbiertas);

    /// <summary>Las carpetas abiertas que se guardan al cerrar la aplicación.</summary>
    /// <param name="guardadas">Carpetas abiertas del árbol completo si se cierra con el árbol filtrado, o <c>null</c> si no se está filtrando.</param>
    /// <param name="raices">El árbol que hay en pantalla.</param>
    /// <param name="esConexion">Dice si un identificador es de una conexión y no de una carpeta.</param>
    /// <returns>Los identificadores de carpeta abiertos, tomados del árbol completo si se está filtrando.</returns>
    public static IReadOnlyList<Guid> CarpetasAbiertasAlCerrar(
        IReadOnlySet<Guid>? guardadas, IEnumerable<NodoArbol> raices, Func<Guid, bool> esConexion) =>
        guardadas is null
            ? raices.SelectMany(n => n.Recorrer())
                .Where(n => n.EsCarpeta && n.Expandido)
                .Select(n => n.Id)
                .ToList()
            : guardadas.Where(id => !esConexion(id)).ToList();

    /// <summary>Los identificadores de los nodos expandidos, sean carpetas o conexiones con servicios.</summary>
    /// <param name="raices">El árbol que hay en pantalla.</param>
    private static HashSet<Guid> IdsExpandidos(IEnumerable<NodoArbol> raices) =>
        new(raices.SelectMany(n => n.Recorrer()).Where(n => n.Expandido).Select(n => n.Id));

    /// <summary>El texto del contador del pie y del árbol vacío.</summary>
    /// <param name="conexiones">Cuántas conexiones quedaron a la vista.</param>
    /// <param name="buscando">Si hay texto en el buscador.</param>
    /// <param name="filtroRapido">La descripción del filtro rápido, o vacío si no hay.</param>
    /// <returns>Una frase que, con cero conexiones, dice si faltan por el filtro o porque no hay ninguna guardada.</returns>
    public static string TextoDelContador(int conexiones, bool buscando, string filtroRapido) =>
        conexiones switch
        {
            0 when buscando && filtroRapido.Length > 0 => $"Sin resultados · {filtroRapido}",
            0 when buscando => "Sin resultados",
            0 when filtroRapido.Length > 0 => $"Ninguna con el filtro: {filtroRapido}",
            0 => "Sin conexiones guardadas",
            1 when filtroRapido.Length > 0 => $"1 conexión · {filtroRapido}",
            1 => "1 conexión",
            var n when filtroRapido.Length > 0 => $"{n} conexiones · {filtroRapido}",
            var n => $"{n} conexiones",
        };

    /// <summary>El texto del panel derecho cuando no hay ninguna pestaña abierta.</summary>
    /// <param name="hayConexiones">Si hay alguna conexión guardada.</param>
    public static string TextoDelPanelVacio(bool hayConexiones) =>
        hayConexiones
            ? "Elegí un servidor del árbol para abrir una sesión"
            : "Todavía no hay conexiones. Creá la primera con «Nueva conexión».";

    /// <summary>Muestra sobre el árbol el motivo por el que no hay filas y la acción que corresponde, o lo esconde si hay filas.</summary>
    /// <param name="hayFiltro">Si el árbol se armó con texto o con filtro rápido.</param>
    private void ActualizarElVacioDelArbol(bool hayFiltro)
    {
        _arbolVacio.Visibility = _raiz.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        _textoDelArbolVacio.Text = _contador.Text;
        _botonNuevaDesdeElVacio.Visibility = hayFiltro ? Visibility.Collapsed : Visibility.Visible;
        _botonQuitarFiltros.Visibility = hayFiltro ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Deja marcado en las tres píldoras sólo el filtro rápido vigente.</summary>
    private void MarcarLosFiltrosRapidos()
    {
        _filtroFavoritas.IsChecked = _filtroRapido == FiltroDelArbol.Favoritas;
        _filtroSsh.IsChecked = _filtroRapido == FiltroDelArbol.Ssh;
        _filtroRdp.IsChecked = _filtroRapido == FiltroDelArbol.Rdp;
    }

    /// <summary>Limpia el buscador y los tres filtros rápidos y refresca el árbol una sola vez.</summary>
    /// <param name="sender">El botón «Quitar filtros».</param>
    /// <param name="e">El clic.</param>
    private void AlQuitarFiltros(object sender, RoutedEventArgs e)
    {
        _filtroRapido = FiltroDelArbol.Ninguno;
        MarcarLosFiltrosRapidos();

        _busqueda.Clear();
        _esperaBusqueda?.Stop();

        _ = RefrescarArbolAsync(_busqueda.Text);
    }

    /// <summary>Borra el texto del buscador y le devuelve el foco.</summary>
    /// <param name="sender">El botón de borrado.</param>
    /// <param name="e">El clic.</param>
    private void AlBorrarBusqueda(object sender, RoutedEventArgs e)
    {
        _busqueda.Clear();
        _busqueda.Focus();
    }

    /// <summary>Maneja Flecha abajo, Enter y Escape en el buscador para llegar a un resultado sin el mouse.</summary>
    /// <param name="sender">El buscador.</param>
    /// <param name="e">La tecla apretada.</param>
    private async void AlPresionarTeclaEnBusqueda(object sender, KeyEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.None)
        {
            return;
        }

        switch (e.Key)
        {
            case Key.Down:
                e.Handled = true;
                await PasarDelBuscadorAlArbolAsync(abrirSiEsUnica: false).ConfigureAwait(true);
                break;

            case Key.Enter:
                e.Handled = true;
                await PasarDelBuscadorAlArbolAsync(abrirSiEsUnica: true).ConfigureAwait(true);
                break;

            case Key.Escape:
                e.Handled = true;
                LimpiarOVolverAlArbol();
                break;
        }
    }

    /// <summary>Aplica la búsqueda pendiente y pasa el foco al primer resultado, o abre la conexión si el filtro dejó una sola.</summary>
    /// <param name="abrirSiEsUnica">Verdadero para abrir la conexión cuando el filtro dejó exactamente una.</param>
    private async Task PasarDelBuscadorAlArbolAsync(bool abrirSiEsUnica)
    {
        if (_esperaBusqueda is { IsEnabled: true })
        {
            _esperaBusqueda.Stop();
            await RefrescarArbolAsync(_busqueda.Text).ConfigureAwait(true);
        }

        var conectables = NodoArbol.Conectables(_raiz);

        if (abrirSiEsUnica
            && HayFiltro(_busqueda.Text, _filtroRapido)
            && conectables is [{ Conexion: { } unica }])
        {
            AbrirSesion(unica);
            return;
        }

        PasarElFocoAlArbol(prefiereLoElegido: false);
    }

    /// <summary>Con texto en el buscador lo borra; con el buscador vacío devuelve el foco al árbol.</summary>
    private void LimpiarOVolverAlArbol()
    {
        if (_busqueda.Text.Length > 0)
        {
            _busqueda.Clear();
            return;
        }

        PasarElFocoAlArbol(prefiereLoElegido: true);
    }

    /// <summary>Pasa el foco del teclado al árbol, sobre lo elegido o, si no hay, sobre la primera conexión a la vista.</summary>
    /// <param name="prefiereLoElegido">Verdadero para volver a lo que estaba elegido antes que a la primera conexión.</param>
    /// <returns>Verdadero si algún nodo recibió el foco.</returns>
    private bool PasarElFocoAlArbol(bool prefiereLoElegido)
    {
        NodoArbol?[] candidatos =
        [
            prefiereLoElegido ? Elegido : null,
            NodoArbol.PrimeraConectableVisible(_raiz),
            NodoArbol.Visibles(_raiz).FirstOrDefault(),
        ];

        return candidatos.OfType<NodoArbol>().Any(EnfocarNodo);
    }

    /// <summary>Elige el nodo, lo trae a la vista y le da el foco del teclado.</summary>
    /// <param name="nodo">El nodo del árbol.</param>
    /// <returns>Falso si el nodo no tiene contenedor en pantalla.</returns>
    private bool EnfocarNodo(NodoArbol nodo)
    {
        _arbol.UpdateLayout();

        if (ContenedorDe(nodo) is not { } contenedor)
        {
            return false;
        }

        contenedor.IsSelected = true;
        contenedor.BringIntoView();

        return contenedor.Focus();
    }

    /// <summary>El elemento visual del árbol que muestra al nodo.</summary>
    /// <param name="nodo">El nodo del árbol.</param>
    /// <returns>El contenedor, o <c>null</c> si el nodo no está en pantalla.</returns>
    private TreeViewItem? ContenedorDe(NodoArbol nodo)
    {
        var camino = new Stack<NodoArbol>();

        for (var actual = nodo; actual is not null; actual = actual.Padre)
        {
            camino.Push(actual);
        }

        ItemsControl nivel = _arbol;
        TreeViewItem? contenedor = null;

        foreach (var paso in camino)
        {
            contenedor = nivel.ItemContainerGenerator.ContainerFromItem(paso) as TreeViewItem;

            if (contenedor is null)
            {
                return null;
            }

            nivel = contenedor;
        }

        return contenedor;
    }
}
