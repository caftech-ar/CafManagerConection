using System.Text;
using System.Text.RegularExpressions;

namespace CafManagerConection.Platform;

/// <summary>Un archivo del volcado de <c>nginx -T</c> con sus sentencias ya leídas.</summary>
/// <param name="Ruta">La ruta de la cabecera <c># configuration file</c>; vacía en el texto que la precede.</param>
/// <param name="Directivas">Las sentencias del nivel superior del archivo.</param>
internal sealed record SeccionDeNginx(string Ruta, IReadOnlyList<DirectivaDeNginx> Directivas);

/// <summary>El volcado de <c>nginx -T</c> repartido por archivo, con los <c>include</c> resueltos entre secciones.</summary>
internal sealed class VolcadoDeNginx
{
    /// <summary>Cuántos niveles de <c>include</c> anidados se siguen antes de cortar.</summary>
    public const int ProfundidadDeInclude = 8;

    private const string CabeceraDeArchivo = "# configuration file ";

    private readonly string _carpeta;

    private readonly Dictionary<string, string> _contextos;

    /// <summary>Reparte el volcado por archivo y lee cada sección.</summary>
    /// <param name="salida">El volcado completo, con una cabecera <c># configuration file</c> por archivo.</param>
    public VolcadoDeNginx(string salida)
    {
        Secciones = Dividir(salida);
        _carpeta = CarpetaDelPrincipal(Secciones);
        _contextos = ContextosHeredados();
    }

    /// <summary>Los archivos del volcado en el orden en que nginx los imprimió.</summary>
    public IReadOnlyList<SeccionDeNginx> Secciones { get; }

    /// <summary>Los bloques <c>server</c> de la sección que pertenecen a http; los de stream y mail quedan fuera.</summary>
    /// <param name="seccion">La sección donde buscar.</param>
    /// <returns>Los bloques server, en el orden del archivo.</returns>
    public IEnumerable<DirectivaDeNginx> ServidoresWeb(SeccionDeNginx seccion) =>
        BloquesWeb(seccion, "server");

    /// <summary>Los bloques con un nombre dado, como <c>upstream</c> o <c>map</c>, que pertenecen a http; los de stream y mail quedan fuera.</summary>
    /// <param name="seccion">La sección donde buscar.</param>
    /// <param name="nombre">La primera palabra del bloque.</param>
    /// <returns>Los bloques, en el orden del archivo.</returns>
    public IEnumerable<DirectivaDeNginx> BloquesWeb(SeccionDeNginx seccion, string nombre) =>
        BuscarBloquesWeb(
            seccion.Directivas,
            _contextos.TryGetValue(seccion.Ruta, out var heredado) ? heredado : null,
            nombre);

    /// <summary>Las sentencias del server con cada <c>include</c> propio sustituido por el contenido de las secciones que coinciden.</summary>
    /// <param name="servidor">El bloque <c>server</c>; los <c>include</c> de sus bloques internos no se expanden.</param>
    /// <param name="origen">La sección donde está declarado.</param>
    /// <returns>Las sentencias expandidas y si todos los <c>include</c> se pudieron resolver.</returns>
    public (IReadOnlyList<DirectivaDeNginx> Sentencias, bool Completo) ExpandirServidor(
        DirectivaDeNginx servidor, SeccionDeNginx origen)
    {
        var visitadas = new HashSet<string>(StringComparer.Ordinal) { origen.Ruta };
        var completo = true;
        var sentencias = Expandir(
            servidor.Bloque ?? Array.Empty<DirectivaDeNginx>(), visitadas, 0, ref completo);

        return (sentencias, completo);
    }

    /// <summary>La carpeta del archivo principal, contra la que nginx resuelve las rutas relativas de la configuración.</summary>
    public string Carpeta => _carpeta;

    /// <summary>Las sentencias que cuelgan directamente de los bloques <c>http</c>, con sus <c>include</c> expandidos.</summary>
    /// <returns>Las sentencias que no abren bloque, en el orden del volcado.</returns>
    public IReadOnlyList<DirectivaDeNginx> SentenciasDeHttp() =>
        Secciones
            .SelectMany(seccion => seccion.Directivas
                .Where(d => d.Bloque is not null && d.Nombre == "http")
                .SelectMany(http => SentenciasPropias(http.Bloque!, seccion)))
            .ToList();

    /// <summary>Las sentencias del nivel principal, el que está fuera de todo bloque, en el archivo principal y en lo que incluye desde ahí.</summary>
    /// <returns>Las sentencias que no abren bloque; vacío si el volcado no trae el archivo principal.</returns>
    public IReadOnlyList<DirectivaDeNginx> SentenciasPrincipales() =>
        Secciones.FirstOrDefault(s => s.Ruta.Length > 0) is { } principal
            ? SentenciasPropias(principal.Directivas, principal)
            : [];

