using CafManagerConection.App.Views;

namespace CafManagerConection.App.Tests.Views;

public sealed class ConservarLoEscritoTrasUnGuardadoFallidoTests
{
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
    public void Pegar_una_clave_no_limpia_el_campo_en_un_finally()
    {
        var cuerpo = Cuerpo(
            FuenteDeLaAplicacion.Leer("Views/PastePrivateKeyWindow.xaml.cs"),
            "private void AlGuardar(");

        Assert.DoesNotContain("finally", cuerpo, StringComparison.Ordinal);
    }

    [Fact]
    public void Pegar_una_clave_limpia_el_campo_solo_al_guardar_con_exito()
    {
        var cuerpo = Cuerpo(
            FuenteDeLaAplicacion.Leer("Views/PastePrivateKeyWindow.xaml.cs"),
            "private void AlGuardar(");

        var guardado = cuerpo.IndexOf("_escritor.Guardar(", StringComparison.Ordinal);
        var limpieza = cuerpo.IndexOf("_pegado.Clear();", StringComparison.Ordinal);
        var cierre = cuerpo.IndexOf("DialogResult = true;", StringComparison.Ordinal);

        Assert.True(guardado >= 0 && limpieza > guardado, "El campo se limpia antes de guardar.");
        Assert.True(cierre > limpieza, "El campo se limpia después de cerrar con resultado afirmativo.");
        Assert.Equal(cuerpo.LastIndexOf("_pegado.Clear();", StringComparison.Ordinal), limpieza);
    }

    [Fact]
    public void Pegar_una_clave_no_muestra_el_texto_crudo_de_la_excepcion()
    {
        var cuerpo = Cuerpo(
            FuenteDeLaAplicacion.Leer("Views/PastePrivateKeyWindow.xaml.cs"),
            "private void AlGuardar(");

        Assert.DoesNotContain("ex.Message", cuerpo, StringComparison.Ordinal);
        Assert.Contains("Logger.TechnicalError", cuerpo, StringComparison.Ordinal);
    }

    [Fact]
    public void Pegar_una_clave_con_un_nombre_ya_usado_dice_que_elija_otro_antes_de_escribir()
    {
        var cuerpo = Cuerpo(
            FuenteDeLaAplicacion.Leer("Views/PastePrivateKeyWindow.xaml.cs"),
            "private void AlGuardar(");

        var existe = cuerpo.IndexOf("ExisteElArchivo(nombre)", StringComparison.Ordinal);
        var escritura = cuerpo.IndexOf("_escritor.Guardar(", StringComparison.Ordinal);

        Assert.True(existe >= 0 && escritura > existe, "El nombre repetido se descubre después de escribir.");
        Assert.Contains("Elegí otro nombre.", cuerpo, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Views/ConnectionEditorWindow.xaml.cs", "private async void AlGuardar(")]
    [InlineData("Views/FolderSettingsWindow.xaml.cs", "private async void AlGuardar(")]
    public void Los_editores_no_vacian_las_contrasenas_en_un_finally(string relativa, string firma)
    {
        var cuerpo = Cuerpo(FuenteDeLaAplicacion.Leer(relativa), firma);

        Assert.DoesNotContain("finally", cuerpo, StringComparison.Ordinal);
        Assert.DoesNotContain(".Clear()", cuerpo, StringComparison.Ordinal);
    }

    [Fact]
    public void El_editor_de_conexion_limpia_la_contrasena_al_cerrarse()
    {
        var cuerpo = Cuerpo(
            FuenteDeLaAplicacion.Leer("Views/ConnectionEditorWindow.xaml.cs"),
            "protected override void OnClosed(");

        Assert.Contains("_clave.Clear();", cuerpo, StringComparison.Ordinal);
    }

    [Fact]
    public void El_editor_de_carpeta_limpia_las_tres_contrasenas_al_cerrarse()
    {
        var cuerpo = Cuerpo(
            FuenteDeLaAplicacion.Leer("Views/FolderSettingsWindow.xaml.cs"),
            "protected override void OnClosed(");

        Assert.Contains("_claveRdp.Clear();", cuerpo, StringComparison.Ordinal);
        Assert.Contains("_claveSsh.Clear();", cuerpo, StringComparison.Ordinal);
        Assert.Contains("_claveWeb.Clear();", cuerpo, StringComparison.Ordinal);
    }

    [Fact]
    public void Los_dos_editores_muestran_el_mismo_texto_fijo_ante_un_error_inesperado()
    {
        var conexion = Cuerpo(
            FuenteDeLaAplicacion.Leer("Views/ConnectionEditorWindow.xaml.cs"),
            "private async void AlGuardar(");
        var carpeta = Cuerpo(
            FuenteDeLaAplicacion.Leer("Views/FolderSettingsWindow.xaml.cs"),
            "private async void AlGuardar(");

        Assert.Contains("MostrarError(MensajeDeGuardadoFallido);", conexion, StringComparison.Ordinal);
        Assert.Contains(
            "MostrarError(ConnectionEditorWindow.MensajeDeGuardadoFallido);",
            carpeta,
            StringComparison.Ordinal);
        Assert.DoesNotContain("ex.Message", conexion, StringComparison.Ordinal);
        Assert.DoesNotContain("ex.Message", carpeta, StringComparison.Ordinal);
    }

    [Fact]
    public void El_texto_fijo_es_neutro_en_espanol_y_manda_el_detalle_al_registro()
    {
        var mensaje = ConnectionEditorWindow.MensajeDeGuardadoFallido;

        Assert.DoesNotContain("conexión", mensaje, StringComparison.Ordinal);
        Assert.DoesNotContain("{", mensaje, StringComparison.Ordinal);
        Assert.EndsWith("registro.", mensaje, StringComparison.Ordinal);
    }

    [Fact]
    public void El_editor_de_carpeta_muestra_el_motivo_de_rango_que_devuelve_el_caso_de_uso()
    {
        var cuerpo = Cuerpo(
            FuenteDeLaAplicacion.Leer("Views/FolderSettingsWindow.xaml.cs"),
            "private async void AlGuardar(");

        var llamada = cuerpo.IndexOf("var guardado = await _root.FolderService.UpdateSettingsAsync(", StringComparison.Ordinal);
        var rechazo = cuerpo.IndexOf("MostrarError(guardado.ErrorMessage", StringComparison.Ordinal);

        Assert.True(llamada >= 0 && rechazo > llamada, "El rechazo del caso de uso no se muestra.");
        Assert.DoesNotContain("ArgumentOutOfRangeException", cuerpo, StringComparison.Ordinal);
    }

    [Fact]
    public void Un_guardado_fallido_de_la_carpeta_borra_del_vault_las_contrasenas_que_acababa_de_crear()
    {
        var cuerpo = Cuerpo(
            FuenteDeLaAplicacion.Leer("Views/FolderSettingsWindow.xaml.cs"),
            "private async void AlGuardar(");

        var descartes = cuerpo.Split("DescartarCredencialesNuevasAsync(clavesNuevas)").Length - 1;

        Assert.Equal(2, descartes);
    }
}
