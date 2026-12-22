using System.Text.RegularExpressions;

namespace CafManagerConection.Domain.Tests;

// SessionView no se puede instanciar en la suite, así que se lee el texto: lo que se olvida es que
// dos botones contiguos queden con el mismo icono, que una acción que escribe en el servidor salga
// sin preguntar o que un botón nuevo se arme sin su nombre accesible.
public sealed partial class BarraDeSesionTests
{
    private static string Fuente() =>
        File.ReadAllText(Path.Combine(
            Repositorio.Raiz(), "src", "CafManagerConection.App", "Views", "SessionView.Barra.cs"));

    /// <summary>El texto de un método, desde su firma hasta la firma del siguiente.</summary>
    /// <param name="fuente">Contenido del archivo.</param>
    /// <param name="firma">Firma del método que se quiere leer.</param>
    /// <param name="siguiente">Firma del método que viene después.</param>
    private static string Cuerpo(string fuente, string firma, string siguiente)
    {
        var inicio = fuente.IndexOf(firma, StringComparison.Ordinal);

        Assert.True(inicio >= 0, $"No se encontró «{firma}».");

        var fin = fuente.IndexOf(siguiente, inicio, StringComparison.Ordinal);

        Assert.True(fin > inicio, $"No se encontró «{siguiente}» después de «{firma}».");

        return fuente[inicio..fin];
    }

    [Fact]
    public void Ningun_boton_de_la_barra_repite_el_icono_de_otro()
    {
        var cuerpo = Cuerpo(Fuente(), "private void Armar()", "private void AgregarSeparador()");

        var usados = IconoUsado().Matches(cuerpo).Select(m => m.Groups[1].Value).ToList();

        Assert.NotEmpty(usados);
        Assert.Equal(usados.Count, usados.Distinct().Count());
    }

    [Fact]
    public void Volver_a_pedir_la_contrasena_de_sudo_tiene_icono_propio()
    {
        var cuerpo = Cuerpo(Fuente(), "private void Armar()", "private void AgregarSeparador()");

        Assert.Contains("IconosDeLaInterfaz.ContrasenaDeSudo", cuerpo, StringComparison.Ordinal);
        Assert.Contains("IconosDeLaInterfaz.Elevar", cuerpo, StringComparison.Ordinal);
    }

    [Fact]
    public void Un_separador_divide_lo_inocuo_de_lo_que_corta_o_escribe_en_el_servidor()
    {
        var cuerpo = Cuerpo(Fuente(), "private void Armar()", "private void AgregarSeparador()");

        var inocuo = cuerpo.IndexOf("IconosDeLaInterfaz.Restablecer", StringComparison.Ordinal);
        var separador = cuerpo.IndexOf("AgregarSeparador()", StringComparison.Ordinal);
        var riesgoso = cuerpo.IndexOf("IconosDeLaInterfaz.Reconectar", StringComparison.Ordinal);

        Assert.True(inocuo >= 0 && separador > inocuo && riesgoso > separador);
    }

    [Fact]
    public void Elevar_pregunta_antes_de_escribir_en_la_sesion()
    {
        var cuerpo = Cuerpo(Fuente(), "private void ElevarShell()", "private bool ConfirmarElevacion()");

        var pregunta = cuerpo.IndexOf("ConfirmarElevacion()", StringComparison.Ordinal);
        var envio = cuerpo.IndexOf(".Send(", StringComparison.Ordinal);

        Assert.True(pregunta >= 0 && envio > pregunta);
    }

    [Fact]
    public void La_confirmacion_de_elevar_muestra_el_comando_que_se_escribe()
    {
        var fuente = Fuente();

        Assert.Contains("const string ComandoDeElevacion = \"sudo -i\"", fuente, StringComparison.Ordinal);

        var cuerpo = fuente[fuente.IndexOf("private bool ConfirmarElevacion()", StringComparison.Ordinal)..];

        Assert.Contains("{ComandoDeElevacion}", cuerpo[..cuerpo.IndexOf("\"Elevar\"", StringComparison.Ordinal)],
            StringComparison.Ordinal);
    }

    [Fact]
    public void Cada_boton_de_la_barra_toma_su_ayuda_como_nombre_accesible_y_con_la_demora_de_los_paneles()
    {
        var cuerpo = Cuerpo(Fuente(), "private void Agregar(string icono", "private void CopiarTodo()");

        Assert.Contains("AutomationProperties.SetName(boton, ayuda)", cuerpo, StringComparison.Ordinal);
        Assert.Contains("SetInitialShowDelay(boton, Panels.PanelInventario.DemoraDeLaAyuda)", cuerpo,
            StringComparison.Ordinal);
    }

    [GeneratedRegex(@"IconosDeLaInterfaz\.(\w+)")]
    private static partial Regex IconoUsado();
}
