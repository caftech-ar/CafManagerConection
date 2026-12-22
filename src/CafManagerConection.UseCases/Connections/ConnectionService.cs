using System.Globalization;
using System.Text;
using CafManagerConection.Domain.Connections;
using CafManagerConection.Domain.Credentials;
using CafManagerConection.UseCases.Abstractions;
using CafManagerConection.UseCases.Folders;
using CafManagerConection.UseCases.Inheritance;

namespace CafManagerConection.UseCases.Connections;

public sealed record ConnectionSummary(
    Guid Id,
    Guid? FolderId,
    string Name,
    Protocol Protocol,
    string Host,
    int EffectivePort,
    string? EffectiveUserName,
    DateTimeOffset? LastConnectedAt,
    int SortOrder,
    Guid? ParentConnectionId = null,
    string? Description = null,
    string? ClaveDeColor = null,
    bool IsFavorite = false,
    Etiqueta? Etiqueta = null,
    string? ClaveDeIcono = null)
{
    public bool TieneEtiqueta => Etiqueta is not null;
}

public sealed class ConnectionService
{
    /// <summary>Entrada de <see cref="Exception.Data"/> con dónde quedó lo que no se pudo limpiar —la conexión, o la <see cref="ReferenciaDeSecreto"/>—; nunca el secreto.</summary>
    public const string DatoDeCredencialHuerfana = "cmc:credencialHuerfana";

    private readonly IConnectionRepository _connections;
    private readonly IFolderRepository _folders;
    private readonly ICredentialStore _credentials;
    private readonly ITagRepository? _tags;
    private readonly IAppLogger? _registro;
    private readonly IConnectionHistoryRepository? _historial;

    public ConnectionService(
        IConnectionRepository connections,
        IFolderRepository folders,
        ICredentialStore credentials,
        ITagRepository? tags = null,
        IAppLogger? registro = null,
        IConnectionHistoryRepository? historial = null)
    {
        _connections = connections;
        _folders = folders;
        _credentials = credentials;
        _tags = tags;
        _registro = registro;
        _historial = historial;
    }

    public async Task<SettingsResolver> CreateResolverAsync(CancellationToken ct = default) =>
        new(await _folders.GetAllAsync(ct).ConfigureAwait(false));

    public async Task<IReadOnlyList<ConnectionSummary>> GetTreeAsync(CancellationToken ct = default)
    {
        var resolver = await CreateResolverAsync(ct).ConfigureAwait(false);
        var connections = await _connections.GetAllAsync(ct).ConfigureAwait(false);
        var catalogo = await LeerCatalogoAsync(ct).ConfigureAwait(false);
        var ultimas = await UltimasConexionesAsync(ct).ConfigureAwait(false);

        // La conexión rápida vive en el mismo repositorio pero no es una entrada del árbol; se filtra acá.
        return connections
            .Where(c => !c.EsRapida)
            .Select(c => ToSummary(c, resolver, catalogo, ultimas))
            .ToList();
    }

    /// <summary>Cuándo conectó bien cada conexión por última vez, según el historial.</summary>
    private async Task<IReadOnlyDictionary<Guid, DateTimeOffset>> UltimasConexionesAsync(
        CancellationToken ct) =>
        _historial is null
            ? new Dictionary<Guid, DateTimeOffset>()
            : await _historial.UltimaConexionExitosaPorConexionAsync(ct).ConfigureAwait(false);

    /// <summary>Arma el destino de una conexión rápida sin dejar rastro en el árbol.</summary>
    public async Task<OperationResult<Guid>> CreateQuickAsync(
        string? userName, string host, int port, CancellationToken ct = default)
    {
        var nombre = string.IsNullOrWhiteSpace(userName) ? host : $"{userName}@{host}";

        if (nombre.Length > Connection.MaxNameLength)
        {
            nombre = nombre[..Connection.MaxNameLength];
        }

        var conexion = new Connection(Guid.NewGuid(), nombre, Protocol.Ssh, host)
        {
            UserName = userName,
            EsRapida = true,
        };

        if (port != Connection.DefaultPortFor(Protocol.Ssh))
        {
            conexion.SetPort(port);
        }

        var record = new ConnectionRecord(conexion);
        var validation = ConnectionValidator.Validate(record);

        if (!validation.IsValid)
        {
            return OperationResult<Guid>.Fail(validation.ToMessage());
        }

        await _connections.AddAsync(record, ct).ConfigureAwait(false);
        return OperationResult<Guid>.Ok(conexion.Id);
    }

