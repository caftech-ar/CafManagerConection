using System.Text.Json;
using System.Text.RegularExpressions;
using CafManagerConection.UseCases.Abstractions;

namespace CafManagerConection.Platform;

public enum AccionDeContenedor
{
    Iniciar,
    Detener,
    Reiniciar,
}

public sealed class ControlDeDocker
{
    private readonly IEjecutorConPrivilegios _runner;
    private readonly int _timeout;
    private readonly IAppLogger? _logger;
    private readonly Guid _conexion;
    private readonly ISeguidorDeRegistro? _streamer;
    private readonly int _timeoutDeCompose;

    /// <summary>Tiempo límite de un pull o un up -d: con varias imágenes grandes sobre un enlace lento, diez segundos no alcanzan ni para empezar.</summary>
    public const int TiempoLimiteDeComposeSegundos = 900;

    public ControlDeDocker(
        IEjecutorConPrivilegios runner,
        int timeoutSeconds = 30,
        IAppLogger? logger = null,
        Guid connectionId = default,
        int timeoutDeComposeSegundos = TiempoLimiteDeComposeSegundos)
    {
        _runner = runner;
        _timeout = timeoutSeconds;
        _timeoutDeCompose = timeoutDeComposeSegundos;
        _logger = logger;
        _conexion = connectionId;
        _streamer = runner as ISeguidorDeRegistro;
    }

    public bool PuedeSeguirRegistro => _streamer is not null;

    /// <summary>Cada línea nueva del registro del contenedor llega a <paramref name="onLinea"/>.</summary>
    /// <returns>Desecharlo es lo único que cierra la conexión SSH; sin eso <c>docker logs -f</c> sigue corriendo allá.</returns>
    public async Task<IAsyncDisposable> SeguirRegistroAsync(
        string contenedor,
        Action<string> onLinea,
        Action<string?> onCerrado,
        CancellationToken ct = default)
    {
        if (_streamer is null)
        {
            throw new InvalidOperationException(
                "Este servidor no tiene disponible el canal de registro en vivo.");
        }

        if (!EsNombreValido(contenedor))
        {
            throw new ArgumentException(
                $"«{contenedor}» no parece un nombre de contenedor.", nameof(contenedor));
        }

        _logger?.PlatformActionPerformed(_conexion, "docker logs -f");

        return await _streamer.SeguirAsync(
                $"docker logs -f --tail 200 {contenedor} 2>&1", onLinea, onCerrado, ct)
            .ConfigureAwait(false);
    }

    /// <summary>El nombre viene de <c>docker ps</c> y termina en una línea con sudo: uno con <c>;</c> ejecutaría cualquier cosa.</summary>
    private static readonly Regex NombreValido =
        new("^[a-zA-Z0-9][a-zA-Z0-9_.-]{0,127}$", RegexOptions.Compiled);

    public static bool EsNombreValido(string? nombre) =>
        nombre is not null && NombreValido.IsMatch(nombre);

    /// <summary>Inicia, detiene o reinicia un contenedor.</summary>
    /// <param name="accion">Qué hacer.</param>
    /// <param name="contenedor">El nombre; uno que no parezca un nombre no se envía.</param>
    /// <param name="ct">Cancela la acción.</param>
    /// <returns>El resultado, con lo que dijo Docker si falló.</returns>
    public async Task<InventoryResult<string>> EjecutarAsync(
        AccionDeContenedor accion, string contenedor, CancellationToken ct = default)
    {
        if (!EsNombreValido(contenedor))
        {
            return InventoryResult<string>.Fail(
                $"«{contenedor}» no parece un nombre de contenedor y no se envió nada.");
        }

        var verbo = accion switch
        {
            AccionDeContenedor.Iniciar => "start",
            AccionDeContenedor.Detener => "stop",
            _ => "restart",
        };

        // Se registra el verbo y no el contenedor: el nombre es contenido de sesión.
        _logger?.PlatformActionPerformed(_conexion, $"docker {verbo}");

        var (ok, salida, error) = await _runner
            .RunWithSudoAsync($"docker {verbo} {contenedor}", _timeout, ct)
            .ConfigureAwait(false);

        if (ok)
        {
            return InventoryResult<string>.Ok($"Listo: docker {verbo} {contenedor}");
        }

        var texto = string.IsNullOrWhiteSpace(error) ? salida : error;

        return InventoryResult<string>.Fail(
            string.IsNullOrWhiteSpace(texto)
                ? $"Docker no contestó nada al pedirle {verbo}."
                : texto.Trim());
    }

