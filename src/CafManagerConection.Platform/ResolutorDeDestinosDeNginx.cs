using System.Net;

namespace CafManagerConection.Platform;

/// <summary>Qué se encontró al comprobar un destino de proxy contra los puertos en escucha y los contenedores.</summary>
public enum EstadoDeDestino
{
    /// <summary>Alguien escucha en esa dirección y ese puerto, o un contenedor en marcha lo publica.</summary>
    Escucha,

    /// <summary>Nadie escucha en esa dirección y ese puerto.</summary>
    SinEscucha,

    /// <summary>El contenedor al que apunta está detenido, reiniciándose o con falla.</summary>
    ContenedorParado,

    /// <summary>Es un nombre sin puerto que ningún <c>upstream</c> ni contenedor define.</summary>
    UpstreamSinDefinir,

    /// <summary>Es de otra máquina o un nombre de dominio: desde acá no se puede comprobar.</summary>
    RemotoSinComprobar,

    /// <summary>Lleva una variable, es un socket unix o es la dirección local de otro contenedor.</summary>
    NoComprobable,
}

/// <summary>El resultado de comprobar una dirección concreta de un destino.</summary>
/// <param name="Direccion">La dirección comprobada tal como está escrita.</param>
/// <param name="Estado">Lo que se encontró.</param>
/// <param name="Proceso">El proceso que escucha; null si no se ve.</param>
/// <param name="Pid">El pid del proceso que escucha; null si no se ve.</param>
/// <param name="Usuario">El usuario dueño del proceso; null si no se ve.</param>
/// <param name="Contenedor">El contenedor que atiende o al que apunta; null si no hay.</param>
/// <param name="EstadoDelContenedor">Por qué el contenedor no atiende, como <c>exited</c> o <c>con falla</c>; null si atiende o no hay contenedor.</param>
/// <param name="PublicadoEnTodasLasInterfaces">Si el destino es local y un contenedor publica ese puerto en todas las interfaces.</param>
public sealed record ComprobacionDeDestino(
    string Direccion,
    EstadoDeDestino Estado,
    string? Proceso = null,
    int? Pid = null,
    string? Usuario = null,
    string? Contenedor = null,
    string? EstadoDelContenedor = null,
    bool PublicadoEnTodasLasInterfaces = false)
{
    /// <summary>Si el destino seguro no responde: sin escucha, contenedor parado o upstream sin definir.</summary>
    public bool EstaRoto =>
        Estado is EstadoDeDestino.SinEscucha or EstadoDeDestino.ContenedorParado or EstadoDeDestino.UpstreamSinDefinir;

    /// <summary>Cómo se dice el estado en el panel.</summary>
    public string Texto
    {
        get
        {
            var estado = Estado switch
            {
                EstadoDeDestino.Escucha => TextoDeEscucha(),
                EstadoDeDestino.SinEscucha => "sin escucha",
                EstadoDeDestino.ContenedorParado => $"contenedor parado: {Contenedor} ({EstadoDelContenedor})",
                EstadoDeDestino.UpstreamSinDefinir => "upstream sin definir",
                EstadoDeDestino.RemotoSinComprobar => "remoto sin comprobar",
                _ => "no se comprueba",
            };

            return PublicadoEnTodasLasInterfaces ? $"{estado} · publicado en todas las interfaces" : estado;
        }
    }

    /// <summary>El texto de «escucha» con el proceso, su pid y su usuario, o con el contenedor.</summary>
    /// <returns>Como <c>escucha: nginx (pid 12, www-data)</c> o <c>escucha: contenedor web-1</c>.</returns>
    private string TextoDeEscucha()
    {
        if (Contenedor is not null)
        {
            return $"escucha: contenedor {Contenedor}";
        }

        if (Proceso is null)
        {
            return "escucha";
        }

        var detalle = string.Join(", ", new[] { Pid is { } pid ? $"pid {pid}" : null, Usuario }.Where(d => !string.IsNullOrEmpty(d)));

        return detalle.Length == 0 ? $"escucha: {Proceso}" : $"escucha: {Proceso} ({detalle})";
    }
}

/// <summary>Lo comprobado de la ruta de un location: una dirección, o una por cada servidor de su <c>upstream</c>.</summary>
/// <param name="Destinos">Cada dirección comprobada, con el nombre del servidor tal como lo escribe el <c>upstream</c>.</param>
public sealed record RutaComprobada(IReadOnlyList<ComprobacionDeDestino> Destinos)
{
    /// <summary>Si ninguna de las direcciones activas responde.</summary>
    public bool Rota => Destinos.Count > 0 && Destinos.All(d => d.EstaRoto);