    /// <summary>Apaga la marca que la escondía del árbol; el resto lo define el editor de siempre.</summary>
    public async Task<OperationResult> MarkAsSavedAsync(Guid id, CancellationToken ct = default)
    {
        var record = await _connections.GetByIdAsync(id, ct).ConfigureAwait(false);

        if (record is null)
        {
            return OperationResult.Fail("La conexión ya no existe.");
        }

        record.Connection.EsRapida = false;
        record.Connection.Touch();
        await _connections.UpdateAsync(record, ct).ConfigureAwait(false);
        return OperationResult.Ok();
    }

    public async Task<int> LimpiarConexionesRapidasAsync(CancellationToken ct = default)
    {
        var todas = await _connections.GetAllAsync(ct).ConfigureAwait(false);
        var huerfanas = todas.Where(c => c.EsRapida).ToList();

        foreach (var conexion in huerfanas)
        {
            await DeleteAsync(conexion.Id, ct).ConfigureAwait(false);
        }

        return huerfanas.Count;
    }

    /// <summary>Filtra por nombre, host o usuario sin distinguir mayúsculas ni acentos.</summary>
    public async Task<IReadOnlyList<ConnectionSummary>> SearchAsync(
        string query, CancellationToken ct = default)
    {
        var all = await GetTreeAsync(ct).ConfigureAwait(false);

        if (string.IsNullOrWhiteSpace(query))
        {
            return all;
        }

        var needle = Normalize(query);

        return all.Where(c => Coincide(c, needle)).ToList();
    }

    /// <summary>Busca también en descripción, etiqueta y entorno por su nombre, no por la sigla.</summary>
    private static bool Coincide(ConnectionSummary c, string needle) =>
        Contiene(c.Name, needle) ||
        Contiene(c.Host, needle) ||
        Contiene(c.EffectiveUserName, needle) ||
        Contiene(c.Description, needle) ||
        Contiene(c.Etiqueta?.Nombre, needle) ||
        Contiene(c.Etiqueta?.Codigo, needle);

    private static bool Contiene(string? valor, string needle) =>
        !string.IsNullOrEmpty(valor) &&
        Normalize(valor).Contains(needle, StringComparison.Ordinal);

    public Task<ConnectionRecord?> GetDetailAsync(Guid id, CancellationToken ct = default) =>
        _connections.GetByIdAsync(id, ct);

    public async Task<OperationResult<Guid>> CreateAsync(
        ConnectionRecord record,
        CredentialPromptResult? credential = null,
        CancellationToken ct = default)
    {
        var validation = ConnectionValidator.Validate(record);
        if (!validation.IsValid)
        {
            return OperationResult<Guid>.Fail(validation.ToMessage());
        }

        if (credential is not null)
        {
            record.Connection.TieneSecreto = true;
            record.Connection.UserName ??= credential.UserName;
        }

        record.Connection.SortOrder =
            await AbrirLugarAsync(record.Connection, null, ct).ConfigureAwait(false);

        await _connections.AddAsync(record, ct).ConfigureAwait(false);

        if (credential is null)
        {
            return OperationResult<Guid>.Ok(record.Connection.Id);
        }

        // Despues del alta y no antes: el secreto es una columna de la conexion, asi que antes de
        // que la fila exista no hay donde escribirlo y el UPDATE no afecta a nadie.
        var donde = ReferenciaDeSecreto.DeConexion(
            record.Connection.Id, record.Connection.Protocol);

        try
        {
            await _credentials.WriteAsync(donde, credential.Secret.ToArray(), ct)
                .ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            // La conexion quedaria diciendo que tiene contraseña sin tenerla, y eso no se ve hasta
            // que falla la sesion. Se deshace el alta entera.
            await CompensarAltaAsync(record.Connection.Id, ex).ConfigureAwait(false);
            throw;
        }

        return OperationResult<Guid>.Ok(record.Connection.Id);
    }

