using CafManagerConection.App.Views;

namespace CafManagerConection.App.Tests.Views;

public sealed class FavoritaDesdeElMenuTests
{
    [Fact]
    public void Una_conexion_que_no_es_favorita_ofrece_marcarla() =>
        Assert.Equal("Marcar como favorita", MainWindow.TextoDeFavorita(esFavorita: false));

    [Fact]
    public void Una_favorita_ofrece_quitarla() =>
        Assert.Equal("Quitar de favoritas", MainWindow.TextoDeFavorita(esFavorita: true));

    [Fact]
    public void Las_dos_ramas_de_conexion_ofrecen_el_item_con_el_icono_de_favorito()
    {
        var codigo = FuenteDeLaAplicacion.Leer("Views/MainWindow.Acciones.cs");
        var inicio = codigo.IndexOf("private ContextMenu ArmarMenu(", StringComparison.Ordinal);
        var fin = codigo.IndexOf("private MenuItem MenuDeEtiquetas(", StringComparison.Ordinal);
        var menu = codigo[inicio..fin];

        var web = menu[menu.IndexOf("Protocolo: Protocol.Web", StringComparison.Ordinal)..];
        var rdpYSsh = menu[menu.IndexOf("Conexion: { } conexion }:", StringComparison.Ordinal)..];

        Assert.Contains("TextoDeFavorita(web.IsFavorite)", web[..web.IndexOf("break;", StringComparison.Ordinal)], StringComparison.Ordinal);
        Assert.Contains("TextoDeFavorita(conexion.IsFavorite)", rdpYSsh[..rdpYSsh.IndexOf("break;", StringComparison.Ordinal)], StringComparison.Ordinal);
        Assert.Equal(2, Contar(menu, "IconosDeLaInterfaz.Favorito"));
    }

    [Fact]
    public void El_cambio_usa_la_operacion_puntual_del_servicio_y_refresca_el_arbol()
    {
        var codigo = FuenteDeLaAplicacion.Leer("Views/MainWindow.Acciones.cs");
        var desde = codigo.IndexOf("private async Task CambiarFavoritaAsync(", StringComparison.Ordinal);
        var cuerpo = codigo[desde..codigo.IndexOf("\n    }", desde, StringComparison.Ordinal)];

        Assert.Contains("_root.ConnectionService", cuerpo, StringComparison.Ordinal);
        Assert.Contains("SetFavoriteAsync(nodo.Id, favorita)", cuerpo, StringComparison.Ordinal);
        Assert.Contains("AvisarSiFallo(resultado", cuerpo, StringComparison.Ordinal);
        Assert.Contains("RefrescarArbolAsync(_busqueda.Text)", cuerpo, StringComparison.Ordinal);
    }

    /// <summary>Cuenta cuántas veces aparece un texto.</summary>
    /// <param name="texto">Donde se busca.</param>
    /// <param name="buscado">Lo que se busca.</param>
    private static int Contar(string texto, string buscado)
    {
        var cuenta = 0;
        var desde = 0;

        while ((desde = texto.IndexOf(buscado, desde, StringComparison.Ordinal)) >= 0)
        {
            cuenta++;
            desde += buscado.Length;
        }

        return cuenta;
    }
}