    /// <summary>Rojo si está rota, ámbar si alguna dirección está rota o publica el puerto en todas las interfaces, normal si no.</summary>
    public GravedadDeSitio Gravedad =>
        Rota ? GravedadDeSitio.Falla
        : Destinos.Any(d => d.EstaRoto || d.PublicadoEnTodasLasInterfaces) ? GravedadDeSitio.Advertencia
        : GravedadDeSitio.Normal;

    /// <summary>El estado como se muestra en la fila: el de la única dirección, o uno por servidor del <c>upstream</c>.</summary>
    public string Texto =>
        Destinos.Count == 1
            ? Destinos[0].Texto
            : string.Join(" · ", Destinos.Select(d => $"{d.Direccion} {d.Texto}"));
}

/// <summary>Cruza los destinos de los location con los puertos en escucha y los contenedores, sin tocar el servidor.</summary>
public static class ResolutorDeDestinosDeNginx
{
    private const int PuertoHttp = 80;

    private const int PuertoHttps = 443;

    /// <summary>Lo que se sabe del servidor al comprobar un destino.</summary>
    /// <param name="Puertos">Los puertos en escucha.</param>
    /// <param name="Contenedores">Los contenedores.</param>
    /// <param name="NginxEnContenedor">Si nginx corre dentro de un contenedor.</param>
    /// <param name="ContenedorPorPuerto">El contenedor que publica cada puerto del servidor.</param>
    private sealed record Entorno(
        IReadOnlyList<ListeningPort> Puertos,
        IReadOnlyList<ContainerInfo> Contenedores,
        bool NginxEnContenedor,
        IReadOnlyDictionary<int, string> ContenedorPorPuerto);

    /// <summary>Comprueba el destino de un location.</summary>
    /// <param name="destino">El destino ya leído y resuelto contra los <c>upstream</c>.</param>
    /// <param name="puertos">Los puertos en escucha del servidor.</param>
    /// <param name="contenedores">Los contenedores del servidor.</param>
    /// <param name="nginxEnContenedor">Si nginx corre dentro de un contenedor: sólo entonces un nombre se resuelve contra los contenedores y 127.0.0.1 deja de ser el servidor.</param>
    /// <returns>Una comprobación por dirección; con variable o socket unix, una sola sin comprobar.</returns>
    public static RutaComprobada Comprobar(
        DestinoDeNginx destino,
        IReadOnlyList<ListeningPort> puertos,
        IReadOnlyList<ContainerInfo> contenedores,
        bool nginxEnContenedor)
    {
        var entorno = new Entorno(
            puertos, contenedores, nginxEnContenedor, PuertosDeContenedores.PorPuertoDelServidor(contenedores));

        if (destino.Variable is not null || destino.EsSocketUnix)
        {
            return new RutaComprobada([new ComprobacionDeDestino(destino.Crudo, EstadoDeDestino.NoComprobable)]);
        }

        if (destino.Upstream is { } upstream)
        {
            return ComprobarUpstream(upstream, entorno);
        }

        var puerto = destino.Puerto ?? PuertoPorEsquema(destino.Esquema);
        var direccion = destino.Host is null ? destino.Crudo : $"{destino.Host}:{puerto}";

        return new RutaComprobada([ComprobarDireccion(destino.Host, puerto, direccion, entorno, puedeSerUpstream: destino.Puerto is null)]);
    }

    /// <summary>El texto de «N rutas, M rotas» que se muestra sobre la tabla.</summary>
    /// <param name="rutas">Las rutas comprobadas.</param>
    /// <returns>Como <c>3 rutas, 1 rota</c>.</returns>
    public static string Resumen(IReadOnlyCollection<RutaComprobada> rutas)
    {
        var rotas = rutas.Count(r => r.Rota);

        return $"{rutas.Count} {(rutas.Count == 1 ? "ruta" : "rutas")}, {rotas} {(rotas == 1 ? "rota" : "rotas")}";
    }

