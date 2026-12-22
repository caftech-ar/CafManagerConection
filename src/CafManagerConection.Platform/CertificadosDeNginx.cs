using System.Globalization;
using System.Text.RegularExpressions;
using CafManagerConection.UseCases.Abstractions;

namespace CafManagerConection.Platform;

/// <summary>Con qué gravedad se pinta un dato de un sitio de nginx en el panel.</summary>
public enum GravedadDeSitio
{
    /// <summary>Sin nada que avisar.</summary>
    Normal,

    /// <summary>Hay que mirarlo: se pinta en ámbar.</summary>
    Advertencia,

    /// <summary>Está roto o por romperse: se pinta en rojo.</summary>
    Falla,
}

/// <summary>Lo que <c>openssl x509</c> dice de un certificado.</summary>
/// <param name="Ruta">La ruta del archivo tal como se consultó.</param>
/// <param name="Vence">Cuándo vence, en UTC; null si el certificado no se pudo leer.</param>
/// <param name="Sujeto">El nombre común del sujeto; null si no lo trae.</param>
/// <param name="Nombres">Los nombres DNS del campo <c>subjectAltName</c>; vacío si no lo trae.</param>
public sealed record CertificadoLeido(
    string Ruta, DateTimeOffset? Vence, string? Sujeto, IReadOnlyList<string> Nombres)
{
    /// <summary>Si se pudo leer el vencimiento.</summary>
    public bool Legible => Vence is not null;
}

/// <summary>Lo que el panel muestra del certificado de un sitio.</summary>
/// <param name="Texto">Los días que faltan, «vencido», «dinámico», «no se pudo leer» o «—», con el aviso de nombre cuando el dominio no figura en el certificado.</param>
/// <param name="Gravedad">Ámbar desde 30 días o con el aviso de nombre; rojo desde 14 días o vencido.</param>
public sealed record VencimientoDeSitio(string Texto, GravedadDeSitio Gravedad);

/// <summary>Lee los certificados que declaran los server de nginx y arma la consulta de sus vencimientos.</summary>
public static class CertificadosDeNginx
{
    /// <summary>Desde cuántos días restantes el vencimiento se pinta en ámbar.</summary>
    public const int DiasEnAmbar = 30;

    /// <summary>Desde cuántos días restantes, o si ya venció, el vencimiento se pinta en rojo.</summary>
    public const int DiasEnRojo = 14;

    private const string Marca = "###CMC###";

    private const string MensajeSinPermiso = "Permission denied";

