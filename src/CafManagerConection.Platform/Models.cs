namespace CafManagerConection.Platform;

public enum ServiceState
{
    NotInstalled,

    NotRunning,

    NoPermission,

    Available,
}

public sealed record ServerCapabilities(
    bool IsLinux,
    ServiceState Docker,
    ServiceState Nginx,
    ServiceState Supervisord)
{
    public static ServerCapabilities None { get; } =
        new(false, ServiceState.NotInstalled, ServiceState.NotInstalled, ServiceState.NotInstalled);

    public bool HasDocker => Docker != ServiceState.NotInstalled;

    public bool HasNginx => Nginx != ServiceState.NotInstalled;

    public bool HasSupervisord => Supervisord != ServiceState.NotInstalled;

    public bool DockerNeedsSudo => Docker == ServiceState.NoPermission;

    public static string Explicar(string servicio, ServiceState estado) => estado switch
    {
        ServiceState.NotInstalled => $"{servicio} no está instalado en este servidor.",
        ServiceState.NotRunning => $"{servicio} está instalado pero no está corriendo.",
        ServiceState.NoPermission =>
            $"{servicio} está corriendo, pero este usuario no puede consultarlo. "
            + "Hace falta permiso de sudo para ese comando, o pertenecer al grupo correspondiente.",
        _ => string.Empty,
    };
}

/// <summary>Un contenedor de <c>docker ps</c>, con las etiquetas de compose que sirven para volver a ejecutarlo.</summary>
public sealed record ContainerInfo(
    string Id,
    string Name,
    string Image,
    string State,
    string Status,
    IReadOnlyList<string> PublishedPorts,
    string? ComposeProject = null,
    string? ComposeService = null,
    string? ComposeWorkingDir = null,
    string? ComposeConfigFiles = null,
    string? ComposeEnvironmentFile = null,
    IReadOnlyList<PuertoDeContenedor>? Puertos = null)
{
    public bool IsRunning =>
        State.Equals("running", StringComparison.OrdinalIgnoreCase);

    public bool IsStandalone => string.IsNullOrEmpty(ComposeProject);

    /// <summary>El código con que terminó, leído de Status («Exited (0) 2 hours ago»); null si no terminó o Docker no lo dice.</summary>
    public int? CodigoDeSalida =>
        System.Text.RegularExpressions.Regex.Match(Status, @"^\s*Exited\s*\((-?\d+)\)") is { Success: true } m
        && int.TryParse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture, out var codigo)
            ? codigo
            : null;

    /// <summary>Si terminó con código 0: un trabajo de una vez, como una migración, que hizo lo suyo.</summary>
    public bool TerminoBien =>
        State.Equals("exited", StringComparison.OrdinalIgnoreCase) && CodigoDeSalida == 0;

    /// <summary>Con qué gravedad pintar el contenedor.</summary>
    // docker ps mete el chequeo de salud en el texto libre de Status: «Up 3 minutes (unhealthy)».
    public GravedadDeContenedor Gravedad
    {
        get
        {
            var estado = State.Trim().ToLowerInvariant();

            if (estado == "running")
            {
                return Status.Contains("(unhealthy)", StringComparison.OrdinalIgnoreCase)
                    ? GravedadDeContenedor.Falla
                    : GravedadDeContenedor.Corriendo;
            }

            return estado switch
            {
                "restarting" or "paused" or "created" => GravedadDeContenedor.Advertencia,
                "dead" => GravedadDeContenedor.Falla,
                _ => GravedadDeContenedor.Detenido,
            };
        }
    }
}

/// <summary>Desde dónde se llega a un puerto de un contenedor.</summary>
public enum AlcanceDePuerto
{
    /// <summary>Publicado en una dirección de la red: se llega desde afuera del servidor.</summary>
    Expuesto,

    /// <summary>Publicado sólo en la interfaz local del servidor.</summary>
    Local,

    /// <summary>Sin publicar: sólo se llega desde las redes de Docker.</summary>
    Interno,
}

/// <summary>Un puerto de un contenedor y desde dónde se llega a él.</summary>
/// <param name="Alcance">Expuesto, local o interno.</param>
/// <param name="Direccion">La dirección del servidor donde se publica; null si no se publica.</param>
/// <param name="Publicado">El puerto o rango del servidor; null si no se publica.</param>
/// <param name="Interno">El puerto o rango del contenedor con su protocolo, como <c>8080/tcp</c>.</param>
public sealed record PuertoDeContenedor(
    AlcanceDePuerto Alcance, string? Direccion, string? Publicado, string Interno)
{
    /// <summary>El alcance que corresponde a una dirección del servidor.</summary>
    /// <param name="direccion">La dirección tal como la da Docker, con o sin corchetes.</param>
    /// <returns>Local para la interfaz de loopback; expuesto para cualquier otra.</returns>
    public static AlcanceDePuerto AlcanceDe(string direccion)
    {
        var limpia = direccion.Trim().Trim('[', ']');

        return limpia is "::1" or "localhost" || limpia.StartsWith("127.", StringComparison.Ordinal)
            ? AlcanceDePuerto.Local
            : AlcanceDePuerto.Expuesto;
    }
}

