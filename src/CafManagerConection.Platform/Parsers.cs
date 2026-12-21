using System.Globalization;
using System.Text.Json;

namespace CafManagerConection.Platform;

/// <summary>Interpreta <c>docker ps</c> pedido en JSON: la salida en tabla trunca los nombres largos.</summary>
public static class DockerPsParser
{
    public const string Format = "{{json .}}";

    /// <summary>Los contenedores de la salida de <c>docker ps</c> con formato JSON.</summary>
    /// <param name="salida">Una línea JSON por contenedor; las que no se entienden se descartan.</param>
    /// <returns>Los contenedores en el orden de la salida.</returns>
    public static IReadOnlyList<ContainerInfo> Parse(string salida)
    {
        var resultado = new List<ContainerInfo>();

        foreach (var linea in salida.ReplaceLineEndings("\n").Split('\n'))
        {
            var texto = linea.Trim();

            if (texto.Length == 0 || !texto.StartsWith('{'))
            {
                continue;
            }

            try
            {
                using var doc = JsonDocument.Parse(texto);
                var raiz = doc.RootElement;

                var estado = Texto(raiz, "State");
                var status = Texto(raiz, "Status");

                // Con formato json, State puede faltar en versiones viejas: se deduce de Status, que empieza con Up.
                if (estado.Length == 0)
                {
                    estado = status.StartsWith("Up", StringComparison.OrdinalIgnoreCase)
                        ? "running"
                        : "exited";
                }

                var etiquetas = ParseEtiquetasDeCompose(Texto(raiz, "Labels"));

                resultado.Add(new ContainerInfo(
                    Texto(raiz, "ID"),
                    Texto(raiz, "Names"),
                    Texto(raiz, "Image"),
                    estado,
                    status,
                    ParsePorts(Texto(raiz, "Ports")),
                    etiquetas.Proyecto,
                    etiquetas.Servicio,
                    etiquetas.Directorio,
                    etiquetas.Archivos,
                    etiquetas.ArchivosDeEntorno,
                    ParsePuertos(Texto(raiz, "Ports"))));
            }
            catch (JsonException)
            {
            }
        }

        return resultado;
    }

    private static string Texto(JsonElement e, string nombre) =>
        e.TryGetProperty(nombre, out var v) ? v.GetString() ?? string.Empty : string.Empty;

    /// <summary>Proyecto y servicio compose desde las etiquetas <c>com.docker.compose.*</c>, que llegan como <c>clave=valor</c> separadas por comas.</summary>
    // Deducirlo del nombre falla: el separador cambió entre versiones (_ en la v1, - en la v2).
    internal static (string? Project, string? Service) ParseComposeLabels(string etiquetas)
    {
        var e = ParseEtiquetasDeCompose(etiquetas);

        return (e.Proyecto, e.Servicio);
    }

    /// <summary>Todas las etiquetas de compose que sirven para volver a ejecutarlo: proyecto, servicio, directorio, archivos y archivos de entorno.</summary>
    /// <param name="etiquetas">La columna Labels de <c>docker ps</c>.</param>
    /// <returns>Las etiquetas encontradas; las que faltan o vienen vacías quedan en null.</returns>
    // docker ps junta las etiquetas con comas sin escaparlas, y config_files lleva comas propias
    // cuando el proyecto se levantó con varios -f: un tramo sin «=» es la continuación del valor
    // anterior y no una etiqueta rota.
    internal static EtiquetasDeCompose ParseEtiquetasDeCompose(string etiquetas)
    {
        if (etiquetas.Length == 0)
        {
            return EtiquetasDeCompose.Ninguna;
        }

        var valores = new Dictionary<string, string>(StringComparer.Ordinal);
        string? ultima = null;

        foreach (var par in etiquetas.Split(','))
        {
            var i = par.IndexOf('=', StringComparison.Ordinal);

            if (i <= 0)
            {
                if (ultima is not null && par.Trim().Length > 0)
                {
                    valores[ultima] = valores[ultima] + "," + par.Trim();
                }

                continue;
            }

            ultima = par[..i].Trim();
            valores[ultima] = par[(i + 1)..].Trim();
        }

        string? Valor(string clave) =>
            valores.TryGetValue(clave, out var v) && v.Length > 0 ? v : null;

        return new EtiquetasDeCompose(
            Valor("com.docker.compose.project"),
            Valor("com.docker.compose.service"),
            Valor("com.docker.compose.project.working_dir"),
            Valor("com.docker.compose.project.config_files"),
            Valor("com.docker.compose.project.environment_file"));
    }

