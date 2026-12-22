using CafManagerConection.Domain.Connections;
using CafManagerConection.UseCases.Abstractions;
using CafManagerConection.UseCases.Connections;
using CafManagerConection.UseCases.Folders;
using NSubstitute;

namespace CafManagerConection.UseCases.Tests.Folders;

public sealed class ActualizarAjustesDeCarpetaTests
{
    private readonly IFolderRepository _carpetas = Substitute.For<IFolderRepository>();
    private readonly IConnectionRepository _conexiones = Substitute.For<IConnectionRepository>();
    private readonly ICredentialStore _credenciales = Substitute.For<ICredentialStore>();

    private FolderService Servicio() => new(_carpetas, _conexiones, _credenciales);

    private static Folder ConAjustes(FolderSettings ajustes) =>
        new(Guid.NewGuid(), "Produccion") { Settings = ajustes };

    [Fact]
    public async Task Unos_ajustes_en_rango_se_guardan_y_devuelven_exito()
    {
        var carpeta = ConAjustes(new FolderSettings { SshPort = 2222, SshKeepAliveSeconds = 30 });

        var resultado = await Servicio().UpdateSettingsAsync(carpeta);

        Assert.True(resultado.Success);
        await _carpetas.Received(1).UpdateAsync(carpeta, Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(65536)]
    [InlineData(-1)]
    public async Task Un_puerto_fuera_de_rango_devuelve_el_motivo_en_espanol_sin_tocar_la_base(int puerto)
    {
        var carpeta = ConAjustes(new FolderSettings { RdpPort = puerto });

        var resultado = await Servicio().UpdateSettingsAsync(carpeta);

        Assert.False(resultado.Success);
        Assert.Contains("El puerto de Rdp debe estar entre 1 y 65535.", resultado.ErrorMessage, StringComparison.Ordinal);
        await _carpetas.DidNotReceive().UpdateAsync(Arg.Any<Folder>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task El_mensaje_de_rango_no_arrastra_el_sufijo_tecnico_de_la_excepcion()
    {
        var carpeta = ConAjustes(new FolderSettings { WebPort = 70000 });

        var resultado = await Servicio().UpdateSettingsAsync(carpeta);

        Assert.DoesNotContain("Parameter", resultado.ErrorMessage, StringComparison.Ordinal);
        Assert.DoesNotContain("Actual value", resultado.ErrorMessage, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Un_keep_alive_fuera_de_rango_devuelve_el_mismo_texto_que_los_editores()
    {
        var carpeta = ConAjustes(new FolderSettings { SshKeepAliveSeconds = 99999 });

        var resultado = await Servicio().UpdateSettingsAsync(carpeta);

        Assert.False(resultado.Success);
        Assert.Equal(ConnectionValidator.MensajeDeKeepAlive, resultado.ErrorMessage);
        await _carpetas.DidNotReceive().UpdateAsync(Arg.Any<Folder>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Una_carpeta_nula_sigue_siendo_un_defecto_de_programacion()
    {
        await Assert.ThrowsAsync<ArgumentNullException>(() => Servicio().UpdateSettingsAsync(null!));
    }
}