    public async Task<OperationResult> UpdateAsync(
        ConnectionRecord record,
        CredentialPromptResult? credential = null,
        CancellationToken ct = default)
    {
        var validation = ConnectionValidator.Validate(record);
        if (!validation.IsValid)
        {
            return OperationResult.Fail(validation.ToMessage());
        }

        var teniaSecreto = record.Connection.TieneSecreto;
        ReferenciaDeSecreto? secretoNuevo = null;

        if (credential is not null)
        {
            var referencia = ReferenciaDeSecreto.DeConexion(
                record.Connection.Id, record.Connection.Protocol);

            var existiaAntes = await _credentials.ExistsAsync(referencia, ct).ConfigureAwait(false);

            await _credentials.WriteAsync(referencia, credential.Secret.ToArray(), ct)
                .ConfigureAwait(false);

            record.Connection.TieneSecreto = true;

            if (!existiaAntes)
            {
                secretoNuevo = referencia;
            }
        }

        record.Connection.Touch();

        try
        {
            await _connections.UpdateAsync(record, ct).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            record.Connection.TieneSecreto = teniaSecreto;

            if (secretoNuevo is { } referencia)
            {
                await CompensarCredencialAsync(referencia, ex).ConfigureAwait(false);
            }

            throw;
        }

        return OperationResult.Ok();
    }

