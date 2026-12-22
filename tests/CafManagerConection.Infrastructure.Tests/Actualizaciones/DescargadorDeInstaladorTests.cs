using System.Security.Cryptography;
using CafManagerConection.Infrastructure.Actualizaciones;
using CafManagerConection.Infrastructure.Configuration;

namespace CafManagerConection.Infrastructure.Tests.Actualizaciones;

public sealed class DescargadorDeInstaladorTests : IDisposable
{
    private const string ContenidoDelInstalador = "contenido de prueba del instalador";

    private readonly string _raiz;
    private readonly AppPaths _rutas;

    public DescargadorDeInstaladorTests()
    {
        _raiz = Path.Combine(Path.GetTempPath(), "cmc-actualizaciones-" + Guid.NewGuid().ToString("N"));
        _rutas = new AppPaths(_raiz);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_raiz, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private static string HashDe(string contenido) =>
        Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(contenido)));

    private static InformacionDeRelease ReleaseCon(params ActivoDeRelease[] activos) =>
        new("v1.4.0", "CMC 1.4.0", null, DateTimeOffset.UtcNow, activos);

    private static ActivoDeRelease Instalador() => new(
        "cmc-setup.exe", "https://github.com/operador/cmc/releases/download/v1.4.0/cmc-setup.exe");

    [Fact]
    public async Task Descarga_y_verifica_cuando_el_hash_coincide_via_asset_sha256()
    {
        var instalador = Instalador();
        var hashCorrecto = HashDe(ContenidoDelInstalador);
        var activoHash = new ActivoDeRelease(
            instalador.Nombre + ".sha256", "https://ejemplo/cmc-setup.exe.sha256");

        var manejador = new ManejadorFalso(peticion =>
            peticion.RequestUri!.ToString() == instalador.UrlDeDescarga
                ? RespuestaHttp.Bytes(System.Text.Encoding.UTF8.GetBytes(ContenidoDelInstalador))
                : RespuestaHttp.Texto($"{hashCorrecto}  cmc-setup.exe\n"));

        using var descargador = new DescargadorDeInstalador(_rutas, manejador);

        using var resultado = await descargador.DescargarYVerificarAsync(
            ReleaseCon(instalador, activoHash), instalador);

        Assert.Equal(EstadoDeDescarga.Verificada, resultado.Estado);
        Assert.NotNull(resultado.RutaArchivo);
        Assert.True(File.Exists(resultado.RutaArchivo));
        Assert.Equal(ContenidoDelInstalador, await File.ReadAllTextAsync(resultado.RutaArchivo!));
    }

    [Fact]
    public async Task Descarga_y_verifica_leyendo_el_hash_del_cuerpo_de_la_release_si_no_hay_asset()
    {
        var instalador = Instalador();
        var hashCorrecto = HashDe(ContenidoDelInstalador);

        var manejador = ManejadorFalso.Fijo(
            RespuestaHttp.Bytes(System.Text.Encoding.UTF8.GetBytes(ContenidoDelInstalador)));

        using var descargador = new DescargadorDeInstalador(_rutas, manejador);

        var release = new InformacionDeRelease(
            "v1.4.0", "CMC 1.4.0", $"Novedades.\n\nSHA-256: {hashCorrecto}", DateTimeOffset.UtcNow,
            [instalador]);

        using var resultado = await descargador.DescargarYVerificarAsync(release, instalador);

        Assert.Equal(EstadoDeDescarga.Verificada, resultado.Estado);
    }

    [Fact]
    public async Task El_archivo_se_borra_cuando_el_hash_no_coincide()
    {
        var instalador = Instalador();
        var hashDeOtraCosa = HashDe("esto no es lo que se descargó");

        var manejador = ManejadorFalso.Fijo(
            RespuestaHttp.Bytes(System.Text.Encoding.UTF8.GetBytes(ContenidoDelInstalador)));

        using var descargador = new DescargadorDeInstalador(_rutas, manejador);

        var release = new InformacionDeRelease(
            "v1.4.0", "CMC 1.4.0", $"SHA-256: {hashDeOtraCosa}", DateTimeOffset.UtcNow, [instalador]);

        var resultado = await descargador.DescargarYVerificarAsync(release, instalador);

        Assert.Equal(EstadoDeDescarga.HashNoCoincide, resultado.Estado);
        Assert.Null(resultado.RutaArchivo);

        var rutaEsperada = Path.Combine(descargador.CarpetaDeDescargas, instalador.Nombre);
        Assert.False(File.Exists(rutaEsperada));
    }

    [Fact]
    public async Task La_verificacion_del_hash_detecta_una_mutacion_que_la_deshabilite()
    {
        var instalador = Instalador();

        var manejador = ManejadorFalso.Fijo(
            RespuestaHttp.Bytes(System.Text.Encoding.UTF8.GetBytes(ContenidoDelInstalador)));

        using var descargador = new DescargadorDeInstalador(_rutas, manejador);

        // 64 'f' es un hash válido en forma pero, con certeza, no el de ContenidoDelInstalador.
        var release = new InformacionDeRelease(
            "v1.4.0", "CMC 1.4.0", $"SHA-256: {new string('f', 64)}", DateTimeOffset.UtcNow,
            [instalador]);

        var resultado = await descargador.DescargarYVerificarAsync(release, instalador);

        Assert.NotEqual(EstadoDeDescarga.Verificada, resultado.Estado);
        Assert.Equal(EstadoDeDescarga.HashNoCoincide, resultado.Estado);
    }

    [Fact]
    public async Task Sin_hash_publicado_no_se_descarga_nada_y_se_informa()
    {
        var instalador = Instalador();
        var manejador = new ManejadorFalso(_ =>
            throw new InvalidOperationException("No debería pedir nada por la red."));

        using var descargador = new DescargadorDeInstalador(_rutas, manejador);

        var resultado = await descargador.DescargarYVerificarAsync(
            ReleaseCon(instalador), instalador);

        Assert.Equal(EstadoDeDescarga.SinHashPublicado, resultado.Estado);
        Assert.Null(resultado.RutaArchivo);
        Assert.NotNull(resultado.Motivo);
    }

    [Fact]
    public async Task Un_fallo_de_red_al_descargar_no_lanza_y_vuelve_como_fallo()
    {
        var instalador = Instalador();
        var hashCorrecto = HashDe(ContenidoDelInstalador);

        var manejador = new ManejadorFalso(peticion =>
            peticion.RequestUri!.ToString() == instalador.UrlDeDescarga
                ? throw new HttpRequestException("sin red")
                : RespuestaHttp.Texto(hashCorrecto));

        using var descargador = new DescargadorDeInstalador(_rutas, manejador);

        var release = new InformacionDeRelease(
            "v1.4.0", "CMC 1.4.0", $"SHA-256: {hashCorrecto}", DateTimeOffset.UtcNow, [instalador]);

        var resultado = await descargador.DescargarYVerificarAsync(release, instalador);

        Assert.Equal(EstadoDeDescarga.Fallo, resultado.Estado);
        Assert.Null(resultado.RutaArchivo);
    }

    [Fact]
    public async Task Informa_el_progreso_de_la_descarga()
    {
        var instalador = Instalador();
        var hashCorrecto = HashDe(ContenidoDelInstalador);

        var manejador = new ManejadorFalso(peticion =>
            peticion.RequestUri!.ToString() == instalador.UrlDeDescarga
                ? RespuestaHttp.Bytes(System.Text.Encoding.UTF8.GetBytes(ContenidoDelInstalador))
                : RespuestaHttp.Texto(hashCorrecto));

        using var descargador = new DescargadorDeInstalador(_rutas, manejador);

        var release = new InformacionDeRelease(
            "v1.4.0", "CMC 1.4.0", $"SHA-256: {hashCorrecto}", DateTimeOffset.UtcNow, [instalador]);

        var avisos = new List<ProgresoDeDescarga>();
        var progreso = new Progress<ProgresoDeDescarga>(avisos.Add);

        using var resultado = await descargador.DescargarYVerificarAsync(release, instalador, progreso);

        Assert.Equal(EstadoDeDescarga.Verificada, resultado.Estado);
        // Progress<T> despacha al SynchronizationContext: puede llegar después de que el método termine.
        await Task.Delay(50);
        Assert.NotEmpty(avisos);
        Assert.Equal(ContenidoDelInstalador.Length, avisos[^1].BytesDescargados);
    }

    private static readonly TimeSpan PlazoDeLaPrueba = TimeSpan.FromSeconds(15);

    /// <summary>Bytes del instalador de prueba.</summary>
    /// <returns>El contenido codificado en UTF-8.</returns>
    private static byte[] BytesDelInstalador() =>
        System.Text.Encoding.UTF8.GetBytes(ContenidoDelInstalador);

    /// <summary>Arma una release que publica el hash del instalador de prueba en sus novedades.</summary>
    /// <param name="instalador">Archivo que la release ofrece.</param>
    /// <returns>La release.</returns>
    private static InformacionDeRelease ReleaseConHashEnElCuerpo(ActivoDeRelease instalador) =>
        new("v1.4.0", "CMC 1.4.0", $"SHA-256: {HashDe(ContenidoDelInstalador)}",
            DateTimeOffset.UtcNow, [instalador]);

    /// <summary>Arma un archivo de release con el nombre indicado.</summary>
    /// <param name="nombre">Nombre tal como llegaría de la release, incluso uno hostil.</param>
    /// <returns>El archivo de la release.</returns>
    private static ActivoDeRelease InstaladorLlamado(string nombre) =>
        new(nombre, "https://example.com/descargas/instalador.exe");

    /// <summary>Arma una respuesta cuyo cuerpo llega por tandas y puede quedarse esperando al final.</summary>
    /// <param name="tandas">Bloques que entrega el cuerpo, uno por lectura.</param>
    /// <param name="pausa">Espera antes de cada bloque salvo el primero.</param>
    /// <param name="seEstancaAlFinal">Si es verdadero, tras el último bloque la lectura no vuelve nunca.</param>
    /// <returns>La respuesta.</returns>
    private static HttpResponseMessage RespuestaPorTandas(
        IReadOnlyList<byte[]> tandas, TimeSpan pausa, bool seEstancaAlFinal) =>
        new(System.Net.HttpStatusCode.OK)
        {
            Content = new StreamContent(new FlujoPorTandas(tandas, pausa, seEstancaAlFinal)),
        };

    /// <summary>Parte los datos en bloques del tamaño indicado.</summary>
    /// <param name="datos">Bytes a repartir.</param>
    /// <param name="tamano">Tamaño de cada bloque; el último puede ser menor.</param>
    /// <returns>Los bloques en orden.</returns>
    private static List<byte[]> EnTandas(byte[] datos, int tamano) =>
        [.. datos.Chunk(tamano)];

    [Fact]
    public async Task La_descarga_se_corta_cuando_el_servidor_deja_de_enviar_bytes()
    {
        var instalador = Instalador();
        var manejador = ManejadorFalso.Fijo(RespuestaPorTandas(
            EnTandas(BytesDelInstalador()[..10], 10), TimeSpan.Zero, seEstancaAlFinal: true));

        using var descargador = new DescargadorDeInstalador(
            _rutas, manejador, inactividadMaxima: TimeSpan.FromMilliseconds(300));

        using var resultado = await descargador
            .DescargarYVerificarAsync(ReleaseConHashEnElCuerpo(instalador), instalador)
            .WaitAsync(PlazoDeLaPrueba);

        Assert.Equal(EstadoDeDescarga.Fallo, resultado.Estado);
        Assert.Null(resultado.RutaArchivo);
        Assert.Contains("dejó de enviar datos", resultado.Motivo!, StringComparison.Ordinal);
        Assert.False(File.Exists(Path.Combine(descargador.CarpetaDeDescargas, instalador.Nombre)));
    }

    [Fact]
    public async Task Una_descarga_lenta_pero_continua_no_se_corta_por_inactividad()
    {
        var instalador = Instalador();
        var manejador = ManejadorFalso.Fijo(RespuestaPorTandas(
            EnTandas(BytesDelInstalador(), 4), TimeSpan.FromMilliseconds(80), seEstancaAlFinal: false));

        using var descargador = new DescargadorDeInstalador(
            _rutas, manejador, inactividadMaxima: TimeSpan.FromMilliseconds(500));

        using var resultado = await descargador
            .DescargarYVerificarAsync(ReleaseConHashEnElCuerpo(instalador), instalador)
            .WaitAsync(PlazoDeLaPrueba);

        Assert.Equal(EstadoDeDescarga.Verificada, resultado.Estado);
    }

    [Fact]
    public async Task Si_el_servidor_no_contesta_las_cabeceras_la_descarga_falla()
    {
        var instalador = Instalador();

        using var descargador = new DescargadorDeInstalador(
            _rutas, ManejadorFalso.QueNuncaContesta(), inactividadMaxima: TimeSpan.FromMilliseconds(300));

        using var resultado = await descargador
            .DescargarYVerificarAsync(ReleaseConHashEnElCuerpo(instalador), instalador)
            .WaitAsync(PlazoDeLaPrueba);

        Assert.Equal(EstadoDeDescarga.Fallo, resultado.Estado);
        Assert.Null(resultado.RutaArchivo);
    }

    [Fact]
    public async Task Una_lectura_del_hash_detenida_devuelve_fallo()
    {
        var instalador = Instalador();
        var activoHash = new ActivoDeRelease(
            instalador.Nombre + ".sha256", "https://example.com/descargas/instalador.exe.sha256");

        using var descargador = new DescargadorDeInstalador(
            _rutas, ManejadorFalso.QueNuncaContesta(), limiteDelHash: TimeSpan.FromMilliseconds(300));

        using var resultado = await descargador
            .DescargarYVerificarAsync(ReleaseCon(instalador, activoHash), instalador)
            .WaitAsync(PlazoDeLaPrueba);

        Assert.Equal(EstadoDeDescarga.Fallo, resultado.Estado);
        Assert.Contains("dejó de enviar datos", resultado.Motivo!, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Cancelar_desde_afuera_no_se_informa_como_corte_por_inactividad()
    {
        var instalador = Instalador();
        using var cancelacion = new CancellationTokenSource(TimeSpan.FromMilliseconds(200));

        using var descargador = new DescargadorDeInstalador(_rutas, ManejadorFalso.QueNuncaContesta());

        using var resultado = await descargador
            .DescargarYVerificarAsync(
                ReleaseConHashEnElCuerpo(instalador), instalador, ct: cancelacion.Token)
            .WaitAsync(PlazoDeLaPrueba);

        Assert.Equal(EstadoDeDescarga.Fallo, resultado.Estado);
        Assert.DoesNotContain("dejó de enviar datos", resultado.Motivo!, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(@"..\..\instalador.exe")]
    [InlineData("a/b/instalador.exe")]
    public async Task Un_nombre_con_separadores_se_guarda_solo_con_su_ultimo_segmento(string nombre)
    {
        var instalador = InstaladorLlamado(nombre);
        var manejador = ManejadorFalso.Fijo(RespuestaHttp.Bytes(BytesDelInstalador()));

        using var descargador = new DescargadorDeInstalador(_rutas, manejador);

        using var resultado = await descargador
            .DescargarYVerificarAsync(ReleaseConHashEnElCuerpo(instalador), instalador);

        var seguro = Path.Combine(descargador.CarpetaDeDescargas, "instalador.exe");
        var ingenuo = Path.GetFullPath(Path.Combine(descargador.CarpetaDeDescargas, nombre));

        Assert.Equal(EstadoDeDescarga.Verificada, resultado.Estado);
        Assert.Equal(seguro, resultado.RutaArchivo);
        Assert.NotEqual(seguro, ingenuo);
        Assert.False(File.Exists(ingenuo));
    }

    [Fact]
    public async Task Un_nombre_con_ruta_absoluta_no_se_guarda_fuera_de_la_carpeta_de_descargas()
    {
        var fuera = Path.Combine(_raiz, "fuera");
        var instalador = InstaladorLlamado(Path.Combine(fuera, "instalador.exe"));
        var manejador = ManejadorFalso.Fijo(RespuestaHttp.Bytes(BytesDelInstalador()));

        using var descargador = new DescargadorDeInstalador(_rutas, manejador);

        using var resultado = await descargador
            .DescargarYVerificarAsync(ReleaseConHashEnElCuerpo(instalador), instalador);

        Assert.Equal(EstadoDeDescarga.Verificada, resultado.Estado);
        Assert.Equal(
            Path.Combine(descargador.CarpetaDeDescargas, "instalador.exe"), resultado.RutaArchivo);
        Assert.False(Directory.Exists(fuera));
    }

    [Theory]
    [InlineData("..")]
    [InlineData(@"carpeta\")]
    [InlineData("   ")]
    public async Task Un_nombre_que_no_es_un_archivo_falla_sin_pedir_nada_por_la_red(string nombre)
    {
        var instalador = InstaladorLlamado(nombre);
        var manejador = ManejadorFalso.Fijo(RespuestaHttp.Bytes(BytesDelInstalador()));

        using var descargador = new DescargadorDeInstalador(_rutas, manejador);

        using var resultado = await descargador
            .DescargarYVerificarAsync(ReleaseConHashEnElCuerpo(instalador), instalador);

        Assert.Equal(EstadoDeDescarga.Fallo, resultado.Estado);
        Assert.Null(manejador.UltimaPeticion);
    }

    [Fact]
    public async Task El_instalador_verificado_queda_bloqueado_hasta_liberar_el_resultado()
    {
        var instalador = Instalador();
        var manejador = ManejadorFalso.Fijo(RespuestaHttp.Bytes(BytesDelInstalador()));

        using var descargador = new DescargadorDeInstalador(_rutas, manejador);

        var resultado = await descargador
            .DescargarYVerificarAsync(ReleaseConHashEnElCuerpo(instalador), instalador);

        var ruta = resultado.RutaArchivo!;

        Assert.Equal(EstadoDeDescarga.Verificada, resultado.Estado);
        Assert.Throws<IOException>(() => File.Delete(ruta));
        Assert.Throws<IOException>(() => File.OpenWrite(ruta));
        Assert.Throws<IOException>(() => File.Move(ruta, ruta + ".movido"));

        using (File.OpenRead(ruta))
        {
        }

        resultado.Dispose();

        File.Delete(ruta);
        Assert.False(File.Exists(ruta));
    }

    [Fact]
    public async Task Liberar_dos_veces_el_resultado_no_falla()
    {
        var instalador = Instalador();
        var manejador = ManejadorFalso.Fijo(RespuestaHttp.Bytes(BytesDelInstalador()));

        using var descargador = new DescargadorDeInstalador(_rutas, manejador);

        var resultado = await descargador
            .DescargarYVerificarAsync(ReleaseConHashEnElCuerpo(instalador), instalador);

        resultado.Dispose();
        resultado.Dispose();

        Assert.True(File.Exists(resultado.RutaArchivo));
    }

    /// <summary>Flujo de sólo lectura que entrega los bloques con una pausa entre uno y otro y respeta la cancelación.</summary>
    /// <param name="tandas">Bloques que entrega, uno por lectura.</param>
    /// <param name="pausa">Espera antes de cada bloque salvo el primero.</param>
    /// <param name="seEstancaAlFinal">Si es verdadero, tras el último bloque la lectura espera hasta cancelarse.</param>
    private sealed class FlujoPorTandas(
        IReadOnlyList<byte[]> tandas, TimeSpan pausa, bool seEstancaAlFinal) : Stream
    {
        private int _siguiente;

        /// <inheritdoc />
        public override bool CanRead => true;

        /// <inheritdoc />
        public override bool CanSeek => false;

        /// <inheritdoc />
        public override bool CanWrite => false;

        /// <inheritdoc />
        public override long Length => throw new NotSupportedException();

        /// <inheritdoc />
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        /// <inheritdoc />
        public override async ValueTask<int> ReadAsync(
            Memory<byte> destino, CancellationToken ct = default)
        {
            if (_siguiente >= tandas.Count)
            {
                if (seEstancaAlFinal)
                {
                    await Task.Delay(Timeout.InfiniteTimeSpan, ct);
                }

                return 0;
            }

            if (_siguiente > 0)
            {
                await Task.Delay(pausa, ct);
            }

            var tanda = tandas[_siguiente++];
            tanda.CopyTo(destino.Span);
            return tanda.Length;
        }

        /// <inheritdoc />
        public override int Read(byte[] buffer, int offset, int count) =>
            ReadAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();

        /// <inheritdoc />
        public override void Flush()
        {
        }

        /// <inheritdoc />
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        /// <inheritdoc />
        public override void SetLength(long value) => throw new NotSupportedException();

        /// <inheritdoc />
        public override void Write(byte[] buffer, int offset, int count) =>
            throw new NotSupportedException();
    }
}
