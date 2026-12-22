using System.Text.RegularExpressions;

namespace CafManagerConection.Platform;

/// <summary>Un <c>location</c> de un server de nginx con la acción que declara.</summary>
/// <param name="Modificador">Lo que precede a la ruta: <c>=</c>, <c>~</c>, <c>~*</c> o <c>^~</c>; vacío si no lleva.</param>
/// <param name="Ruta">La ruta o el patrón tal como está escrito.</param>
/// <param name="Directiva">La acción: <c>proxy_pass</c>, <c>fastcgi_pass</c>, <c>grpc_pass</c>, <c>return</c>, <c>alias</c> o <c>root</c>; null si no declara ninguna.</param>
/// <param name="Destino">Los argumentos de la acción tal como están escritos, separados por un espacio; null si no hay acción.</param>
public sealed record LocationDeNginx(string Modificador, string Ruta, string? Directiva, string? Destino);

/// <summary>Un <c>server</c> de un <c>upstream</c> con sus marcas.</summary>
/// <param name="Direccion">La dirección tal como está escrita: <c>192.0.2.10:8080</c>, un nombre o un socket unix.</param>
/// <param name="Peso">El <c>weight</c>; 1 cuando no lo declara.</param>
/// <param name="Respaldo">Si lleva <c>backup</c>.</param>
/// <param name="Caido">Si lleva <c>down</c>.</param>
public sealed record ServidorDeUpstream(string Direccion, int Peso, bool Respaldo, bool Caido)
{
    /// <summary>La dirección con sus marcas como las escribe nginx, por ejemplo <c>192.0.2.10:8080 weight=3 backup</c>.</summary>
    public string Texto =>
        Direccion
        + (Peso != 1 ? $" weight={Peso}" : string.Empty)
        + (Respaldo ? " backup" : string.Empty)
        + (Caido ? " down" : string.Empty);
}

/// <summary>Un bloque <c>upstream</c> de http con sus servidores.</summary>
/// <param name="Nombre">El nombre con que lo nombran los <c>proxy_pass</c>.</param>
/// <param name="Servidores">Sus <c>server</c> en el orden en que se declaran.</param>
public sealed record UpstreamDeNginx(string Nombre, IReadOnlyList<ServidorDeUpstream> Servidores);

/// <summary>Un par de un bloque <c>map</c>.</summary>
/// <param name="Clave">El patrón de la izquierda, o <c>default</c>.</param>
/// <param name="Valor">El valor que toma la variable.</param>
public sealed record EntradaDeMap(string Clave, string Valor);

/// <summary>Un bloque <c>map</c> de http.</summary>
/// <param name="Expresion">Lo que se evalúa, como <c>$host</c>.</param>
/// <param name="Variable">La variable que se define, como <c>$destino</c>.</param>
/// <param name="Entradas">Los pares del bloque en el orden en que se declaran.</param>
public sealed record MapDeNginx(string Expresion, string Variable, IReadOnlyList<EntradaDeMap> Entradas);

/// <summary>Lo que se lee de un volcado de nginx: los sitios y las tablas de nivel http a las que apuntan.</summary>
/// <param name="Sitios">Los server web, en el orden del volcado.</param>
/// <param name="Upstreams">Los bloques <c>upstream</c> de http.</param>
/// <param name="Mapas">Los bloques <c>map</c> de http.</param>
public sealed record ConfiguracionDeNginx(
    IReadOnlyList<NginxSite> Sitios,
    IReadOnlyList<UpstreamDeNginx> Upstreams,
    IReadOnlyList<MapDeNginx> Mapas)
{
    /// <summary>Una configuración sin sitios ni tablas.</summary>
    public static ConfiguracionDeNginx Vacia { get; } = new([], [], []);
}