    /// <summary>Las sentencias sin bloque de un nivel con sus <c>include</c> sustituidos por el contenido de las secciones que coinciden.</summary>
    /// <param name="directivas">Las sentencias del nivel.</param>
    /// <param name="origen">La sección donde está el nivel.</param>
    /// <returns>Las sentencias que no abren bloque.</returns>
    private List<DirectivaDeNginx> SentenciasPropias(
        IReadOnlyList<DirectivaDeNginx> directivas, SeccionDeNginx origen)
    {
        var visitadas = new HashSet<string>(StringComparer.Ordinal) { origen.Ruta };
        var completo = true;

        return Expandir(directivas, visitadas, 0, ref completo)
            .Where(s => s.Bloque is null)
            .ToList();
    }

    /// <summary>Reparte el volcado en una sección por cabecera de archivo.</summary>
    /// <param name="salida">El volcado completo.</param>
    /// <returns>Las secciones; la primera reúne el texto anterior a la primera cabecera.</returns>
    private static List<SeccionDeNginx> Dividir(string salida)
    {
        var secciones = new List<SeccionDeNginx>();
        var ruta = string.Empty;
        var texto = new StringBuilder();

        foreach (var linea in salida.ReplaceLineEndings("\n").Split('\n'))
        {
            var recortada = linea.Trim();

            if (!recortada.StartsWith(CabeceraDeArchivo, StringComparison.Ordinal))
            {
                texto.Append(linea).Append('\n');
                continue;
            }

            secciones.Add(new SeccionDeNginx(ruta, LectorDeNginx.Leer(texto.ToString())));
            texto.Clear();
            ruta = recortada[CabeceraDeArchivo.Length..].TrimEnd(':');
        }

        secciones.Add(new SeccionDeNginx(ruta, LectorDeNginx.Leer(texto.ToString())));

        return secciones;
    }

    /// <summary>La carpeta del primer archivo del volcado, contra la que se resuelven los <c>include</c> relativos.</summary>
    /// <param name="secciones">Las secciones del volcado.</param>
    /// <returns>La carpeta sin barra final; vacía si el volcado no trae cabeceras.</returns>
    private static string CarpetaDelPrincipal(IReadOnlyList<SeccionDeNginx> secciones)
    {
        var principal = secciones.FirstOrDefault(s => s.Ruta.Length > 0)?.Ruta ?? string.Empty;
        var corte = principal.LastIndexOf('/');

        return corte < 0 ? string.Empty : principal[..corte];
    }

    /// <summary>Qué secciones se incluyen desde un bloque stream o mail, directa o indirectamente.</summary>
    /// <returns>Para cada ruta de sección, el bloque desde el que se incluye.</returns>
    private Dictionary<string, string> ContextosHeredados()
    {
        var contextos = new Dictionary<string, string>(StringComparer.Ordinal);

        for (var vuelta = 0; vuelta < ProfundidadDeInclude; vuelta++)
        {
            var hubo = false;

            foreach (var seccion in Secciones)
            {
                var heredado = contextos.TryGetValue(seccion.Ruta, out var previo) ? previo : null;

                foreach (var (contexto, patron) in IncludesDeStreamOMail(seccion.Directivas, heredado))
                {
                    foreach (var destino in Coincidentes(patron))
                    {
                        hubo |= contextos.TryAdd(destino.Ruta, contexto);
                    }
                }
            }

            if (!hubo)
            {
                break;
            }
        }

        return contextos;
    }

    /// <summary>Los <c>include</c> que están dentro de un bloque stream o mail.</summary>
    /// <param name="directivas">Las sentencias donde buscar, con sus bloques internos.</param>
    /// <param name="contexto">El bloque stream, mail o http que contiene a las sentencias; null si no hay.</param>
    /// <returns>Cada <c>include</c> con el bloque que lo contiene y su patrón de ruta.</returns>
    private static IEnumerable<(string Contexto, string Patron)> IncludesDeStreamOMail(
        IEnumerable<DirectivaDeNginx> directivas, string? contexto)
    {
        foreach (var directiva in directivas)
        {
            if (directiva.Bloque is not null)
            {
                var interno = ContextoDelBloque(directiva, contexto);

                foreach (var hallado in IncludesDeStreamOMail(directiva.Bloque, interno))
                {
                    yield return hallado;
                }
            }
            else if (EsStreamOMail(contexto)
                     && directiva.Nombre == "include"
                     && directiva.Palabras.Count > 1)
            {
                yield return (contexto!, directiva.Palabras[1]);
            }
        }
    }

