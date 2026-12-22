using CafManagerConection.Domain.Settings;
using CafManagerConection.Infrastructure.Database;

namespace CafManagerConection.Infrastructure.Tests.Database;

/// <summary>Lectura de las preferencias del terminal, con el historial acotado al tope.</summary>
public sealed class AjustesDelTerminalTests
{
    private static async Task<(SettingsStore Almacen, AppSettingsService Servicio)> PrepararAsync(TempDatabase db)
    {
        await db.CreateInitializer().InitializeAsync();

        var almacen = new SettingsStore(db.Factory);

        return (almacen, new AppSettingsService(almacen));
    }

    [Fact]
    public async Task Un_historial_absurdo_ya_guardado_se_acota_al_leerlo()
    {
        using var db = new TempDatabase();
        var (almacen, servicio) = await PrepararAsync(db);
        await almacen.SetAsync(SettingKeys.TerminalScrollbackLines, "2000000000");

        var leido = await servicio.GetTerminalPreferencesAsync();

        Assert.Equal(TerminalPreferences.MaximoDeHistorial, leido.ScrollbackLines);
    }

    [Fact]
    public async Task Acotar_al_leer_no_reescribe_el_valor_guardado()
    {
        using var db = new TempDatabase();
        var (almacen, servicio) = await PrepararAsync(db);
        await almacen.SetAsync(SettingKeys.TerminalScrollbackLines, "2000000000");

        await servicio.GetTerminalPreferencesAsync();

        var guardados = await almacen.GetAllAsync();

        Assert.Equal("2000000000", guardados[SettingKeys.TerminalScrollbackLines]);
    }

    [Fact]
    public async Task Un_historial_dentro_del_tope_se_lee_tal_cual()
    {
        using var db = new TempDatabase();
        var (almacen, servicio) = await PrepararAsync(db);
        await almacen.SetAsync(SettingKeys.TerminalScrollbackLines, "5000");

        var leido = await servicio.GetTerminalPreferencesAsync();

        Assert.Equal(5000, leido.ScrollbackLines);
    }

    [Fact]
    public async Task Un_historial_negativo_se_lee_como_cero()
    {
        using var db = new TempDatabase();
        var (almacen, servicio) = await PrepararAsync(db);
        await almacen.SetAsync(SettingKeys.TerminalScrollbackLines, "-30");

        var leido = await servicio.GetTerminalPreferencesAsync();

        Assert.Equal(0, leido.ScrollbackLines);
    }

    [Fact]
    public async Task Sin_nada_guardado_se_usa_el_valor_por_omision()
    {
        using var db = new TempDatabase();
        var (_, servicio) = await PrepararAsync(db);

        var leido = await servicio.GetTerminalPreferencesAsync();

        Assert.Equal(TerminalPreferences.Default.ScrollbackLines, leido.ScrollbackLines);
    }

    [Fact]
    public async Task Un_historial_dentro_del_tope_sobrevive_a_guardar_y_leer()
    {
        using var db = new TempDatabase();
        var (_, servicio) = await PrepararAsync(db);

        await servicio.SaveTerminalPreferencesAsync(TerminalPreferences.Default with { ScrollbackLines = 25_000 });

        var leido = await servicio.GetTerminalPreferencesAsync();

        Assert.Equal(25_000, leido.ScrollbackLines);
    }
}