/// <summary>El destino de un <c>proxy_pass</c>, <c>fastcgi_pass</c> o <c>grpc_pass</c> leído tal como está escrito y, si nombra un <c>upstream</c> definido, resuelto contra él.</summary>
/// <param name="Crudo">El destino tal como está escrito.</param>
/// <param name="Variable">La primera variable que lleva, como <c>$destino</c>; null si no lleva.</param>
/// <param name="Upstream">El <c>upstream</c> definido al que apunta; null si no apunta a ninguno.</param>
/// <param name="Esquema">El esquema, como <c>http</c>; null si no lo trae.</param>
/// <param name="Host">El nombre o la dirección; null si lleva variable o es un socket unix.</param>
/// <param name="Puerto">El puerto tal como está escrito; null si no lo trae.</param>
/// <param name="EsSocketUnix">Si apunta a un socket unix.</param>
public sealed record DestinoDeNginx(
    string Crudo,
    string? Variable,
    UpstreamDeNginx? Upstream,
    string? Esquema,
    string? Host,
    int? Puerto,
    bool EsSocketUnix)
{
    private static readonly Regex Variables =
        new(@"\$(\{\w+\}|\w+)", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex Autoridad =
        new(@"^(?:(?<esquema>[A-Za-z][A-Za-z0-9+.\-]*)://)?(?<host>\[[^\]]+\]|[^/:]+)(?::(?<puerto>\d+))?",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>Cómo se muestra el destino: <c>dinámico: $variable</c>, el <c>upstream</c> con sus servidores o el texto escrito.</summary>
    public string Texto =>
        Variable is not null ? $"dinámico: {Variable}"
        : Upstream is not null
            ? $"{Upstream.Nombre} → {string.Join(", ", Upstream.Servidores.Select(s => s.Texto))}"
        : Crudo;

    /// <summary>Lee un destino y lo resuelve contra los <c>upstream</c> definidos.</summary>
    /// <param name="crudo">El destino tal como está escrito; null o vacío da un destino sin datos.</param>
    /// <param name="upstreams">Los <c>upstream</c> de http; el nombre se compara sin distinguir mayúsculas.</param>
    /// <returns>El destino; con variable no se resuelve nada más, y un nombre sin puerto sólo apunta a un <c>upstream</c> si está definido.</returns>
    public static DestinoDeNginx Resolver(string? crudo, IReadOnlyList<UpstreamDeNginx> upstreams)
    {
        var texto = (crudo ?? string.Empty).Trim();

        if (Variables.Match(texto) is { Success: true } variable)
        {
            return new DestinoDeNginx(texto, variable.Value, null, null, null, null, false);
        }

        if (texto.StartsWith("unix:", StringComparison.Ordinal))
        {
            return new DestinoDeNginx(texto, null, null, null, null, null, true);
        }

        var partes = Autoridad.Match(texto);

        if (!partes.Success)
        {
            return new DestinoDeNginx(texto, null, null, null, null, null, false);
        }

        var esquema = partes.Groups["esquema"].Success ? partes.Groups["esquema"].Value : null;
        var host = partes.Groups["host"].Value;
        var puerto = partes.Groups["puerto"].Success
                     && int.TryParse(partes.Groups["puerto"].Value, out var numero)
            ? numero
            : (int?)null;

        var upstream = puerto is null
            ? upstreams.FirstOrDefault(u => u.Nombre.Equals(host, StringComparison.OrdinalIgnoreCase))
            : null;

        return new DestinoDeNginx(texto, null, upstream, esquema, host, puerto, false);
    }
}

/// <summary>Un dominio del panel de nginx: los server que comparten algún <c>server_name</c>.</summary>
/// <param name="Nombres">Los <c>server_name</c> de sus server sin repetir, en el orden del volcado; vacío para los server sin nombre.</param>
/// <param name="Sitios">Sus server, del puerto más bajo al más alto y, a igual puerto, en el orden del volcado.</param>
public sealed record DominioDeNginx(IReadOnlyList<string> Nombres, IReadOnlyList<NginxSite> Sitios);

/// <summary>Las reglas con que el panel de nginx muestra a dónde va cada dominio.</summary>
public static class DominiosDeNginx
{
    private static readonly Regex RetornoAHttps =
        new(@"^\s*30[12378]\s+https://", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private const string RutaDelDesafioAcme = "/.well-known/acme-challenge";

    /// <summary>Si un <c>return</c> redirige a una dirección <c>https://</c>.</summary>
    /// <param name="retorno">Los argumentos del <c>return</c>, como <c>301 https://$host$request_uri</c>; null si no hay.</param>
    /// <returns>Verdadero si el código es de redirección y el destino empieza con <c>https://</c>.</returns>
    public static bool RedirigeAHttps(string? retorno) =>
        retorno is not null && RetornoAHttps.IsMatch(retorno);

    /// <summary>Si el server sólo existe para llevar el tráfico sin TLS a HTTPS.</summary>
    /// <param name="sitio">El server.</param>
    /// <returns>Verdadero si no atiende TLS y redirige a <c>https://</c> desde el server o desde sus locations, sin más contenido que el desafío ACME.</returns>
    public static bool RedirigeAHttps(NginxSite sitio)
    {
        if (sitio.EsSeguro)
        {
            return false;
        }

        if (RedirigeAHttps(sitio.Retorno))
        {
            return true;
        }

        return sitio.Locations.Any(RedireccionaAHttps)
               && sitio.Locations.All(l => RedireccionaAHttps(l) || EsDelDesafioAcme(l));
    }

    /// <summary>Junta en un dominio los server que comparten algún <c>server_name</c>, aunque sea a través de un tercero.</summary>
    /// <param name="sitios">Los server leídos, en el orden del volcado.</param>
    /// <returns>Los dominios ordenados por su primer nombre; los server sin nombre van juntos al final.</returns>
    public static IReadOnlyList<DominioDeNginx> Agrupar(IReadOnlyList<NginxSite> sitios)
    {
        var grupos = new List<List<NginxSite>>();

        foreach (var sitio in sitios)
        {
            var unidos = grupos.Where(g => g.Exists(otro => CompartenNombre(otro, sitio))).ToList();

            grupos.RemoveAll(unidos.Contains);
            grupos.Add(unidos.SelectMany(g => g).Append(sitio).ToList());
        }

        var orden = new Dictionary<NginxSite, int>(ReferenceEqualityComparer.Instance);

        foreach (var (sitio, i) in sitios.Select((s, i) => (s, i)))
        {
            orden.TryAdd(sitio, i);
        }

        return grupos
            .Select(g => new DominioDeNginx(
                g.OrderBy(s => orden[s])
                    .SelectMany(s => s.ServerNames)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList(),
                g.OrderBy(PuertoMenor).ThenBy(s => orden[s]).ToList()))
            .OrderBy(d => d.Nombres.Count == 0)
            .ThenBy(d => d.Nombres.FirstOrDefault(), StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>Si dos server van al mismo dominio: comparten un nombre o ninguno de los dos declara nombres.</summary>
    /// <param name="a">Un server.</param>
    /// <param name="b">El otro.</param>
    /// <returns>Verdadero si tienen un <c>server_name</c> en común, sin distinguir mayúsculas, o si los dos no tienen.</returns>
    private static bool CompartenNombre(NginxSite a, NginxSite b) =>
        a.ServerNames.Count == 0
            ? b.ServerNames.Count == 0
            : a.ServerNames.Intersect(b.ServerNames, StringComparer.OrdinalIgnoreCase).Any();

    /// <summary>El puerto más bajo en que escucha el server, para ordenarlo dentro de su dominio.</summary>
    /// <param name="sitio">El server.</param>
    /// <returns>El puerto; <see cref="int.MaxValue"/> si no escucha en ninguno.</returns>
    private static int PuertoMenor(NginxSite sitio) =>
        sitio.ListenPorts.Count == 0 ? int.MaxValue : sitio.ListenPorts.Min();

    /// <summary>La redirección de un server que sólo lleva a HTTPS, como se muestra en la columna Destino.</summary>
    /// <param name="sitio">El server.</param>
    /// <returns>Como <c>301 → https://$host$request_uri</c>; «—» si el server no redirige a <c>https://</c>.</returns>
    public static string TextoDeRedireccion(NginxSite sitio) =>
        RedirigeAHttps(sitio.Retorno) ? TextoDeRetorno(sitio.Retorno)
        : sitio.Locations.FirstOrDefault(RedireccionaAHttps) is { } location ? TextoDeRetorno(location.Destino)
        : "—";

    /// <summary>Si el location responde con un <c>return</c> que redirige a <c>https://</c>.</summary>
    /// <param name="location">El location.</param>
    /// <returns>Verdadero si su acción es ese <c>return</c>.</returns>
    private static bool RedireccionaAHttps(LocationDeNginx location) =>
        location.Directiva == "return" && RedirigeAHttps(location.Destino);

    /// <summary>Si el location atiende la validación de certificados bajo <c>/.well-known/acme-challenge</c>.</summary>
    /// <param name="location">El location.</param>
    /// <returns>Verdadero si su ruta empieza con ese prefijo.</returns>
    private static bool EsDelDesafioAcme(LocationDeNginx location) =>
        location.Ruta.StartsWith(RutaDelDesafioAcme, StringComparison.Ordinal);

    /// <summary>El texto de la columna Ruta: el modificador y la ruta del location.</summary>
    /// <param name="location">El location.</param>
    /// <returns>Como <c>= /health</c> o <c>/</c>.</returns>
    public static string TextoDeRuta(LocationDeNginx location) =>
        location.Modificador.Length == 0 ? location.Ruta : $"{location.Modificador} {location.Ruta}";

    /// <summary>El texto de la columna Destino: a dónde manda el location lo que recibe.</summary>
    /// <param name="location">El location.</param>
    /// <param name="upstreams">Los <c>upstream</c> contra los que se resuelve el destino.</param>
    /// <returns>El destino resuelto, <c>fastcgi:</c> o <c>grpc:</c> delante de esos destinos, la redirección o el <c>root</c>/<c>alias</c> tal como está escrito; «—» si el location no declara ninguna acción.</returns>
    public static string TextoDeDestino(LocationDeNginx location, IReadOnlyList<UpstreamDeNginx> upstreams) =>
        location.Directiva switch
        {
            null => "—",
            "proxy_pass" => DestinoDeNginx.Resolver(location.Destino, upstreams).Texto,
            "fastcgi_pass" => $"fastcgi: {DestinoDeNginx.Resolver(location.Destino, upstreams).Texto}",
            "grpc_pass" => $"grpc: {DestinoDeNginx.Resolver(location.Destino, upstreams).Texto}",
            "return" => TextoDeRetorno(location.Destino),
            _ => $"{location.Directiva} {location.Destino}",
        };

    /// <summary>El texto de un <c>return</c>: la redirección con su código o la respuesta fija.</summary>
    /// <param name="retorno">Los argumentos del <c>return</c>, como <c>301 https://example.com</c>.</param>
    /// <returns>Como <c>301 → https://example.com</c> para una redirección y <c>return 444</c> para lo demás.</returns>
    public static string TextoDeRetorno(string? retorno)
    {
        var partes = (retorno ?? string.Empty).Trim().Split(' ', 2, StringSplitOptions.TrimEntries);
        var esRedireccion = partes.Length == 2
                            && partes[0].Length == 3
                            && partes[0].StartsWith('3')
                            && partes[1].Length > 0;

        return esRedireccion ? $"{partes[0]} → {partes[1]}" : $"return {retorno}".TrimEnd();
    }
}