    /// <summary>Ejecuta <c>docker compose pull</c>, <c>up -d</c> o las dos sobre un proyecto, entregando la salida mientras llega.</summary>
    /// <param name="accion">Qué pasos se ejecutan.</param>
    /// <param name="destino">El proyecto, como lo devuelve <see cref="ResolverDestinoAsync"/>.</param>
    /// <param name="alRecibir">Recibe cada línea de la salida, desde otro hilo; null si sólo interesa el final.</param>
    /// <param name="ct">Cancela la ejecución; lo que compose ya hizo en el servidor queda hecho.</param>
    /// <returns>El desenlace con la salida entera. Si falta el archivo compose o el directorio no se ejecuta nada y se dice cuál falta.</returns>
    public async Task<ResultadoDeCompose> EjecutarComposeAsync(
        AccionDeCompose accion,
        DestinoDeCompose destino,
        Action<string>? alRecibir = null,
        CancellationToken ct = default)
    {
        if (ComandosDeCompose.Validar(destino) is { } problema)
        {
            return new ResultadoDeCompose(DesenlaceDeCompose.NoSeEjecuto, problema);
        }

        // Igual que con los contenedores: el verbo sí, el proyecto y las rutas no.
        _logger?.PlatformActionPerformed(
            _conexion, $"docker compose {ComandosDeCompose.Verbo(accion)}");

        var (ok, salida, error) = await _runner
            .EjecutarEnVivoAsync(
                ComandosDeCompose.Armar(accion, destino),
                _timeoutDeCompose,
                alRecibir ?? (_ => { }),
                escalarSi: s => ComandosDeCompose.PasosQueEmpezaron(accion, s) == 0,
                ct)
            .ConfigureAwait(false);

        return ComandosDeCompose.Interpretar(accion, ok, salida, error);
    }

    /// <summary>Arma el destino de compose con las etiquetas que tienen ahora los contenedores del proyecto, leídas con <c>docker inspect</c>.</summary>
    /// <param name="proyecto">El nombre del proyecto compose.</param>
    /// <param name="proyectos">Lo último que informó <c>docker compose ls</c>.</param>
    /// <param name="ct">Cancela la lectura.</param>
    /// <returns>El destino, o el error si Docker no contestó.</returns>
    public async Task<InventoryResult<DestinoDeCompose>> ResolverDestinoAsync(
        string proyecto, IReadOnlyList<ComposeProject> proyectos, CancellationToken ct = default)
    {
        if (!EsNombreValido(proyecto))
        {
            return InventoryResult<DestinoDeCompose>.Ok(new DestinoDeCompose(proyecto, [], null));
        }

        var filtro = ShellPosix.EntreComillas($"label=com.docker.compose.project={proyecto}");

        var guion = $"ids=$(docker ps -aq --filter {filtro})\n"
                    + "if [ -n \"$ids\" ]; then docker inspect --format "
                    + ShellPosix.EntreComillas(FormatoDeEtiquetas)
                    + " $ids; fi";

        var (ok, salida, error) = await _runner
            .RunWithSudoAsync(guion, _timeout, ct).ConfigureAwait(false);

        if (!ok)
        {
            return InventoryResult<DestinoDeCompose>.Fail(
                string.IsNullOrWhiteSpace(error)
                    ? $"Docker no contestó al leer las etiquetas de «{proyecto}»."
                    : error.Trim());
        }

        return InventoryResult<DestinoDeCompose>.Ok(
            DestinoDeCompose.Resolver(proyecto, proyectos, LeerEtiquetas(proyecto, salida)));
    }

    /// <summary>Una línea por contenedor con un arreglo JSON: id, nombre, working_dir, config_files y environment_file.</summary>
    // Cada valor sale entero y escapado: en la columna Labels de docker ps un «,clave=valor»
    // metido en otra etiqueta se confunde con una etiqueta propia.
    private const string FormatoDeEtiquetas =
        "[{{json .Id}},{{json .Name}}"
        + ",{{json (index .Config.Labels \"com.docker.compose.project.working_dir\")}}"
        + ",{{json (index .Config.Labels \"com.docker.compose.project.config_files\")}}"
        + ",{{json (index .Config.Labels \"com.docker.compose.project.environment_file\")}}]";