    /// <summary>Los bloques con un nombre dado que no viven dentro de stream ni de mail.</summary>
    /// <param name="directivas">Las sentencias donde buscar, con sus bloques internos.</param>
    /// <param name="contexto">El bloque stream, mail o http que contiene a las sentencias; null si no hay.</param>
    /// <param name="nombre">La primera palabra del bloque buscado.</param>
    /// <returns>Los bloques de http, en el orden del archivo.</returns>
    private static IEnumerable<DirectivaDeNginx> BuscarBloquesWeb(
        IEnumerable<DirectivaDeNginx> directivas, string? contexto, string nombre)
    {
        foreach (var directiva in directivas)
        {
            if (directiva.Bloque is null)
            {
                continue;
            }

            if (directiva.Nombre == nombre)
            {
                if (!EsStreamOMail(contexto))
                {
                    yield return directiva;
                }

                continue;
            }

            var interno = ContextoDelBloque(directiva, contexto);

            foreach (var encontrado in BuscarBloquesWeb(directiva.Bloque, interno, nombre))
            {
                yield return encontrado;
            }
        }
    }

    /// <summary>El bloque de protocolo que rige a las sentencias de un bloque.</summary>
    /// <param name="bloque">La sentencia que abre el bloque.</param>
    /// <param name="externo">El bloque de protocolo que contiene a la sentencia; null si no hay.</param>
    /// <returns>El nombre del bloque si es http, stream o mail; si no, el externo.</returns>
    private static string? ContextoDelBloque(DirectivaDeNginx bloque, string? externo) =>
        (bloque.Nombre is "http" or "stream" or "mail") ? bloque.Nombre : externo;

    /// <summary>Si el contexto es un bloque stream o mail.</summary>
    /// <param name="contexto">El bloque de protocolo; null si no hay.</param>
    /// <returns>Verdadero para stream y mail.</returns>
    private static bool EsStreamOMail(string? contexto) => contexto is "stream" or "mail";

    /// <summary>Sustituye cada <c>include</c> de las sentencias por el contenido de las secciones que coinciden.</summary>
    /// <param name="directivas">Las sentencias a expandir.</param>
    /// <param name="visitadas">Las rutas ya expandidas en este server; cada una se expande una sola vez.</param>
    /// <param name="nivel">Cuántos <c>include</c> anidados lleva la expansión.</param>
    /// <param name="completo">Pasa a falso cuando un <c>include</c> sin comodín no coincide con ninguna sección o se corta por profundidad.</param>
    /// <returns>Las sentencias con los <c>include</c> reemplazados; los bloques no se recorren.</returns>
    private List<DirectivaDeNginx> Expandir(
        IReadOnlyList<DirectivaDeNginx> directivas,
        HashSet<string> visitadas,
        int nivel,
        ref bool completo)
    {
        var resultado = new List<DirectivaDeNginx>();

        foreach (var directiva in directivas)
        {
            if (directiva.Bloque is not null
                || directiva.Nombre != "include"
                || directiva.Palabras.Count < 2)
            {
                resultado.Add(directiva);
                continue;
            }

            var patron = directiva.Palabras[1];
            var coincidentes = Coincidentes(patron);
            var llevaComodin = patron.Contains('*') || patron.Contains('?');

            if (nivel >= ProfundidadDeInclude || (coincidentes.Count == 0 && !llevaComodin))
            {
                completo = false;
                continue;
            }

            foreach (var seccion in coincidentes)
            {
                if (visitadas.Add(seccion.Ruta))
                {
                    resultado.AddRange(Expandir(seccion.Directivas, visitadas, nivel + 1, ref completo));
                }
            }
        }

        return resultado;
    }

    /// <summary>Las secciones cuya ruta coincide con el patrón de un <c>include</c>.</summary>
    /// <param name="patron">La ruta del <c>include</c>, con <c>*</c> y <c>?</c>; la relativa parte de la carpeta del archivo principal.</param>
    /// <returns>Las secciones que coinciden, en el orden del volcado.</returns>
    private List<SeccionDeNginx> Coincidentes(string patron)
    {
        var completo = patron.StartsWith('/') || _carpeta.Length == 0
            ? patron
            : $"{_carpeta}/{patron}";
        var regex = new Regex(PatronDeRuta(completo), RegexOptions.CultureInvariant);

        return Secciones.Where(s => s.Ruta.Length > 0 && regex.IsMatch(s.Ruta)).ToList();
    }

    /// <summary>Traduce una ruta con comodines a una expresión regular anclada.</summary>
    /// <param name="comodin">La ruta; <c>*</c> reemplaza cualquier tramo sin barras y <c>?</c> un carácter.</param>
    /// <returns>La expresión regular equivalente.</returns>
    private static string PatronDeRuta(string comodin)
    {
        var patron = new StringBuilder("^");

        foreach (var c in comodin)
        {
            patron.Append(c switch
            {
                '*' => "[^/]*",
                '?' => "[^/]",
                _ => Regex.Escape(c.ToString()),
            });
        }

        return patron.Append('$').ToString();
    }
}