    // Docker lista IPv4 e IPv6 por separado (0.0.0.0:80->80/tcp y :::80->80/tcp); sin la flecha el puerto no sale de la red de Docker.
    internal static IReadOnlyList<string> ParsePorts(string ports)
    {
        if (string.IsNullOrWhiteSpace(ports))
        {
            return [];
        }

        return ports
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(p => p.Contains("->", StringComparison.Ordinal))
            .Select(SinDireccion)
            .Distinct(StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>Todos los puertos de la columna Ports de <c>docker ps</c>, con desde dónde se llega a cada uno.</summary>
    /// <param name="ports">Los mapeos separados por comas, como <c>0.0.0.0:8093-&gt;8080/tcp, 80/tcp</c>.</param>
    /// <returns>Un puerto por mapeo; el mismo mapeo publicado en IPv4 e IPv6 queda una sola vez.</returns>
    internal static IReadOnlyList<PuertoDeContenedor> ParsePuertos(string ports)
    {
        if (string.IsNullOrWhiteSpace(ports))
        {
            return [];
        }

        return ports
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(LeerPuerto)
            .DistinctBy(p => (p.Alcance, p.Publicado, p.Interno))
            .ToList();
    }

    /// <summary>Un mapeo de la columna Ports: con flecha está publicado, sin flecha es interno.</summary>
    /// <param name="mapeo">Un tramo como <c>127.0.0.1:8092-&gt;8080/tcp</c>, <c>[::]:80-&gt;80/tcp</c> o <c>443/udp</c>.</param>
    /// <returns>El puerto con su alcance.</returns>
    private static PuertoDeContenedor LeerPuerto(string mapeo)
    {
        var flecha = mapeo.IndexOf("->", StringComparison.Ordinal);

        if (flecha < 0)
        {
            return new PuertoDeContenedor(AlcanceDePuerto.Interno, null, null, mapeo);
        }

        var izquierda = mapeo[..flecha];
        var interno = mapeo[(flecha + 2)..];
        var dosPuntos = izquierda.LastIndexOf(':');

        if (dosPuntos <= 0)
        {
            return new PuertoDeContenedor(
                AlcanceDePuerto.Expuesto, null, izquierda.TrimStart(':'), interno);
        }

        var direccion = izquierda[..dosPuntos].Trim('[', ']');

        return new PuertoDeContenedor(
            PuertoDeContenedor.AlcanceDe(direccion), direccion, izquierda[(dosPuntos + 1)..], interno);
    }

    private static string SinDireccion(string mapeo)
    {
        var flecha = mapeo.IndexOf("->", StringComparison.Ordinal);
        var izquierda = mapeo[..flecha];
        var ultimoDosPuntos = izquierda.LastIndexOf(':');

        return ultimoDosPuntos >= 0
            ? mapeo[(ultimoDosPuntos + 1)..]
            : mapeo;
    }
}

/// <summary>Interpreta <c>docker compose ls --format json</c> y <c>docker compose config --services</c>.</summary>
public static class ComposeParser
{
    public static IReadOnlyList<(string Name, string FilePath, string Status)> ParseProjects(
        string salida)
    {
        var resultado = new List<(string, string, string)>();
        var texto = salida.Trim();

        if (texto.Length == 0)
        {
            return resultado;
        }

        try
        {
            using var doc = JsonDocument.Parse(texto);

            // `compose ls` devuelve un arreglo; algunas versiones, una línea por objeto.
            if (doc.RootElement.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in doc.RootElement.EnumerateArray())
                {
                    Agregar(item);
                }
            }
            else
            {
                Agregar(doc.RootElement);
            }
        }
        catch (JsonException)
        {
            foreach (var linea in texto.ReplaceLineEndings("\n").Split('\n'))
            {
                var l = linea.Trim();
                if (!l.StartsWith('{'))
                {
                    continue;
                }

                try
                {
                    using var doc = JsonDocument.Parse(l);
                    Agregar(doc.RootElement);
                }
                catch (JsonException)
                {
                }
            }
        }

        return resultado;

        void Agregar(JsonElement e)
        {
            var nombre = e.TryGetProperty("Name", out var n) ? n.GetString() : null;
            var archivos = e.TryGetProperty("ConfigFiles", out var c) ? c.GetString() : null;
            var estado = e.TryGetProperty("Status", out var st) ? st.GetString() : null;

            if (!string.IsNullOrEmpty(nombre))
            {
                resultado.Add((nombre, archivos ?? string.Empty, estado ?? string.Empty));
            }
        }
    }

    /// <summary>Relaciona servicios y contenedores por las etiquetas de compose, y por el nombre <c>proyecto-servicio-N</c> cuando el contenedor no las tiene.</summary>
    /// <param name="proyecto">El nombre del proyecto compose.</param>
    /// <param name="servicios">Los servicios que declara el proyecto.</param>
    /// <param name="contenedores">Todos los contenedores leídos.</param>
    /// <returns>Un servicio por cada declarado, con su contenedor si lo tiene; entre varios, el que corre.</returns>
    public static IReadOnlyList<ComposeService> Correlate(
        string proyecto,
        IReadOnlyList<string> servicios,
        IReadOnlyList<ContainerInfo> contenedores)
    {
        var resultado = new List<ComposeService>();
        var porCorrer = contenedores.OrderByDescending(c => c.IsRunning).ToList();

        foreach (var servicio in servicios)
        {
            var prefijo = $"{proyecto}-{servicio}";
            var prefijoViejo = $"{proyecto}_{servicio}";

            var contenedor =
                porCorrer.FirstOrDefault(c =>
                    string.Equals(c.ComposeProject, proyecto, StringComparison.Ordinal)
                    && string.Equals(c.ComposeService, servicio, StringComparison.Ordinal))
                ?? porCorrer.FirstOrDefault(c =>
                    c.ComposeService is null
                    && (c.Name.StartsWith(prefijo, StringComparison.OrdinalIgnoreCase)
                        || c.Name.StartsWith(prefijoViejo, StringComparison.OrdinalIgnoreCase)));

            resultado.Add(new ComposeService(
                servicio, contenedor?.Name, contenedor?.IsRunning ?? false));
        }

        return resultado;
    }

    /// <summary>Separa los archivos de <c>ConfigFiles</c>, que compose junta con comas.</summary>
    public static IReadOnlyList<string> SepararArchivos(string? archivos) =>
        string.IsNullOrWhiteSpace(archivos)
            ? []
            : archivos
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Distinct(StringComparer.Ordinal)
                .ToList();

    public static IReadOnlyList<string> ParseServices(string salida) =>
        salida.ReplaceLineEndings("\n")
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(l => l.Length > 0 && !l.StartsWith("WARN", StringComparison.Ordinal))
            .ToList();
}

/// <summary>Interpreta <c>nginx -T</c>: la configuración efectiva, con los <c>include</c> ya resueltos.</summary>
public static class NginxConfigParser
{
    public static IReadOnlyList<NginxSite> Parse(string salida)
    {
        var sitios = new List<NginxSite>();

        var archivoActual = string.Empty;
        var profundidad = 0;
        var enServer = false;
        var profundidadServer = 0;

        var nombres = new List<string>();
        var puertos = new List<int>();
        string? raiz = null;

        foreach (var lineaCruda in salida.ReplaceLineEndings("\n").Split('\n'))
        {
            var linea = lineaCruda.Trim();

            // nginx -T antecede cada archivo con un comentario de configuración.
            if (linea.StartsWith("# configuration file ", StringComparison.Ordinal))
            {
                archivoActual = linea["# configuration file ".Length..].TrimEnd(':');
                continue;
            }

            if (linea.StartsWith('#') || linea.Length == 0)
            {
                continue;
            }

            var abre = linea.Count(c => c == '{');
            var cierra = linea.Count(c => c == '}');

            if (!enServer && linea.StartsWith("server", StringComparison.Ordinal) && abre > 0)
            {
                enServer = true;
                profundidadServer = profundidad;
                nombres = [];
                puertos = [];
                raiz = null;
            }
            else if (enServer)
            {
                if (linea.StartsWith("server_name", StringComparison.Ordinal))
                {
                    nombres.AddRange(Valores(linea, "server_name"));
                }
                else if (linea.StartsWith("listen", StringComparison.Ordinal))
                {
                    foreach (var v in Valores(linea, "listen"))
                    {
                        var puerto = v.Contains(':', StringComparison.Ordinal)
                            ? v[(v.LastIndexOf(':') + 1)..]
                            : v;

                        if (int.TryParse(puerto, out var p))
                        {
                            puertos.Add(p);
                        }
                    }
                }
                else if (linea.StartsWith("root", StringComparison.Ordinal))
                {
                    raiz = Valores(linea, "root").FirstOrDefault();
                }
            }

            profundidad += abre - cierra;

            if (enServer && profundidad <= profundidadServer)
            {
                enServer = false;

                if (nombres.Count > 0 || puertos.Count > 0)
                {
                    sitios.Add(new NginxSite(
                        $"{archivoActual}#{sitios.Count}",
                        nombres.Distinct(StringComparer.Ordinal).ToList(),
                        puertos.Distinct().ToList(),
                        raiz,
                        archivoActual));
                }
            }
        }

        return sitios;
    }