    /// <summary>Los contenedores del proyecto con sus etiquetas, desde la salida de <see cref="FormatoDeEtiquetas"/>.</summary>
    /// <param name="proyecto">El proyecto al que pertenecen todos.</param>
    /// <param name="salida">Una línea por contenedor; las que no son un arreglo de cinco textos se descartan.</param>
    /// <returns>Los contenedores, sin imagen ni estado.</returns>
    internal static IReadOnlyList<ContainerInfo> LeerEtiquetas(string proyecto, string salida)
    {
        var contenedores = new List<ContainerInfo>();

        foreach (var linea in salida.ReplaceLineEndings("\n").Split('\n'))
        {
            string?[]? valores;

            try
            {
                valores = JsonSerializer.Deserialize<string?[]>(linea.Trim());
            }
            catch (JsonException)
            {
                continue;
            }

            if (valores is not { Length: 5 } || string.IsNullOrEmpty(valores[0]))
            {
                continue;
            }

            string? Valor(int i) => string.IsNullOrEmpty(valores[i]) ? null : valores[i];

            contenedores.Add(new ContainerInfo(
                valores[0]!,
                (valores[1] ?? string.Empty).TrimStart('/'),
                string.Empty,
                string.Empty,
                string.Empty,
                [],
                proyecto,
                ComposeWorkingDir: Valor(2),
                ComposeConfigFiles: Valor(3),
                ComposeEnvironmentFile: Valor(4)));
        }

        return contenedores;
    }

    /// <summary>Los contenedores del stack con estado, salud, dependencias, redes, puertos y origen de la imagen, leídos con <c>docker inspect</c>.</summary>
    /// <param name="proyecto">El nombre del proyecto compose.</param>
    /// <param name="ct">Cancela la lectura.</param>
    /// <returns>Los servicios ordenados por nombre, o el error si Docker no contestó.</returns>
    public async Task<InventoryResult<IReadOnlyList<ServicioDelStack>>> LeerStackAsync(
        string proyecto, CancellationToken ct = default)
    {
        if (!EsNombreValido(proyecto))
        {
            return InventoryResult<IReadOnlyList<ServicioDelStack>>.Fail(
                $"«{proyecto}» no parece un nombre de proyecto compose.");
        }

        var filtro = ShellPosix.EntreComillas($"label=com.docker.compose.project={proyecto}");

        var guion = $"ids=$(docker ps -aq --filter {filtro})\n"
                    + "if [ -n \"$ids\" ]; then docker inspect --format "
                    + ShellPosix.EntreComillas(FormatoDelStack)
                    + " $ids; fi";

        var (ok, salida, error) = await _runner
            .RunWithSudoAsync(guion, _timeout, ct).ConfigureAwait(false);

        if (!ok)
        {
            return InventoryResult<IReadOnlyList<ServicioDelStack>>.Fail(
                string.IsNullOrWhiteSpace(error)
                    ? $"Docker no contestó al leer los contenedores de «{proyecto}»."
                    : error.Trim());
        }

        return InventoryResult<IReadOnlyList<ServicioDelStack>>.Ok(LeerServicios(proyecto, salida));
    }

    /// <summary>Tiempo límite de la lectura de recursos: <c>docker system df -v</c> mide cada volumen y con muchos tarda.</summary>
    private const int TiempoLimiteDeRecursosSegundos = 60;

    /// <summary>El disco de Docker, sus imágenes, contenedores, volúmenes, redes y caché, con cuánto ocupa y si están en uso.</summary>
    /// <param name="ct">Cancela la lectura.</param>
    /// <returns>Lo que se pudo leer, con una falla por cada parte que no; el error si Docker no contestó nada.</returns>
    public async Task<InventoryResult<RecursosDeDocker>> LeerRecursosAsync(CancellationToken ct = default)
    {
        var (ok, salida, error) = await _runner
            .RunWithSudoAsync(RecursosDeDockerParser.Guion, Math.Max(_timeout, TiempoLimiteDeRecursosSegundos), ct)
            .ConfigureAwait(false);

        var recursos = RecursosDeDockerParser.Parse(salida, error);

        if (!ok && recursos.Disco is null && recursos.Recursos.Count == 0 && recursos.Totales.Count == 0)
        {
            return InventoryResult<RecursosDeDocker>.Fail(
                string.IsNullOrWhiteSpace(error) ? "Docker no contestó al leer los recursos." : error.Trim());
        }

        return InventoryResult<RecursosDeDocker>.Ok(recursos);
    }

