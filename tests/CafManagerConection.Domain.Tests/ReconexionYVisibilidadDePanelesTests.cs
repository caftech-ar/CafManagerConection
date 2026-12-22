using System.Text.RegularExpressions;

namespace CafManagerConection.Domain.Tests;

public sealed class ReconexionYVisibilidadDePanelesTests
{
    private static string Fuente(string archivoDeLaApp) =>
        File.ReadAllText(Path.Combine(
                Repositorio.Raiz(), "src", "CafManagerConection.App", archivoDeLaApp))
            .ReplaceLineEndings("\n");

    private static string Bloque(string texto, string firma)
    {
        var inicio = texto.IndexOf(firma, StringComparison.Ordinal);

        Assert.True(inicio >= 0, $"No se encontró «{firma}».");

        var fin = texto.IndexOf("\n    }\n", inicio, StringComparison.Ordinal);

        Assert.True(fin > inicio, $"No se encontró el final de «{firma}».");

        return texto[inicio..fin];
    }

    private static string Expresion(string texto, string firma)
    {
        var inicio = texto.IndexOf(firma, StringComparison.Ordinal);

        Assert.True(inicio >= 0, $"No se encontró «{firma}».");

        var fin = texto.IndexOf(";\n", inicio, StringComparison.Ordinal);

        Assert.True(fin > inicio, $"No se encontró el final de «{firma}».");

        return texto[inicio..fin];
    }

    private static string Descarte() => Bloque(
        Fuente("Views/SessionView.Paneles.cs"),
        "private void DescartarLoArmadoSobreElEjecutor()");

    [Fact]
    public void Reconectar_descarta_lo_armado_sobre_el_ejecutor_anterior()
    {
        var fuente = Fuente("Views/SessionView.xaml.cs");

        Assert.Contains(
            "SoltarLaConexion();", Bloque(fuente, "private void DesarmarParaReconectar()"), StringComparison.Ordinal);
        Assert.Contains(
            "DescartarLoArmadoSobreElEjecutor();", Bloque(fuente, "private void SoltarLaConexion()"), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("_panelProcesos = null;")]
    [InlineData("_monitorDeProcesos = null;")]
    [InlineData("_inventarioPrivilegiado = null;")]
    [InlineData("_puertosConPrivilegios = false;")]
    [InlineData("_escaladaDeSudo = null;")]
    [InlineData("_motivoDeFallo = null;")]
    public void El_descarte_reinicia_cada_campo_construido_sobre_el_ejecutor(string asignacion)
    {
        Assert.Contains(asignacion, Descarte(), StringComparison.Ordinal);
    }

    [Fact]
    public void El_descarte_detiene_el_panel_de_procesos_antes_de_anularlo()
    {
        var cuerpo = Descarte();

        var detiene = cuerpo.IndexOf("_panelProcesos?.Detener()", StringComparison.Ordinal);
        var anula = cuerpo.IndexOf("_panelProcesos = null;", StringComparison.Ordinal);

        Assert.True(detiene >= 0, "El descarte no detiene el panel de procesos.");
        Assert.True(detiene < anula, "El descarte anula el panel de procesos sin detenerlo antes.");
    }

    [Fact]
    public void Todo_lo_que_se_guarda_con_coalescencia_en_los_paneles_se_descarta_al_reconectar()
    {
        var fuente = Fuente("Views/SessionView.Paneles.cs");
        var descarte = Descarte();

        var guardados = Regex.Matches(fuente, @"(_\w+)\s*\?\?=")
            .Select(m => m.Groups[1].Value)
            .Distinct()
            .ToList();

        Assert.NotEmpty(guardados);

        var sinDescartar = guardados
            .Where(campo => !descarte.Contains($"{campo} = null;", StringComparison.Ordinal))
            .ToList();

        Assert.True(
            sinDescartar.Count == 0,
            "Estos campos quedan apuntando al ejecutor anterior tras reconectar: "
            + string.Join(", ", sinDescartar));
    }

    [Fact]
    public void Al_cambiar_la_visibilidad_de_la_pestana_se_ajusta_el_muestreo_de_los_paneles()
    {
        var constructor = Bloque(
            Fuente("Views/SessionView.xaml.cs"), "public SessionView(CompositionRoot root");

        Assert.Contains(
            "IsVisibleChanged += AlCambiarLaVisibilidadDeLaPestana;",
            constructor,
            StringComparison.Ordinal);

        var manejador = Expresion(
            Fuente("Views/SessionView.Paneles.cs"),
            "private void AlCambiarLaVisibilidadDeLaPestana(");

        Assert.Contains("AjustarRelojDeEstado(IsVisible ? _abierto : null)", manejador, StringComparison.Ordinal);
    }

    [Fact]
    public void El_panel_de_procesos_no_se_detiene_por_salir_del_arbol_visual()
    {
        var codigo = Fuente("Panels/ProcesosPanel.xaml.cs");

        Assert.DoesNotContain("Unloaded +=", codigo, StringComparison.Ordinal);
    }

    [Fact]
    public void El_ajuste_del_muestreo_detiene_ambos_paneles_cuando_nada_esta_a_la_vista()
    {
        var cuerpo = Bloque(
            Fuente("Views/SessionView.Paneles.cs"),
            "private void AjustarRelojDeEstado(TipoPanel? visible)");

        Assert.Contains("visible == TipoPanel.Estado", cuerpo, StringComparison.Ordinal);
        Assert.Contains("visible == TipoPanel.Procesos", cuerpo, StringComparison.Ordinal);
        Assert.Contains("estado.Detener()", cuerpo, StringComparison.Ordinal);
        Assert.Contains("procesos.Detener()", cuerpo, StringComparison.Ordinal);
    }
}
