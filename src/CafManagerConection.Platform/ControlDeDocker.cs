using System.Text.Json;
using System.Text.RegularExpressions;
using CafManagerConection.UseCases.Abstractions;

namespace CafManagerConection.Platform;

/// <summary>Qué se le pide a un contenedor.</summary>
public enum AccionDeContenedor
{
    /// <summary>Arrancar el contenedor.</summary>
    Iniciar,
    /// <summary>Detener el contenedor.</summary>
    Detener,
    /// <summary>Reiniciar el contenedor.</summary>
    Reiniciar,
}

/// <summary>Acciones sobre los contenedores y los stacks compose de un servidor, y lectura de su ficha.</summary>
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

    /// <summary>Control de Docker sobre un servidor.</summary>
    /// <param name="runner">Ejecuta los comandos, con reintento por sudo.</param>
    /// <param name="timeoutSeconds">Tiempo límite de cada comando.</param>
    /// <param name="logger">Registro de las acciones; null para no registrar.</param>
    /// <param name="connectionId">La conexión a la que se atribuyen las acciones en el registro.</param>
    /// <param name="timeoutDeComposeSegundos">Tiempo límite de un pull o un up -d.</param>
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

    /// <summary>Si el servidor tiene un canal para seguir el registro de un contenedor en vivo.</summary>
    public bool PuedeSeguirRegistro => _streamer is not null;

    /// <summary>Cada línea nueva del registro del contenedor llega a <paramref name="onLinea"/>; Docker se usa con sudo sin contraseña si el usuario no puede sin privilegios.</summary>
    /// <param name="contenedor">El nombre del contenedor.</param>
    /// <param name="onLinea">Recibe cada línea, desde otro hilo.</param>
    /// <param name="onCerrado">Recibe el motivo cuando el canal se corta; si Docker exige sudo con contraseña, lo dice.</param>
    /// <param name="ct">Cancela la apertura.</param>
    /// <param name="opciones">Cuántas líneas, desde cuándo, con hora y con qué texto; null para las últimas 200 sin filtro.</param>
    /// <returns>Desecharlo es lo único que cierra la conexión SSH; sin eso <c>docker logs -f</c> sigue corriendo allá.</returns>
    /// <exception cref="InvalidOperationException">El servidor no tiene canal de registro en vivo.</exception>
    /// <exception cref="ArgumentException">El nombre o las opciones no son válidos.</exception>
    public async Task<IAsyncDisposable> SeguirRegistroAsync(
        string contenedor,
        Action<string> onLinea,
        Action<string?> onCerrado,
        CancellationToken ct = default,
        OpcionesDeRegistro? opciones = null)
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

        var comando = ComandosDeRegistro.DeContenedor(
            contenedor, opciones ?? new OpcionesDeRegistro(), seguir: true);

        _logger?.PlatformActionPerformed(_conexion, "docker logs -f");

        var permiso = new RechazoDelSeguimiento();

        return await _streamer.SeguirAsync(
                comando, permiso.Filtrar(onLinea), permiso.Cerrar(onCerrado), ct)
            .ConfigureAwait(false);
    }

    /// <summary>Distingue un seguimiento que se cortó porque Docker exige sudo con contraseña de uno que se cortó por otra causa.</summary>
    internal sealed class RechazoDelSeguimiento
    {
        private int _rechazado;
        private int _llegoContenido;

        /// <summary>Envuelve el receptor de líneas: el rechazo de permiso que abre el flujo se anota y no llega a quien mira; desde la primera línea que no es rechazo todo pasa.</summary>
        /// <param name="destino">Quien recibe las líneas del registro.</param>
        /// <returns>El receptor que filtra el rechazo inicial.</returns>
        public Action<string> Filtrar(Action<string> destino) => linea =>
        {
            if (Volatile.Read(ref _llegoContenido) == 0 && ComandosDeRegistro.EsRechazo(linea))
            {
                Interlocked.Exchange(ref _rechazado, 1);
                return;
            }

            Interlocked.Exchange(ref _llegoContenido, 1);
            destino(linea);
        };

        /// <summary>Envuelve el aviso de cierre: si hubo rechazo de permiso, el motivo es que Docker necesita sudo.</summary>
        /// <param name="destino">Quien recibe el motivo del cierre.</param>
        /// <returns>El aviso que reemplaza el motivo cuando corresponde.</returns>
        public Action<string?> Cerrar(Action<string?> destino) => motivo =>
            destino(Volatile.Read(ref _rechazado) != 0
                ? $"{ComandosDeRegistro.DockerNecesitaSudo} y sudo pide contraseña: el seguimiento en vivo no puede continuar. Seguilo desde el terminal de la sesión."
                : motivo);
    }

    /// <summary>El nombre viene de <c>docker ps</c> y termina en una línea con sudo: uno con <c>;</c> ejecutaría cualquier cosa.</summary>
    private static readonly Regex NombreValido =
        new("^[a-zA-Z0-9][a-zA-Z0-9_.-]{0,127}$", RegexOptions.Compiled);

    /// <summary>Si un texto sirve como nombre de contenedor o de proyecto compose.</summary>
    /// <param name="nombre">El nombre a revisar.</param>
    /// <returns>Verdadero si es un nombre que Docker acepta; falso si es null o trae caracteres que no corresponden.</returns>
    public static bool EsNombreValido(string? nombre) =>
        nombre is not null && NombreValido.IsMatch(nombre);

    /// <summary>El guion que abre bash dentro del contenedor y, si no lo tiene, sh.</summary>
    private const string GuionDelShellDelContenedor = "command -v bash >/dev/null && exec bash || exec sh";

    /// <summary>El comando que abre un shell interactivo dentro del contenedor, para escribirlo en el prompt de la sesión.</summary>
    /// <param name="contenedor">El nombre del contenedor; uno que no parezca un nombre no arma ningún comando.</param>
    /// <param name="conSudo">Si el comando lleva <c>sudo</c> delante, para un servidor donde Docker lo exige.</param>
    /// <returns>El comando con el nombre entre comillas; null si el nombre no es válido.</returns>
    public static string? ComandoParaEntrar(string? contenedor, bool conSudo)
    {
        if (!EsNombreValido(contenedor) || contenedor!.Any(char.IsControl))
        {
            return null;
        }

        var comando = $"docker exec -it {ShellPosix.EntreComillas(contenedor!)} "
                      + $"sh -c {ShellPosix.EntreComillas(GuionDelShellDelContenedor)}";

        return conSudo ? $"sudo {comando}" : comando;
    }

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
            .RunWithSudoAsync(
                $"docker {verbo} {contenedor}",
                Math.Max(_timeout, TiempoLimiteDeAccionSobreContenedorSegundos),
                ct)
            .ConfigureAwait(false);

        if (ok)
        {
            return InventoryResult<string>.Ok($"Listo: docker {verbo} {contenedor}");
        }

        var texto = string.IsNullOrWhiteSpace(error) ? salida : error;

        return InventoryResult<string>.Fail(
            string.IsNullOrWhiteSpace(texto)
                ? $"Docker no contestó nada al pedirle {verbo}."
                : ConAvisoDeTiempoAgotado(texto.Trim()));
    }

    /// <summary>Tiempo límite de iniciar, detener o reiniciar un contenedor: <c>docker stop</c> espera hasta 10 s a que cierre antes de forzarlo, o lo que declare <c>stop_grace_period</c>.</summary>
    private const int TiempoLimiteDeAccionSobreContenedorSegundos = 60;

    /// <summary>Aclara en el mensaje de un tiempo agotado que la acción pudo haber terminado igual en el servidor.</summary>
    /// <param name="mensaje">Lo que informó el ejecutor.</param>
    /// <param name="queRevisar">Qué conviene mirar en el servidor para saber cómo quedó.</param>
    /// <returns>El mensaje con la aclaración si fue un tiempo agotado; si no, tal cual.</returns>
    private static string ConAvisoDeTiempoAgotado(
        string mensaje, string queRevisar = "el estado actual del contenedor") =>
        mensaje.Contains("excedió los", StringComparison.OrdinalIgnoreCase)
        || mensaje.Contains("timed out", StringComparison.OrdinalIgnoreCase)
            ? $"{mensaje} La acción pudo haber terminado igual en el servidor: revisá {queRevisar}."
            : mensaje;

    /// <summary>Ejecuta <c>docker compose pull</c>, <c>up -d</c> o las dos sobre un proyecto, entregando la salida mientras llega.</summary>
    /// <param name="accion">Qué pasos se ejecutan.</param>
    /// <param name="destino">El proyecto, como lo devuelve <see cref="ResolverDestinoAsync"/>.</param>
    /// <param name="alRecibir">Recibe cada línea de la salida, desde otro hilo; null si sólo interesa el final.</param>
    /// <param name="ct">Cancela la ejecución; lo que compose ya hizo en el servidor queda hecho.</param>
    /// <param name="servicio">El servicio sobre el que actúan los pasos, con el nombre validado; null si actúan sobre el proyecto entero.</param>
    /// <returns>El desenlace con la salida entera. Si falta el archivo compose o el directorio no se ejecuta nada y se dice cuál falta.</returns>
    public async Task<ResultadoDeCompose> EjecutarComposeAsync(
        AccionDeCompose accion,
        DestinoDeCompose destino,
        Action<string>? alRecibir = null,
        CancellationToken ct = default,
        string? servicio = null)
    {
        if (ComandosDeCompose.Validar(destino, servicio) is { } problema)
        {
            return new ResultadoDeCompose(DesenlaceDeCompose.NoSeEjecuto, problema);
        }

        // Igual que con los contenedores: el verbo sí, el proyecto y las rutas no.
        _logger?.PlatformActionPerformed(
            _conexion, $"docker compose {ComandosDeCompose.Verbo(accion)}");

        var (ok, salida, error) = await _runner
            .EjecutarEnVivoAsync(
                ComandosDeCompose.Armar(accion, destino, servicio),
                _timeoutDeCompose,
                alRecibir ?? (_ => { }),
                escalarSi: s => ComandosDeCompose.DebeEscalarse(accion, s, servicio),
                ct)
            .ConfigureAwait(false);

        return ComandosDeCompose.Interpretar(accion, ok, salida, error, servicio);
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

        var guion = $"ids=$(docker ps -aq --filter {filtro}) || exit 1\n"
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

    /// <summary>Una línea por contenedor con un arreglo JSON: id, nombre, working_dir, config_files, environment_file y oneoff.</summary>
    // Cada valor sale entero y escapado: en la columna Labels de docker ps un «,clave=valor»
    // metido en otra etiqueta se confunde con una etiqueta propia.
    private const string FormatoDeEtiquetas =
        "[{{json .Id}},{{json .Name}}"
        + ",{{json (index .Config.Labels \"com.docker.compose.project.working_dir\")}}"
        + ",{{json (index .Config.Labels \"com.docker.compose.project.config_files\")}}"
        + ",{{json (index .Config.Labels \"com.docker.compose.project.environment_file\")}}"
        + ",{{json (index .Config.Labels \"com.docker.compose.oneoff\")}}]";

    /// <summary>Los contenedores del proyecto con sus etiquetas, desde la salida de <see cref="FormatoDeEtiquetas"/>.</summary>
    /// <param name="proyecto">El proyecto al que pertenecen todos.</param>
    /// <param name="salida">Una línea por contenedor; las que no son un arreglo de seis textos se descartan.</param>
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

            if (valores is not { Length: 6 } || string.IsNullOrEmpty(valores[0]))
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
                ComposeEnvironmentFile: Valor(4),
                ComposeOneOff: EsOneOff(valores[5])));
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

        var guion = $"ids=$(docker ps -aq --filter {filtro}) || exit 1\n"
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

    /// <summary>Tiempo límite de borrar un recurso o vaciar la caché: <c>docker builder prune</c> y <c>docker volume rm</c> sobre varios GiB tardan más que una lectura.</summary>
    private const int TiempoLimiteDeLimpiezaSegundos = 300;

    /// <summary>Borra una imagen o un volumen sin uso por su identificador real.</summary>
    /// <param name="recurso">La imagen o el volumen; uno que no pase <see cref="ComandosDeLimpieza.Validar"/> no se envía.</param>
    /// <param name="ct">Cancela la acción.</param>
    /// <returns>Lo que dijo Docker, o el motivo por el que no se pudo.</returns>
    public Task<InventoryResult<string>> BorrarRecursoAsync(
        RecursoDeDocker recurso, CancellationToken ct = default)
    {
        if (ComandosDeLimpieza.Validar(recurso) is { } problema)
        {
            return Task.FromResult(InventoryResult<string>.Fail($"{problema} No se envió nada."));
        }

        return EjecutarLimpiezaAsync(
            ComandosDeLimpieza.Armar(recurso)!,
            recurso.Clase == ClaseDeRecurso.Imagen ? "docker image rm" : "docker volume rm",
            ct);
    }

    /// <summary>Vacía la caché de compilación entera.</summary>
    /// <param name="ct">Cancela la acción.</param>
    /// <returns>Lo que dijo Docker, o el motivo por el que no se pudo.</returns>
    public Task<InventoryResult<string>> LimpiarCacheAsync(CancellationToken ct = default) =>
        EjecutarLimpiezaAsync(ComandosDeLimpieza.LimpiarCache, "docker builder prune", ct);

    /// <summary>Ejecuta un comando de limpieza con el tiempo límite propio y el sudo que resuelve el ejecutor.</summary>
    /// <param name="comando">El comando ya armado y validado.</param>
    /// <param name="accion">El verbo que se anota en el registro de la aplicación, sin el recurso.</param>
    /// <param name="ct">Cancela la acción.</param>
    /// <returns>La salida de Docker si salió bien, o su error si no.</returns>
    private async Task<InventoryResult<string>> EjecutarLimpiezaAsync(
        string comando, string accion, CancellationToken ct)
    {
        _logger?.PlatformActionPerformed(_conexion, accion);

        var (ok, salida, error) = await _runner
            .RunWithSudoAsync(comando, Math.Max(_timeout, TiempoLimiteDeLimpiezaSegundos), ct)
            .ConfigureAwait(false);

        if (ok)
        {
            return InventoryResult<string>.Ok(
                string.IsNullOrWhiteSpace(salida) ? $"Listo: {comando}" : salida.Trim());
        }

        var texto = string.IsNullOrWhiteSpace(error) ? salida : error;

        return InventoryResult<string>.Fail(
            string.IsNullOrWhiteSpace(texto)
                ? $"Docker no contestó nada al pedirle {accion}."
                : ConAvisoDeTiempoAgotado(texto.Trim(), "lo que quedó en la solapa Recursos"));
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
        + ",{{json .NetworkSettings.Ports}}"
        + Etiqueta("com.docker.compose.oneoff")
        + "]";

    /// <summary>Los servicios del stack desde la salida de <see cref="FormatoDelStack"/>; los contenedores creados con <c>docker compose run</c> no son servicios y quedan afuera.</summary>
    /// <param name="proyecto">El proyecto al que pertenecen todos.</param>
    /// <param name="salida">Una línea por contenedor; las que no son un arreglo de 22 valores se descartan.</param>
    /// <returns>Los servicios ordenados por nombre.</returns>
    internal static IReadOnlyList<ServicioDelStack> LeerServicios(string proyecto, string salida)
    {
        var servicios = new List<ServicioDelStack>();

        foreach (var linea in salida.ReplaceLineEndings("\n").Split('\n'))
        {
            if (LeerServicio(proyecto, linea.Trim()) is { } servicio && !servicio.Contenedor.ComposeOneOff)
            {
                servicios.Add(servicio);
            }
        }

        return servicios
            .OrderBy(s => s.Servicio, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>Si el valor de la etiqueta <c>com.docker.compose.oneoff</c> marca un contenedor creado con <c>docker compose run</c>.</summary>
    /// <param name="valor">El valor de la etiqueta, que compose escribe como <c>True</c> o <c>False</c>.</param>
    /// <returns>True si el valor es «true», sin distinguir mayúsculas.</returns>
    private static bool EsOneOff(string? valor) =>
        string.Equals(valor, "true", StringComparison.OrdinalIgnoreCase);

    /// <summary>Un servicio desde una línea de <see cref="FormatoDelStack"/>.</summary>
    /// <param name="proyecto">El proyecto al que pertenece.</param>
    /// <param name="linea">El arreglo JSON de la línea.</param>
    /// <returns>El servicio, o null si la línea no es un arreglo de 22 valores con id.</returns>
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

            if (v.ValueKind != JsonValueKind.Array || v.GetArrayLength() != 22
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
                PuertosDeInspect(v[20]),
                EsOneOff(Texto(v[21])));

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

    /// <summary>Tiempo límite de leer un registro: con miles de líneas y un filtro, diez segundos no alcanzan.</summary>
    private const int TiempoLimiteDeRegistroSegundos = 60;

    /// <summary>Las últimas líneas del registro de todos los servicios del stack.</summary>
    /// <param name="destino">El proyecto.</param>
    /// <param name="lineas">Cuántas líneas por servicio.</param>
    /// <param name="ct">Cancela la lectura.</param>
    /// <returns>El registro con el servicio al comienzo de cada línea, o el error.</returns>
    public Task<InventoryResult<string>> LeerRegistroDelStackAsync(
        DestinoDeCompose destino, int lineas, CancellationToken ct = default) =>
        LeerRegistroDelStackAsync(destino, new OpcionesDeRegistro(lineas), ct);

    /// <summary>El registro del stack, acotado por cantidad de líneas, ventana de tiempo, marcas de hora, texto y servicio.</summary>
    /// <param name="destino">El proyecto.</param>
    /// <param name="opciones">Cómo se acota; con un servicio lee sólo ese.</param>
    /// <param name="ct">Cancela la lectura.</param>
    /// <returns>El registro con el servicio al comienzo de cada línea, o el error.</returns>
    public async Task<InventoryResult<string>> LeerRegistroDelStackAsync(
        DestinoDeCompose destino, OpcionesDeRegistro opciones, CancellationToken ct = default)
    {
        if (!EsNombreValido(destino.Proyecto))
        {
            return InventoryResult<string>.Fail(
                $"«{destino.Proyecto}» no parece un nombre de proyecto compose.");
        }

        if (ComandosDeRegistro.Validar(opciones) is { } problema)
        {
            return InventoryResult<string>.Fail(problema);
        }

        var (ok, salida, error) = await _runner
            .RunWithSudoAsync(
                ComandosDeRegistro.DeStack(ComposeDelStack(destino), opciones, seguir: false),
                Math.Max(_timeout, TiempoLimiteDeRegistroSegundos),
                ct)
            .ConfigureAwait(false);

        return ResultadoDelRegistro(ok, salida, error, "compose no devolvió el registro.");
    }

    /// <summary>El registro de un contenedor, acotado por cantidad de líneas, ventana de tiempo, marcas de hora y texto.</summary>
    /// <param name="contenedor">El nombre del contenedor.</param>
    /// <param name="opciones">Cómo se acota.</param>
    /// <param name="ct">Cancela la lectura.</param>
    /// <returns>El registro, o el error.</returns>
    public async Task<InventoryResult<string>> LeerRegistroDeContenedorAsync(
        string contenedor, OpcionesDeRegistro opciones, CancellationToken ct = default)
    {
        if (!EsNombreValido(contenedor))
        {
            return InventoryResult<string>.Fail($"«{contenedor}» no parece un nombre de contenedor.");
        }

        if (ComandosDeRegistro.Validar(opciones) is { } problema)
        {
            return InventoryResult<string>.Fail(problema);
        }

        var (ok, salida, error) = await _runner
            .RunWithSudoAsync(
                ComandosDeRegistro.DeContenedor(contenedor, opciones, seguir: false),
                Math.Max(_timeout, TiempoLimiteDeRegistroSegundos),
                ct)
            .ConfigureAwait(false);

        return ResultadoDelRegistro(ok, salida, error, "Docker no devolvió el registro.");
    }

    /// <summary>Traduce lo que devolvió una lectura de registro: el registro mismo, el rechazo de permiso dicho como tal, o el error.</summary>
    /// <param name="ok">Si el comando terminó bien.</param>
    /// <param name="salida">La salida, que trae el registro.</param>
    /// <param name="error">La salida de error.</param>
    /// <param name="sinRegistro">Qué decir si no hubo ni registro ni error.</param>
    /// <returns>El resultado de la lectura.</returns>
    private static InventoryResult<string> ResultadoDelRegistro(
        bool ok, string salida, string error, string sinRegistro)
    {
        if (!ok && ComandosDeRegistro.EsSoloElRechazo(salida))
        {
            return InventoryResult<string>.Fail(
                $"{ComandosDeRegistro.DockerNecesitaSudo} y sudo pide contraseña: no se pudo leer el registro.");
        }

        return ok || salida.Length > 0
            ? InventoryResult<string>.Ok(salida)
            : InventoryResult<string>.Fail(
                string.IsNullOrWhiteSpace(error) ? sinRegistro : error.Trim());
    }

    /// <summary>Cada línea nueva del registro de los servicios del stack llega a <paramref name="onLinea"/>, empezando por las últimas que ya había, en un solo canal y sin hueco entre unas y otras.</summary>
    /// <param name="destino">El proyecto.</param>
    /// <param name="onLinea">Recibe cada línea, desde otro hilo.</param>
    /// <param name="onCerrado">Recibe el motivo cuando el canal se corta; si Docker exige sudo con contraseña, lo dice.</param>
    /// <param name="ct">Cancela la apertura.</param>
    /// <param name="opciones">Cuántas líneas, desde cuándo, con hora, con qué texto y de qué servicio; null para las últimas 200 de todos.</param>
    /// <returns>Desecharlo es lo único que cierra la conexión SSH; sin eso <c>logs -f</c> sigue corriendo allá.</returns>
    /// <exception cref="InvalidOperationException">El servidor no tiene canal de registro en vivo.</exception>
    /// <exception cref="ArgumentException">El nombre del proyecto o las opciones no son válidos.</exception>
    public async Task<IAsyncDisposable> SeguirRegistroDelStackAsync(
        DestinoDeCompose destino,
        Action<string> onLinea,
        Action<string?> onCerrado,
        CancellationToken ct = default,
        OpcionesDeRegistro? opciones = null)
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

        var comando = ComandosDeRegistro.DeStack(
            ComposeDelStack(destino), opciones ?? new OpcionesDeRegistro(), seguir: true);

        _logger?.PlatformActionPerformed(_conexion, "docker compose logs -f");

        var permiso = new RechazoDelSeguimiento();

        return await _streamer.SeguirAsync(
                comando, permiso.Filtrar(onLinea), permiso.Cerrar(onCerrado), ct)
            .ConfigureAwait(false);
    }

    /// <summary>El resumen del contenedor como un arreglo JSON de una línea: cada campo, y el comando con la ruta y los argumentos por separado, es un valor propio.</summary>
    internal const string FormatoDelResumen =
        "[{{json .Name}},{{json .Config.Image}},{{json .State.Status}},{{json .RestartCount}}"
        + ",{{json .State.StartedAt}},{{json .HostConfig.RestartPolicy.Name}},{{json .Config.WorkingDir}}"
        + ",{{json .Path}},{{json .Args}},{{json .Id}},{{json .Image}},{{json .Created}}]";

    /// <summary>Cómo terminó el contenedor: código de salida, falta de memoria, hora de fin y error del estado.</summary>
    internal const string FormatoDeLaTerminacion =
        "[{{json .State.ExitCode}},{{json .State.OOMKilled}},{{json .State.FinishedAt}},{{json .State.Error}}]";

    /// <summary>Los límites de memoria en bytes y de CPU en milmillonésimas de núcleo; cero es sin límite.</summary>
    internal const string FormatoDeLosLimites =
        "[{{json .HostConfig.Memory}},{{json .HostConfig.NanoCpus}}]";

    /// <summary>Una línea por chequeo de salud, del más viejo al más nuevo: racha de fallos, código y los primeros 300 caracteres de la salida; sin chequeo de salud no imprime nada.</summary>
    internal const string FormatoDelChequeo =
        "{{with index .State \"Health\"}}{{$racha := .FailingStreak}}{{range .Log}}{{\"\\n\"}}"
        + "[{{json $racha}},{{json .ExitCode}},{{json (printf \"%.300s\" .Output)}}]{{end}}{{end}}";

    /// <summary>Lee el detalle de un contenedor en una sola ida y vuelta, con <c>docker stats</c> al final porque es lo que tarda y así lo demás ya está leído si corta el tiempo límite.</summary>
    /// <param name="contenedor">El nombre del contenedor.</param>
    /// <param name="ct">Cancela la lectura.</param>
    /// <returns>El detalle, o el error si Docker no contestó.</returns>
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
            "docker inspect --format " + ShellPosix.EntreComillas(FormatoDelResumen) + " " + contenedor,
            $"echo '{Marca.Salud}'",
            "docker inspect --format '{{.State.Health.Status}}' " + contenedor + " 2>/dev/null",
            $"echo '{Marca.Chequeo}'",
            "docker inspect --format " + ShellPosix.EntreComillas(FormatoDelChequeo)
            + " " + contenedor + " 2>/dev/null | tail -n 1",
            $"echo '{Marca.Terminacion}'",
            "docker inspect --format " + ShellPosix.EntreComillas(FormatoDeLaTerminacion)
            + " " + contenedor + " 2>/dev/null",
            $"echo '{Marca.Limites}'",
            "docker inspect --format " + ShellPosix.EntreComillas(FormatoDeLosLimites)
            + " " + contenedor + " 2>/dev/null",
            $"echo '{Marca.Compose}'",
            "docker inspect --format "
            + "'{{index .Config.Labels \"com.docker.compose.project\"}}"
            + "|{{index .Config.Labels \"com.docker.compose.service\"}}' "
            + contenedor + " 2>/dev/null",
            $"echo '{Marca.Etiquetas}'",
            "docker inspect --format '{{json .Config.Labels}}' " + contenedor + " 2>/dev/null",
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

        public const string Chequeo = "cmc:chequeo";

        public const string Terminacion = "cmc:terminacion";

        public const string Limites = "cmc:limites";

        public const string Compose = "cmc:compose";

        public const string Etiquetas = "cmc:etiquetas";
    }
}
