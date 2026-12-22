using CafManagerConection.App.Services;
using CafManagerConection.Domain.Settings;
using Microsoft.Win32;

namespace CafManagerConection.App.Tests.Services;

public sealed class TemasTests
{
    [Theory]
    [InlineData(AppTheme.System, UserPreferenceCategory.General, false, true, true)]
    [InlineData(AppTheme.System, UserPreferenceCategory.General, true, false, true)]
    [InlineData(AppTheme.System, UserPreferenceCategory.General, true, true, false)]
    [InlineData(AppTheme.System, UserPreferenceCategory.General, false, false, false)]
    [InlineData(AppTheme.System, UserPreferenceCategory.Window, false, true, false)]
    [InlineData(AppTheme.System, UserPreferenceCategory.Color, false, true, false)]
    [InlineData(AppTheme.Light, UserPreferenceCategory.General, false, true, false)]
    [InlineData(AppTheme.Dark, UserPreferenceCategory.General, true, false, false)]
    public void Windows_obliga_a_reaplicar_el_tema_solo_si_la_preferencia_lo_acompana_y_su_modo_cambio(
        AppTheme preferencia,
        UserPreferenceCategory categoria,
        bool oscuroAplicado,
        bool windowsOscuro,
        bool esperado)
    {
        Assert.Equal(
            esperado,
            Temas.DebeReaplicar(preferencia, categoria, oscuroAplicado, windowsOscuro));
    }

    [Fact]
    public void La_ayuda_del_tema_claro_dice_cual_esta_activo_y_que_un_clic_lo_cambia() =>
        Assert.Equal("Tema: claro. Un clic lo cambia.", Temas.Ayuda(AppTheme.Light, oscuro: false));

    [Fact]
    public void La_ayuda_del_tema_oscuro_ignora_lo_que_diga_Windows() =>
        Assert.Equal("Tema: oscuro. Un clic lo cambia.", Temas.Ayuda(AppTheme.Dark, oscuro: false));

    [Theory]
    [InlineData(true, "Tema: acompañar a Windows (ahora oscuro). Un clic lo cambia.")]
    [InlineData(false, "Tema: acompañar a Windows (ahora claro). Un clic lo cambia.")]
    public void La_ayuda_de_acompanar_a_Windows_dice_que_tema_quedo_aplicado(bool oscuro, string esperado) =>
        Assert.Equal(esperado, Temas.Ayuda(AppTheme.System, oscuro));

    [Fact]
    public void La_ventana_principal_escucha_a_Windows_y_deja_de_hacerlo_al_cerrarse()
    {
        var codigo = FuenteDeLaAplicacion.Leer("Views/MainWindow.xaml.cs");

        Assert.Contains("Temas.EscucharACambiosDeWindows();", codigo, StringComparison.Ordinal);

        var alCerrarse = codigo[codigo.IndexOf("Closed += (_, _) =>", StringComparison.Ordinal)..];

        Assert.Contains(
            "Temas.DejarDeEscucharACambiosDeWindows();",
            alCerrarse[..alCerrarse.IndexOf("};", StringComparison.Ordinal)],
            StringComparison.Ordinal);
    }

    [Fact]
    public void Aplicar_un_tema_actualiza_la_ayuda_del_boton()
    {
        var codigo = FuenteDeLaAplicacion.Leer("Views/MainWindow.xaml.cs");
        var desde = codigo.IndexOf("private void AlAplicarElTema()", StringComparison.Ordinal);
        var manejador = codigo[desde..codigo.IndexOf('}', desde)];

        Assert.Contains(
            "_botonTema.ToolTip = Temas.Ayuda(Temas.Actual, Temas.EsOscuro);",
            manejador,
            StringComparison.Ordinal);
    }
}
