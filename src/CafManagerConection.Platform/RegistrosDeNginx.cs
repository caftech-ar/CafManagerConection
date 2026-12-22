using System.Text.RegularExpressions;
using CafManagerConection.UseCases.Abstractions;

namespace CafManagerConection.Platform;

/// <summary>Cuál de los dos registros de un server de nginx.</summary>
public enum ClaseDeRegistroDeNginx
{
    /// <summary>El <c>access_log</c>.</summary>
    Accesos,

    /// <summary>El <c>error_log</c>.</summary>
    Errores,
}

/// <summary>Cómo se puede leer un archivo de registro desde la sesión.</summary>
public enum PermisoDeLectura
{
    /// <summary>El usuario de la sesión lo lee sin privilegios.</summary>
    Directo,

    /// <summary>Sólo con <c>sudo -n</c>, que no pide contraseña.</summary>
    ConSudo,

    /// <summary>Ni sin privilegios ni con <c>sudo -n</c>.</summary>
    Ninguno,
}

/// <summary>Un archivo de registro que escribe un server de nginx.</summary>
/// <param name="Clase">Accesos o errores.</param>
/// <param name="Ruta">La ruta absoluta tal como está escrita, <c>/dev/stdout</c> o <c>/dev/stderr</c>.</param>
/// <param name="NombraAlDominio">Si el <c>log_format</c> del registro de accesos incluye <c>$host</c> o <c>$server_name</c>; siempre falso en los errores.</param>
public sealed record RegistroDeNginx(ClaseDeRegistroDeNginx Clase, string Ruta, bool NombraAlDominio)
{
    /// <summary>Si el registro va a la salida estándar del proceso en lugar de a un archivo.</summary>
    public bool EsSalidaEstandar => Ruta is "/dev/stdout" or "/dev/stderr";
}

/// <summary>Cómo se abre un registro de nginx para un dominio: qué dominios filtran las líneas y qué se le avisa al usuario.</summary>
/// <param name="Registro">El registro a abrir.</param>
/// <param name="Dominios">Los nombres por los que se filtra con <c>grep -F</c>; vacío si se muestra el archivo entero.</param>
/// <param name="Aviso">Lo que se le dice al usuario cuando el archivo se muestra sin filtrar siendo compartido; null si no hace falta.</param>
public sealed record PlanDeRegistroDeNginx(
    RegistroDeNginx Registro, IReadOnlyList<string> Dominios, string? Aviso);

/// <summary>Lee los registros que declara cada server de nginx y arma los comandos que los leen y los siguen.</summary>
public static class RegistrosDeNginx
{
    /// <summary>Cuántas de las últimas líneas trae la lectura inicial.</summary>
    public const int LineasDeLectura = 2000;

    /// <summary>El texto con que se dice que no se puede seguir un archivo porque sudo pide contraseña.</summary>
    public const string SinPermisoParaSeguir =
        "El archivo no se puede leer con el usuario de la sesión y sudo pide contraseña: el seguimiento en vivo no puede continuar. Seguilo desde el terminal de la sesión.";

    private const string FormatoPorOmision = "combined";

    private const int MaximoDeDominiosEnElFiltro = 10;

