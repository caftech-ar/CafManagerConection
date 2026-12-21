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
