using CafManagerConection.Domain.Connections;
using CafManagerConection.Ssh;

namespace CafManagerConection.Ssh.Tests;

public sealed class DescargaConservaLaCopiaLocalTests : IDisposable
{
    private readonly string _carpeta = Directory.CreateTempSubdirectory("cmc-descarga").FullName;

    public void Dispose()
    {
        foreach (var archivo in Directory.EnumerateFiles(_carpeta))
        {
            File.SetAttributes(archivo, FileAttributes.Normal);
        }

        Directory.Delete(_carpeta, recursive: true);
    }

    private static SshSessionRequest Pedido() => new(
        Guid.NewGuid(),
        "192.0.2.30",
        22,
        "prueba",
        SshAuthMethod.Password,
        null,
        null,
        0,
        80,
        24,
        5);

    private static RemoteFileSession SesionSinConexion() =>
        new(Pedido(), new ServidorDePrueba.AceptaTodo(), null);

    private static RemoteFileSession SesionReal() => new(
        ServidorDePrueba.Pedido(),
        new ServidorDePrueba.AceptaTodo(),
        ServidorDePrueba.Credencial());

    private string CopiaLocal(string contenido = "copia buena")
    {
        var ruta = Path.Combine(_carpeta, "config.json");
        File.WriteAllText(ruta, contenido);

        return ruta;
    }

    [Fact]
    public async Task Una_descarga_que_falla_antes_de_crear_el_archivo_deja_la_copia_local_intacta()
    {
        var local = CopiaLocal();
        await using var sesion = SesionSinConexion();

        var resultado = await sesion.DownloadAsync("/srv/config.json", local);

        Assert.False(resultado.Success);
        Assert.Equal("copia buena", File.ReadAllText(local));
        Assert.Equal([local], Directory.GetFiles(_carpeta));
    }

    [Fact]
    public async Task Una_descarga_fallida_sobre_un_destino_de_solo_lectura_devuelve_un_resultado_sin_lanzar()
    {
        var local = CopiaLocal();
        File.SetAttributes(local, FileAttributes.ReadOnly);
        await using var sesion = SesionSinConexion();

        var resultado = await sesion.DownloadAsync("/srv/config.json", local);

        Assert.False(resultado.Success);
        Assert.NotNull(resultado.Error);
        Assert.Equal("copia buena", File.ReadAllText(local));
    }

    [Fact]
    public async Task Una_descarga_cancelada_antes_de_empezar_deja_la_copia_local_intacta()
    {
        var local = CopiaLocal();
        await using var sesion = SesionSinConexion();
        using var cancelacion = new CancellationTokenSource();
        await cancelacion.CancelAsync();

        var resultado = await sesion.DownloadAsync("/srv/config.json", local, null, cancelacion.Token);

        Assert.False(resultado.Success);
        Assert.Equal("Cancelado.", resultado.Error);
        Assert.Equal("copia buena", File.ReadAllText(local));
        Assert.Equal([local], Directory.GetFiles(_carpeta));
    }

    [Fact]
    public void Un_permiso_denegado_del_disco_local_se_traduce_con_la_ruta_local() =>
        Assert.Equal(
            @"Sin permisos sobre D:\bajadas\config.json.",
            RemoteFileSession.Traducir(
                new UnauthorizedAccessException("denegado"), @"D:\bajadas\config.json"));

    [PruebaDeIntegracionSsh]
    public async Task Bajar_sobre_un_destino_de_solo_lectura_devuelve_el_error_y_conserva_el_contenido()
    {
        await using var sesion = SesionReal();
        Assert.Null(await sesion.ConnectAsync());

        var remoto = RutaRemota.Combinar(sesion.HomeDirectory, "cmc-prueba-" + Guid.NewGuid() + ".txt");
        var origen = Path.Combine(_carpeta, "origen.txt");
        await File.WriteAllTextAsync(origen, "contenido remoto");

        var local = CopiaLocal();
        File.SetAttributes(local, FileAttributes.ReadOnly);

        try
        {
            Assert.True((await sesion.UploadAsync(origen, remoto)).Success);

            var resultado = await sesion.DownloadAsync(remoto, local);

            Assert.False(resultado.Success);
            Assert.Equal("copia buena", File.ReadAllText(local));
            Assert.DoesNotContain(
                Directory.GetFiles(_carpeta),
                archivo => archivo.EndsWith(".parte", StringComparison.Ordinal));
        }
        finally
        {
            await sesion.DeleteAsync(remoto, isDirectory: false);
        }
    }

    [PruebaDeIntegracionSsh]
    public async Task Bajar_un_archivo_remoto_que_no_existe_conserva_la_copia_local()
    {
        await using var sesion = SesionReal();
        Assert.Null(await sesion.ConnectAsync());

        var local = CopiaLocal();

        var resultado = await sesion.DownloadAsync(
            RutaRemota.Combinar(sesion.HomeDirectory, "cmc-no-existe-" + Guid.NewGuid()), local);

        Assert.False(resultado.Success);
        Assert.Equal("copia buena", File.ReadAllText(local));
    }
}

public sealed class NombreSinPisarTests
{
    private static readonly DateTimeOffset Instante = new(2026, 12, 21, 10, 30, 5, TimeSpan.Zero);

    [Theory]
    [InlineData("informe.txt", "informe (20261221-103005).txt")]
    [InlineData("backup.tar.gz", "backup.tar (20261221-103005).gz")]
    [InlineData("LEEME", "LEEME (20261221-103005)")]
    public void El_sello_va_antes_de_la_extension(string nombre, string esperado) =>
        Assert.Equal(esperado, NombreSinPisar.Para(nombre, Instante));
}
