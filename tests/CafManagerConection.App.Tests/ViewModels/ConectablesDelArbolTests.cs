using CafManagerConection.App.ViewModels;
using CafManagerConection.Domain.Connections;
using CafManagerConection.UseCases.Connections;

namespace CafManagerConection.App.Tests.ViewModels;

/// <summary>Qué nodos del árbol se ven y cuáles se pueden abrir, para llegar a un resultado con el teclado.</summary>
public sealed class ConectablesDelArbolTests
{
    private static NodoArbol Carpeta(string nombre, bool expandida = true)
    {
        var nodo = NodoArbol.Carpeta(new Folder(Guid.NewGuid(), nombre));
        nodo.Expandido = expandida;

        return nodo;
    }

    private static NodoArbol Conexion(string nombre) =>
        NodoArbol.Conectable(new ConnectionSummary(
            Guid.NewGuid(),
            FolderId: null,
            Name: nombre,
            Protocol: Protocol.Ssh,
            Host: "192.0.2.10",
            EffectivePort: 22,
            EffectiveUserName: null,
            LastConnectedAt: null,
            SortOrder: 0));

    private static NodoArbol Con(NodoArbol padre, params NodoArbol[] hijos)
    {
        foreach (var hijo in hijos)
        {
            padre.Agregar(hijo);
        }

        return padre;
    }

    [Fact]
    public void Las_conectables_salen_en_el_orden_del_arbol_y_sin_carpetas()
    {
        var a = Conexion("A");
        var b = Conexion("B");
        var c = Conexion("C");

        var raices = new[] { Con(Carpeta("Uno"), a, Con(Carpeta("Dos"), b)), c };

        Assert.Equal(new[] { a, b, c }, NodoArbol.Conectables(raices).ToArray());
    }

    [Fact]
    public void Las_conectables_incluyen_las_de_una_carpeta_cerrada()
    {
        var oculta = Conexion("Oculta");

        var raices = new[] { Con(Carpeta("Cerrada", expandida: false), oculta) };

        Assert.Equal(new[] { oculta }, NodoArbol.Conectables(raices).ToArray());
    }

    [Fact]
    public void Sin_nodos_no_hay_conectables()
    {
        Assert.Empty(NodoArbol.Conectables(Array.Empty<NodoArbol>()));
    }

    [Fact]
    public void La_primera_conectable_visible_salta_las_carpetas()
    {
        var primera = Conexion("Primera");

        var raices = new[]
        {
            Con(Carpeta("Uno"), Con(Carpeta("Dos"), primera), Conexion("Segunda")),
        };

        Assert.Same(primera, NodoArbol.PrimeraConectableVisible(raices));
    }

    [Fact]
    public void Una_carpeta_cerrada_no_aporta_sus_conexiones_a_las_visibles()
    {
        var oculta = Conexion("Oculta");
        var visible = Conexion("Visible");

        var raices = new[] { Con(Carpeta("Cerrada", expandida: false), oculta), visible };

        Assert.Same(visible, NodoArbol.PrimeraConectableVisible(raices));
    }

    [Fact]
    public void Si_todo_esta_cerrado_no_hay_conectable_visible()
    {
        var raices = new[] { Con(Carpeta("Cerrada", expandida: false), Conexion("Oculta")) };

        Assert.Null(NodoArbol.PrimeraConectableVisible(raices));
    }

    [Fact]
    public void Los_visibles_respetan_el_orden_y_dejan_afuera_lo_que_cuelga_de_un_cerrado()
    {
        var abierta = Carpeta("Abierta");
        var cerrada = Carpeta("Cerrada", expandida: false);
        var dentroDeAbierta = Conexion("Dentro");
        var dentroDeCerrada = Conexion("Escondida");

        var raices = new[] { Con(abierta, dentroDeAbierta), Con(cerrada, dentroDeCerrada) };

        Assert.Equal(new[] { abierta, dentroDeAbierta, cerrada }, NodoArbol.Visibles(raices).ToArray());
    }
}
