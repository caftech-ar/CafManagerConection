using System.Security.Cryptography;
using System.Text.RegularExpressions;
using CafManagerConection.Infrastructure.Configuration;
using CafManagerConection.UseCases.Abstractions;

namespace CafManagerConection.Infrastructure.Actualizaciones;

public sealed record ProgresoDeDescarga(long BytesDescargados, long? BytesTotales);

public enum EstadoDeDescarga
{
    Verificada,

    /// <summary>Se descargó pero el hash no coincide. El archivo ya se borró.</summary>
    HashNoCoincide,

    SinHashPublicado,

    Fallo,
}

public sealed record ResultadoDeDescarga(EstadoDeDescarga Estado, string? RutaArchivo, string? Motivo) : IDisposable
{
    private readonly Stream? _retencion;

    private ResultadoDeDescarga(string ruta, Stream retencion)
        : this(EstadoDeDescarga.Verificada, ruta, null)
    {
        _retencion = retencion;
    }

    /// <summary>Resultado de una descarga cuyo hash coincide.</summary>
    /// <param name="ruta">Ruta del instalador verificado.</param>
    /// <param name="retencion">Flujo de lectura abierto sobre el archivo que impide escribirlo o borrarlo hasta que se libere este resultado; <c>null</c> si no se retiene.</param>
    /// <returns>El resultado verificado, que es dueño de <paramref name="retencion"/>.</returns>
    public static ResultadoDeDescarga Verificada(string ruta, Stream? retencion = null) =>
        retencion is null
            ? new ResultadoDeDescarga(EstadoDeDescarga.Verificada, ruta, null)
            : new ResultadoDeDescarga(ruta, retencion);

    /// <summary>Libera la retención del archivo verificado; no hace nada si no había.</summary>
    public void Dispose() => _retencion?.Dispose();

    public static ResultadoDeDescarga HashNoCoincide(string motivo) =>
        new(EstadoDeDescarga.HashNoCoincide, null, motivo);

    public static ResultadoDeDescarga SinHashPublicado(string motivo) =>
        new(EstadoDeDescarga.SinHashPublicado, null, motivo);

    public static ResultadoDeDescarga Fallo(string motivo) =>
        new(EstadoDeDescarga.Fallo, null, motivo);
}

// El instalador no lleva firma de certificado de código: el hash publicado en la misma release es lo único que distingue el original de uno reemplazado en el camino.
public sealed class DescargadorDeInstalador : IDisposable
{
    // 64 caracteres hexadecimales seguidos: la forma de un SHA-256 en cualquier notación habitual.
    private static readonly Regex PatronDeHash = new("[0-9a-fA-F]{64}", RegexOptions.Compiled);

    /// <summary>Tiempo sin recibir bytes del servidor tras el cual se corta la descarga del instalador.</summary>
    public static readonly TimeSpan InactividadMaxima = TimeSpan.FromSeconds(30);

    /// <summary>Tiempo máximo para leer el archivo de hash publicado.</summary>
    public static readonly TimeSpan LimiteDelHash = TimeSpan.FromSeconds(30);

    private readonly HttpClient _http;
    private readonly AppPaths _rutas;
    private readonly IAppLogger? _logger;
    private readonly TimeSpan _inactividadMaxima;
    private readonly TimeSpan _limiteDelHash;