    private static IEnumerable<string> Valores(string linea, string directiva) =>
        linea[directiva.Length..]
            .TrimEnd(';', ' ')
            .Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(v => v is not ("default_server" or "ssl" or "http2" or "ipv6only=on"));
}

public static class SupervisorStatusParser
{
    public static IReadOnlyList<SupervisorProcess> Parse(string salida)
    {
        var resultado = new List<SupervisorProcess>();

        foreach (var linea in salida.ReplaceLineEndings("\n").Split('\n'))
        {
            var texto = linea.Trim();

            if (texto.Length == 0)
            {
                continue;
            }

            var partes = texto.Split(' ', StringSplitOptions.RemoveEmptyEntries);

            if (partes.Length < 2)
            {
                continue;
            }

            var nombre = partes[0];
            var estado = partes[1];

            if (!estado.All(c => char.IsUpper(c) || c == '_'))
            {
                continue;
            }

            var detalle = partes.Length > 2
                ? string.Join(' ', partes.Skip(2))
                : null;

            resultado.Add(new SupervisorProcess(nombre, estado, detalle));
        }

        return resultado;
    }
}

/// <summary>Lee la salida de <c>docker stats --no-stream</c>.</summary>
// Formato de plantilla y no {{json .}}: los campos vienen ya formateados en los dos casos.
public static class DockerStatsParser
{
    public const string Format = "{{.ID}}\t{{.CPUPerc}}\t{{.MemUsage}}";