    /// <summary>Comprueba cada servidor activo de un <c>upstream</c>.</summary>
    /// <param name="upstream">El <c>upstream</c> definido.</param>
    /// <param name="entorno">Los puertos y los contenedores.</param>
    /// <returns>Una comprobación por servidor que no esté marcado <c>down</c>; sin ninguno, una sin escucha con el nombre del <c>upstream</c>.</returns>
    private static RutaComprobada ComprobarUpstream(UpstreamDeNginx upstream, Entorno entorno)
    {
        var activos = upstream.Servidores.Where(s => !s.Caido).ToList();

        if (activos.Count == 0)
        {
            return new RutaComprobada([new ComprobacionDeDestino(upstream.Nombre, EstadoDeDestino.SinEscucha)]);
        }

        var comprobaciones = activos.Select(servidor =>
        {
            var destino = DestinoDeNginx.Resolver(servidor.Direccion, []);

            return destino.EsSocketUnix || destino.Variable is not null
                ? new ComprobacionDeDestino(servidor.Direccion, EstadoDeDestino.NoComprobable)
                : ComprobarDireccion(destino.Host, destino.Puerto ?? PuertoHttp, servidor.Direccion, entorno, puedeSerUpstream: false);
        });

        return new RutaComprobada(comprobaciones.ToList());
    }

    /// <summary>Comprueba una dirección: una local contra los puertos, un nombre contra los contenedores, y lo demás queda sin comprobar.</summary>
    /// <param name="host">El nombre o la IP; null si no se pudo leer.</param>
    /// <param name="puerto">El puerto.</param>
    /// <param name="direccion">La dirección como se muestra.</param>
    /// <param name="entorno">Los puertos y los contenedores.</param>
    /// <param name="puedeSerUpstream">Si un nombre que no es contenedor puede ser un upstream sin definir: sólo cuando el destino no escribió puerto y no es un servidor de un upstream.</param>
    /// <returns>La comprobación.</returns>
    private static ComprobacionDeDestino ComprobarDireccion(
        string? host, int puerto, string direccion, Entorno entorno, bool puedeSerUpstream)
    {
        if (host is null)
        {
            return new ComprobacionDeDestino(direccion, EstadoDeDestino.NoComprobable);
        }

        var nombre = Normalizar(host);

        if (EsLoopback(nombre))
        {
            return entorno.NginxEnContenedor
                ? new ComprobacionDeDestino(direccion, EstadoDeDestino.NoComprobable)
                : ComprobarLocal(nombre, puerto, direccion, entorno, esLoopback: true);
        }

        if (IPAddress.TryParse(nombre, out _))
        {
            return EsDelServidor(nombre, entorno)
                ? ComprobarLocal(nombre, puerto, direccion, entorno, esLoopback: false)
                : new ComprobacionDeDestino(direccion, EstadoDeDestino.RemotoSinComprobar);
        }

        return ComprobarPorNombre(nombre, direccion, entorno, puedeSerUpstream);
    }

    /// <summary>Comprueba un nombre: dentro de un contenedor se busca entre los contenedores por nombre o servicio de compose; con puntos o con puerto explícito es de otra máquina; sólo un nombre sin puerto ni puntos es un <c>upstream</c> que no existe.</summary>
    /// <param name="nombre">El nombre, en minúsculas.</param>
    /// <param name="direccion">La dirección como se muestra.</param>
    /// <param name="entorno">Los puertos y los contenedores.</param>
    /// <param name="puedeSerUpstream">Si el destino no escribió puerto: sólo entonces un nombre sin puntos que no es contenedor es un <c>upstream</c> sin definir.</param>
    /// <returns>La comprobación.</returns>
    private static ComprobacionDeDestino ComprobarPorNombre(
        string nombre, string direccion, Entorno entorno, bool puedeSerUpstream)
    {
        if (entorno.NginxEnContenedor
            && entorno.Contenedores
                .Where(c => !c.ComposeOneOff
                            && (c.Name.Equals(nombre, StringComparison.OrdinalIgnoreCase)
                                || string.Equals(c.ComposeService, nombre, StringComparison.OrdinalIgnoreCase)))
                .OrderByDescending(c => c.IsRunning)
                .FirstOrDefault() is { } contenedor)
        {
            return ResultadoDelContenedor(contenedor, direccion, publicado: false);
        }

        return nombre.Contains('.') || !puedeSerUpstream
            ? new ComprobacionDeDestino(direccion, EstadoDeDestino.RemotoSinComprobar)
            : new ComprobacionDeDestino(direccion, EstadoDeDestino.UpstreamSinDefinir);
    }

