using CafManagerConection.Ssh;

namespace CafManagerConection.Ssh.Tests;

public sealed class DestinoLocalTests : IDisposable
{
    private readonly string _raiz = Directory.CreateTempSubdirectory("cmc-destino").FullName;

    public void Dispose() => Directory.Delete(_raiz, recursive: true);

    [Theory]
    [InlineData("datos.txt")]
    [InlineData("informe final.pdf")]
    [InlineData(".env")]
    [InlineData("a..b")]
    [InlineData("backup-2026.tar.gz")]
    public void Un_nombre_comun_se_admite(string nombre) =>
        Assert.True(DestinoLocal.EsNombreAdmisible(nombre));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(".")]
    [InlineData("..")]
    [InlineData(@"..\..\x.bat")]
    [InlineData(@"C:\x\y.txt")]
    [InlineData(@"\x")]
    [InlineData("/x")]
    [InlineData("a/b")]
    [InlineData("a:b")]
    [InlineData("x*")]
    [InlineData("que?")]
    [InlineData("a|b")]
    [InlineData("a\tb")]
    [InlineData("NUL")]
    [InlineData("com1.txt")]
    [InlineData("termina.")]
    [InlineData("termina ")]
    public void Un_nombre_que_Windows_no_admite_se_rechaza(string? nombre) =>
        Assert.False(DestinoLocal.EsNombreAdmisible(nombre));

    [Fact]
    public void Un_nombre_comun_queda_dentro_de_la_carpeta()
    {
        Assert.Equal(
            Path.Combine(_raiz, "datos.txt"),
            DestinoLocal.Resolver(_raiz, _raiz, "datos.txt"));
    }

    [Theory]
    [InlineData(@"..\..\x.bat")]
    [InlineData(@"C:\x\y.txt")]
    [InlineData(@"\x")]
    [InlineData("..")]
    public void Un_nombre_hostil_no_tiene_destino(string nombre) =>
        Assert.Null(DestinoLocal.Resolver(_raiz, _raiz, nombre));

    [Fact]
    public void Un_destino_que_resuelve_fuera_de_la_raiz_se_descarta_aunque_el_nombre_sea_valido()
    {
        var afuera = Path.GetDirectoryName(_raiz)!;

        Assert.Null(DestinoLocal.Resolver(_raiz, afuera, "datos.txt"));
    }

    [Fact]
    public void La_carpeta_raiz_del_servidor_se_baja_directo_en_la_carpeta_elegida()
    {
        Assert.Equal(_raiz, DestinoLocal.RaizDeLaBajada("/", _raiz));
    }

    [Theory]
    [InlineData("/srv/datos")]
    [InlineData("/srv/datos/")]
    public void Una_carpeta_remota_cae_en_una_subcarpeta_con_su_nombre(string remota)
    {
        Assert.Equal(Path.Combine(_raiz, "datos"), DestinoLocal.RaizDeLaBajada(remota, _raiz));
    }

    [Fact]
    public void Una_carpeta_remota_con_nombre_invalido_en_Windows_no_tiene_raiz()
    {
        Assert.Null(DestinoLocal.RaizDeLaBajada("/srv/a:b", _raiz));
    }

    private static RemoteEntry Archivo(string nombre, string carpeta) =>
        new(nombre, RutaRemota.Combinar(carpeta, nombre), false, 1, DateTimeOffset.UnixEpoch);

    private static RemoteEntry Carpeta(string nombre, string carpeta) =>
        new(nombre, RutaRemota.Combinar(carpeta, nombre), true, 0, DateTimeOffset.UnixEpoch);

    private static Func<string, CancellationToken, Task<RemoteListing>> Servidor(
        Dictionary<string, RemoteEntry[]> arbol) =>
        (ruta, _) => Task.FromResult(new RemoteListing(arbol[ruta], 0));

    [Fact]
    public async Task Los_nombres_con_separadores_o_unidad_se_omiten_y_se_cuentan()
    {
        var arbol = new Dictionary<string, RemoteEntry[]>
        {
            ["/srv/datos"] =
            [
                Archivo(@"..\..\x.bat", "/srv/datos"),
                Archivo(@"C:\x\y.txt", "/srv/datos"),
                Archivo("bueno.txt", "/srv/datos"),
            ],
        };

        var plan = await PlanDeBajada.PlanificarAsync(
            "/srv/datos", _raiz, Servidor(arbol), CancellationToken.None);

        var (remoto, local) = Assert.Single(plan.Archivos);
        Assert.Equal("/srv/datos/bueno.txt", remoto);
        Assert.Equal(Path.Combine(_raiz, "bueno.txt"), local);
        Assert.Equal(2, plan.Omitidos);
    }

    [Fact]
    public async Task Un_nombre_valido_en_Linux_e_invalido_en_Windows_no_aborta_el_resto()
    {
        var arbol = new Dictionary<string, RemoteEntry[]>
        {
            ["/srv/datos"] =
            [
                Archivo("a:b", "/srv/datos"),
                Archivo("x*", "/srv/datos"),
                Carpeta("hijos", "/srv/datos"),
            ],
            ["/srv/datos/hijos"] = [Archivo("hoja.txt", "/srv/datos/hijos")],
        };

        var plan = await PlanDeBajada.PlanificarAsync(
            "/srv/datos", _raiz, Servidor(arbol), CancellationToken.None);

        Assert.Equal(2, plan.Omitidos);
        Assert.Equal(Path.Combine(_raiz, "hijos", "hoja.txt"), Assert.Single(plan.Archivos).Local);
    }

    [Fact]
    public async Task Bajar_la_raiz_del_servidor_deja_todo_dentro_de_la_carpeta_elegida()
    {
        var arbol = new Dictionary<string, RemoteEntry[]>
        {
            ["/"] = [Carpeta("etc", "/"), Archivo("leeme.txt", "/")],
            ["/etc"] = [Archivo("hosts", "/etc")],
        };

        var raiz = DestinoLocal.RaizDeLaBajada("/", _raiz)!;

        var plan = await PlanDeBajada.PlanificarAsync("/", raiz, Servidor(arbol), CancellationToken.None);

        var prefijo = _raiz + Path.DirectorySeparatorChar;

        Assert.All(plan.Archivos, a => Assert.StartsWith(prefijo, a.Local, StringComparison.OrdinalIgnoreCase));
        Assert.Equal([_raiz, Path.Combine(_raiz, "etc")], plan.Carpetas);
        Assert.Equal(0, plan.Omitidos);
    }

    [Fact]
    public async Task Una_subcarpeta_hostil_no_se_crea_ni_se_recorre()
    {
        var arbol = new Dictionary<string, RemoteEntry[]>
        {
            ["/srv/datos"] = [Carpeta(@"..\fuera", "/srv/datos"), Archivo("ok.txt", "/srv/datos")],
        };

        var plan = await PlanDeBajada.PlanificarAsync(
            "/srv/datos", _raiz, Servidor(arbol), CancellationToken.None);

        Assert.Equal([_raiz], plan.Carpetas);
        Assert.Equal(1, plan.Omitidos);
        Assert.Single(plan.Archivos);
    }

    [Fact]
    public async Task Planificar_no_toca_el_disco_aunque_se_cancele_a_mitad_de_camino()
    {
        var llamadas = 0;

        Task<RemoteListing> Listar(string ruta, CancellationToken ct)
        {
            if (++llamadas == 2)
            {
                throw new OperationCanceledException();
            }

            return Task.FromResult(new RemoteListing([Carpeta("hija", ruta)], 0));
        }

        await Assert.ThrowsAsync<OperationCanceledException>(() => PlanDeBajada.PlanificarAsync(
            "/srv/datos", _raiz, Listar, CancellationToken.None));

        Assert.Empty(Directory.GetFileSystemEntries(_raiz));
    }
}