    public static IReadOnlyDictionary<string, ContainerUsage> Parse(string salida)
    {
        var resultado = new Dictionary<string, ContainerUsage>(StringComparer.Ordinal);

        foreach (var linea in salida.ReplaceLineEndings("\n").Split('\n'))
        {
            var partes = linea.Trim().Split('\t');

            if (partes.Length < 3 || partes[0].Length == 0)
            {
                continue;
            }

            var id = partes[0].Trim();
            var cpu = ParsePorcentaje(partes[1]);
            var (uso, limite) = ParseMemoria(partes[2]);

            resultado[id] = new ContainerUsage(id, cpu, uso, limite);
        }

        return resultado;
    }

    private static double ParsePorcentaje(string texto)
    {
        var limpio = texto.Trim().TrimEnd('%');

        return double.TryParse(
            limpio, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : 0;
    }

    /// <summary>Convierte <c>"1.5GiB / 8GiB"</c> en bytes de uso y de límite.</summary>
    private static (long Uso, long Limite) ParseMemoria(string texto)
    {
        var partes = texto.Split('/');

        return partes.Length < 2
            ? (ParseTamano(partes.ElementAtOrDefault(0) ?? string.Empty), 0)
            : (ParseTamano(partes[0]), ParseTamano(partes[1]));
    }

    /// <summary>Tamaño con sufijo de Docker a bytes: <c>KiB/MiB/GiB</c> son 1024 y <c>kB/MB/GB</c> son 1000.</summary>
    // Tratar todo como 1024 da un error del 7 % en los valores en GB.
    internal static long ParseTamano(string texto)
    {
        var limpio = texto.Trim();

        if (limpio.Length == 0)
        {
            return 0;
        }

        var corte = 0;

        while (corte < limpio.Length
               && (char.IsDigit(limpio[corte]) || limpio[corte] is '.' or ','))
        {
            corte++;
        }

        if (!double.TryParse(
                limpio[..corte].Replace(',', '.'),
                NumberStyles.Float,
                CultureInfo.InvariantCulture,
                out var numero))
        {
            return 0;
        }

        var factor = limpio[corte..].Trim().ToLowerInvariant() switch
        {
            "b" or "" => 1D,
            "kib" => 1024D,
            "mib" => 1024D * 1024,
            "gib" => 1024D * 1024 * 1024,
            "tib" => 1024D * 1024 * 1024 * 1024,
            "kb" => 1000D,
            "mb" => 1000D * 1000,
            "gb" => 1000D * 1000 * 1000,
            "tb" => 1000D * 1000 * 1000 * 1000,
            _ => 1D,
        };

        return (long)(numero * factor);
    }
}

/// <summary>Lee <c>ss -tulnpH</c> o <c>netstat -tulnp</c>: los puertos a la escucha.</summary>
// Se filtran las conexiones establecidas: un servidor con tráfico devuelve cientos de sockets en ESTAB.
public static class PuertosParser
{
    private const string MarcaDeDuenos = "cmc:duenos";