public enum GravedadDeContenedor
{
    Corriendo,

    Detenido,

    Advertencia,

    Falla,
}

// Una sola lectura por consulta; el CPU% que informa Docker pasa de 100 % con varios núcleos.
public sealed record ContainerUsage(
    string Id,
    double CpuPercent,
    long MemoryBytes,
    long MemoryLimitBytes)
{
    public double MemoryPercent =>
        MemoryLimitBytes > 0 ? MemoryBytes * 100.0 / MemoryLimitBytes : 0;
}

public sealed record ComposeService(string Name, string? ContainerName, bool IsRunning);

/// <summary>Un proyecto de <c>docker compose ls</c>; <c>FilePath</c> trae los archivos juntos con comas, como los da compose.</summary>
public sealed record ComposeProject(
    string Name, string FilePath, IReadOnlyList<ComposeService> Services, string Status = "")
{
    public IReadOnlyList<string> ConfigFiles => ComposeParser.SepararArchivos(FilePath);
}

/// <summary>Un contenedor de un stack compose con lo que hace falta para la ficha del stack: salud, dependencias, redes y de dónde sale su imagen.</summary>
/// <param name="Contenedor">Nombre, imagen, estado, puertos y etiquetas de compose.</param>
/// <param name="Salud">El estado del chequeo de salud; null si no tiene.</param>
/// <param name="Desde">Cuándo arrancó por última vez; null si nunca.</param>
/// <param name="Hasta">Cuándo terminó por última vez; null si no terminó.</param>
/// <param name="CodigoDeSalida">El código con que terminó la última vez.</param>
/// <param name="Reinicios">Cuántas veces lo reinició Docker.</param>
/// <param name="Politica">La política de reinicio; null si es «no».</param>
/// <param name="VersionDeCompose">La versión de compose que lo creó.</param>
/// <param name="Dependencias">Los servicios que espera y con qué condición, como <c>service_healthy</c>.</param>
/// <param name="Redes">Las redes de Docker a las que está conectado.</param>
/// <param name="OrigenDeImagen">El repositorio de la imagen, de la etiqueta OCI <c>source</c>.</param>
/// <param name="VersionDeImagen">La versión de la imagen, de la etiqueta OCI <c>version</c>.</param>
/// <param name="RevisionDeImagen">El commit de la imagen, de la etiqueta OCI <c>revision</c>.</param>
public sealed record ServicioDelStack(
    ContainerInfo Contenedor,
    string? Salud,
    DateTimeOffset? Desde,
    DateTimeOffset? Hasta,
    int CodigoDeSalida,
    int Reinicios,
    string? Politica,
    string? VersionDeCompose,
    IReadOnlyList<(string Servicio, string Condicion)> Dependencias,
    IReadOnlyList<string> Redes,
    string? OrigenDeImagen,
    string? VersionDeImagen,
    string? RevisionDeImagen)
{
    /// <summary>El nombre del servicio, o el del contenedor si no tiene la etiqueta.</summary>
    public string Servicio => Contenedor.ComposeService ?? Contenedor.Name;
}

/// <summary>Qué clase de recurso de Docker ocupa lugar o existe en el servidor.</summary>
public enum ClaseDeRecurso
{
    /// <summary>Una imagen.</summary>
    Imagen,

    /// <summary>Un volumen.</summary>
    Volumen,

    /// <summary>La capa escribible de un contenedor.</summary>
    Contenedor,

    /// <summary>Una red.</summary>
    Red,

    /// <summary>La caché de compilación, entera.</summary>
    Cache,
}

/// <summary>Si un recurso se está usando.</summary>
public enum UsoDeRecurso
{
    /// <summary>Lo usa al menos un contenedor, o el contenedor corre.</summary>
    EnUso,

    /// <summary>No lo usa nadie, o el contenedor está detenido: es lugar que se puede recuperar.</summary>
    SinUso,

    /// <summary>Lo crea Docker y no se borra, como las redes bridge, host y none.</summary>
    Sistema,
}

/// <summary>Un recurso de Docker con lo que ocupa y si se usa.</summary>
/// <param name="Clase">Imagen, volumen, contenedor, red o caché.</param>
/// <param name="Nombre">Cómo se lo reconoce.</param>
/// <param name="Detalle">Lo que lo describe en una línea, como quién lo usa o cuándo se creó.</param>
/// <param name="Bytes">Lo que ocupa en el disco; null si Docker no lo informa.</param>
/// <param name="Uso">Si se usa.</param>
public sealed record RecursoDeDocker(
    ClaseDeRecurso Clase, string Nombre, string Detalle, long? Bytes, UsoDeRecurso Uso);

