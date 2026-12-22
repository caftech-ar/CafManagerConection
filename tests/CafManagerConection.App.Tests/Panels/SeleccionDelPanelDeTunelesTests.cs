using System.Xml.Linq;
using CafManagerConection.App.Panels;

namespace CafManagerConection.App.Tests.Panels;

public sealed class SeleccionDelPanelDeTunelesTests
{
    private const string NombresXaml = "http://schemas.microsoft.com/winfx/2006/xaml";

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

    [Fact]
    public void Un_tunel_detenido_elegido_habilita_Levantar_y_Quitar_pero_no_Bajar()
    {
        var acciones = TunnelsPanel.AccionesPara(hayElegido: true, activo: false);

        Assert.True(acciones.Levantar);
        Assert.False(acciones.Bajar);
        Assert.True(acciones.Quitar);
    }

    [Fact]
    public void Un_tunel_activo_elegido_habilita_Bajar_y_Quitar_pero_no_Levantar()
    {
        var acciones = TunnelsPanel.AccionesPara(hayElegido: true, activo: true);

        Assert.False(acciones.Levantar);
        Assert.True(acciones.Bajar);
        Assert.True(acciones.Quitar);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Sin_fila_elegida_ninguna_accion_queda_habilitada(bool activo)
    {
        var acciones = TunnelsPanel.AccionesPara(hayElegido: false, activo: activo);

        Assert.False(acciones.Levantar);
        Assert.False(acciones.Bajar);
        Assert.False(acciones.Quitar);
    }

    [Fact]
    public void Los_botones_de_estado_nacen_deshabilitados_y_con_nombre()
    {
        var raiz = XDocument.Parse(FuenteDeLaAplicacion.Leer("Panels/TunnelsPanel.xaml")).Root!;

        foreach (var nombre in new[] { "_levantar", "_bajar", "_quitar" })
        {
            var boton = raiz.Descendants()
                .Single(e => (string?)e.Attribute(XName.Get("Name", NombresXaml)) == nombre);

            Assert.Equal("False", (string?)boton.Attribute("IsEnabled"));
        }
    }

    [Fact]
    public void El_refresco_vuelve_a_elegir_la_fila_por_el_id_del_tunel_antes_de_recalcular_las_acciones()
    {
        var cuerpo = Cuerpo(
            FuenteDeLaAplicacion.Leer("Panels/TunnelsPanel.xaml.cs"),
            "public async Task RefrescarAsync(");

        var guardado = cuerpo.IndexOf("var elegido = (_lista.SelectedItem as Fila)?.Tunel.Id;", StringComparison.Ordinal);
        var nuevaFuente = cuerpo.IndexOf("_lista.ItemsSource = filas;", StringComparison.Ordinal);
        var reeleccion = cuerpo.IndexOf("_lista.SelectedItem = filas.FirstOrDefault(f => f.Tunel.Id == elegido);", StringComparison.Ordinal);
        var acciones = cuerpo.IndexOf("ActualizarAcciones();", StringComparison.Ordinal);

        Assert.True(guardado >= 0, "No se guarda el túnel elegido antes de reemplazar la lista.");
        Assert.True(nuevaFuente > guardado, "La lista se reemplaza antes de guardar lo elegido.");
        Assert.True(reeleccion > nuevaFuente, "La fila no se vuelve a elegir después de reemplazar la lista.");
        Assert.True(acciones > reeleccion, "Las acciones se recalculan antes de volver a elegir.");
    }

    [Fact]
    public void Cambiar_la_seleccion_recalcula_las_acciones_con_el_estado_del_anfitrion()
    {
        var codigo = FuenteDeLaAplicacion.Leer("Panels/TunnelsPanel.xaml.cs");

        Assert.Contains("ActualizarAcciones();", Cuerpo(codigo, "private void AlElegir("), StringComparison.Ordinal);
        Assert.Contains("_host.IsActive(fila.Tunel.Id)", Cuerpo(codigo, "private void ActualizarAcciones("), StringComparison.Ordinal);
    }
}
