using CafManagerConection.Ssh;

namespace CafManagerConection.Ssh.Tests;

public sealed class TransferenciaDeCarpetaTests : IDisposable
{
    private readonly string _local = Directory.CreateTempSubdirectory("cmc-transferencia").FullName;

    public void Dispose() => Directory.Delete(_local, recursive: true);

    private static TransferOutcome Bien(string archivo) => new(archivo, true, null, false);

    private static TransferOutcome Mal(string archivo, string motivo) =>
        new(archivo, false, motivo, false);

    private string Existente(string relativa)
    {
        var ruta = Path.Combine(_local, relativa);
        Directory.CreateDirectory(Path.GetDirectoryName(ruta)!);
        File.WriteAllText(ruta, "previo");

        return ruta;
    }

    private PlanDeBajada Plan(params string[] relativas)
    {
        var plan = new PlanDeBajada();

        foreach (var relativa in relativas)
        {
            plan.Archivos.Add(("/srv/datos/" + relativa, Path.Combine(_local, relativa)));
        }

        return plan;
    }

    private static Func<string, Task<ConflictResolution?>> Siempre(
        ConflictResolution? respuesta, List<string>? preguntados = null) =>
        nombre =>
        {
            preguntados?.Add(nombre);
            return Task.FromResult(respuesta);
        };

    [Fact]
    public async Task Bajar_sin_archivos_existentes_no_pregunta_nada()
    {
        var preguntados = new List<string>();

        var resultado = await TransferenciaDeCarpeta.BajarAsync(
            Plan("a.txt", "b.txt"),
            _local,
            (remoto, local) => Task.FromResult(Bien(remoto)),
            Siempre(ConflictResolution.Skip, preguntados),
            null,
            CancellationToken.None);

        Assert.Empty(preguntados);
        Assert.Equal(2, resultado.Transferred);
        Assert.Equal(0, resultado.Failed);
        Assert.Null(resultado.Error);
        Assert.Null(resultado.Failures);
    }

    [Fact]
    public async Task Bajar_un_archivo_existente_pregunta_con_su_ruta_relativa()
    {
        Existente(Path.Combine("sub", "config.json"));
        var preguntados = new List<string>();

        await TransferenciaDeCarpeta.BajarAsync(
            Plan(Path.Combine("sub", "config.json")),
            _local,
            (remoto, local) => Task.FromResult(Bien(remoto)),
            Siempre(ConflictResolution.Overwrite, preguntados),
            null,
            CancellationToken.None);

        Assert.Equal([Path.Combine("sub", "config.json")], preguntados);
    }

    [Fact]
    public async Task Omitir_deja_el_archivo_existente_sin_bajar()
    {
        var existente = Existente("config.json");
        var bajados = new List<string>();

        var resultado = await TransferenciaDeCarpeta.BajarAsync(
            Plan("config.json"),
            _local,
            (remoto, local) =>
            {
                bajados.Add(local);
                return Task.FromResult(Bien(remoto));
            },
            Siempre(ConflictResolution.Skip),
            null,
            CancellationToken.None);

        Assert.Empty(bajados);
        Assert.Equal(0, resultado.Transferred);
        Assert.Equal(0, resultado.Failed);
        Assert.Equal("previo", File.ReadAllText(existente));
    }

    [Fact]
    public async Task Reemplazar_baja_sobre_el_mismo_destino()
    {
        var existente = Existente("config.json");
        var bajados = new List<string>();

        var resultado = await TransferenciaDeCarpeta.BajarAsync(
            Plan("config.json"),
            _local,
            (remoto, local) =>
            {
                bajados.Add(local);
                return Task.FromResult(Bien(remoto));
            },
            Siempre(ConflictResolution.Overwrite),
            null,
            CancellationToken.None);

        Assert.Equal([existente], bajados);
        Assert.Equal(1, resultado.Transferred);
    }