    /// <summary>Comprueba una dirección del propio servidor contra los puertos en escucha y los puertos que publican los contenedores.</summary>
    /// <param name="host">La IP o <c>localhost</c>, en minúsculas.</param>
    /// <param name="puerto">El puerto.</param>
    /// <param name="direccion">La dirección como se muestra.</param>
    /// <param name="entorno">Los puertos y los contenedores.</param>
    /// <param name="esLoopback">Si la dirección es la local, para marcar un puerto publicado en todas las interfaces.</param>
    /// <returns>Escucha con su proceso, escucha por un contenedor, contenedor parado o sin escucha.</returns>
    private static ComprobacionDeDestino ComprobarLocal(
        string host, int puerto, string direccion, Entorno entorno, bool esLoopback)
    {
        var publicado = esLoopback && PublicaEnTodasLasInterfaces(entorno.Contenedores, puerto);

        var escucha = entorno.Puertos
            .Where(p => p.Protocol.StartsWith("tcp", StringComparison.Ordinal)
                        && p.Port == puerto
                        && Atiende(p.Address, host))
            .OrderByDescending(p => !EsComodin(p.Address))
            .FirstOrDefault();

        if (escucha is not null)
        {
            return new ComprobacionDeDestino(
                direccion,
                EstadoDeDestino.Escucha,
                escucha.Process,
                escucha.Pid,
                escucha.Usuario.Length > 0 ? escucha.Usuario : null,
                PuertosDeContenedores.ContenedorDeLaFila(escucha.Process, puerto, entorno.ContenedorPorPuerto),
                PublicadoEnTodasLasInterfaces: publicado);
        }

        var quePublica = entorno.Contenedores
            .Where(c => Publica(c, puerto, host))
            .OrderByDescending(c => c.IsRunning)
            .FirstOrDefault();

        return quePublica is null
            ? new ComprobacionDeDestino(direccion, EstadoDeDestino.SinEscucha, PublicadoEnTodasLasInterfaces: publicado)
            : ResultadoDelContenedor(quePublica, direccion, publicado);
    }

    /// <summary>El resultado de un destino que corresponde a un contenedor.</summary>
    /// <param name="contenedor">El contenedor.</param>
    /// <param name="direccion">La dirección como se muestra.</param>
    /// <param name="publicado">Si el puerto está publicado en todas las interfaces.</param>
    /// <returns>Escucha si el contenedor corre sano; si no, contenedor parado con su estado.</returns>
    private static ComprobacionDeDestino ResultadoDelContenedor(
        ContainerInfo contenedor, string direccion, bool publicado) =>
        contenedor.Gravedad == GravedadDeContenedor.Corriendo
            ? new ComprobacionDeDestino(
                direccion, EstadoDeDestino.Escucha, Contenedor: contenedor.Name, PublicadoEnTodasLasInterfaces: publicado)
            : new ComprobacionDeDestino(
                direccion,
                EstadoDeDestino.ContenedorParado,
                Contenedor: contenedor.Name,
                EstadoDelContenedor: contenedor.IsRunning ? "con falla" : contenedor.State,
                PublicadoEnTodasLasInterfaces: publicado);

    /// <summary>Si un contenedor en marcha publica el puerto en todas las interfaces del servidor.</summary>
    /// <param name="contenedores">Los contenedores.</param>
    /// <param name="puerto">El puerto del servidor.</param>
    /// <returns>Verdadero si alguno lo publica en <c>0.0.0.0</c> o <c>::</c>.</returns>
    private static bool PublicaEnTodasLasInterfaces(IReadOnlyList<ContainerInfo> contenedores, int puerto) =>
        contenedores.Any(c =>
            c.IsRunning
            && (c.Puertos ?? []).Any(p =>
                p.Alcance != AlcanceDePuerto.Interno
                && EsTcp(p)
                && EsComodin(p.Direccion ?? string.Empty)
                && CubrePuerto(p.Publicado, puerto)));

    /// <summary>Si un contenedor publica el puerto en una dirección que atiende a la que se pide.</summary>
    /// <param name="contenedor">El contenedor.</param>
    /// <param name="puerto">El puerto del servidor.</param>
    /// <param name="host">La IP o <c>localhost</c> a la que apunta el destino.</param>
    /// <returns>Verdadero si lo publica; sin el detalle de direcciones, cualquier mapeo de ese puerto cuenta.</returns>
    private static bool Publica(ContainerInfo contenedor, int puerto, string host) =>
        contenedor.Puertos is { } detallados
            ? detallados.Any(p =>
                p.Alcance != AlcanceDePuerto.Interno
                && EsTcp(p)
                && CubrePuerto(p.Publicado, puerto)
                && Atiende(p.Direccion ?? "*", host))
            : contenedor.PublishedPorts.Any(m =>
                !m.EndsWith("/udp", StringComparison.Ordinal)
                && PuertosDeContenedores.PuertosDelServidor(m).Contains(puerto));