    /// <summary>Crea el descargador sobre la carpeta de datos indicada.</summary>
    /// <param name="rutas">Rutas de la aplicación; el instalador se guarda bajo su raíz.</param>
    /// <param name="manejador">Manejador HTTP; <c>null</c> usa el del sistema.</param>
    /// <param name="logger">Registro técnico; <c>null</c> no registra.</param>
    /// <param name="inactividadMaxima">Tiempo sin bytes que corta la descarga; <c>null</c> usa <see cref="InactividadMaxima"/>.</param>
    /// <param name="limiteDelHash">Tiempo máximo de la lectura del hash; <c>null</c> usa <see cref="LimiteDelHash"/>.</param>
    /// <exception cref="ArgumentNullException">Si <paramref name="rutas"/> es <c>null</c>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Si algún límite no es positivo.</exception>
    public DescargadorDeInstalador(
        AppPaths rutas,
        HttpMessageHandler? manejador = null,
        IAppLogger? logger = null,
        TimeSpan? inactividadMaxima = null,
        TimeSpan? limiteDelHash = null)
    {
        ArgumentNullException.ThrowIfNull(rutas);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(
            inactividadMaxima ?? InactividadMaxima, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(
            limiteDelHash ?? LimiteDelHash, TimeSpan.Zero);

        _rutas = rutas;
        _inactividadMaxima = inactividadMaxima ?? InactividadMaxima;
        _limiteDelHash = limiteDelHash ?? LimiteDelHash;
        _http = new HttpClient(manejador ?? new HttpClientHandler(), disposeHandler: true)
        {
            Timeout = Timeout.InfiniteTimeSpan,
        };

        _http.DefaultRequestHeaders.UserAgent.ParseAdd(ConsultorDeReleases.NombreDelProducto);
        _logger = logger;
    }

    public string CarpetaDeDescargas => Path.Combine(_rutas.Root, "actualizaciones");

    /// <summary>Descarga el instalador y lo verifica. Nunca lanza: el fallo vuelve como <see cref="ResultadoDeDescarga"/> con el motivo.</summary>
    /// <param name="release">Release que publica el instalador y su hash.</param>
    /// <param name="instalador">Archivo de la release que se descarga.</param>
    /// <param name="progreso">Receptor del avance; <c>null</c> no informa.</param>
    /// <param name="ct">Cancela la descarga.</param>
    /// <returns>El resultado; si es verificado, retiene el archivo hasta que se libere.</returns>
    public async Task<ResultadoDeDescarga> DescargarYVerificarAsync(
        InformacionDeRelease release,
        ActivoDeRelease instalador,
        IProgress<ProgresoDeDescarga>? progreso = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(release);
        ArgumentNullException.ThrowIfNull(instalador);

        var nombreDeArchivo = NombreDeArchivoSeguro(instalador.Nombre);

        if (nombreDeArchivo is null)
        {
            return ResultadoDeDescarga.Fallo("El nombre del instalador publicado no es válido.");
        }

        string? destino = null;
        FileStream? retenido = null;

        try
        {
            var hashPublicado = await HashPublicadoAsync(release, instalador, ct)
                .ConfigureAwait(false);

            if (hashPublicado is null)
            {
                return ResultadoDeDescarga.SinHashPublicado(
                    "La release no publica un hash SHA-256 para este archivo.");
            }

            Directory.CreateDirectory(CarpetaDeDescargas);
            destino = Path.Combine(CarpetaDeDescargas, nombreDeArchivo);

            await DescargarArchivoAsync(instalador.UrlDeDescarga, destino, progreso, ct)
                .ConfigureAwait(false);

            retenido = new FileStream(
                destino, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, useAsync: true);

            var hashCalculado = Convert.ToHexString(
                await SHA256.HashDataAsync(retenido, ct).ConfigureAwait(false));

            if (!string.Equals(hashCalculado, hashPublicado, StringComparison.OrdinalIgnoreCase))
            {
                await retenido.DisposeAsync().ConfigureAwait(false);
                retenido = null;
                BorrarSiExiste(destino);

                return ResultadoDeDescarga.HashNoCoincide(
                    "El archivo descargado no coincide con el hash publicado en la release; " +
                    "se borró sin ejecutarlo.");
            }

            var verificada = ResultadoDeDescarga.Verificada(destino, retenido);
            retenido = null;
            return verificada;
        }
        catch (Exception ex)
        {
            _logger?.TechnicalError("descargar y verificar el instalador", ex);
            retenido?.Dispose();
            BorrarSiExiste(destino);
            return ResultadoDeDescarga.Fallo(MotivoDelFallo(ex, ct));
        }
    }

    /// <summary>Quita de un nombre publicado todo lo que sea carpeta o unidad, para que el archivo caiga siempre dentro de la carpeta de descargas.</summary>
    /// <param name="nombre">Nombre del archivo tal como llega de la release.</param>
    /// <returns>El último segmento del nombre, o <c>null</c> si no queda un nombre de archivo utilizable.</returns>
    private static string? NombreDeArchivoSeguro(string nombre)
    {
        var simple = Path.GetFileName(nombre);

        return string.IsNullOrWhiteSpace(simple) || simple is "." or ".." ? null : simple;
    }

    /// <summary>Texto que se muestra al usuario cuando la descarga falla.</summary>
    /// <param name="ex">Excepción que cortó la descarga.</param>
    /// <param name="ct">Token del llamador, para distinguir su cancelación de un corte por inactividad.</param>
    /// <returns>El motivo del fallo.</returns>
    private static string MotivoDelFallo(Exception ex, CancellationToken ct) =>
        ex is OperationCanceledException && !ct.IsCancellationRequested
            ? "El servidor dejó de enviar datos y la descarga se cortó."
            : "No se pudo descargar el instalador.";

    /// <summary>Primero el asset <c>&lt;instalador&gt;.sha256</c>; si no existe, un hash suelto en el cuerpo de la release.</summary>
    /// <param name="release">Release que publica el hash.</param>
    /// <param name="instalador">Instalador cuyo hash se busca.</param>
    /// <param name="ct">Cancela la lectura.</param>
    /// <returns>El hash publicado, o <c>null</c> si la release no trae ninguno.</returns>
    /// <exception cref="OperationCanceledException">Si la lectura del asset de hash excede <see cref="LimiteDelHash"/> o se cancela.</exception>
    private async Task<string?> HashPublicadoAsync(
        InformacionDeRelease release, ActivoDeRelease instalador, CancellationToken ct)
    {
        var nombreEsperado = instalador.Nombre + ".sha256";

        var activoDeHash = release.Activos.FirstOrDefault(
            a => string.Equals(a.Nombre, nombreEsperado, StringComparison.OrdinalIgnoreCase));

        if (activoDeHash is not null)
        {
            using var corte = CancellationTokenSource.CreateLinkedTokenSource(ct);
            corte.CancelAfter(_limiteDelHash);

            var contenido = await _http.GetStringAsync(activoDeHash.UrlDeDescarga, corte.Token)
                .ConfigureAwait(false);

            var enElAsset = PatronDeHash.Match(contenido);

            if (enElAsset.Success)
            {
                return enElAsset.Value;
            }
        }

        if (release.Novedades is { } novedades)
        {
            var enElCuerpo = PatronDeHash.Match(novedades);

            if (enElCuerpo.Success)
            {
                return enElCuerpo.Value;
            }
        }

        return null;
    }

    /// <summary>Descarga la URL al archivo de destino, cortando si pasan <see cref="InactividadMaxima"/> sin recibir bytes.</summary>
    /// <param name="url">Dirección del instalador.</param>
    /// <param name="destino">Ruta del archivo local, que se crea o se pisa.</param>
    /// <param name="progreso">Receptor del avance; <c>null</c> no informa.</param>
    /// <param name="ct">Cancela la descarga.</param>
    /// <returns>Tarea que termina cuando el archivo quedó completo y cerrado.</returns>
    /// <exception cref="OperationCanceledException">Si el servidor deja de enviar bytes durante el plazo de inactividad o se cancela.</exception>
    /// <exception cref="HttpRequestException">Si el servidor responde con un estado de error.</exception>
    private async Task DescargarArchivoAsync(
        string url, string destino, IProgress<ProgresoDeDescarga>? progreso, CancellationToken ct)
    {
        using var corte = CancellationTokenSource.CreateLinkedTokenSource(ct);

        corte.CancelAfter(_inactividadMaxima);

        using var respuesta = await _http
            .GetAsync(url, HttpCompletionOption.ResponseHeadersRead, corte.Token)
            .ConfigureAwait(false);

        respuesta.EnsureSuccessStatusCode();

        var total = respuesta.Content.Headers.ContentLength;

        await using var origen = await respuesta.Content.ReadAsStreamAsync(corte.Token)
            .ConfigureAwait(false);

        corte.CancelAfter(Timeout.InfiniteTimeSpan);

        await using var archivo = new FileStream(
            destino, FileMode.Create, FileAccess.Write, FileShare.None);

        var buffer = new byte[81920];
        long descargados = 0;
        int leidos;

        while ((leidos = await LeerConLimiteAsync(origen, buffer, corte).ConfigureAwait(false)) > 0)
        {
            await archivo.WriteAsync(buffer.AsMemory(0, leidos), ct).ConfigureAwait(false);
            descargados += leidos;
            progreso?.Report(new ProgresoDeDescarga(descargados, total));
        }
    }

    /// <summary>Lee un bloque del origen con el plazo de inactividad corriendo sólo mientras espera los bytes.</summary>
    /// <param name="origen">Flujo del cuerpo de la respuesta.</param>
    /// <param name="buffer">Destino de los bytes leídos.</param>
    /// <param name="corte">Fuente de cancelación enlazada al llamador, cuyo plazo se rearma en cada lectura.</param>
    /// <returns>Cantidad de bytes leídos; cero al terminar el cuerpo.</returns>
    /// <exception cref="OperationCanceledException">Si pasa el plazo de inactividad o se cancela al llamador.</exception>
    private async ValueTask<int> LeerConLimiteAsync(
        Stream origen, byte[] buffer, CancellationTokenSource corte)
    {
        corte.CancelAfter(_inactividadMaxima);

        try
        {
            return await origen.ReadAsync(buffer, corte.Token).ConfigureAwait(false);
        }
        finally
        {
            corte.CancelAfter(Timeout.InfiniteTimeSpan);
        }
    }

    private void BorrarSiExiste(string? ruta)
    {
        if (ruta is null)
        {
            return;
        }

        try
        {
            File.Delete(ruta);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger?.TechnicalError($"borrar el instalador descartado {ruta}", ex);
        }
    }

    public void Dispose() => _http.Dispose();
}