    [Fact]
    public async Task Conservar_ambos_baja_a_un_nombre_con_sello_en_la_misma_carpeta()
    {
        var existente = Existente(Path.Combine("sub", "informe.txt"));
        var bajados = new List<string>();

        await TransferenciaDeCarpeta.BajarAsync(
            Plan(Path.Combine("sub", "informe.txt")),
            _local,
            (remoto, local) =>
            {
                bajados.Add(local);
                return Task.FromResult(Bien(remoto));
            },
            Siempre(ConflictResolution.KeepBoth),
            null,
            CancellationToken.None);

        var bajado = Assert.Single(bajados);

        Assert.NotEqual(existente, bajado);
        Assert.Equal(Path.GetDirectoryName(existente), Path.GetDirectoryName(bajado));
        Assert.StartsWith("informe (", Path.GetFileName(bajado), StringComparison.Ordinal);
        Assert.EndsWith(").txt", Path.GetFileName(bajado), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Sin_quien_resuelva_los_conflictos_se_reemplaza_sin_preguntar()
    {
        var existente = Existente("config.json");
        var bajados = new List<string>();

        await TransferenciaDeCarpeta.BajarAsync(
            Plan("config.json"),
            _local,
            (remoto, local) =>
            {
                bajados.Add(local);
                return Task.FromResult(Bien(remoto));
            },
            null,
            null,
            CancellationToken.None);

        Assert.Equal([existente], bajados);
    }

    [Fact]
    public async Task Cancelar_en_un_conflicto_corta_y_conserva_lo_ya_bajado()
    {
        Existente("b.txt");
        var bajados = new List<string>();

        var resultado = await TransferenciaDeCarpeta.BajarAsync(
            Plan("a.txt", "b.txt", "c.txt"),
            _local,
            (remoto, local) =>
            {
                bajados.Add(Path.GetFileName(local));
                return Task.FromResult(Bien(remoto));
            },
            Siempre(null),
            null,
            CancellationToken.None);

        Assert.Equal(["a.txt"], bajados);
        Assert.Equal(1, resultado.Transferred);
        Assert.Equal("Cancelado.", resultado.Error);
    }

    [Fact]
    public async Task Cada_bajada_fallida_guarda_su_archivo_y_su_motivo()
    {
        var resultado = await TransferenciaDeCarpeta.BajarAsync(
            Plan(Path.Combine("sub", "a.txt"), "b.txt", "c.txt"),
            _local,
            (remoto, local) => Task.FromResult(
                Path.GetFileName(local) == "b.txt" ? Bien(remoto) : Mal(remoto, "Sin permisos sobre " + remoto + ".")),
            null,
            null,
            CancellationToken.None);

        Assert.Equal(1, resultado.Transferred);
        Assert.Equal(2, resultado.Failed);
        Assert.Equal(
            [
                Path.Combine("sub", "a.txt") + ": Sin permisos sobre /srv/datos/" + Path.Combine("sub", "a.txt") + ".",
                "c.txt: Sin permisos sobre /srv/datos/c.txt.",
            ],
            resultado.Failures);
    }

    [Fact]
    public async Task El_avance_cuenta_tambien_los_archivos_omitidos()
    {
        Existente("a.txt");
        var avances = new List<TransferProgress>();

        await TransferenciaDeCarpeta.BajarAsync(
            Plan("a.txt", "b.txt"),
            _local,
            (remoto, local) => Task.FromResult(Bien(remoto)),
            Siempre(ConflictResolution.Skip),
            new ProgresoSincrono(avances.Add),
            CancellationToken.None);

        Assert.Equal(
            [new TransferProgress(1, 2), new TransferProgress(2, 2)],
            avances);
    }

    private static Task<ExistenciaRemota> Existe(bool existe) =>
        Task.FromResult(new ExistenciaRemota(existe, null));

    private Task<DirectoryTransferOutcome> Subir(
        string[] relativas,
        Func<string, string, Task<TransferOutcome>> subir,
        Func<string, CancellationToken, Task<ExistenciaRemota>>? existencia = null,
        Func<string, Task<ConflictResolution?>>? resolver = null,
        Func<string, CancellationToken, Task<string?>>? asegurar = null) =>
        TransferenciaDeCarpeta.SubirAsync(
            relativas.Select(r => Path.Combine(_local, r)).ToList(),
            _local,
            "/srv/destino/carpeta",
            asegurar ?? ((ruta, ct) => Task.FromResult<string?>(null)),
            existencia ?? ((ruta, ct) => Existe(false)),
            subir,
            resolver,
            null,
            CancellationToken.None);

    [Fact]
    public async Task Una_subida_parcial_cuenta_los_subidos_y_los_fallidos_con_su_motivo()
    {
        var relativas = Enumerable.Range(1, 10).Select(i => $"a{i}.txt").ToArray();

        var resultado = await Subir(
            relativas,
            (local, remoto) => Task.FromResult(
                int.Parse(Path.GetFileNameWithoutExtension(local)[1..]) <= 7
                    ? Bien(local)
                    : Mal(local, "Sin permisos sobre " + remoto + ".")));

        Assert.Equal(7, resultado.Transferred);
        Assert.Equal(3, resultado.Failed);
        Assert.Equal(3, resultado.Failures!.Count);
        Assert.Equal("a8.txt: Sin permisos sobre /srv/destino/carpeta/a8.txt.", resultado.Failures[0]);
        Assert.Null(resultado.Error);
    }

    [Fact]
    public async Task Si_fallan_todos_se_cuentan_cero_subidos_y_todos_los_motivos()
    {
        var resultado = await Subir(
            ["a.txt", "b.txt"],
            (local, remoto) => Task.FromResult(Mal(local, "Sin espacio.")));

        Assert.Equal(0, resultado.Transferred);
        Assert.Equal(2, resultado.Failed);
        Assert.Equal(["a.txt: Sin espacio.", "b.txt: Sin espacio."], resultado.Failures);
    }

    [Fact]
    public async Task Un_archivo_cuya_carpeta_remota_no_se_pudo_asegurar_cuenta_como_fallido_y_no_se_sube()
    {
        var subidos = new List<string>();

        var resultado = await Subir(
            ["a.txt"],
            (local, remoto) =>
            {
                subidos.Add(remoto);
                return Task.FromResult(Bien(local));
            },
            asegurar: (ruta, ct) => Task.FromResult<string?>("Sin permisos sobre /srv/destino."));

        Assert.Empty(subidos);
        Assert.Equal(1, resultado.Failed);
        Assert.Equal(["a.txt: Sin permisos sobre /srv/destino."], resultado.Failures);
    }

    [Fact]
    public async Task Si_no_se_pudo_saber_si_existe_no_se_sube_y_se_cuenta_como_fallido()
    {
        var subidos = new List<string>();

        var resultado = await Subir(
            ["a.txt"],
            (local, remoto) =>
            {
                subidos.Add(remoto);
                return Task.FromResult(Bien(local));
            },
            existencia: (ruta, ct) => Task.FromResult(
                new ExistenciaRemota(null, RemoteFileSession.ConexionPerdida)),
            resolver: Siempre(ConflictResolution.Overwrite));

        Assert.Empty(subidos);
        Assert.Equal(0, resultado.Transferred);
        Assert.Equal(["a.txt: " + RemoteFileSession.ConexionPerdida], resultado.Failures);
    }

    [Fact]
    public async Task Sin_quien_resuelva_los_conflictos_no_se_consulta_la_existencia()
    {
        var consultas = 0;

        var resultado = await Subir(
            ["a.txt"],
            (local, remoto) => Task.FromResult(Bien(local)),
            existencia: (ruta, ct) =>
            {
                consultas++;
                return Existe(true);
            });

        Assert.Equal(0, consultas);
        Assert.Equal(1, resultado.Transferred);
    }

    [Fact]
    public async Task Subir_un_archivo_que_ya_existe_pregunta_y_omitir_no_lo_sube()
    {
        var preguntados = new List<string>();
        var subidos = new List<string>();

        var resultado = await Subir(
            [Path.Combine("sub", "a.txt"), "b.txt"],
            (local, remoto) =>
            {
                subidos.Add(remoto);
                return Task.FromResult(Bien(local));
            },
            existencia: (ruta, ct) => Existe(ruta.EndsWith("/sub/a.txt", StringComparison.Ordinal)),
            resolver: Siempre(ConflictResolution.Skip, preguntados));

        Assert.Equal(["sub/a.txt"], preguntados);
        Assert.Equal(["/srv/destino/carpeta/b.txt"], subidos);
        Assert.Equal(1, resultado.Transferred);
        Assert.Equal(0, resultado.Failed);
    }

    [Fact]
    public async Task Conservar_ambos_sube_a_un_nombre_con_sello_en_la_misma_carpeta_remota()
    {
        var subidos = new List<string>();

        await Subir(
            ["informe.txt"],
            (local, remoto) =>
            {
                subidos.Add(remoto);
                return Task.FromResult(Bien(local));
            },
            existencia: (ruta, ct) => Existe(true),
            resolver: Siempre(ConflictResolution.KeepBoth));

        var remoto = Assert.Single(subidos);

        Assert.StartsWith("/srv/destino/carpeta/informe (", remoto, StringComparison.Ordinal);
        Assert.EndsWith(").txt", remoto, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Reemplazar_sube_sobre_la_misma_ruta_remota()
    {
        var subidos = new List<string>();

        await Subir(
            ["a.txt"],
            (local, remoto) =>
            {
                subidos.Add(remoto);
                return Task.FromResult(Bien(local));
            },
            existencia: (ruta, ct) => Existe(true),
            resolver: Siempre(ConflictResolution.Overwrite));

        Assert.Equal(["/srv/destino/carpeta/a.txt"], subidos);
    }

    [Fact]
    public async Task Cancelar_en_un_conflicto_de_subida_conserva_lo_ya_subido()
    {
        var resultado = await Subir(
            ["a.txt", "b.txt", "c.txt"],
            (local, remoto) => Task.FromResult(Bien(local)),
            existencia: (ruta, ct) => Existe(ruta.EndsWith("/b.txt", StringComparison.Ordinal)),
            resolver: Siempre(null));

        Assert.Equal(1, resultado.Transferred);
        Assert.Equal("Cancelado.", resultado.Error);
    }

    private sealed class ProgresoSincrono(Action<TransferProgress> alAvanzar)
        : IProgress<TransferProgress>
    {
        public void Report(TransferProgress value) => alAvanzar(value);
    }
}