    private async Task CompensarAltaAsync(Guid conexion, Exception causa)
    {
        try
        {
            await _connections.DeleteAsync(conexion, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception falla)
        {
            _registro?.TechnicalError(
                $"deshacer el alta de la conexión {conexion:D} tras fallar el guardado de su "
                + "contraseña", falla);

            causa.Data[DatoDeCredencialHuerfana] = conexion.ToString("D");
        }
    }

    private async Task CompensarCredencialAsync(ReferenciaDeSecreto referencia, Exception causa)
    {
        try
        {
            await _credentials.DeleteAsync(referencia, CancellationToken.None)
                .ConfigureAwait(false);
        }
        catch (Exception falla)
        {
            // La referencia dice donde esta el secreto, no cual es: registrarla es lo que permite
            // limpiarlo.
            _registro?.TechnicalError($"limpiar la contraseña huérfana de {referencia}", falla);
            causa.Data[DatoDeCredencialHuerfana] = referencia.ToString();
        }
    }

    /// <summary>El secreto está en la fila de la conexión, así que se va con ella y no puede quedar huérfano.</summary>
    public async Task<OperationResult> DeleteAsync(Guid id, CancellationToken ct = default)
    {
        var record = await _connections.GetByIdAsync(id, ct).ConfigureAwait(false);
        if (record is null)
        {
            return OperationResult.Fail("La conexión ya no existe.");
        }

        await _connections.DeleteAsync(id, ct).ConfigureAwait(false);
        return OperationResult.Ok();
    }

    public async Task<OperationResult> ClearCredentialAsync(Guid id, CancellationToken ct = default)
    {
        var record = await _connections.GetByIdAsync(id, ct).ConfigureAwait(false);
        if (record is null)
        {
            return OperationResult.Fail("La conexión ya no existe.");
        }

        // Sin clave logica el secreto es de esta fila y de ninguna otra: no hay que averiguar si
        // alguien mas lo usa.
        await _credentials.DeleteAsync(
            ReferenciaDeSecreto.DeConexion(record.Connection.Id, record.Connection.Protocol), ct)
            .ConfigureAwait(false);

        record.Connection.TieneSecreto = false;
        await _connections.UpdateAsync(record, ct).ConfigureAwait(false);
        return OperationResult.Ok();
    }

    public async Task<bool> HasStoredCredentialAsync(Guid id, CancellationToken ct = default)
    {
        var record = await _connections.GetByIdAsync(id, ct).ConfigureAwait(false);

        return record is not null
               && record.Connection.TieneSecreto
               && await _credentials.ExistsAsync(
                   ReferenciaDeSecreto.DeConexion(
                       record.Connection.Id, record.Connection.Protocol), ct)
                   .ConfigureAwait(false);
    }

    /// <summary>Se advierte, no se impide.</summary>
    public async Task<bool> IsNameDuplicatedAsync(
        Guid? folderId, string name, Guid? excludingId = null, CancellationToken ct = default)
    {
        var all = await _connections.GetAllAsync(ct).ConfigureAwait(false);

        return all.Any(c =>
            c.FolderId == folderId &&
            c.Id != excludingId &&
            string.Equals(c.Name, name.Trim(), StringComparison.OrdinalIgnoreCase));
    }

    public async Task<OperationResult<Guid>> DuplicateAsync(Guid id, CancellationToken ct = default)
    {
        var original = await _connections.GetByIdAsync(id, ct).ConfigureAwait(false);
        if (original is null)
        {
            return OperationResult<Guid>.Fail("La conexión ya no existe.");
        }

        var o = original.Connection;
        var copia = new Connection(Guid.NewGuid(), $"{o.Name} (copia)", o.Protocol, o.Host)
        {
            FolderId = o.FolderId,
            UserName = o.UserName,
            Notes = o.Notes,
            SortOrder = o.SortOrder + 1,
            Description = o.Description,
            ClaveDeColor = o.ClaveDeColor,
            ClaveDeIcono = o.ClaveDeIcono,
            IsFavorite = o.IsFavorite,
            TagId = o.TagId,
        };
        copia.SetPort(o.Port);

        foreach (var (nombre, valor) in o.CustomFields)
        {
            copia.SetCustomField(nombre, valor);
        }

        if (o.TieneSecreto)
        {
            var secreto = await _credentials
                .ReadAsync(ReferenciaDeSecreto.DeConexion(o.Id, o.Protocol), ct)
                .ConfigureAwait(false);

            if (secreto is not null)
            {
                try
                {
                    await _credentials.WriteAsync(
                        ReferenciaDeSecreto.DeConexion(copia.Id, copia.Protocol), secreto, ct)
                        .ConfigureAwait(false);

                    copia.TieneSecreto = true;
                }
                finally
                {
                    Array.Clear(secreto);
                }
            }
        }

        var record = new ConnectionRecord(
            copia,
            original.Rdp is null ? null : Clone(original.Rdp, copia.Id),
            original.Ssh is null ? null : Clone(original.Ssh, copia.Id),
            original.Web is null ? null : Clone(original.Web, copia.Id));

        await _connections.AddAsync(record, ct).ConfigureAwait(false);
        return OperationResult<Guid>.Ok(copia.Id);
    }

    /// <summary>Mueve la conexión y le deja su lugar dentro de la carpeta; sin <paramref name="posicion"/> va al alfabético.</summary>
    public async Task<OperationResult> MoveAsync(
        Guid id, Guid? folderId, int? posicion = null, CancellationToken ct = default)
    {
        var record = await _connections.GetByIdAsync(id, ct).ConfigureAwait(false);
        if (record is null)
        {
            return OperationResult.Fail("La conexión ya no existe.");
        }

        var hijas = (await _connections.GetAllAsync(ct).ConfigureAwait(false))
            .Where(c => c.ParentConnectionId == id)
            .Select(c => c.Id)
            .ToList();

        record.Connection.FolderId = folderId;
        record.Connection.ParentConnectionId = null;

        record.Connection.SortOrder =
            await AbrirLugarAsync(record.Connection, posicion, ct).ConfigureAwait(false);

        record.Connection.Touch();
        await _connections.UpdateAsync(record, ct).ConfigureAwait(false);
        await MoverHijasAsync(hijas, folderId, ct).ConfigureAwait(false);

        return OperationResult.Ok();
    }

    /// <summary>Arrastra las hijas a la carpeta del padre: la herencia sube por la carpeta, y dejarlas atrás les cambiaría el usuario y la contraseña con los que conectan.</summary>
    private async Task MoverHijasAsync(
        IReadOnlyList<Guid> hijas, Guid? folderId, CancellationToken ct)
    {
        foreach (var hija in hijas)
        {
            var registro = await _connections.GetByIdAsync(hija, ct).ConfigureAwait(false);

            if (registro is null)
            {
                continue;
            }

            registro.Connection.FolderId = folderId;
            registro.Connection.Touch();
            await _connections.UpdateAsync(registro, ct).ConfigureAwait(false);
        }
    }

    /// <summary>Cambia la etiqueta sin abrir el editor; <c>null</c> la quita.</summary>
    public async Task<OperationResult> SetTagAsync(
        Guid id, Guid? tagId, CancellationToken ct = default)
    {
        var record = await _connections.GetByIdAsync(id, ct).ConfigureAwait(false);
        if (record is null)
        {
            return OperationResult.Fail("La conexión ya no existe.");
        }

        record.Connection.TagId = tagId;
        record.Connection.Touch();
        await _connections.UpdateAsync(record, ct).ConfigureAwait(false);
        return OperationResult.Ok();
    }

    /// <summary>Marca o desmarca la conexión como favorita sin abrir el editor.</summary>
    /// <param name="id">La conexión a cambiar.</param>
    /// <param name="favorita">Verdadero para marcarla, falso para quitarla de favoritas.</param>
    /// <param name="ct">Cancelación.</param>
    /// <returns>Éxito, o un fallo si la conexión ya no existe.</returns>
    public async Task<OperationResult> SetFavoriteAsync(
        Guid id, bool favorita, CancellationToken ct = default)
    {
        var record = await _connections.GetByIdAsync(id, ct).ConfigureAwait(false);
        if (record is null)
        {
            return OperationResult.Fail("La conexión ya no existe.");
        }

        record.Connection.IsFavorite = favorita;
        record.Connection.Touch();
        await _connections.UpdateAsync(record, ct).ConfigureAwait(false);
        return OperationResult.Ok();
    }

    /// <summary>Renumera a las hermanas dejando libre el lugar que le toca, y devuelve cuál es.</summary>
    private async Task<int> AbrirLugarAsync(
        Connection conexion, int? posicion, CancellationToken ct)
    {
        var hermanas = (await _connections.GetAllAsync(ct).ConfigureAwait(false))
            .Where(c => c.Id != conexion.Id
                        && c.FolderId == conexion.FolderId
                        && c.ParentConnectionId == conexion.ParentConnectionId
                        && !c.EsRapida)
            .ToList();

        var lugar = Math.Clamp(
            posicion ?? OrdenAlfabetico.Posicion(
                [.. hermanas.Select(c => c.Name)], conexion.Name),
            0,
            hermanas.Count);

        var orden = hermanas.Select(c => c.Id).ToList();
        orden.Insert(lugar, conexion.Id);

        await _connections.ReorderAsync(conexion.FolderId, orden, ct).ConfigureAwait(false);
        return lugar;
    }

    /// <summary>Cuelga una conexión de otra, o la suelta si <paramref name="parentId"/> es <c>null</c>.</summary>
    public async Task<OperationResult> SetParentAsync(
        Guid id, Guid? parentId, CancellationToken ct = default)
    {
        var record = await _connections.GetByIdAsync(id, ct).ConfigureAwait(false);
        if (record is null)
        {
            return OperationResult.Fail("La conexión ya no existe.");
        }

        Connection? padre = null;

        if (parentId is { } pid)
        {
            var registroPadre = await _connections.GetByIdAsync(pid, ct).ConfigureAwait(false);
            if (registroPadre is null)
            {
                return OperationResult.Fail("La conexión de destino ya no existe.");
            }

            padre = registroPadre.Connection;
        }

        var todas = await _connections.GetAllAsync(ct).ConfigureAwait(false);
        var tieneHijas = todas.Any(c => c.ParentConnectionId == id);

        var validacion = ConnectionValidator.ValidateParent(record.Connection, padre, tieneHijas);

        if (!validacion.IsValid)
        {
            return OperationResult.Fail(validacion.ToMessage());
        }

        record.Connection.ParentConnectionId = parentId;

        if (padre is not null)
        {
            record.Connection.FolderId = padre.FolderId;
        }

        record.Connection.Touch();
        await _connections.UpdateAsync(record, ct).ConfigureAwait(false);
        return OperationResult.Ok();
    }

    public async Task<IReadOnlyList<string>> PreviewMoveAsync(
        Guid id, Guid? newFolderId, CancellationToken ct = default)
    {
        var record = await _connections.GetByIdAsync(id, ct).ConfigureAwait(false);
        if (record is null)
        {
            return [];
        }

        var resolver = await CreateResolverAsync(ct).ConfigureAwait(false);
        return resolver.DiffOnMove(record.Connection, newFolderId, record.Rdp, record.Ssh);
    }

    public Task ReorderAsync(
        Guid? folderId, IReadOnlyList<Guid> orderedIds, CancellationToken ct = default) =>
        _connections.ReorderAsync(folderId, orderedIds, ct);

    private async Task<CatalogoDeEtiquetas> LeerCatalogoAsync(CancellationToken ct) =>
        _tags is null
            ? new CatalogoDeEtiquetas()
            : new CatalogoDeEtiquetas(await _tags.GetAllAsync(ct).ConfigureAwait(false));

    private static ConnectionSummary ToSummary(
        Connection c,
        SettingsResolver resolver,
        CatalogoDeEtiquetas catalogo,
        IReadOnlyDictionary<Guid, DateTimeOffset> ultimas)
    {
        var efectivo = resolver.Resolve(c);

        var etiqueta = efectivo.TagId.IsDefined ? catalogo.Por(efectivo.TagId.Value) : null;

        return new ConnectionSummary(
            c.Id, c.FolderId, c.Name, c.Protocol, c.Host,
            efectivo.ResolvedPort, efectivo.UserName.Value,
            ultimas.TryGetValue(c.Id, out var cuando) ? cuando : null,
            c.SortOrder,
            c.ParentConnectionId,
            c.Description,
            c.ClaveDeColor,
            c.IsFavorite,
            etiqueta,
            c.ClaveDeIcono);
    }

    internal static string Normalize(string value)
    {
        var descompuesto = value.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(descompuesto.Length);

        foreach (var c in descompuesto)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
            {
                sb.Append(char.ToLowerInvariant(c));
            }
        }

        return sb.ToString().Normalize(NormalizationForm.FormC);
    }

    private static RdpSettings Clone(RdpSettings s, Guid newId) => new()
    {
        ConnectionId = newId,
        Domain = s.Domain,
        ClipboardEnabled = s.ClipboardEnabled,
        IgnoreCertificateWarnings = s.IgnoreCertificateWarnings,
        AbreEnVentanaPropia = s.AbreEnVentanaPropia,
    };

    private static SshSettings Clone(SshSettings s, Guid newId) => new()
    {
        ConnectionId = newId,
        AuthMethod = s.AuthMethod,
        PrivateKeyPath = s.PrivateKeyPath,
        CertificatePath = s.CertificatePath,
        KnownHostFingerprint = s.KnownHostFingerprint,
        KeepAliveSeconds = s.KeepAliveSeconds,
    };

    private static WebSettings Clone(WebSettings s, Guid newId) => new()
    {
        ConnectionId = newId,
        Url = s.Url,
        Browser = s.Browser,
        PrivateWindow = s.PrivateWindow,
    };
}
