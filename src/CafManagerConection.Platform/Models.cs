namespace CafManagerConection.Platform;

/// <summary>El estado de un servicio del servidor, como Docker, nginx o supervisord.</summary>
public enum ServiceState
{
    /// <summary>El servicio no está instalado.</summary>
    NotInstalled,

    /// <summary>El servicio está instalado pero no está corriendo.</summary>
    NotRunning,

    /// <summary>El servicio corre pero este usuario no puede consultarlo.</summary>
    NoPermission,

    /// <summary>El servicio corre y se puede consultar.</summary>
    Available,
}

/// <summary>Qué servicios tiene un servidor y en qué estado están.</summary>
/// <param name="IsLinux">Si el servidor es Linux.</param>
/// <param name="Docker">El estado de Docker.</param>
/// <param name="Nginx">El estado de nginx.</param>
/// <param name="Supervisord">El estado de supervisord.</param>
public sealed record ServerCapabilities(
    bool IsLinux,
    ServiceState Docker,
    ServiceState Nginx,
    ServiceState Supervisord)
{
    /// <summary>Un servidor sin ningún servicio detectado.</summary>
    public static ServerCapabilities None { get; } =
        new(false, ServiceState.NotInstalled, ServiceState.NotInstalled, ServiceState.NotInstalled);

    /// <summary>Si Docker está instalado.</summary>
    public bool HasDocker => Docker != ServiceState.NotInstalled;

    /// <summary>Si nginx está instalado.</summary>
    public bool HasNginx => Nginx != ServiceState.NotInstalled;

    /// <summary>Si supervisord está instalado.</summary>
    public bool HasSupervisord => Supervisord != ServiceState.NotInstalled;

    /// <summary>Si Docker corre pero este usuario necesita sudo para consultarlo.</summary>
    public bool DockerNeedsSudo => Docker == ServiceState.NoPermission;

    /// <summary>El texto que explica por qué un servicio no está disponible.</summary>
    /// <param name="servicio">El nombre del servicio, como se muestra.</param>
    /// <param name="estado">El estado detectado.</param>
    /// <returns>La explicación; vacío si el servicio está disponible.</returns>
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
    IReadOnlyList<PuertoDeContenedor>? Puertos = null,
    bool ComposeOneOff = false,
    IReadOnlyList<string>? ReglasDeTraefik = null)
{
    /// <summary>El dominio y la ruta con que el proxy publica el contenedor, una regla tras otra separadas por «·»; vacío si no declara ninguna.</summary>
    public string DominioYRuta => string.Join(" · ", ReglasDeTraefik ?? []);

    /// <summary>Si el contenedor está corriendo.</summary>
    public bool IsRunning =>
        State.Equals("running", StringComparison.OrdinalIgnoreCase);

    /// <summary>Si el contenedor no pertenece a ningún proyecto compose.</summary>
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

/// <summary>Con qué gravedad se muestra un contenedor.</summary>
public enum GravedadDeContenedor
{
    /// <summary>El contenedor está corriendo.</summary>
    Corriendo,

    /// <summary>El contenedor está detenido.</summary>
    Detenido,

    /// <summary>El contenedor está reiniciando, en pausa o recién creado.</summary>
    Advertencia,

    /// <summary>El contenedor falló, está muerto o su chequeo de salud da negativo.</summary>
    Falla,
}

// Una sola lectura por consulta; el CPU% que informa Docker pasa de 100 % con varios núcleos.
/// <summary>El consumo de un contenedor en una lectura de <c>docker stats</c>.</summary>
/// <param name="Id">El identificador del contenedor.</param>
/// <param name="CpuPercent">El porcentaje de CPU; con varios núcleos puede pasar de 100.</param>
/// <param name="MemoryBytes">La memoria en uso, en bytes.</param>
/// <param name="MemoryLimitBytes">El límite de memoria, en bytes; cero si no hay.</param>
public sealed record ContainerUsage(
    string Id,
    double CpuPercent,
    long MemoryBytes,
    long MemoryLimitBytes)
{
    /// <summary>El porcentaje de memoria usada sobre el límite; cero si no hay límite.</summary>
    public double MemoryPercent =>
        MemoryLimitBytes > 0 ? MemoryBytes * 100.0 / MemoryLimitBytes : 0;
}

/// <summary>Un servicio de un proyecto compose.</summary>
/// <param name="Name">El nombre del servicio.</param>
/// <param name="ContainerName">El nombre de su contenedor; null si no tiene.</param>
/// <param name="IsRunning">Si el servicio está corriendo.</param>
public sealed record ComposeService(string Name, string? ContainerName, bool IsRunning);

/// <summary>Un proyecto de <c>docker compose ls</c>; <c>FilePath</c> trae los archivos juntos con comas, como los da compose.</summary>
public sealed record ComposeProject(
    string Name, string FilePath, IReadOnlyList<ComposeService> Services, string Status = "")
{
    /// <summary>Los archivos de configuración del proyecto, uno por elemento.</summary>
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
/// <param name="Identificador">Con qué se lo nombra en un comando de borrado: <c>repositorio:etiqueta</c> o el identificador de una imagen sin etiqueta, o el nombre completo de un volumen; null si no se lo puede nombrar sin ambigüedad.</param>
/// <param name="ProyectoDeCompose">El proyecto compose que dice su etiqueta; null si no tiene.</param>
public sealed record RecursoDeDocker(
    ClaseDeRecurso Clase,
    string Nombre,
    string Detalle,
    long? Bytes,
    UsoDeRecurso Uso,
    string? Identificador = null,
    string? ProyectoDeCompose = null);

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
/// <param name="Proyecto">El nombre del proyecto compose.</param>
/// <param name="Servicio">El nombre del servicio.</param>
/// <param name="Directorio">El directorio del proyecto.</param>
/// <param name="Archivos">Los archivos compose, juntos con comas.</param>
/// <param name="ArchivosDeEntorno">Los archivos de entorno, juntos con comas.</param>
/// <param name="OneOff">Si lo creó <c>docker compose run</c> y no es un servicio del stack.</param>
internal sealed record EtiquetasDeCompose(
    string? Proyecto,
    string? Servicio,
    string? Directorio,
    string? Archivos,
    string? ArchivosDeEntorno,
    bool OneOff = false)
{
    public static EtiquetasDeCompose Ninguna { get; } = new(null, null, null, null, null);
}

/// <summary>Una directiva <c>listen</c> de un server de nginx.</summary>
/// <param name="Direccion">La dirección tal como está escrita; null cuando el listen sólo trae el puerto.</param>
/// <param name="Puerto">El puerto; 80 cuando el listen no lo trae y 0 para un socket unix.</param>
/// <param name="Tls">Si el listen lleva <c>ssl</c> o <c>quic</c>.</param>
/// <param name="PorOmision">Si el listen lleva <c>default_server</c>.</param>
public sealed record EscuchaDeNginx(string? Direccion, int Puerto, bool Tls, bool PorOmision);

/// <summary>Un server de nginx con lo que el panel muestra de él.</summary>
/// <param name="Id">Identifica al server dentro de la lectura: archivo y orden.</param>
/// <param name="ServerNames">Los <c>server_name</c> sin repetir; vacío si no declara ninguno.</param>
/// <param name="ListenPorts">Los puertos de sus <c>listen</c> sin modificadores ni repetidos.</param>
/// <param name="DocumentRoot">El <c>root</c> propio del server; null si no lo declara.</param>
/// <param name="ConfigFile">El archivo donde se declara el server.</param>
/// <param name="Escuchas">Cada <c>listen</c> con su dirección, su TLS y si es el server por omisión.</param>
/// <param name="DeclaraCertificado">Si el server declara <c>ssl_certificate</c>.</param>
public sealed record NginxSite(
    string Id,
    IReadOnlyList<string> ServerNames,
    IReadOnlyList<int> ListenPorts,
    string? DocumentRoot,
    string? ConfigFile,
    IReadOnlyList<EscuchaDeNginx> Escuchas,
    bool DeclaraCertificado)
{
    /// <summary>Si el server atiende TLS: algún listen lleva <c>ssl</c> o <c>quic</c>, o declara <c>ssl_certificate</c>.</summary>
    public bool EsSeguro => DeclaraCertificado || Escuchas.Any(e => e.Tls);

    /// <summary>Si algún listen del server lleva <c>default_server</c>.</summary>
    public bool PorOmision => Escuchas.Any(e => e.PorOmision);

    /// <summary>Los <c>location</c> del server con su acción y su destino tal como están escritos.</summary>
    public IReadOnlyList<LocationDeNginx> Locations { get; init; } = [];

    /// <summary>Los argumentos del <c>return</c> que el server declara fuera de sus locations, como <c>301 https://$host$request_uri</c>; null si no declara uno.</summary>
    public string? Retorno { get; init; }

    /// <summary>La línea donde empieza el server dentro de su archivo, contando desde 1; 0 si no se conoce.</summary>
    public int LineaDeInicio { get; init; }

    /// <summary>Las rutas de <c>ssl_certificate</c> del server o, si no declara ninguna, las de http; las relativas ya resueltas contra la carpeta de nginx y las que llevan variable tal como están escritas.</summary>
    public IReadOnlyList<string> Certificados { get; init; } = [];

    /// <summary>Los registros de accesos y de errores que escribe el server, con los heredados de http y del nivel principal.</summary>
    public IReadOnlyList<RegistroDeNginx> Registros { get; init; } = [];

    /// <summary>Los <c>server_name</c> que son nombres de host literales, en minúsculas: sin comodines, expresiones regulares, variables ni «_».</summary>
    public IReadOnlyList<string> NombresDeHost =>
        ServerNames
            .Where(EsNombreDeHost)
            .Select(n => n.ToLowerInvariant())
            .Distinct(StringComparer.Ordinal)
            .ToList();

    /// <summary>Si un <c>server_name</c> es un nombre de host literal.</summary>
    /// <param name="nombre">El nombre tal como está escrito.</param>
    /// <returns>Verdadero si sólo lleva letras, dígitos, guiones y puntos intermedios.</returns>
    private static bool EsNombreDeHost(string nombre) =>
        nombre.Length > 0
        && char.IsAsciiLetterOrDigit(nombre[0])
        && nombre.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '.');
}

/// <summary>Con qué gravedad se muestra un proceso de supervisord.</summary>
public enum GravedadDeProceso
{
    /// <summary>El proceso está corriendo.</summary>
    Corriendo,

    /// <summary>El proceso está en un estado intermedio o detenido.</summary>
    Advertencia,

    /// <summary>El proceso falló.</summary>
    Falla,
}

/// <summary>Un proceso de supervisord con su estado.</summary>
/// <param name="Name">El nombre del proceso.</param>
/// <param name="State">El estado que informa supervisord, como <c>RUNNING</c> o <c>FATAL</c>.</param>
/// <param name="Detail">El detalle que acompaña al estado; null si no hay.</param>
public sealed record SupervisorProcess(string Name, string State, string? Detail)
{
    /// <summary>Si el proceso está en <c>FATAL</c>, <c>BACKOFF</c>, <c>EXITED</c> o <c>UNKNOWN</c>.</summary>
    public bool HasFailed =>
        State.Equals("FATAL", StringComparison.OrdinalIgnoreCase) ||
        State.Equals("BACKOFF", StringComparison.OrdinalIgnoreCase) ||
        State.Equals("EXITED", StringComparison.OrdinalIgnoreCase) ||
        State.Equals("UNKNOWN", StringComparison.OrdinalIgnoreCase);

    /// <summary>Si el proceso está en <c>RUNNING</c>.</summary>
    public bool IsRunning => State.Equals("RUNNING", StringComparison.OrdinalIgnoreCase);

    /// <summary>Con qué gravedad pintar el proceso según su estado.</summary>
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