    /// <summary>Si el puerto del contenedor es TCP.</summary>
    /// <param name="puerto">El puerto con su protocolo, como <c>8080/tcp</c>.</param>
    /// <returns>Verdadero salvo que sea UDP.</returns>
    private static bool EsTcp(PuertoDeContenedor puerto) =>
        !puerto.Interno.EndsWith("/udp", StringComparison.Ordinal);

    /// <summary>Si un puerto o rango publicado incluye el puerto buscado.</summary>
    /// <param name="publicado">El puerto o rango, como <c>8093</c> o <c>8000-8005</c>; null si no se publica.</param>
    /// <param name="puerto">El puerto buscado.</param>
    /// <returns>Verdadero si lo incluye.</returns>
    private static bool CubrePuerto(string? publicado, int puerto) =>
        publicado is not null && PuertosDeContenedores.PuertosDelServidor($"{publicado}->0").Contains(puerto);

    /// <summary>Si el servidor tiene la dirección como propia: algún socket o algún puerto publicado está atado a ella.</summary>
    /// <param name="ip">La IP, en minúsculas.</param>
    /// <param name="entorno">Los puertos y los contenedores.</param>
    /// <returns>Verdadero si alguna escucha o publicación usa exactamente esa dirección.</returns>
    private static bool EsDelServidor(string ip, Entorno entorno) =>
        entorno.Puertos.Any(p => Normalizar(p.Address) == ip)
        || entorno.Contenedores.Any(c => (c.Puertos ?? []).Any(p => p.Direccion is not null && Normalizar(p.Direccion) == ip));

    /// <summary>Si un socket atado a una dirección atiende a la que apunta el destino.</summary>
    /// <param name="escucha">La dirección de escucha, como <c>0.0.0.0</c>, <c>[::]</c>, <c>*</c> o una IP.</param>
    /// <param name="host">La IP o <c>localhost</c> a la que apunta el destino.</param>
    /// <returns>Verdadero si es la misma, o es un comodín: <c>0.0.0.0</c> atiende las IPv4 y <c>::</c> y <c>*</c> las dos familias.</returns>
    private static bool Atiende(string escucha, string host)
    {
        var propia = Normalizar(escucha);
        string[] destinos = host == "localhost" ? ["127.0.0.1", "::1"] : [host];

        return destinos.Any(d =>
            propia is "*" or "::" or ""
            || (propia == "0.0.0.0" && !d.Contains(':'))
            || propia == d);
    }

    /// <summary>Si la dirección de escucha atiende cualquier dirección del servidor.</summary>
    /// <param name="direccion">La dirección tal como la informa <c>ss</c> o Docker.</param>
    /// <returns>Verdadero para <c>0.0.0.0</c>, <c>::</c>, <c>*</c> o vacía.</returns>
    private static bool EsComodin(string direccion) =>
        Normalizar(direccion) is "0.0.0.0" or "::" or "*" or "";

    /// <summary>Si el nombre es la dirección local del propio servidor.</summary>
    /// <param name="nombre">El nombre o IP en minúsculas.</param>
    /// <returns>Verdadero para <c>localhost</c>, <c>::1</c> y las IPv4 que empiezan con <c>127.</c>.</returns>
    private static bool EsLoopback(string nombre) =>
        nombre is "localhost" or "::1" || nombre.StartsWith("127.", StringComparison.Ordinal);

    /// <summary>Deja una dirección en minúsculas y sin corchetes ni espacios.</summary>
    /// <param name="texto">La dirección.</param>
    /// <returns>La dirección normalizada.</returns>
    private static string Normalizar(string texto) =>
        texto.Trim().Trim('[', ']').ToLowerInvariant();

    /// <summary>El puerto que nginx usa cuando el destino no lo escribe.</summary>
    /// <param name="esquema">El esquema, como <c>http</c>; null si no lo trae.</param>
    /// <returns>443 para <c>https</c> y <c>grpcs</c>; 80 para el resto.</returns>
    private static int PuertoPorEsquema(string? esquema) =>
        esquema is "https" or "grpcs" ? PuertoHttps : PuertoHttp;
}
