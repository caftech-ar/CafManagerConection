namespace CafManagerConection.Platform;

// Sólo lectura: no hay matar, ni señalar, ni cambiar prioridad; un kill equivocado no tiene deshacer.
// Cada dato se lee por separado: sin permisos los enlaces de /proc fallan y el resto de la ficha sale igual.
/// <summary>La ficha de un proceso del servidor: quién lo corre, qué binario es, desde dónde y con qué comando.</summary>
public sealed record DetalleDeProceso
{
    /// <summary>El identificador del proceso.</summary>
    public int Pid { get; init; }

    /// <summary>El nombre del proceso.</summary>
    public string Nombre { get; init; } = string.Empty;

    /// <summary>El usuario dueño del proceso; null si no se leyó.</summary>
    public string? Usuario { get; init; }

    /// <summary>La ruta del binario que ejecuta; null si no se pudo leer.</summary>
    public string? Binario { get; init; }

    /// <summary>El directorio de trabajo del proceso; null si no se pudo leer.</summary>
    public string? Directorio { get; init; }

    /// <summary>La línea de comando con sus argumentos; null si no se leyó.</summary>
    public string? Comando { get; init; }

    /// <summary>Cuánto lleva corriendo; null si no se leyó.</summary>
    public TimeSpan? Corriendo { get; init; }

    /// <summary>El identificador del proceso padre; null si no se leyó.</summary>
    public int? Padre { get; init; }

    /// <summary>La cantidad de hilos; null si no se leyó.</summary>
    public int? Hilos { get; init; }

    /// <summary>Los datos que no se pudieron leer por falta de permisos, cada uno explicado.</summary>
    public IReadOnlyList<string> NoSePudo { get; init; } = [];

    /// <summary>Si el proceso existe en el servidor.</summary>
    public bool Existe { get; init; }

    /// <summary>Si se leyó algún dato del proceso además de su nombre.</summary>
    public bool TieneAlgo =>
        Usuario is not null || Binario is not null || Comando is not null || Hilos is not null;

    /// <summary>Arma la ficha a partir de lo que imprimió el comando de lectura.</summary>
    /// <param name="pid">El identificador del proceso consultado.</param>
    /// <param name="nombre">El nombre a usar si la salida no trae uno.</param>
    /// <param name="salida">La salida del comando, dividida en tramos por marcas.</param>
    /// <returns>La ficha; <see cref="Existe"/> es falso si el servidor no mostró el proceso.</returns>
    public static DetalleDeProceso Interpretar(int pid, string nombre, string salida)
    {
        var tramos = Cortar(salida ?? string.Empty);
        var noSePudo = new List<string>();

        // ps es lo único que necesita existir: sin su línea, o el proceso ya no está o no hay permiso ni para verlo.
        var ps = Primera(tramos, MarcaDeProceso.Ps);
        var campos = ps.Split('|', StringSplitOptions.TrimEntries);

        string? Campo(int i) =>
            i < campos.Length && campos[i] is { Length: > 0 } v && v != "-" ? v : null;

        var existe = ps.Length > 0;
        var binario = Leer(MarcaDeProceso.Binario, "La ruta del binario");
        var directorio = Leer(MarcaDeProceso.Directorio, "El directorio de trabajo");

        // Un tramo vacío también es un fallo de lectura: readlink sobre el /proc de un proceso ajeno no imprime nada.
        string Leer(string marca, string queCosa)
        {
            var texto = Primera(tramos, marca);

            if (EsFalloDePermiso(texto) || (existe && texto.Length == 0))
            {
                noSePudo.Add($"{queCosa} necesita permisos que este usuario no tiene.");
                return string.Empty;
            }

            return texto;
        }

        return new DetalleDeProceso
        {
            Pid = pid,
            Nombre = Campo(0) ?? nombre,
            Existe = existe,
            Usuario = Campo(1),
            Corriendo = LeerDuracion(Campo(2)),
            Padre = int.TryParse(Campo(3), out var padre) ? padre : null,
            Hilos = int.TryParse(Campo(4), out var hilos) ? hilos : null,
            Comando = Campo(5),
            Binario = binario is { Length: > 0 } ? binario : null,
            Directorio = directorio is { Length: > 0 } ? directorio : null,
            NoSePudo = noSePudo,
        };
    }

    private static bool EsFalloDePermiso(string texto) =>
        texto.Contains("Permission denied", StringComparison.OrdinalIgnoreCase)
        || texto.Contains("Operation not permitted", StringComparison.OrdinalIgnoreCase)
        || texto.Contains("No such file", StringComparison.OrdinalIgnoreCase)
        || texto.Contains("cannot access", StringComparison.OrdinalIgnoreCase);

    /// <summary>Formato de <c>ps -o etime</c>: <c>[[dd-]hh:]mm:ss</c>, o sea <c>01:23</c>, <c>10:05:33</c> o <c>12-04:11:09</c>.</summary>
    internal static TimeSpan? LeerDuracion(string? etime)
    {
        if (string.IsNullOrWhiteSpace(etime))
        {
            return null;
        }

        var texto = etime.Trim();
        var dias = 0;

        var guion = texto.IndexOf('-');

        if (guion > 0)
        {
            if (!int.TryParse(texto[..guion], out dias))
            {
                return null;
            }

            texto = texto[(guion + 1)..];
        }

        var partes = texto.Split(':');

        if (partes.Length is < 2 or > 3)
        {
            return null;
        }

        var numeros = new int[partes.Length];

        for (var i = 0; i < partes.Length; i++)
        {
            if (!int.TryParse(partes[i], out numeros[i]))
            {
                return null;
            }
        }

        return partes.Length == 3
            ? new TimeSpan(dias, numeros[0], numeros[1], numeros[2])
            : new TimeSpan(dias, 0, numeros[0], numeros[1]);
    }

    private static Dictionary<string, string> Cortar(string salida)
    {
        var tramos = new Dictionary<string, string>(StringComparer.Ordinal);
        var actual = string.Empty;
        var texto = new System.Text.StringBuilder();

        foreach (var linea in salida.ReplaceLineEndings("\n").Split('\n'))
        {
            var limpia = linea.Trim();

            if (limpia.StartsWith("cmc:", StringComparison.Ordinal))
            {
                if (actual.Length > 0)
                {
                    tramos[actual] = texto.ToString();
                }

                actual = limpia;
                texto.Clear();
                continue;
            }

            if (actual.Length > 0)
            {
                texto.Append(linea).Append('\n');
            }
        }

        if (actual.Length > 0)
        {
            tramos[actual] = texto.ToString();
        }

        return tramos;
    }

    private static string Primera(Dictionary<string, string> tramos, string marca) =>
        tramos.TryGetValue(marca, out var texto)
            ? texto.Split('\n', StringSplitOptions.RemoveEmptyEntries)
                .FirstOrDefault(l => l.Trim().Length > 0)
                ?.Trim() ?? string.Empty
            : string.Empty;
}

internal static class MarcaDeProceso
{
    public const string Ps = "cmc:ps";
    public const string Binario = "cmc:binario";
    public const string Directorio = "cmc:directorio";
}