/// <summary>El disco donde Docker guarda imágenes, volúmenes y contenedores.</summary>
/// <param name="Raiz">El directorio raíz de Docker.</param>
/// <param name="Total">El tamaño del sistema de archivos, en bytes.</param>
/// <param name="Usado">Lo usado, en bytes.</param>
/// <param name="Libre">Lo disponible, en bytes.</param>
public sealed record EspacioDeDocker(string Raiz, long Total, long Usado, long Libre)
{
    /// <summary>El porcentaje usado, como lo calcula df: usado sobre usado más libre.</summary>
    public double Porcentaje => Usado + Libre > 0 ? 100.0 * Usado / (Usado + Libre) : 0;
}

/// <summary>El total de una clase de recurso tal como lo calcula Docker, sin contar dos veces las capas compartidas.</summary>
/// <param name="Clase">Imagen, volumen, contenedor o caché.</param>
/// <param name="Cantidad">Cuántos hay.</param>
/// <param name="Activos">Cuántos se usan.</param>
/// <param name="Bytes">Lo que ocupan entre todos.</param>
/// <param name="Recuperable">Lo que se liberaría borrando los que no se usan.</param>
public sealed record TotalDeRecurso(ClaseDeRecurso Clase, int Cantidad, int Activos, long Bytes, long Recuperable);

/// <summary>Lo que ocupa Docker en el servidor: el disco, cada recurso, los totales y lo que no se pudo leer.</summary>
/// <param name="Disco">El disco de la raíz de Docker; null si no se pudo leer.</param>
/// <param name="Recursos">Imágenes, volúmenes, contenedores y redes; la caché sólo tiene total.</param>
/// <param name="Totales">El total de cada clase según <c>docker system df</c>.</param>
/// <param name="Fallas">Lo que Docker no contestó, una línea por lectura.</param>
public sealed record RecursosDeDocker(
    EspacioDeDocker? Disco,
    IReadOnlyList<RecursoDeDocker> Recursos,
    IReadOnlyList<TotalDeRecurso> Totales,
    IReadOnlyList<string> Fallas);

/// <summary>Las etiquetas <c>com.docker.compose.*</c> de un contenedor.</summary>
internal sealed record EtiquetasDeCompose(
    string? Proyecto, string? Servicio, string? Directorio, string? Archivos, string? ArchivosDeEntorno)
{
    public static EtiquetasDeCompose Ninguna { get; } = new(null, null, null, null, null);
}

public sealed record NginxSite(
    string Id,
    IReadOnlyList<string> ServerNames,
    IReadOnlyList<int> ListenPorts,
    string? DocumentRoot,
    string? ConfigFile);

public enum GravedadDeProceso
{
    Corriendo,

    Advertencia,

    Falla,
}

public sealed record SupervisorProcess(string Name, string State, string? Detail)
{
    public bool HasFailed =>
        State.Equals("FATAL", StringComparison.OrdinalIgnoreCase) ||
        State.Equals("BACKOFF", StringComparison.OrdinalIgnoreCase) ||
        State.Equals("EXITED", StringComparison.OrdinalIgnoreCase) ||
        State.Equals("UNKNOWN", StringComparison.OrdinalIgnoreCase);

    public bool IsRunning => State.Equals("RUNNING", StringComparison.OrdinalIgnoreCase);

    public GravedadDeProceso Gravedad => State.ToUpperInvariant() switch
    {
        "RUNNING" => GravedadDeProceso.Corriendo,
        "FATAL" or "BACKOFF" or "UNKNOWN" => GravedadDeProceso.Falla,
        _ => GravedadDeProceso.Advertencia,
    };

    /// <summary>Cuánto lleva arriba, leído de <c>pid 80621, uptime 77 days, 22:02:44</c>.</summary>
    public TimeSpan? Uptime
    {
        get
        {
            if (Detail is null)
            {
                return null;
            }

            var m = TiempoArriba.Match(Detail);

            if (!m.Success)
            {
                return null;
            }

            var dias = m.Groups[1].Success ? int.Parse(m.Groups[1].Value) : 0;

            return new TimeSpan(
                dias,
                int.Parse(m.Groups[2].Value),
                int.Parse(m.Groups[3].Value),
                int.Parse(m.Groups[4].Value));
        }
    }

    private static readonly System.Text.RegularExpressions.Regex TiempoArriba = new(
        @"uptime\s+(?:(\d+)\s+days?,\s*)?(\d+):(\d{2}):(\d{2})",
        System.Text.RegularExpressions.RegexOptions.Compiled
        | System.Text.RegularExpressions.RegexOptions.IgnoreCase);
}

/// <summary>Un puerto a la escucha; <c>Process</c> y <c>Pid</c> quedan nulos sin permiso para ver el socket, y <c>Usuario</c> y <c>DirectorioDeTrabajo</c> quedan vacíos cuando el proceso es ajeno y no se pudo leer su <c>/proc</c>.</summary>
public sealed record ListeningPort(
    string Protocol,
    string Address,
    int Port,
    string? Process,
    int? Pid = null,
    string Usuario = "",
    string DirectorioDeTrabajo = "");
