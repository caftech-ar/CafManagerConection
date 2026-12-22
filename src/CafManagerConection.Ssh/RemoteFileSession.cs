using CafManagerConection.Domain.Connections;
using CafManagerConection.Domain.Credentials;
using Renci.SshNet;
using Renci.SshNet.Common;
using Renci.SshNet.Sftp;
using System.Buffers;
using System.Text.RegularExpressions;

namespace CafManagerConection.Ssh;

public sealed record RemoteEntry(
    string Name,
    string FullPath,
    bool IsDirectory,
    long SizeBytes,
    DateTimeOffset ModifiedAt);

public readonly record struct TransferProgress(long BytesTransferred, long TotalBytes)
{
    public double Percent => TotalBytes == 0 ? 0 : BytesTransferred * 100.0 / TotalBytes;
}

public enum ConflictResolution
{
    Ask,
    Overwrite,
    Skip,
    KeepBoth,
}

public sealed record TransferOutcome(string File, bool Success, string? Error, bool Skipped);

/// <summary>Cómo terminó la transferencia de una carpeta.</summary>
/// <param name="Transferred">Cuántos archivos se transfirieron.</param>
/// <param name="Failed">Cuántos archivos fallaron.</param>
/// <param name="Error">El motivo cuando la carpeta entera no se pudo transferir o se canceló; <c>null</c> si se recorrió completa.</param>
/// <param name="Omitted">Cuántas entradas se dejaron afuera por tener un nombre que no se puede guardar.</param>
/// <param name="Failures">Una línea «archivo: motivo» por cada archivo que falló; <c>null</c> cuando no hubo ninguno.</param>
public sealed record DirectoryTransferOutcome(
    int Transferred,
    int Failed,
    string? Error,
    int Omitted = 0,
    IReadOnlyList<string>? Failures = null);

/// <summary>Respuesta a la pregunta «¿existe esta ruta en el servidor?»: sí, no, o no se pudo saber.</summary>
/// <param name="Existe">Si existe la ruta; <c>null</c> cuando la consulta falló.</param>
/// <param name="Error">El motivo ya traducido cuando la consulta falló; <c>null</c> en los otros dos casos.</param>
public readonly record struct ExistenciaRemota(bool? Existe, string? Error)
{
    /// <summary>La consulta no llegó a una respuesta, así que no se puede decidir ni pisar ni crear.</summary>
    public bool NoSePudoSaber => Existe is null;
}

/// <summary>Lo que el servidor devuelve de un nivel, antes de decidir qué se ofrece.</summary>
public readonly record struct EntradaCruda(
    string Name,
    string FullPath,
    bool IsDirectory,
    bool IsSymbolicLink,
    long SizeBytes,
    DateTimeOffset ModifiedAt);

public sealed record RemoteListing(IReadOnlyList<RemoteEntry> Entries, int SymbolicLinksOmitted);

/// <summary>Un enlace simbólico no se ofrece, y hay que decir cuántos se sacaron.</summary>
public static class ListadoRemoto
{
    public static RemoteListing Filtrar(IEnumerable<EntradaCruda> crudas)
    {
        var utiles = crudas.Where(e => e.Name is not "." and not "..").ToList();

        var entradas = utiles
            .Where(e => !e.IsSymbolicLink)
            .Select(e => new RemoteEntry(
                e.Name,
                e.FullPath,
                e.IsDirectory,
                e.IsDirectory ? 0 : e.SizeBytes,
                e.ModifiedAt))
            .OrderByDescending(e => e.IsDirectory)
            .ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return new RemoteListing(entradas, utiles.Count(e => e.IsSymbolicLink));
    }
}

public static class RutaRemota
{
    public static string Combinar(string carpeta, string nombre) =>
        carpeta.TrimEnd('/') + "/" + nombre.TrimStart('/');

    public static string Padre(string ruta)
    {
        var limpia = ruta.TrimEnd('/');
        var corte = limpia.LastIndexOf('/');

        return corte <= 0 ? "/" : limpia[..corte];
    }

    public static string Nombre(string ruta)
    {
        var limpia = ruta.TrimEnd('/');

        return limpia.Length == 0 ? "/" : limpia[(limpia.LastIndexOf('/') + 1)..];
    }

    public static string DesdeRutaLocal(string relativa) => relativa.Replace('\\', '/');