    private static readonly Regex SalidaEstandarResuelta = new(
        @"^(?:/dev/(?:stdout|stderr)|/proc/(?:self|\d+)/fd/[12])$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex VariableDelDominio = new(
        @"\$(?:host|server_name)(?!\w)|\$\{(?:host|server_name)\}",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>Los registros que escribe un server: los suyos o, si no declara ninguno, los heredados.</summary>
    /// <param name="servidor">Las sentencias del server con sus <c>include</c> ya expandidos.</param>
    /// <param name="http">Las sentencias de nivel http, de donde se heredan los registros y salen los <c>log_format</c>.</param>
    /// <param name="principal">Las sentencias del nivel principal, de donde se hereda el <c>error_log</c>.</param>
    /// <returns>Los accesos y los errores sin repetir; no entran <c>off</c>, <c>syslog:</c>, <c>memory:</c>, <c>/dev/null</c> ni las rutas relativas.</returns>
    internal static IReadOnlyList<RegistroDeNginx> Leer(
        IReadOnlyList<DirectivaDeNginx> servidor,
        IReadOnlyList<DirectivaDeNginx> http,
        IReadOnlyList<DirectivaDeNginx> principal)
    {
        var formatos = FormatosDeRegistro(http);
        var registros = new List<RegistroDeNginx>();

        foreach (var sentencia in PrimerNivelConDeclaraciones("access_log", servidor, http))
        {
            if (!EsArchivoAbsoluto(sentencia.Palabras[1]))
            {
                continue;
            }

            var formato = sentencia.Palabras.Count > 2 && EsNombreDeFormato(sentencia.Palabras[2])
                ? sentencia.Palabras[2]
                : FormatoPorOmision;

            var nombraAlDominio = formatos.TryGetValue(formato, out var texto) && VariableDelDominio.IsMatch(texto);

            registros.Add(new RegistroDeNginx(ClaseDeRegistroDeNginx.Accesos, sentencia.Palabras[1], nombraAlDominio));
        }

        foreach (var sentencia in PrimerNivelConDeclaraciones("error_log", servidor, http, principal))
        {
            var ruta = sentencia.Palabras[1] == "stderr" ? "/dev/stderr" : sentencia.Palabras[1];

            if (EsArchivoAbsoluto(ruta))
            {
                registros.Add(new RegistroDeNginx(ClaseDeRegistroDeNginx.Errores, ruta, false));
            }
        }

        return registros.Distinct().ToList();
    }

    /// <summary>Si un server comparte el archivo de un registro con otro server de un dominio distinto.</summary>
    /// <param name="sitio">El server que abre el registro.</param>
    /// <param name="registro">El registro que abre.</param>
    /// <param name="sitios">Todos los server leídos.</param>
    /// <returns>Verdadero si otro server sin nombres en común escribe en la misma ruta la misma clase de registro.</returns>
    public static bool EsCompartido(NginxSite sitio, RegistroDeNginx registro, IEnumerable<NginxSite> sitios) =>
        sitios.Any(otro =>
            !ReferenceEquals(otro, sitio)
            && !otro.ServerNames.Intersect(sitio.ServerNames, StringComparer.OrdinalIgnoreCase).Any()
            && otro.Registros.Any(r => r.Clase == registro.Clase && r.Ruta == registro.Ruta));

    /// <summary>Decide cómo se abre un registro de un dominio: entero, o filtrado por el dominio cuando el archivo es compartido y el formato lo permite.</summary>
    /// <param name="sitio">El server dueño del registro.</param>
    /// <param name="registro">El registro elegido.</param>
    /// <param name="sitios">Todos los server leídos, para saber si el archivo es compartido.</param>
    /// <returns>El plan; un archivo compartido sin forma de filtrar por dominio lleva el aviso de que se muestra sin filtrar.</returns>
    public static PlanDeRegistroDeNginx Planificar(
        NginxSite sitio, RegistroDeNginx registro, IEnumerable<NginxSite> sitios)
    {
        if (!EsCompartido(sitio, registro, sitios))
        {
            return new PlanDeRegistroDeNginx(registro, [], null);
        }

        var dominios = sitio.NombresDeHost.Take(MaximoDeDominiosEnElFiltro).ToList();

        if (registro.Clase == ClaseDeRegistroDeNginx.Accesos && registro.NombraAlDominio && dominios.Count > 0)
        {
            return new PlanDeRegistroDeNginx(registro, dominios, null);
        }

        var motivo = registro.Clase == ClaseDeRegistroDeNginx.Accesos
            ? "su log_format no incluye $host ni $server_name"
            : "el registro de errores no se filtra por dominio";

        return new PlanDeRegistroDeNginx(
            registro,
            [],
            $"El archivo lo comparten otros dominios y {motivo}: se muestra sin filtrar por dominio.");
    }

    /// <summary>El comando que lee las últimas líneas de un registro.</summary>
    /// <param name="ruta">La ruta absoluta del archivo, en el servidor o dentro del contenedor.</param>
    /// <param name="dominios">Los nombres por los que se filtra con <c>grep -F</c>; vacío para no filtrar.</param>
    /// <param name="contenedor">El contenedor de nginx, con el nombre ya validado; null si nginx corre en el host.</param>
    /// <returns>El comando; si <c>tail</c> no puede leer el archivo termina con error aunque haya filtro, para que el ejecutor escale por permiso.</returns>
    /// <exception cref="ArgumentException">La ruta no es absoluta o trae caracteres de control.</exception>
    public static string ComandoDeLectura(string ruta, IReadOnlyList<string> dominios, string? contenedor)
    {
        var citada = SeguimientoDeArchivo.Citar(ruta);

        var lectura = contenedor is null
            ? $"LC_ALL=C tail -n {LineasDeLectura} -- {citada} 2>&1"
            : $"docker exec {contenedor} tail -n {LineasDeLectura} -- {citada} 2>&1";

        return dominios.Count == 0
            ? lectura
            : $"s=$({lectura}) || {{ printf '%s\\n' \"$s\"; exit 1; }}; printf '%s\\n' \"$s\" | {Filtro(dominios, lineaPorLinea: false)}; exit 0";
    }

    /// <summary>El comando que sigue un registro en vivo.</summary>
    /// <param name="ruta">La ruta absoluta del archivo, en el servidor o dentro del contenedor.</param>
    /// <param name="dominios">Los nombres por los que se filtra con <c>grep -F</c>; vacío para no filtrar.</param>
    /// <param name="contenedor">El contenedor de nginx, con el nombre ya validado; null si nginx corre en el host.</param>
    /// <param name="conSudo">Si <c>tail</c> y, en un contenedor, <c>docker</c> corren con <c>sudo -n</c>.</param>
    /// <returns>El comando con <c>tail -F</c>; el filtro deja pasar los avisos de <c>tail</c> para que el visor vea la rotación y los permisos.</returns>
    /// <exception cref="ArgumentException">La ruta no es absoluta o trae caracteres de control.</exception>
    public static string ComandoDeSeguimiento(
        string ruta, IReadOnlyList<string> dominios, string? contenedor, bool conSudo)
    {
        var citada = SeguimientoDeArchivo.Citar(ruta);
        var sudo = conSudo ? "sudo -n " : string.Empty;

        var tail = contenedor is null
            ? $"{sudo}{(conSudo ? "env " : string.Empty)}LC_ALL=C tail -n {SeguimientoDeArchivo.LineasIniciales} -F -- {citada} 2>&1"
            : $"{sudo}docker exec {contenedor} tail -n {SeguimientoDeArchivo.LineasIniciales} -F -- {citada} 2>&1";

        return dominios.Count == 0
            ? tail
            : $"{tail} | {Filtro(dominios, lineaPorLinea: true)}";
    }

    /// <summary>El comando que resuelve, dentro del contenedor de nginx, adónde apunta la ruta de un registro.</summary>
    /// <param name="ruta">La ruta absoluta del registro dentro del contenedor.</param>
    /// <param name="contenedor">El contenedor de nginx.</param>
    /// <returns>Un comando <c>docker exec</c> con <c>readlink --</c> que imprime a dónde apunta el enlace; la imagen oficial de nginx enlaza sus registros directo a <c>/dev/stdout</c> y <c>/dev/stderr</c>.</returns>
    /// <exception cref="ArgumentException">El contenedor no tiene un nombre válido o la ruta no es absoluta o trae caracteres de control.</exception>
    public static string ComandoDeResolucion(string ruta, string contenedor)
    {
        if (!ControlDeDocker.EsNombreValido(contenedor))
        {
            throw new ArgumentException(
                $"«{contenedor}» no parece un nombre de contenedor.", nameof(contenedor));
        }

        return $"docker exec {contenedor} readlink -- {SeguimientoDeArchivo.Citar(ruta)}";
    }

    /// <summary>Si la ruta ya resuelta de un registro es la salida estándar o de errores del proceso.</summary>
    /// <param name="rutaResuelta">Lo que imprimió <see cref="ComandoDeResolucion"/>; null o vacío si no se pudo resolver.</param>
    /// <returns>Verdadero si es <c>/dev/stdout</c>, <c>/dev/stderr</c>, <c>/proc/self/fd/1</c>, <c>/proc/self/fd/2</c> o ese mismo descriptor con el pid del proceso.</returns>
    public static bool ResuelveASalidaEstandar(string? rutaResuelta) =>
        rutaResuelta is not null && SalidaEstandarResuelta.IsMatch(rutaResuelta.Trim());

    /// <summary>El comando que averigua cómo se puede leer el archivo sin pedir contraseña.</summary>
    /// <param name="ruta">La ruta absoluta del archivo, en el servidor o dentro del contenedor.</param>
    /// <param name="contenedor">El contenedor de nginx, con el nombre ya validado; null si nginx corre en el host.</param>
    /// <returns>Un comando que imprime <c>directo</c>, <c>sudo</c> o <c>ninguno</c>.</returns>
    /// <exception cref="ArgumentException">La ruta no es absoluta o trae caracteres de control.</exception>
    public static string ComandoDeSonda(string ruta, string? contenedor)
    {
        var citada = SeguimientoDeArchivo.Citar(ruta);

        var prueba = contenedor is null
            ? $"test -r {citada}"
            : $"docker exec {contenedor} test -r {citada}";

        return $"if {prueba} >/dev/null 2>&1; then echo directo; "
               + $"elif sudo -n {prueba} >/dev/null 2>&1; then echo sudo; "
               + "else echo ninguno; fi";
    }

    /// <summary>Interpreta lo que imprimió la sonda de permiso.</summary>
    /// <param name="salida">La salida del comando de <see cref="ComandoDeSonda"/>.</param>
    /// <returns>El permiso; una salida que no se reconoce cuenta como ninguno.</returns>
    public static PermisoDeLectura LeerSonda(string? salida)
    {
        var texto = (salida ?? string.Empty).Trim();

        return texto switch
        {
            "directo" => PermisoDeLectura.Directo,
            "sudo" => PermisoDeLectura.ConSudo,
            _ => PermisoDeLectura.Ninguno,
        };
    }

    /// <summary>Las sentencias de una directiva en el primer nivel que la declara, del más cercano al server al más lejano.</summary>
    /// <param name="nombre">La directiva, como <c>access_log</c>.</param>
    /// <param name="niveles">Las sentencias de cada nivel, del server hacia afuera.</param>
    /// <returns>Las que declara el primer nivel que declara alguna; vacío si ninguno declara.</returns>
    private static IEnumerable<DirectivaDeNginx> PrimerNivelConDeclaraciones(
        string nombre, params IReadOnlyList<DirectivaDeNginx>[] niveles)
    {
        foreach (var nivel in niveles)
        {
            var declaradas = nivel
                .Where(s => s.Bloque is null && s.Nombre == nombre && s.Palabras.Count > 1)
                .ToList();

            if (declaradas.Count > 0)
            {
                return declaradas;
            }
        }

        return [];
    }

    /// <summary>El texto de cada <c>log_format</c> de nivel http.</summary>
    /// <param name="http">Las sentencias de nivel http.</param>
    /// <returns>El texto de cada formato por nombre, sin la opción <c>escape=</c>.</returns>
    private static Dictionary<string, string> FormatosDeRegistro(IReadOnlyList<DirectivaDeNginx> http)
    {
        var formatos = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var sentencia in http.Where(s => s.Bloque is null && s.Nombre == "log_format" && s.Palabras.Count > 2))
        {
            formatos[sentencia.Palabras[1]] = string.Concat(
                sentencia.Palabras.Skip(2).Where(p => !p.StartsWith("escape=", StringComparison.Ordinal)));
        }

        return formatos;
    }