    /// <summary>El texto de una etiqueta del contenedor como valor JSON del arreglo de <see cref="FormatoDelStack"/>.</summary>
    /// <param name="clave">La etiqueta.</param>
    /// <returns>El tramo de plantilla, con la coma que lo separa del anterior.</returns>
    private static string Etiqueta(string clave) =>
        ",{{json (index .Config.Labels \"" + clave + "\")}}";

    // Sólo campos y etiquetas puntuales: Config.Env lleva contraseñas y la traza guarda la salida.
    private static readonly string FormatoDelStack =
        "[{{json .Id}},{{json .Name}},{{json .Config.Image}},{{json .State.Status}}"
        + ",{{with index .State \"Health\"}}{{json .Status}}{{else}}null{{end}}"
        + ",{{json .State.StartedAt}},{{json .State.FinishedAt}},{{json .State.ExitCode}}"
        + ",{{json .RestartCount}},{{json .HostConfig.RestartPolicy.Name}}"
        + Etiqueta("com.docker.compose.service")
        + Etiqueta("com.docker.compose.project.working_dir")
        + Etiqueta("com.docker.compose.project.config_files")
        + Etiqueta("com.docker.compose.project.environment_file")
        + Etiqueta("com.docker.compose.version")
        + Etiqueta("com.docker.compose.depends_on")
        + Etiqueta("org.opencontainers.image.source")
        + Etiqueta("org.opencontainers.image.version")
        + Etiqueta("org.opencontainers.image.revision")
        + ",[{{range $red, $conf := .NetworkSettings.Networks}}{{json $red}},{{end}}null]"
        + ",{{json .NetworkSettings.Ports}}]";