    public static IEnumerable<string> Ascendencia(string ruta)
    {
        var segmentos = ruta.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var acumulada = string.Empty;

        foreach (var segmento in segmentos)
        {
            acumulada += "/" + segmento;
            yield return acumulada;
        }
    }
}

/// <summary>Arma el nombre con que se conservan los dos archivos cuando el destino ya tiene uno igual.</summary>
public static class NombreSinPisar
{
    /// <summary>Agrega la fecha y hora al nombre, antes de la extensión.</summary>
    /// <param name="nombre">El nombre del archivo, sin carpeta.</param>
    /// <param name="ahora">El instante que se escribe en el nombre.</param>
    /// <returns>El nombre con el sello, como <c>informe (20261221-103000).txt</c>.</returns>
    public static string Para(string nombre, DateTimeOffset ahora)
    {
        var sello = ahora.ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture);

        return $"{Path.GetFileNameWithoutExtension(nombre)} ({sello}){Path.GetExtension(nombre)}";
    }
}

/// <summary>Decide dónde cae en el disco local cada nombre que manda el servidor, sin dejar que salga de la carpeta elegida.</summary>
internal static class DestinoLocal
{
    private static readonly SearchValues<char> Prohibidos = SearchValues.Create("\\/:*?\"<>|");

    private static readonly Regex Dispositivo = new(
        @"^(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])(\..*)?$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>Cómo se comparan las rutas locales: sin distinguir mayúsculas en Windows.</summary>
    private static StringComparison Comparacion =>
        OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    /// <summary>Indica si el nombre puede usarse tal cual como nombre de archivo o carpeta de Windows.</summary>
    /// <param name="nombre">El nombre tal como lo mandó el servidor.</param>
    /// <returns><c>false</c> si está vacío, es «.» o «..», trae separadores, unidad, comodines, caracteres de control o un nombre de dispositivo reservado, o termina en punto o espacio.</returns>
    public static bool EsNombreAdmisible(string? nombre) =>
        !string.IsNullOrEmpty(nombre)
        && nombre is not ("." or "..")
        && nombre.AsSpan().IndexOfAny(Prohibidos) < 0
        && !nombre.Any(char.IsControl)
        && nombre[^1] is not ('.' or ' ')
        && !Dispositivo.IsMatch(nombre);

    /// <summary>Decide la carpeta local donde cae el contenido de la carpeta remota que se baja.</summary>
    /// <param name="remoteDirectory">La carpeta remota elegida.</param>
    /// <param name="localParent">La carpeta local que eligió el usuario.</param>
    /// <returns>La propia carpeta elegida si la remota es la raíz «/»; si no, una subcarpeta con su nombre, o <c>null</c> si ese nombre no se puede guardar.</returns>
    public static string? RaizDeLaBajada(string remoteDirectory, string localParent)
    {
        var nombre = RutaRemota.Nombre(remoteDirectory);

        return nombre == "/" ? localParent : Resolver(localParent, localParent, nombre);
    }

    /// <summary>Resuelve el destino local de una entrada remota y comprueba que quede dentro de la carpeta raíz de la bajada.</summary>
    /// <param name="raiz">La carpeta local que eligió el usuario para la bajada.</param>
    /// <param name="carpeta">La carpeta local que contiene a la entrada, dentro de <paramref name="raiz"/>.</param>
    /// <param name="nombre">El nombre remoto de la entrada.</param>
    /// <returns>La ruta completa del destino, o <c>null</c> si el nombre no es admisible o la ruta saldría de la raíz.</returns>
    public static string? Resolver(string raiz, string carpeta, string nombre)
    {
        if (!EsNombreAdmisible(nombre))
        {
            return null;
        }

        try
        {
            var destino = Path.GetFullPath(Path.Combine(carpeta, nombre));
            var limite = Path.GetFullPath(raiz);

            var prefijo = Path.EndsInDirectorySeparator(limite)
                ? limite
                : limite + Path.DirectorySeparatorChar;

            return destino.StartsWith(prefijo, Comparacion) ? destino : null;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }
}

/// <summary>Qué carpetas crear y qué archivos bajar para una carpeta remota, ya resuelto dentro de la carpeta local elegida.</summary>
internal sealed class PlanDeBajada
{
    /// <summary>Las carpetas locales que hay que crear, la raíz incluida.</summary>
    public List<string> Carpetas { get; } = [];

    /// <summary>Cada archivo remoto con su destino local.</summary>
    public List<(string Remoto, string Local)> Archivos { get; } = [];

    /// <summary>Cuántas entradas se dejaron afuera por tener un nombre que no se puede guardar.</summary>
    public int Omitidos { get; private set; }

    /// <summary>Recorre el árbol remoto sin tocar el disco local y arma el plan de la bajada.</summary>
    /// <param name="remoto">La carpeta remota a bajar.</param>
    /// <param name="raiz">La carpeta local donde cae el contenido de <paramref name="remoto"/>.</param>
    /// <param name="listar">Lee un nivel del servidor.</param>
    /// <param name="ct">Cancela el recorrido.</param>
    /// <returns>El plan, sin las entradas cuyo nombre no es admisible ni su contenido.</returns>
    /// <exception cref="OperationCanceledException">Si se cancela el recorrido.</exception>
    public static async Task<PlanDeBajada> PlanificarAsync(
        string remoto,
        string raiz,
        Func<string, CancellationToken, Task<RemoteListing>> listar,
        CancellationToken ct)
    {
        var plan = new PlanDeBajada();

        plan.Carpetas.Add(raiz);
        await plan.RecorrerAsync(remoto, raiz, raiz, listar, ct).ConfigureAwait(false);

        return plan;
    }

    /// <summary>Agrega al plan el contenido de una carpeta remota y baja a sus subcarpetas.</summary>
    /// <param name="remoto">La carpeta remota que se lee.</param>
    /// <param name="local">Su carpeta local equivalente.</param>
    /// <param name="raiz">La carpeta raíz de la bajada, de la que ningún destino puede salir.</param>
    /// <param name="listar">Lee un nivel del servidor.</param>
    /// <param name="ct">Cancela el recorrido.</param>
    private async Task RecorrerAsync(
        string remoto,
        string local,
        string raiz,
        Func<string, CancellationToken, Task<RemoteListing>> listar,
        CancellationToken ct)
    {
        var listado = await listar(remoto, ct).ConfigureAwait(false);

        foreach (var entrada in listado.Entries)
        {
            if (DestinoLocal.Resolver(raiz, local, entrada.Name) is not { } destino)
            {
                Omitidos++;
                continue;
            }

            if (entrada.IsDirectory)
            {
                Carpetas.Add(destino);
                await RecorrerAsync(entrada.FullPath, destino, raiz, listar, ct).ConfigureAwait(false);
            }
            else
            {
                Archivos.Add((entrada.FullPath, destino));
            }
        }
    }
}

public sealed class RemoteFileSession : IAsyncDisposable
{
    private readonly SshSessionRequest _request;
    private readonly IHostKeyVerifier _verifier;
    private readonly StoredCredential? _credential;

    private readonly object _cierre = new();

    private SftpClient? _client;
    private bool _cerrado;

    public RemoteFileSession(
        SshSessionRequest request, IHostKeyVerifier verifier, StoredCredential? credential)
    {
        _request = request;
        _verifier = verifier;
        _credential = credential;
    }

    public bool IsConnected => _client is { IsConnected: true };

    /// <summary>Abre la conexión SFTP, liberando antes el cliente anterior si había uno caído o fallido.</summary>
    /// <param name="ct">Cancela la conexión.</param>
    /// <returns><c>null</c> si quedó conectada, o el mensaje del fallo.</returns>
    public async Task<string?> ConnectAsync(CancellationToken ct = default)
    {
        if (IsConnected)
        {
            return null;
        }

        SftpClient? anterior;

        lock (_cierre)
        {
            if (_cerrado)
            {
                return SshCommandRunner.TextoDeSesionCerrada;
            }

            anterior = _client;
            _client = null;
        }

        SshSession.Liberar(anterior);

        SftpClient? creado = null;

        try
        {
            var cliente = new SshSession(_request, _verifier).CreateSftpClient(_credential);
            creado = cliente;

            await Task.Run(() => cliente.Connect(), ct).ConfigureAwait(false);

            lock (_cierre)
            {
                if (!_cerrado)
                {
                    _client = cliente;
                    return null;
                }
            }

            SshSession.Liberar(cliente);
            return SshCommandRunner.TextoDeSesionCerrada;
        }
        catch (Exception ex)
        {
            SshSession.Liberar(creado);
            return SshSession.Map(ex).UserMessage;
        }
    }

    public string HomeDirectory => _client?.WorkingDirectory ?? "/";

    /// <summary>Lista un nivel del servidor.</summary>
    /// <param name="path">La carpeta remota.</param>
    /// <param name="ct">Cancela la lectura.</param>
    /// <returns>El listado, sin enlaces simbólicos.</returns>
    /// <exception cref="SshConnectionException">Si no hay una conexión SFTP abierta.</exception>
    public async Task<RemoteListing> ListAsync(string path, CancellationToken ct = default)
    {
        if (_client is not { IsConnected: true } cliente)
        {
            throw new SshConnectionException("No hay una sesión SFTP abierta.");
        }

        var crudas = await Task.Run(
            () => cliente.ListDirectory(path)
                .Select(e => new EntradaCruda(
                    e.Name,
                    e.FullName,
                    e.IsDirectory,
                    e.IsSymbolicLink,
                    e.IsDirectory ? 0 : e.Length,
                    new DateTimeOffset(e.LastWriteTimeUtc, TimeSpan.Zero)))
                .ToList(),
            ct).ConfigureAwait(false);

        return ListadoRemoto.Filtrar(crudas);
    }

    public async Task<string?> CreateDirectoryAsync(string path, CancellationToken ct = default)
    {
        try
        {
            await Task.Run(() => _client!.CreateDirectory(path), ct).ConfigureAwait(false);
            return null;
        }
        catch (Exception ex)
        {
            return Traducir(ex, path);
        }
    }

    public async Task<string?> RenameAsync(string from, string to, CancellationToken ct = default)
    {
        try
        {
            await Task.Run(() => _client!.RenameFile(from, to), ct).ConfigureAwait(false);
            return null;
        }
        catch (Exception ex)
        {
            return Traducir(ex, from);
        }
    }

    public async Task<string?> DeleteAsync(
        string path, bool isDirectory, CancellationToken ct = default)
    {
        try
        {
            await Task.Run(
                () =>
                {
                    if (isDirectory)
                    {
                        BorrarRecursivo(path);
                    }
                    else
                    {
                        _client!.DeleteFile(path);
                    }
                },
                ct).ConfigureAwait(false);

            return null;
        }
        catch (Exception ex)
        {
            return Traducir(ex, path);
        }
    }

    /// <summary>SFTP sólo borra directorios vacíos, así que hay que vaciarlos primero.</summary>
    private void BorrarRecursivo(string path)
    {
        foreach (var e in _client!.ListDirectory(path))
        {
            if (e.Name is "." or "..")
            {
                continue;
            }

            if (e.IsDirectory)
            {
                BorrarRecursivo(e.FullName);
            }
            else
            {
                _client.DeleteFile(e.FullName);
            }
        }

        _client.DeleteDirectory(path);
    }

    /// <summary>Consulta si una ruta existe en el servidor sin bloquear al llamador.</summary>
    /// <param name="path">La ruta remota.</param>
    /// <param name="ct">Cancela la consulta.</param>
    /// <returns>Si existe, si no existe, o que no se pudo saber con el motivo traducido. Nunca lanza.</returns>
    public async Task<ExistenciaRemota> ExistsAsync(string path, CancellationToken ct = default)
    {
        if (_client is not { IsConnected: true } cliente)
        {
            return new ExistenciaRemota(null, ConexionPerdida);
        }

        try
        {
            var existe = await Task.Run(() => cliente.Exists(path), ct).ConfigureAwait(false);

            return new ExistenciaRemota(existe, null);
        }
        catch (OperationCanceledException)
        {
            return new ExistenciaRemota(null, "Cancelado.");
        }
        catch (Exception ex)
        {
            return new ExistenciaRemota(null, Traducir(ex, path));
        }
    }

    public async Task<TransferOutcome> UploadAsync(
        string localPath,
        string remotePath,
        IProgress<TransferProgress>? progress = null,
        CancellationToken ct = default)
    {
        var nombre = Path.GetFileName(localPath);

        try
        {
            var total = new FileInfo(localPath).Length;

            await Task.Run(
                () =>
                {
                    using var stream = File.OpenRead(localPath);
                    _client!.UploadFile(
                        stream,
                        remotePath,
                        canOverride: true,
                        uploaded =>
                        {
                            ct.ThrowIfCancellationRequested();
                            progress?.Report(new TransferProgress((long)uploaded, total));
                        });
                },
                ct).ConfigureAwait(false);

            return new TransferOutcome(nombre, true, null, false);
        }
        catch (OperationCanceledException)
        {
            return new TransferOutcome(nombre, false, "Cancelado.", false);
        }
        catch (Exception ex)
        {
            return new TransferOutcome(
                nombre, false, Traducir(ex, ex is SshException ? remotePath : localPath), false);
        }
    }

    /// <summary>Baja un archivo a uno temporal junto al destino y lo deja en su lugar sólo cuando la descarga terminó bien.</summary>
    /// <param name="remotePath">El archivo remoto.</param>
    /// <param name="localPath">El destino local; si ya existe se reemplaza al terminar, y si la descarga falla o se cancela queda intacto.</param>
    /// <param name="progress">Recibe el avance en bytes.</param>
    /// <param name="ct">Cancela la descarga.</param>
    /// <returns>El resultado de la descarga; nunca lanza.</returns>
    public async Task<TransferOutcome> DownloadAsync(
        string remotePath,
        string localPath,
        IProgress<TransferProgress>? progress = null,
        CancellationToken ct = default)
    {
        var nombre = Path.GetFileName(remotePath);
        var temporal = TemporalJuntoA(localPath);

        try
        {
            var total = await Task.Run(
                () => _client!.GetAttributes(remotePath).Size, ct).ConfigureAwait(false);

            await Task.Run(
                () =>
                {
                    using (var stream = File.Create(temporal))
                    {
                        _client!.DownloadFile(
                            remotePath,
                            stream,
                            downloaded =>
                            {
                                ct.ThrowIfCancellationRequested();
                                progress?.Report(new TransferProgress((long)downloaded, total));
                            });
                    }

                    File.Move(temporal, localPath, overwrite: true);
                },
                ct).ConfigureAwait(false);

            return new TransferOutcome(nombre, true, null, false);
        }
        catch (OperationCanceledException)
        {
            TryDelete(temporal);
            return new TransferOutcome(nombre, false, "Cancelado.", false);
        }
        catch (Exception ex)
        {
            TryDelete(temporal);

            return new TransferOutcome(
                nombre, false, Traducir(ex, ex is SshException ? remotePath : localPath), false);
        }
    }

    /// <summary>Arma el nombre del archivo temporal en la carpeta del destino, distinto en cada llamada.</summary>
    /// <param name="destino">La ruta local final.</param>
    /// <returns>La misma ruta con un sufijo único y la extensión <c>.parte</c>.</returns>
    private static string TemporalJuntoA(string destino) =>
        $"{destino}.{Guid.NewGuid().ToString("N")[..8]}.parte";

    /// <summary>Sube una carpeta local con todo su contenido a la carpeta remota indicada.</summary>
    /// <param name="localDirectory">La carpeta local.</param>
    /// <param name="remoteParent">La carpeta remota donde se crea.</param>
    /// <param name="progress">Recibe el avance por archivo.</param>
    /// <param name="ct">Cancela la subida.</param>
    /// <param name="resolveConflict">Decide qué hacer con cada archivo que ya existe en el servidor, recibiendo su ruta relativa; si contesta <c>null</c> se cancela la subida, y si es <c>null</c> se reemplaza sin preguntar.</param>
    /// <returns>Cuántos archivos se subieron y cuántos fallaron, con el motivo de cada fallo, o el motivo si no empezó o se canceló.</returns>
    public Task<DirectoryTransferOutcome> UploadDirectoryAsync(
        string localDirectory,
        string remoteParent,
        IProgress<TransferProgress>? progress = null,
        CancellationToken ct = default,
        Func<string, Task<ConflictResolution?>>? resolveConflict = null) =>
        IsConnected
            ? Task.Run(
                () => SubirCarpetaAsync(localDirectory, remoteParent, progress, resolveConflict, ct),
                ct)
            : Task.FromResult(
                new DirectoryTransferOutcome(0, 0, "No hay una sesión SFTP abierta."));

    /// <summary>Sube una carpeta local con todo su contenido, contando como fallido cada archivo cuya carpeta remota no se pudo asegurar ni consultar.</summary>
    /// <param name="localDirectory">La carpeta local.</param>
    /// <param name="remoteParent">La carpeta remota donde se crea.</param>
    /// <param name="progress">Recibe el avance por archivo.</param>
    /// <param name="resolveConflict">Decide qué hacer con cada archivo que ya existe; <c>null</c> reemplaza sin preguntar.</param>
    /// <param name="ct">Cancela la subida.</param>
    /// <returns>Cuántos archivos se subieron y cuántos fallaron, o el motivo si no empezó.</returns>
    private async Task<DirectoryTransferOutcome> SubirCarpetaAsync(
        string localDirectory,
        string remoteParent,
        IProgress<TransferProgress>? progress,
        Func<string, Task<ConflictResolution?>>? resolveConflict,
        CancellationToken ct)
    {
        try
        {
            var raiz = RutaRemota.Combinar(
                remoteParent, Path.GetFileName(SinBarraFinal(localDirectory)));

            var archivos = ArchivosLocales(localDirectory).ToList();

            if (await AsegurarDirectorioAsync(raiz, ct).ConfigureAwait(false) is { } errorDeRaiz)
            {
                return new DirectoryTransferOutcome(0, 0, errorDeRaiz);
            }

            return await TransferenciaDeCarpeta.SubirAsync(
                archivos,
                localDirectory,
                raiz,
                AsegurarDirectorioAsync,
                ExistsAsync,
                (local, remoto) => UploadAsync(local, remoto, null, ct),
                resolveConflict,
                progress,
                ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return new DirectoryTransferOutcome(0, 0, "Cancelado.");
        }
        catch (Exception ex)
        {
            return new DirectoryTransferOutcome(0, 0, Traducir(ex, localDirectory));
        }
    }

    /// <summary>Baja una carpeta remota con todo su contenido dentro de la carpeta local elegida.</summary>
    /// <param name="remoteDirectory">La carpeta remota; si es la raíz, su contenido cae directo en <paramref name="localParent"/>.</param>
    /// <param name="localParent">La carpeta local que eligió el usuario.</param>
    /// <param name="progress">Recibe el avance por archivo.</param>
    /// <param name="ct">Cancela la bajada.</param>
    /// <param name="resolveConflict">Decide qué hacer con cada archivo que ya existe en el disco, recibiendo su ruta relativa; si contesta <c>null</c> se cancela la bajada, y si es <c>null</c> se reemplaza sin preguntar.</param>
    /// <returns>Cuántos archivos se bajaron y cuántos fallaron, con el motivo de cada fallo, y cuántas entradas se omitieron.</returns>
    public Task<DirectoryTransferOutcome> DownloadDirectoryAsync(
        string remoteDirectory,
        string localParent,
        IProgress<TransferProgress>? progress = null,
        CancellationToken ct = default,
        Func<string, Task<ConflictResolution?>>? resolveConflict = null) =>
        IsConnected
            ? Task.Run(
                () => BajarCarpetaAsync(remoteDirectory, localParent, progress, resolveConflict, ct),
                ct)
            : Task.FromResult(
                new DirectoryTransferOutcome(0, 0, "No hay una sesión SFTP abierta."));

    /// <summary>Baja una carpeta remota dentro de la carpeta local elegida, omitiendo y contando las entradas cuyo nombre no se puede guardar.</summary>
    /// <param name="remoteDirectory">La carpeta remota; si es la raíz, su contenido cae directo en <paramref name="localParent"/>.</param>
    /// <param name="localParent">La carpeta local que eligió el usuario.</param>
    /// <param name="progress">Recibe el avance por archivo.</param>
    /// <param name="resolveConflict">Decide qué hacer con cada archivo que ya existe; <c>null</c> reemplaza sin preguntar.</param>
    /// <param name="ct">Cancela la bajada.</param>
    /// <returns>Cuántos archivos se bajaron, cuántos fallaron y cuántas entradas se omitieron.</returns>
    private async Task<DirectoryTransferOutcome> BajarCarpetaAsync(
        string remoteDirectory,
        string localParent,
        IProgress<TransferProgress>? progress,
        Func<string, Task<ConflictResolution?>>? resolveConflict,
        CancellationToken ct)
    {
        try
        {
            if (DestinoLocal.RaizDeLaBajada(remoteDirectory, localParent) is not { } raiz)
            {
                return new DirectoryTransferOutcome(
                    0,
                    0,
                    $"El nombre «{RutaRemota.Nombre(remoteDirectory)}» no se puede guardar como carpeta en Windows y no se bajó nada.",
                    1);
            }

            var plan = await PlanDeBajada.PlanificarAsync(remoteDirectory, raiz, ListAsync, ct)
                .ConfigureAwait(false);

            foreach (var carpeta in plan.Carpetas)
            {
                Directory.CreateDirectory(carpeta);
            }

            var resultado = await TransferenciaDeCarpeta.BajarAsync(
                plan,
                raiz,
                (remoto, local) => DownloadAsync(remoto, local, null, ct),
                resolveConflict,
                progress,
                ct).ConfigureAwait(false);

            return resultado with { Omitted = plan.Omitidos };
        }
        catch (OperationCanceledException)
        {
            return new DirectoryTransferOutcome(0, 0, "Cancelado.");
        }
        catch (Exception ex)
        {
            return new DirectoryTransferOutcome(0, 0, Traducir(ex, remoteDirectory));
        }
    }

    /// <summary>Crea cada nivel de la ruta remota que falte, sin intentar crear uno cuya existencia no se pudo consultar.</summary>
    /// <param name="path">La carpeta remota que tiene que quedar creada.</param>
    /// <param name="ct">Cancela la operación.</param>
    /// <returns><c>null</c> si la ruta quedó lista, o el motivo traducido del primer nivel que falló.</returns>
    /// <exception cref="OperationCanceledException">Si se cancela la operación.</exception>
    private async Task<string?> AsegurarDirectorioAsync(string path, CancellationToken ct)
    {
        foreach (var nivel in RutaRemota.Ascendencia(path))
        {
            ct.ThrowIfCancellationRequested();

            var existencia = await ExistsAsync(nivel, ct).ConfigureAwait(false);

            if (existencia.NoSePudoSaber)
            {
                return existencia.Error;
            }

            if (existencia.Existe == true)
            {
                continue;
            }

            if (await CreateDirectoryAsync(nivel, ct).ConfigureAwait(false) is { } error)
            {
                return error;
            }
        }

        return null;
    }

    /// <summary>Un punto de reanálisis se saltea: seguirlo puede volver sobre sí mismo.</summary>
    private static IEnumerable<string> ArchivosLocales(string carpeta)
    {
        if ((File.GetAttributes(carpeta) & FileAttributes.ReparsePoint) != 0)
        {
            yield break;
        }

        foreach (var archivo in Directory.EnumerateFiles(carpeta))
        {
            if ((File.GetAttributes(archivo) & FileAttributes.ReparsePoint) == 0)
            {
                yield return archivo;
            }
        }

        foreach (var hija in Directory.EnumerateDirectories(carpeta))
        {
            foreach (var archivo in ArchivosLocales(hija))
            {
                yield return archivo;
            }
        }
    }

    private static string SinBarraFinal(string ruta) =>
        ruta.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

    /// <summary>Borra un archivo local si existe, sin lanzar si no se puede.</summary>
    /// <param name="path">El archivo a borrar.</param>
    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    /// <summary>Lo que el usuario lee cuando se perdió la conexión SFTP.</summary>
    public const string ConexionPerdida = "Se perdió la conexión con el servidor.";

    /// <summary>Traduce un fallo de SFTP al mensaje que ve el usuario.</summary>
    /// <param name="ex">El fallo.</param>
    /// <param name="path">La ruta sobre la que se operaba.</param>
    /// <returns>El mensaje en español.</returns>
    public static string Traducir(Exception ex, string path) => ex switch
    {
        SftpPermissionDeniedException =>
            $"Sin permisos sobre {path}.",

        SftpPathNotFoundException =>
            $"No se encontró {path}.",

        SshConnectionException =>
            ConexionPerdida,

        UnauthorizedAccessException =>
            $"Sin permisos sobre {path}.",

        IOException e when e.Message.Contains("space", StringComparison.OrdinalIgnoreCase) =>
            "No hay espacio suficiente en el destino.",

        _ => ex.Message,
    };

    public async ValueTask DisposeAsync()
    {
        SftpClient? cliente;

        lock (_cierre)
        {
            _cerrado = true;
            cliente = _client;
            _client = null;
        }

        try
        {
            if (cliente is { IsConnected: true })
            {
                await Task.Run(() => cliente.Disconnect()).ConfigureAwait(false);
            }

            cliente?.Dispose();
        }
        catch (Exception)
        {
        }
    }
}