    private static readonly Regex NombreDns = new(
        @"DNS:\s*([^,\s]+)", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex NombreComun = new(
        @"CN\s*=\s*([^,/]+)", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>Las rutas de <c>ssl_certificate</c> de un server o, si no declara ninguna, las de http.</summary>
    /// <param name="servidor">Las sentencias del server con sus <c>include</c> ya expandidos.</param>
    /// <param name="http">Las sentencias de nivel http.</param>
    /// <param name="carpeta">La carpeta de nginx, contra la que se resuelven las rutas relativas.</param>
    /// <returns>Las rutas sin repetir; las que llevan variable quedan como están escritas. <c>ssl_certificate_key</c> no se lee.</returns>
    internal static IReadOnlyList<string> Declarados(
        IReadOnlyList<DirectivaDeNginx> servidor, IReadOnlyList<DirectivaDeNginx> http, string carpeta)
    {
        var propias = Rutas(servidor, carpeta);

        return propias.Count > 0 ? propias : Rutas(http, carpeta);
    }

    /// <summary>Si la ruta de un certificado lleva una variable y sólo se conoce al atender cada pedido.</summary>
    /// <param name="ruta">La ruta tal como está escrita.</param>
    /// <returns>Verdadero si contiene <c>$</c>.</returns>
    public static bool EsDinamico(string ruta) => ruta.Contains('$');

    /// <summary>El comando que lee el vencimiento, el sujeto y los nombres de cada certificado.</summary>
    /// <param name="rutas">Las rutas de los certificados; las dinámicas, las repetidas y las que no son absolutas no se consultan.</param>
    /// <returns>Un comando de sólo lectura que falla si algún certificado no se pudo leer, para que el ejecutor escale a sudo; null si no hay nada que consultar.</returns>
    public static string? ComandoDeLectura(IEnumerable<string> rutas)
    {
        var consultables = rutas
            .Where(r => r.StartsWith('/') && !EsDinamico(r) && !r.Any(char.IsControl))
            .Distinct(StringComparer.Ordinal)
            .ToList();

        if (consultables.Count == 0)
        {
            return null;
        }

        var partes = consultables.Select(ParteDeLectura);

        return "estado=0\n" + string.Join('\n', partes) + "\nexit $estado";
    }

    /// <summary>Lee lo que imprimió <see cref="ComandoDeLectura"/>.</summary>
    /// <param name="salida">La salida del comando, con una marca y la ruta delante de cada certificado.</param>
    /// <returns>Un certificado por ruta consultada; el que no se pudo leer queda sin vencimiento.</returns>
    public static IReadOnlyDictionary<string, CertificadoLeido> LeerSalida(string? salida)
    {
        var leidos = new Dictionary<string, CertificadoLeido>(StringComparer.Ordinal);
        var bloques = (salida ?? string.Empty).ReplaceLineEndings("\n").Split(Marca);

        foreach (var bloque in bloques.Skip(1))
        {
            var lineas = bloque.Split('\n').Select(l => l.TrimEnd()).SkipWhile(l => l.Length == 0).ToList();

            if (lineas.Count == 0)
            {
                continue;
            }

            var ruta = lineas[0].Trim();
            leidos[ruta] = LeerBloque(ruta, lineas.Skip(1));
        }

        return leidos;
    }

    /// <summary>Qué mostrar del certificado de un sitio y con qué gravedad.</summary>
    /// <param name="sitio">El server.</param>
    /// <param name="leidos">Los certificados consultados por ruta; null si no se consultó ninguno.</param>
    /// <param name="ahora">El momento contra el que se cuentan los días.</param>
    /// <returns>«—» si el sitio no atiende TLS o no declara certificado; «dinámico» si todas sus rutas llevan variable; «no se pudo leer» si ninguno se leyó; si no, los días del que vence primero.</returns>
    public static VencimientoDeSitio Evaluar(
        NginxSite sitio, IReadOnlyDictionary<string, CertificadoLeido>? leidos, DateTimeOffset ahora)
    {
        if (!sitio.EsSeguro || sitio.Certificados.Count == 0)
        {
            return new VencimientoDeSitio("—", GravedadDeSitio.Normal);
        }

        var estaticos = sitio.Certificados.Where(r => !EsDinamico(r)).ToList();

        if (estaticos.Count == 0)
        {
            return new VencimientoDeSitio("dinámico", GravedadDeSitio.Normal);
        }

        if (leidos is null)
        {
            return new VencimientoDeSitio("—", GravedadDeSitio.Normal);
        }

        var legibles = estaticos
            .Select(r => leidos.GetValueOrDefault(r))
            .OfType<CertificadoLeido>()
            .Where(c => c.Legible)
            .ToList();

        if (legibles.Count == 0)
        {
            return new VencimientoDeSitio("no se pudo leer", GravedadDeSitio.Normal);
        }

        var primero = legibles.MinBy(c => c.Vence)!;
        var (texto, gravedad) = Plazo(primero.Vence!.Value - ahora);
        var sinNombre = sitio.NombresDeHost.Where(n => !legibles.Any(c => Cubre(c, n))).ToList();

        if (sinNombre.Count == 0)
        {
            return new VencimientoDeSitio(texto, gravedad);
        }

        var aviso = sinNombre.Count == 1
            ? $"{sinNombre[0]} no figura en el certificado"
            : $"{sinNombre.Count} dominios no figuran en el certificado";

        return new VencimientoDeSitio(
            $"{texto} · {aviso}", gravedad == GravedadDeSitio.Falla ? gravedad : GravedadDeSitio.Advertencia);
    }

    /// <summary>Si un certificado vale para un nombre.</summary>
    /// <param name="certificado">El certificado leído.</param>
    /// <param name="nombre">El nombre de host, en minúsculas.</param>
    /// <returns>Verdadero si el nombre está entre los nombres DNS del certificado o, si no los trae, es su nombre común; <c>*.</c> cubre un solo tramo.</returns>
    public static bool Cubre(CertificadoLeido certificado, string nombre)
    {
        var validos = certificado.Nombres.Count > 0
            ? certificado.Nombres
            : certificado.Sujeto is { } comun ? [comun] : [];

        return validos.Any(v => CoincideConElPatron(v.ToLowerInvariant(), nombre.ToLowerInvariant()));
    }

    /// <summary>Las rutas de <c>ssl_certificate</c> de un nivel.</summary>
    /// <param name="sentencias">Las sentencias del nivel.</param>
    /// <param name="carpeta">La carpeta de nginx.</param>
    /// <returns>Las rutas resueltas, sin repetir.</returns>
    private static List<string> Rutas(IReadOnlyList<DirectivaDeNginx> sentencias, string carpeta) =>
        sentencias
            .Where(s => s.Bloque is null && s.Nombre == "ssl_certificate" && s.Palabras.Count > 1)
            .Select(s => Resolver(s.Palabras[1], carpeta))
            .Distinct(StringComparer.Ordinal)
            .ToList();

    /// <summary>Resuelve la ruta de un certificado contra la carpeta de nginx.</summary>
    /// <param name="ruta">La ruta tal como está escrita.</param>
    /// <param name="carpeta">La carpeta de nginx; vacía si no se conoce.</param>
    /// <returns>La ruta tal cual si es absoluta, lleva variable o no hay carpeta; si no, unida a la carpeta.</returns>
    private static string Resolver(string ruta, string carpeta) =>
        ruta.StartsWith('/') || EsDinamico(ruta) || carpeta.Length == 0
            ? ruta
            : $"{carpeta}/{ruta}";

    /// <summary>El tramo del comando que consulta un certificado.</summary>
    /// <param name="ruta">La ruta absoluta del certificado.</param>
    /// <returns>Una marca, la ruta y la lectura con <c>openssl x509</c>; sin el campo de nombres si la versión de openssl no lo admite.</returns>
    private static string ParteDeLectura(string ruta)
    {
        var citada = ShellPosix.EntreComillas(ruta);
        var lectura = "LC_ALL=C openssl x509 -noout -enddate -subject";

        return $"echo '{Marca}'; printf '%s\\n' {citada}; "
               + $"if [ -r {citada} ]; then "
               + $"{lectura} -ext subjectAltName -in {citada} 2>/dev/null || {lectura} -in {citada} 2>&1 || estado=1; "
               + $"else echo '{MensajeSinPermiso}'; estado=1; fi";
    }

    /// <summary>Lee las líneas que <c>openssl x509</c> imprimió para un certificado.</summary>
    /// <param name="ruta">La ruta del certificado.</param>
    /// <param name="lineas">Las líneas que siguen a la ruta.</param>
    /// <returns>El certificado; sin vencimiento si la salida no trae <c>notAfter=</c>.</returns>
    private static CertificadoLeido LeerBloque(string ruta, IEnumerable<string> lineas)
    {
        DateTimeOffset? vence = null;
        string? sujeto = null;
        var nombres = new List<string>();
        var enNombres = false;

        foreach (var linea in lineas)
        {
            if (enNombres && linea.Length > 0 && char.IsWhiteSpace(linea[0]))
            {
                nombres.AddRange(NombreDns.Matches(linea).Select(m => m.Groups[1].Value));
                continue;
            }

            enNombres = false;

            if (linea.StartsWith("notAfter=", StringComparison.Ordinal))
            {
                vence = LeerFecha(linea["notAfter=".Length..]);
            }
            else if (linea.StartsWith("subject=", StringComparison.Ordinal))
            {
                sujeto = NombreComun.Match(linea) is { Success: true } comun ? comun.Groups[1].Value.Trim() : null;
            }
            else if (linea.TrimStart().StartsWith("X509v3 Subject Alternative Name", StringComparison.Ordinal))
            {
                enNombres = true;
            }
        }

        return new CertificadoLeido(ruta, vence, sujeto, nombres);
    }

    /// <summary>Lee la fecha que imprime <c>openssl</c>, como <c>Mar  5 12:00:00 2027 GMT</c>.</summary>
    /// <param name="texto">El texto tras <c>notAfter=</c>.</param>
    /// <returns>La fecha en UTC; null si no se entiende.</returns>
    private static DateTimeOffset? LeerFecha(string texto)
    {
        var normalizado = Regex.Replace(texto.Trim(), @"\s+", " ");

        if (normalizado.EndsWith(" GMT", StringComparison.Ordinal))
        {
            normalizado = normalizado[..^" GMT".Length];
        }

        return DateTimeOffset.TryParseExact(
            normalizado,
            "MMM d HH:mm:ss yyyy",
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
            out var fecha)
            ? fecha
            : null;
    }

    /// <summary>El texto y la gravedad del plazo que falta.</summary>
    /// <param name="restante">Lo que falta para el vencimiento; cero o menos es vencido.</param>
    /// <returns>«vencido» en rojo, o los días que faltan con la gravedad que les toca.</returns>
    private static (string Texto, GravedadDeSitio Gravedad) Plazo(TimeSpan restante)
    {
        if (restante <= TimeSpan.Zero)
        {
            return ("vencido", GravedadDeSitio.Falla);
        }

        var dias = (int)Math.Floor(restante.TotalDays);

        var texto = dias switch
        {
            0 => "menos de 1 día",
            1 => "1 día",
            _ => $"{dias} días",
        };

        var gravedad = dias <= DiasEnRojo ? GravedadDeSitio.Falla
            : dias <= DiasEnAmbar ? GravedadDeSitio.Advertencia
            : GravedadDeSitio.Normal;

        return (texto, gravedad);
    }

    /// <summary>Si un nombre de un certificado coincide con un nombre de host.</summary>
    /// <param name="patron">El nombre del certificado, que puede empezar con <c>*.</c>.</param>
    /// <param name="nombre">El nombre de host.</param>
    /// <returns>Verdadero si son iguales o el patrón es <c>*.</c> y el nombre agrega un solo tramo.</returns>
    private static bool CoincideConElPatron(string patron, string nombre)
    {
        if (patron == nombre)
        {
            return true;
        }

        if (!patron.StartsWith("*.", StringComparison.Ordinal))
        {
            return false;
        }

        var sufijo = patron[1..];

        return nombre.Length > sufijo.Length
               && nombre.EndsWith(sufijo, StringComparison.Ordinal)
               && !nombre[..^sufijo.Length].Contains('.');
    }
}