    /// <summary>Los servicios del stack desde la salida de <see cref="FormatoDelStack"/>.</summary>
    /// <param name="proyecto">El proyecto al que pertenecen todos.</param>
    /// <param name="salida">Una línea por contenedor; las que no son un arreglo de 21 valores se descartan.</param>
    /// <returns>Los servicios ordenados por nombre.</returns>
    internal static IReadOnlyList<ServicioDelStack> LeerServicios(string proyecto, string salida)
    {
        var servicios = new List<ServicioDelStack>();

        foreach (var linea in salida.ReplaceLineEndings("\n").Split('\n'))
        {
            if (LeerServicio(proyecto, linea.Trim()) is { } servicio)
            {
                servicios.Add(servicio);
            }
        }

        return servicios
            .OrderBy(s => s.Servicio, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>Un servicio desde una línea de <see cref="FormatoDelStack"/>.</summary>
    /// <param name="proyecto">El proyecto al que pertenece.</param>
    /// <param name="linea">El arreglo JSON de la línea.</param>
    /// <returns>El servicio, o null si la línea no es un arreglo de 21 valores con id.</returns>
    private static ServicioDelStack? LeerServicio(string proyecto, string linea)
    {
        if (!linea.StartsWith('['))
        {
            return null;
        }

        try
        {
            using var doc = JsonDocument.Parse(linea);
            var v = doc.RootElement;

            if (v.ValueKind != JsonValueKind.Array || v.GetArrayLength() != 21
                || Texto(v[0]) is not { } id)
            {
                return null;
            }

            var estado = Texto(v[3]) ?? string.Empty;
            var salud = Texto(v[4]);
            var codigo = v[7].ValueKind == JsonValueKind.Number ? v[7].GetInt32() : 0;

            var contenedor = new ContainerInfo(
                id,
                (Texto(v[1]) ?? string.Empty).TrimStart('/'),
                Texto(v[2]) ?? string.Empty,
                estado,
                ComoDockerPs(estado, salud, codigo),
                [],
                proyecto,
                Texto(v[10]),
                Texto(v[11]),
                Texto(v[12]),
                Texto(v[13]),
                PuertosDeInspect(v[20]));

            return new ServicioDelStack(
                contenedor,
                salud,
                Fecha(v[5]),
                estado == "running" ? null : Fecha(v[6]),
                codigo,
                v[8].ValueKind == JsonValueKind.Number ? v[8].GetInt32() : 0,
                Texto(v[9]) is { } politica && politica != "no" ? politica : null,
                Texto(v[14]),
                Dependencias(Texto(v[15])),
                v[19].ValueKind == JsonValueKind.Array
                    ? v[19].EnumerateArray().Select(Texto).OfType<string>().ToList()
                    : [],
                Texto(v[16]),
                Texto(v[17]),
                Texto(v[18]));
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException)
        {
            return null;
        }
    }

    /// <summary>El texto de un valor JSON.</summary>
    /// <param name="valor">El valor.</param>
    /// <returns>El texto, o null si no es texto o está vacío.</returns>
    private static string? Texto(JsonElement valor) =>
        valor.ValueKind == JsonValueKind.String && valor.GetString() is { Length: > 0 } texto
            ? texto
            : null;

    /// <summary>Una fecha de <c>docker inspect</c>.</summary>
    /// <param name="valor">El valor JSON con la fecha en ISO 8601.</param>
    /// <returns>La fecha, o null si falta o es el cero de Go que Docker usa para «nunca».</returns>
    private static DateTimeOffset? Fecha(JsonElement valor) =>
        Texto(valor) is { } texto
        && DateTimeOffset.TryParse(
            texto,
            System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.AdjustToUniversal
            | System.Globalization.DateTimeStyles.AssumeUniversal,
            out var fecha)
        && fecha.Year > 1
            ? fecha
            : null;

    /// <summary>El texto de Status que daría <c>docker ps</c>, para que la gravedad y el código de salida se lean igual.</summary>
    /// <param name="estado">El estado del contenedor.</param>
    /// <param name="salud">El estado del chequeo de salud, si tiene.</param>
    /// <param name="codigo">El código con que terminó.</param>
    /// <returns>«Up (healthy)», «Exited (0)» o el estado tal cual.</returns>
    private static string ComoDockerPs(string estado, string? salud, int codigo) => estado switch
    {
        "running" => salud is null ? "Up" : $"Up ({salud})",
        "exited" => $"Exited ({codigo})",
        _ => estado,
    };

    /// <summary>Las dependencias de la etiqueta <c>com.docker.compose.depends_on</c>.</summary>
    /// <param name="etiqueta">El valor, como <c>migrate:service_completed_successfully:false,db:service_healthy:true</c>.</param>
    /// <returns>Cada servicio con su condición, en el orden de la etiqueta.</returns>
    internal static IReadOnlyList<(string Servicio, string Condicion)> Dependencias(string? etiqueta) =>
        string.IsNullOrWhiteSpace(etiqueta)
            ? []
            : etiqueta
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(d => d.Split(':'))
                .Where(partes => partes[0].Length > 0)
                .Select(partes => (partes[0], partes.Length > 1 ? partes[1] : "service_started"))
                .ToList();

    /// <summary>Los puertos de <c>.NetworkSettings.Ports</c>: un objeto con cada puerto del contenedor y dónde se publica.</summary>
    /// <param name="puertos">El objeto JSON, o null si el contenedor no tiene red.</param>
    /// <returns>Un puerto por publicación, y uno interno por cada puerto sin publicar.</returns>
    private static IReadOnlyList<PuertoDeContenedor> PuertosDeInspect(JsonElement puertos)
    {
        if (puertos.ValueKind != JsonValueKind.Object)
        {
            return [];
        }

        var resultado = new List<PuertoDeContenedor>();

        foreach (var puerto in puertos.EnumerateObject())
        {
            if (puerto.Value.ValueKind != JsonValueKind.Array || puerto.Value.GetArrayLength() == 0)
            {
                resultado.Add(new PuertoDeContenedor(AlcanceDePuerto.Interno, null, null, puerto.Name));
                continue;
            }

            foreach (var publicacion in puerto.Value.EnumerateArray())
            {
                var direccion = publicacion.TryGetProperty("HostIp", out var ip) ? Texto(ip) : null;
                var publicado = publicacion.TryGetProperty("HostPort", out var hp) ? Texto(hp) : null;

                resultado.Add(new PuertoDeContenedor(
                    direccion is null ? AlcanceDePuerto.Expuesto : PuertoDeContenedor.AlcanceDe(direccion),
                    direccion,
                    publicado,
                    puerto.Name));
            }
        }

        return resultado.DistinctBy(p => (p.Alcance, p.Publicado, p.Interno)).ToList();
    }

    /// <summary>Lee los archivos compose del stack tal como están en el disco del servidor; los de entorno no, porque llevan contraseñas.</summary>
    /// <param name="destino">El proyecto, con sus archivos.</param>
    /// <param name="ct">Cancela la lectura.</param>
    /// <returns>El contenido; con varios archivos, cada uno precedido de <c>==&gt; ruta &lt;==</c>.</returns>
    public async Task<InventoryResult<string>> LeerArchivosDeComposeAsync(
        DestinoDeCompose destino, CancellationToken ct = default)
    {
        if (destino.Archivos.Count == 0)
        {
            return InventoryResult<string>.Fail(
                $"El servidor no informa con qué archivos se levantó «{destino.Proyecto}».");
        }

        var archivos = string.Join(' ', destino.Archivos.Select(ShellPosix.EntreComillas));

        var (ok, salida, error) = await _runner
            .RunWithSudoAsync($"tail -n +1 -- {archivos}", _timeout, ct).ConfigureAwait(false);

        return ok
            ? InventoryResult<string>.Ok(salida)
            : InventoryResult<string>.Fail(
                string.IsNullOrWhiteSpace(error)
                    ? $"No se pudo leer {string.Join(", ", destino.Archivos)}."
                    : error.Trim());
    }

    /// <summary>El comienzo de un comando de compose sobre el stack: con sus archivos si se pueden usar, y sólo con el nombre si no.</summary>
    /// <param name="destino">El proyecto.</param>
    /// <returns>El comando sin el verbo.</returns>
    private static string ComposeDelStack(DestinoDeCompose destino) =>
        ComandosDeCompose.Validar(destino) is null
            ? ComandosDeCompose.Prefijo(destino)
            : "docker compose -p " + ShellPosix.EntreComillas(destino.Proyecto);

    /// <summary>Las últimas líneas del registro de todos los servicios del stack.</summary>
    /// <param name="destino">El proyecto.</param>
    /// <param name="lineas">Cuántas líneas por servicio.</param>
    /// <param name="ct">Cancela la lectura.</param>
    /// <returns>El registro con el servicio al comienzo de cada línea, o el error.</returns>
    public async Task<InventoryResult<string>> LeerRegistroDelStackAsync(
        DestinoDeCompose destino, int lineas, CancellationToken ct = default)
    {
        if (!EsNombreValido(destino.Proyecto))
        {
            return InventoryResult<string>.Fail(
                $"«{destino.Proyecto}» no parece un nombre de proyecto compose.");
        }

        var (ok, salida, error) = await _runner
            .RunWithSudoAsync($"{ComposeDelStack(destino)} logs --tail {lineas} 2>&1", _timeout, ct)
            .ConfigureAwait(false);

        return ok || salida.Length > 0
            ? InventoryResult<string>.Ok(salida)
            : InventoryResult<string>.Fail(
                string.IsNullOrWhiteSpace(error) ? "compose no devolvió el registro." : error.Trim());
    }

    /// <summary>Cada línea nueva del registro de los servicios del stack llega a <paramref name="onLinea"/>.</summary>
    /// <param name="destino">El proyecto.</param>
    /// <param name="onLinea">Recibe cada línea, desde otro hilo.</param>
    /// <param name="onCerrado">Recibe el motivo cuando el canal se corta.</param>
    /// <param name="ct">Cancela la apertura.</param>
    /// <returns>Desecharlo es lo único que cierra la conexión SSH; sin eso <c>logs -f</c> sigue corriendo allá.</returns>
    /// <exception cref="InvalidOperationException">El servidor no tiene canal de registro en vivo.</exception>
    /// <exception cref="ArgumentException">El nombre del proyecto no es válido.</exception>
    public async Task<IAsyncDisposable> SeguirRegistroDelStackAsync(
        DestinoDeCompose destino,
        Action<string> onLinea,
        Action<string?> onCerrado,
        CancellationToken ct = default)
    {
        if (_streamer is null)
        {
            throw new InvalidOperationException(
                "Este servidor no tiene disponible el canal de registro en vivo.");
        }

        if (!EsNombreValido(destino.Proyecto))
        {
            throw new ArgumentException(
                $"«{destino.Proyecto}» no parece un nombre de proyecto compose.", nameof(destino));
        }

        _logger?.PlatformActionPerformed(_conexion, "docker compose logs -f");

        return await _streamer.SeguirAsync(
                $"{ComposeDelStack(destino)} logs -f --tail 0 2>&1", onLinea, onCerrado, ct)
            .ConfigureAwait(false);
    }

    // docker stats --no-stream va último: es el que tarda, y así lo demás ya está leído si corta el tiempo límite.
    public async Task<InventoryResult<DetalleDeContenedor>> GetDetalleAsync(
        string contenedor, CancellationToken ct = default)
    {
        if (!EsNombreValido(contenedor))
        {
            return InventoryResult<DetalleDeContenedor>.Fail(
                $"«{contenedor}» no parece un nombre de contenedor.");
        }

        var guion = string.Join('\n', [
            $"echo '{Marca.Resumen}'",
            // Las variables de entorno no se piden: ahí viven las contraseñas de base y las claves de API.
            "docker inspect --format "
            + "'{{.Name}}|{{.Config.Image}}|{{.State.Status}}"
            + "|{{.RestartCount}}|{{.State.StartedAt}}|{{.HostConfig.RestartPolicy.Name}}"
            + "|{{.Config.WorkingDir}}|{{.Path}} {{range .Args}}{{.}} {{end}}"
            + "|{{.Id}}|{{.Image}}|{{.Created}}' "
            + contenedor,
            $"echo '{Marca.Salud}'",
            "docker inspect --format '{{.State.Health.Status}}' " + contenedor + " 2>/dev/null",
            $"echo '{Marca.Compose}'",
            "docker inspect --format "
            + "'{{index .Config.Labels \"com.docker.compose.project\"}}"
            + "|{{index .Config.Labels \"com.docker.compose.service\"}}' "
            + contenedor + " 2>/dev/null",
            $"echo '{Marca.Redes}'",
            "docker inspect --format "
            + "'{{range $red, $conf := .NetworkSettings.Networks}}{{$red}}"
            + "{{if $conf.IPAddress}} -> {{$conf.IPAddress}}{{end}}{{\"\\n\"}}{{end}}' "
            + contenedor,
            $"echo '{Marca.Puertos}'",
            "docker port " + contenedor,
            $"echo '{Marca.Volumenes}'",
            "docker inspect --format "
            + "'{{range .Mounts}}{{.Source}} -> {{.Destination}} ({{.Mode}}){{\"\\n\"}}{{end}}' "
            + contenedor,
            $"echo '{Marca.Registro}'",
            "docker logs --tail 40 " + contenedor + " 2>&1",
            $"echo '{Marca.Consumo}'",
            "docker stats --no-stream --format "
            + "'{{.CPUPerc}}|{{.MemUsage}}|{{.MemPerc}}|{{.NetIO}}|{{.BlockIO}}|{{.PIDs}}' "
            + contenedor,
        ]);

        var (ok, salida, error) = await _runner
            .RunWithSudoAsync(guion, _timeout, ct).ConfigureAwait(false);

        if (string.IsNullOrWhiteSpace(salida))
        {
            return InventoryResult<DetalleDeContenedor>.Fail(
                string.IsNullOrWhiteSpace(error)
                    ? "Docker no devolvió nada sobre ese contenedor."
                    : error.Trim());
        }

        var detalle = DetalleDeContenedor.Interpretar(contenedor, salida);

        // El estado de salida no decide: docker port termina distinto de cero si el contenedor no publica ninguno.
        return ok || detalle.TieneAlgo
            ? InventoryResult<DetalleDeContenedor>.Ok(detalle)
            : InventoryResult<DetalleDeContenedor>.Fail(
                string.IsNullOrWhiteSpace(error) ? "No se pudo leer el detalle." : error.Trim());
    }

    internal static class Marca
    {
        public const string Resumen = "cmc:resumen";
        public const string Puertos = "cmc:puertos";
        public const string Volumenes = "cmc:volumenes";
        public const string Registro = "cmc:registro";
        public const string Consumo = "cmc:consumo";
        public const string Redes = "cmc:redes";

        public const string Salud = "cmc:salud";

        public const string Compose = "cmc:compose";
    }
}