    public static IReadOnlyList<ListeningPort> Parse(string salida)
    {
        var resultado = new List<ListeningPort>();
        var vistos = new HashSet<string>(StringComparer.Ordinal);

        var completa = salida.ReplaceLineEndings("\n");
        var corte = completa.IndexOf(MarcaDeDuenos, StringComparison.Ordinal);

        var duenos = corte < 0
            ? []
            : LeerDuenos(completa[(corte + MarcaDeDuenos.Length)..]);

        // Sin la marca, la salida es sólo la de ss: es lo que llega desde una prueba o desde un
        // servidor donde el bloque de dueños no se pudo emitir.
        foreach (var linea in (corte < 0 ? completa : completa[..corte]).Split('\n'))
        {
            var fila = linea.Trim();

            if (fila.Length == 0 ||
                fila.StartsWith("Netid", StringComparison.OrdinalIgnoreCase) ||
                fila.StartsWith("Proto", StringComparison.OrdinalIgnoreCase) ||
                fila.StartsWith("Active", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var partes = fila.Split(' ', StringSplitOptions.RemoveEmptyEntries);

            if (partes.Length < 4)
            {
                continue;
            }

            var protocolo = partes[0].ToLowerInvariant();

            if (!protocolo.StartsWith("tcp", StringComparison.Ordinal) &&
                !protocolo.StartsWith("udp", StringComparison.Ordinal))
            {
                continue;
            }

            // La dirección local es la primera columna con formato host:puerto; buscarla tolera las variantes de ancho.
            var local = partes.FirstOrDefault(EsDireccionConPuerto);

            if (local is null || !TryPuerto(local, out var puerto, out var direccion))
            {
                continue;
            }

            var proceso = LeerProceso(fila);

            // La misma escucha aparece dos veces cuando el servicio abre IPv4 e IPv6.
            var clave = $"{protocolo}:{puerto}:{proceso}";

            if (!vistos.Add(clave))
            {
                continue;
            }

            var pid = LeerPid(fila);
            var dueno = pid is { } p && duenos.TryGetValue(p, out var d)
                ? d
                : (Usuario: string.Empty, Cwd: string.Empty);

            resultado.Add(new ListeningPort(
                protocolo, direccion, puerto, proceso, pid, dueno.Usuario, dueno.Cwd));
        }

        return resultado
            .OrderBy(p => p.Port)
            .ThenBy(p => p.Protocol, StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>El bloque que el guión emite después de la marca: pid, usuario y directorio de
    /// trabajo, separados por tabulador. Los dos últimos vienen vacíos cuando el servidor no dejó
    /// leer el <c>/proc</c> de un proceso ajeno.</summary>
    private static Dictionary<int, (string Usuario, string Cwd)> LeerDuenos(string bloque)
    {
        var duenos = new Dictionary<int, (string, string)>();

        foreach (var linea in bloque.Split('\n'))
        {
            var campos = linea.Split('\t');

            if (campos.Length < 3 || !int.TryParse(campos[0].Trim(), out var pid))
            {
                continue;
            }

            duenos[pid] = (campos[1].Trim(), campos[2].Trim());
        }

        return duenos;
    }

    private static bool EsDireccionConPuerto(string valor) =>
        valor.LastIndexOf(':') > 0 &&
        int.TryParse(valor[(valor.LastIndexOf(':') + 1)..], out var p) &&
        p is > 0 and <= 65535;

    private static bool TryPuerto(string valor, out int puerto, out string direccion)
    {
        var corte = valor.LastIndexOf(':');

        direccion = valor[..corte];

        // ss le pega el nombre de la interfaz a la dirección cuando el socket está atado a una sola: 127.0.0.53%lo:53.
        var interfaz = direccion.IndexOf('%');

        if (interfaz > 0)
        {
            direccion = direccion[..interfaz];
        }

        direccion = direccion.Length == 0 ? "*" : direccion;

        return int.TryParse(valor[(corte + 1)..], out puerto);
    }

    /// <summary>PID dueño del socket: <c>pid=1234</c> en <c>ss</c>, <c>1234/nginx</c> en <c>netstat</c>.</summary>
    private static int? LeerPid(string linea)
    {
        const string marca = "pid=";
        var i = linea.IndexOf(marca, StringComparison.Ordinal);

        if (i >= 0)
        {
            var desde = i + marca.Length;
            var hasta = desde;

            while (hasta < linea.Length && char.IsAsciiDigit(linea[hasta]))
            {
                hasta++;
            }

            if (hasta > desde && int.TryParse(linea[desde..hasta], out var pid))
            {
                return pid;
            }
        }

        var ultima = linea.Split(' ', StringSplitOptions.RemoveEmptyEntries).LastOrDefault();
        var barra = ultima?.IndexOf('/') ?? -1;

        return barra > 0 && int.TryParse(ultima![..barra], out var dePid) ? dePid : null;
    }

    private static string? LeerProceso(string linea)
    {
        var users = linea.IndexOf("users:((\"", StringComparison.Ordinal);

        if (users >= 0)
        {
            var desde = users + "users:((\"".Length;
            var hasta = linea.IndexOf('"', desde);

            if (hasta > desde)
            {
                return linea[desde..hasta];
            }
        }

        var ultima = linea.Split(' ', StringSplitOptions.RemoveEmptyEntries).LastOrDefault();

        if (ultima is not null && ultima.Contains('/', StringComparison.Ordinal))
        {
            var nombre = ultima[(ultima.IndexOf('/') + 1)..].TrimEnd(':');
            return nombre.Length > 0 ? nombre : null;
        }

        return null;
    }
}

/// <summary>Interpreta la lectura de recursos de Docker: el disco de su raíz, las redes y quién las usa, y <c>docker system df</c>.</summary>
public static class RecursosDeDockerParser
{
    private const string MarcaDisco = "cmc:disco";
    private const string MarcaRedes = "cmc:redes";
    private const string MarcaUsoDeRedes = "cmc:uso-de-redes";
    private const string MarcaTotales = "cmc:totales";
    private const string MarcaDetalle = "cmc:detalle";

    /// <summary>Las redes que crea Docker y no se pueden borrar.</summary>
    private static readonly string[] RedesDelSistema = ["bridge", "host", "none"];

    /// <summary>El guion que lee todo de una vez, con una marca antes de cada parte.</summary>
    public static string Guion { get; } = string.Join('\n', [
        $"echo '{MarcaDisco}'",
        "raiz=$(docker info --format '{{.DockerRootDir}}')",
        "echo \"$raiz\"",
        "[ -n \"$raiz\" ] && df -Pk \"$raiz\" | tail -n 1",
        $"echo '{MarcaRedes}'",
        "docker network ls --no-trunc --format '{{json .}}'",
        $"echo '{MarcaUsoDeRedes}'",
        "docker ps -a --no-trunc --format '{{.Names}}|{{.State}}|{{.Networks}}'",
        $"echo '{MarcaTotales}'",
        "docker system df --format '{{json .}}'",
        $"echo '{MarcaDetalle}'",
        "docker system df -v --format '{{json .}}'",
    ]);

    /// <summary>Los recursos de la salida de <see cref="Guion"/>.</summary>
    /// <param name="salida">La salida estándar, con las marcas.</param>
    /// <param name="error">La salida de error, para explicar la parte que falte.</param>
    /// <returns>Lo que se pudo leer, con una falla por cada parte que no.</returns>
    public static RecursosDeDocker Parse(string salida, string error)
    {
        var partes = Partes(salida);
        var fallas = new List<string>();
        var motivo = PrimeraLinea(error);

        var disco = Disco(partes.GetValueOrDefault(MarcaDisco, []));

        if (disco is null)
        {
            fallas.Add("No se pudo leer el disco de la raíz de Docker." + motivo);
        }

        var usoDeRedes = UsoDeRedes(partes.GetValueOrDefault(MarcaUsoDeRedes, []));
        var redes = Redes(partes.GetValueOrDefault(MarcaRedes, []), usoDeRedes);

        if (redes.Count == 0)
        {
            fallas.Add("docker network ls no devolvió ninguna red." + motivo);
        }

        var totales = Totales(partes.GetValueOrDefault(MarcaTotales, []));

        if (totales.Count == 0)
        {
            fallas.Add("docker system df no devolvió los totales." + motivo);
        }

        var detalle = Detalle(string.Join('\n', partes.GetValueOrDefault(MarcaDetalle, [])));

        if (detalle is null)
        {
            fallas.Add("docker system df -v no devolvió el detalle de imágenes, contenedores y volúmenes." + motivo);
        }

        return new RecursosDeDocker(disco, [.. detalle ?? [], .. redes], totales, fallas);
    }

    /// <summary>Las líneas de cada parte de la salida, por marca.</summary>
    /// <param name="salida">La salida del guion.</param>
    /// <returns>Las líneas no vacías que siguen a cada marca.</returns>
    private static Dictionary<string, List<string>> Partes(string salida)
    {
        var partes = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        List<string>? actual = null;

        foreach (var cruda in salida.ReplaceLineEndings("\n").Split('\n'))
        {
            var linea = cruda.Trim();

            if (linea.StartsWith("cmc:", StringComparison.Ordinal))
            {
                actual = partes[linea] = [];
            }
            else if (linea.Length > 0)
            {
                actual?.Add(linea);
            }
        }

        return partes;
    }

    /// <summary>La primera línea del error, para agregarla a una falla.</summary>
    /// <param name="error">La salida de error.</param>
    /// <returns>« Docker dijo: …», o vacío si no dijo nada.</returns>
    private static string PrimeraLinea(string error) =>
        error.ReplaceLineEndings("\n").Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0)
            is { } linea
            ? $" Docker dijo: {linea}"
            : string.Empty;

    /// <summary>El disco desde la raíz de Docker y la última línea de <c>df -Pk</c>.</summary>
    /// <param name="lineas">La raíz y la línea de df.</param>
    /// <returns>El disco, o null si falta alguna de las dos.</returns>
    internal static EspacioDeDocker? Disco(IReadOnlyList<string> lineas)
    {
        if (lineas.Count < 2)
        {
            return null;
        }

        var campos = lineas[1].Split(' ', StringSplitOptions.RemoveEmptyEntries);

        return campos.Length >= 4
               && long.TryParse(campos[1], CultureInfo.InvariantCulture, out var total)
               && long.TryParse(campos[2], CultureInfo.InvariantCulture, out var usado)
               && long.TryParse(campos[3], CultureInfo.InvariantCulture, out var libre)
            ? new EspacioDeDocker(lineas[0], total * 1024, usado * 1024, libre * 1024)
            : null;
    }

    /// <summary>Qué contenedores usan cada red, desde las líneas <c>nombre|estado|red1,red2</c>.</summary>
    /// <param name="lineas">Una línea por contenedor.</param>
    /// <returns>Por red, los contenedores y si corren.</returns>
    internal static Dictionary<string, List<(string Contenedor, bool Corre)>> UsoDeRedes(IReadOnlyList<string> lineas)
    {
        var uso = new Dictionary<string, List<(string, bool)>>(StringComparer.Ordinal);

        foreach (var linea in lineas)
        {
            var campos = linea.Split('|');

            if (campos.Length < 3)
            {
                continue;
            }

            foreach (var red in campos[2].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (!uso.TryGetValue(red, out var contenedores))
                {
                    uso[red] = contenedores = [];
                }

                contenedores.Add((campos[0], campos[1] == "running"));
            }
        }

        return uso;
    }

    /// <summary>Las redes de <c>docker network ls</c>, con quién las usa.</summary>
    /// <param name="lineas">Una línea JSON por red.</param>
    /// <param name="uso">Los contenedores de cada red.</param>
    /// <returns>Las redes; las de Docker van como del sistema.</returns>
    private static List<RecursoDeDocker> Redes(
        IReadOnlyList<string> lineas, Dictionary<string, List<(string Contenedor, bool Corre)>> uso)
    {
        var redes = new List<RecursoDeDocker>();

        foreach (var linea in lineas)
        {
            if (Objeto(linea) is not { } red || Texto(red, "Name") is not { Length: > 0 } nombre)
            {
                continue;
            }

            var contenedores = uso.GetValueOrDefault(nombre, []);
            var corriendo = contenedores.Count(c => c.Corre);
            var driver = Texto(red, "Driver");

            var detalle = contenedores.Count == 0
                ? $"{driver} · ningún contenedor"
                : $"{driver} · {contenedores.Count} contenedor(es), {corriendo} corriendo: "
                  + string.Join(", ", contenedores.Select(c => c.Contenedor));

            var usoDeLaRed = RedesDelSistema.Contains(nombre, StringComparer.Ordinal) ? UsoDeRecurso.Sistema
                : contenedores.Count > 0 ? UsoDeRecurso.EnUso
                : UsoDeRecurso.SinUso;

            redes.Add(new RecursoDeDocker(ClaseDeRecurso.Red, nombre, detalle, null, usoDeLaRed));
        }

        return redes;
    }

    /// <summary>Los totales de <c>docker system df</c>, una línea JSON por clase.</summary>
    /// <param name="lineas">Las líneas.</param>
    /// <returns>Un total por clase que se pudo leer.</returns>
    internal static List<TotalDeRecurso> Totales(IReadOnlyList<string> lineas)
    {
        var totales = new List<TotalDeRecurso>();

        foreach (var linea in lineas)
        {
            if (Objeto(linea) is not { } total)
            {
                continue;
            }

            ClaseDeRecurso? clase = Texto(total, "Type") switch
            {
                "Images" => ClaseDeRecurso.Imagen,
                "Containers" => ClaseDeRecurso.Contenedor,
                "Local Volumes" => ClaseDeRecurso.Volumen,
                "Build Cache" => ClaseDeRecurso.Cache,
                _ => null,
            };

            if (clase is { } c)
            {
                totales.Add(new TotalDeRecurso(
                    c,
                    Entero(Texto(total, "TotalCount")) ?? 0,
                    Entero(Texto(total, "Active")) ?? 0,
                    Bytes(Texto(total, "Size")) ?? 0,
                    Bytes(Texto(total, "Reclaimable")) ?? 0));
            }
        }

        return totales;
    }

    /// <summary>Imágenes, contenedores y volúmenes del objeto JSON de <c>docker system df -v</c>.</summary>
    /// <param name="json">El objeto, con las listas Images, Containers y Volumes.</param>
    /// <returns>Los recursos, o null si no es ese objeto.</returns>
    internal static List<RecursoDeDocker>? Detalle(string json)
    {
        if (Objeto(json) is not { } raiz)
        {
            return null;
        }

        var recursos = new List<RecursoDeDocker>();

        foreach (var imagen in Lista(raiz, "Images"))
        {
            var usos = Entero(Texto(imagen, "Containers"));
            var creada = Texto(imagen, "CreatedAt").Split(' ')[0];

            recursos.Add(new RecursoDeDocker(
                ClaseDeRecurso.Imagen,
                NombreDeImagen(Texto(imagen, "Repository"), Texto(imagen, "Tag"), Texto(imagen, "ID")),
                (usos is null ? "uso desconocido" : $"{usos} contenedor(es)")
                + (creada.Length > 0 ? $" · creada el {creada}" : string.Empty),
                Bytes(Texto(imagen, "Size")),
                usos == 0 ? UsoDeRecurso.SinUso : UsoDeRecurso.EnUso));
        }

        foreach (var contenedor in Lista(raiz, "Containers"))
        {
            var corre = Texto(contenedor, "State") == "running";

            recursos.Add(new RecursoDeDocker(
                ClaseDeRecurso.Contenedor,
                Texto(contenedor, "Names"),
                $"{Texto(contenedor, "Status")} · {Texto(contenedor, "Image")}",
                Bytes(Texto(contenedor, "Size")),
                corre ? UsoDeRecurso.EnUso : UsoDeRecurso.SinUso));
        }

        foreach (var volumen in Lista(raiz, "Volumes"))
        {
            var usos = Entero(Texto(volumen, "Links"));
            var proyecto = Etiqueta(Texto(volumen, "Labels"), "com.docker.compose.project");
            var nombre = Texto(volumen, "Name");

            recursos.Add(new RecursoDeDocker(
                ClaseDeRecurso.Volumen,
                EsAnonimo(nombre) ? $"{nombre[..12]}… (anónimo)" : nombre,
                (usos is null ? "uso desconocido" : $"{usos} contenedor(es)")
                + (proyecto is null ? string.Empty : $" · stack {proyecto}"),
                Bytes(Texto(volumen, "Size")),
                usos == 0 ? UsoDeRecurso.SinUso : UsoDeRecurso.EnUso));
        }

        return recursos;
    }

    /// <summary>El nombre de una imagen: repositorio y etiqueta, o el identificador corto si no tiene.</summary>
    /// <param name="repositorio">El repositorio, o «&lt;none&gt;».</param>
    /// <param name="etiqueta">La etiqueta, o «&lt;none&gt;».</param>
    /// <param name="id">El identificador, con o sin «sha256:».</param>
    /// <returns>Como «api:v1», «api» o «sin etiqueta 0123456789ab».</returns>
    internal static string NombreDeImagen(string repositorio, string etiqueta, string id)
    {
        if (repositorio is "" or "<none>")
        {
            var corto = id.Replace("sha256:", string.Empty, StringComparison.Ordinal);
            return $"sin etiqueta {corto[..Math.Min(12, corto.Length)]}";
        }

        return etiqueta is "" or "<none>" ? repositorio : $"{repositorio}:{etiqueta}";
    }

    /// <summary>Si el volumen es anónimo: Docker los nombra con 64 caracteres hexadecimales.</summary>
    /// <param name="nombre">El nombre del volumen.</param>
    /// <returns>Verdadero si es anónimo.</returns>
    private static bool EsAnonimo(string nombre) =>
        nombre.Length == 64 && nombre.All(char.IsAsciiHexDigitLower);

    /// <summary>El valor de una etiqueta en la lista <c>clave=valor</c> separada por comas que da Docker.</summary>
    /// <param name="etiquetas">La lista.</param>
    /// <param name="clave">La etiqueta buscada.</param>
    /// <returns>El valor, o null si no está.</returns>
    private static string? Etiqueta(string etiquetas, string clave) =>
        etiquetas.Split(',')
            .Select(par => par.Split('=', 2))
            .FirstOrDefault(par => par.Length == 2 && par[0].Trim() == clave)?[1].Trim();

    /// <summary>Un tamaño de Docker en bytes, tomando lo que va antes de un paréntesis.</summary>
    /// <param name="texto">Como «138MB», «12.3kB (virtual 138MB)» o «2.1GB (25%)».</param>
    /// <returns>Los bytes, o null si no empieza con un número, como «N/A».</returns>
    internal static long? Bytes(string texto)
    {
        var limpio = texto.Split('(')[0].Trim();

        return limpio.Length > 0 && char.IsDigit(limpio[0]) ? DockerStatsParser.ParseTamano(limpio) : null;
    }

    /// <summary>Un entero de un texto de Docker.</summary>
    /// <param name="texto">El texto.</param>
    /// <returns>El número, o null si no es uno, como «N/A».</returns>
    private static int? Entero(string texto) =>
        int.TryParse(texto, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : null;

    /// <summary>Un objeto JSON de una línea.</summary>
    /// <param name="json">El texto.</param>
    /// <returns>Una copia del objeto, o null si no es un objeto JSON.</returns>
    private static JsonElement? Objeto(string json)
    {
        if (!json.TrimStart().StartsWith('{'))
        {
            return null;
        }

        try
        {
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.ValueKind == JsonValueKind.Object ? doc.RootElement.Clone() : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Los objetos de una lista del objeto JSON.</summary>
    /// <param name="objeto">El objeto.</param>
    /// <param name="nombre">La lista.</param>
    /// <returns>Los objetos; ninguno si la lista falta o es null.</returns>
    private static IEnumerable<JsonElement> Lista(JsonElement objeto, string nombre) =>
        objeto.TryGetProperty(nombre, out var lista) && lista.ValueKind == JsonValueKind.Array
            ? lista.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.Object)
            : [];

    /// <summary>Un campo de un objeto JSON como texto, sea texto, número o booleano.</summary>
    /// <param name="objeto">El objeto.</param>
    /// <param name="nombre">El campo.</param>
    /// <returns>El texto, o vacío si falta o es null.</returns>
    private static string Texto(JsonElement objeto, string nombre) =>
        objeto.TryGetProperty(nombre, out var v)
            ? v.ValueKind switch
            {
                JsonValueKind.String => v.GetString() ?? string.Empty,
                JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False => v.GetRawText(),
                _ => string.Empty,
            }
            : string.Empty;
}