    /// <summary>Si la ruta es la de un archivo o la salida estándar y no un destino que no se puede abrir.</summary>
    /// <param name="ruta">La ruta tal como está escrita.</param>
    /// <returns>Verdadero si es absoluta y no es <c>/dev/null</c>.</returns>
    private static bool EsArchivoAbsoluto(string ruta) =>
        ruta.StartsWith('/') && ruta != "/dev/null";

    /// <summary>Si el argumento que sigue a la ruta de un <c>access_log</c> es el nombre del formato y no una opción.</summary>
    /// <param name="palabra">El argumento.</param>
    /// <returns>Verdadero si no es <c>gzip</c> ni una opción con <c>=</c>.</returns>
    private static bool EsNombreDeFormato(string palabra) =>
        palabra != "gzip" && !palabra.Contains('=');

    /// <summary>El filtro de líneas por dominio: texto literal, y las líneas de aviso de <c>tail</c> siempre pasan.</summary>
    /// <param name="dominios">Los nombres a buscar.</param>
    /// <param name="lineaPorLinea">Si el filtro entrega cada línea apenas llega, para seguir en vivo.</param>
    /// <returns>El comando <c>grep -F</c> con cada nombre entre comillas.</returns>
    private static string Filtro(IReadOnlyList<string> dominios, bool lineaPorLinea)
    {
        var buscados = dominios.Select(d => $"-e {ShellPosix.EntreComillas(d)}");

        return $"grep -F{(lineaPorLinea ? " --line-buffered" : string.Empty)} {string.Join(' ', buscados)} -e 'tail: '";
    }
}
