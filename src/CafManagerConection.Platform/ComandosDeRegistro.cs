using System.Text;
using System.Text.RegularExpressions;
using CafManagerConection.UseCases.Abstractions;

namespace CafManagerConection.Platform;

/// <summary>Cómo se acota lo que se lee y se sigue del registro de un contenedor o de un stack.</summary>
/// <param name="Lineas">Cuántas de las últimas líneas se leen; <see cref="ComandosDeRegistro.LineasMaximas"/> como tope.</param>
/// <param name="Desde">La ventana de tiempo hacia atrás, como <c>90s</c>, <c>10m</c> o <c>2h</c>; null para no acotar por tiempo.</param>
/// <param name="ConHora">Si cada línea lleva su marca de hora.</param>
/// <param name="Texto">El texto que tienen que contener las líneas, sin distinguir mayúsculas y como texto literal; null o vacío para no filtrar.</param>
/// <param name="Servicio">El servicio del stack que se lee; null para todos. No aplica al registro de un contenedor.</param>
public sealed record OpcionesDeRegistro(
    int Lineas = ComandosDeRegistro.LineasPorOmision,
    string? Desde = null,
    bool ConHora = false,
    string? Texto = null,
    string? Servicio = null)
{
    /// <summary>Si hay un texto por el cual filtrar.</summary>
    public bool TieneFiltro => !string.IsNullOrEmpty(Texto);
}

/// <summary>Arma los comandos que leen y siguen el registro de un contenedor o de un stack, con la escalada a sudo decidida por permiso.</summary>
public static class ComandosDeRegistro
{
    /// <summary>Cuántas líneas se leen cuando nadie pide otra cantidad.</summary>
    public const int LineasPorOmision = 200;

    /// <summary>El máximo de líneas que se puede pedir.</summary>
    public const int LineasMaximas = 10_000;

    /// <summary>El texto con que se dice que Docker sólo se alcanza con sudo en el servidor.</summary>
    public const string DockerNecesitaSudo = "Docker necesita sudo en este servidor";

    /// <summary>El código de salida de la sonda cuando no hay forma de usar Docker sin contraseña.</summary>
    private const int SalidaSinPermiso = 77;

    private static readonly Regex Ventana = new(@"^[1-9][0-9]{0,4}[smh]$", RegexOptions.Compiled);

    /// <summary>Elige cómo correr Docker: sin privilegios si <c>docker ps -q</c> responde, con <c>sudo -n</c> si no, y si tampoco se puede muestra el rechazo de Docker y termina.</summary>
    private static readonly string SondaDePermiso =
        "if docker ps -q >/dev/null 2>&1; then s=\n"
        + "elif sudo -n true >/dev/null 2>&1; then s='sudo -n'\n"
        + $"else docker ps -q 2>&1 >/dev/null; exit {SalidaSinPermiso}\n"
        + "fi\n";

    /// <summary>Corta todo el grupo de procesos cuando la entrada estándar llega a su fin, que es cuando el cliente cerró la conexión.</summary>
    private const string VigilanteDeEntrada =
        "exec 3<&0\n"
        + "( cat <&3 >/dev/null 2>&1; kill -s TERM 0 ) >/dev/null 2>&1 &\n";

    /// <summary>Lo que impide usar estas opciones, o null si se pueden usar.</summary>
    /// <param name="opciones">Las opciones.</param>
    /// <returns>El motivo, dicho al usuario; null si son válidas.</returns>
    public static string? Validar(OpcionesDeRegistro opciones)
    {
        if (opciones.Lineas is < 1 or > LineasMaximas)
        {
            return $"La cantidad de líneas va de 1 a {LineasMaximas}.";
        }

        if (opciones.Desde is { } desde && !Ventana.IsMatch(desde))
        {
            return $"«{desde}» no es una ventana de tiempo: va un número seguido de s, m o h, como 10m.";
        }

        if (opciones.Texto is { } texto && texto.Any(char.IsControl))
        {
            return "El texto a buscar no puede llevar saltos de línea ni caracteres de control.";
        }

        return opciones.Servicio is { } servicio && !ControlDeDocker.EsNombreValido(servicio)
            ? $"«{servicio}» no parece un nombre de servicio compose."
            : null;
    }

    /// <summary>Las opciones de <c>docker logs</c> y <c>docker compose logs</c> que corresponden a estas opciones.</summary>
    /// <param name="opciones">Las opciones, ya validadas.</param>
    /// <param name="seguir">Si el comando sigue lo que llega en lugar de terminar.</param>
    /// <returns>Un tramo que empieza con un espacio, como <c> -f --tail 200 --since 10m -t</c>.</returns>
    internal static string Argumentos(OpcionesDeRegistro opciones, bool seguir)
    {
        var argumentos = new StringBuilder(seguir ? " -f" : string.Empty)
            .Append(" --tail ").Append(opciones.Lineas);

        if (opciones.Desde is { } desde)
        {
            argumentos.Append(" --since ").Append(desde);
        }

        return opciones.ConHora ? argumentos.Append(" -t").ToString() : argumentos.ToString();
    }

    /// <summary>El comando que lee o sigue el registro de un contenedor.</summary>
    /// <param name="contenedor">El nombre, ya validado.</param>
    /// <param name="opciones">Cómo se acota el registro.</param>
    /// <param name="seguir">Si sigue lo que llega en lugar de terminar.</param>
    /// <returns>El comando listo para enviar.</returns>
    /// <exception cref="ArgumentException">Las opciones o el nombre no son válidos.</exception>
    public static string DeContenedor(string contenedor, OpcionesDeRegistro opciones, bool seguir)
    {
        if (!ControlDeDocker.EsNombreValido(contenedor))
        {
            throw new ArgumentException(
                $"«{contenedor}» no parece un nombre de contenedor.", nameof(contenedor));
        }

        return Armar(
            $"docker logs{Argumentos(Exigir(opciones), seguir)} {ShellPosix.EntreComillas(contenedor)}",
            opciones,
            seguir);
    }

    /// <summary>El comando que lee o sigue el registro de los servicios de un stack, o el de uno solo.</summary>
    /// <param name="composeDelStack">El comienzo del comando de compose, con el proyecto y sus archivos, sin el verbo.</param>
    /// <param name="opciones">Cómo se acota el registro; con <see cref="OpcionesDeRegistro.Servicio"/> lee sólo ese servicio.</param>
    /// <param name="seguir">Si sigue lo que llega en lugar de terminar.</param>
    /// <returns>El comando listo para enviar.</returns>
    /// <exception cref="ArgumentException">Las opciones no son válidas.</exception>
    public static string DeStack(string composeDelStack, OpcionesDeRegistro opciones, bool seguir)
    {
        var servicio = Exigir(opciones).Servicio is { } nombre
            ? $" {ShellPosix.EntreComillas(nombre)}"
            : string.Empty;

        return Armar(
            $"{composeDelStack} logs{Argumentos(opciones, seguir)}{servicio}", opciones, seguir);
    }

    /// <summary>Valida las opciones y las devuelve.</summary>
    /// <param name="opciones">Las opciones.</param>
    /// <returns>Las mismas opciones.</returns>
    /// <exception cref="ArgumentException">Las opciones no son válidas.</exception>
    private static OpcionesDeRegistro Exigir(OpcionesDeRegistro opciones) =>
        Validar(opciones) is { } problema
            ? throw new ArgumentException(problema, nameof(opciones))
            : opciones;

    /// <summary>Completa un comando de Docker con la sonda de permiso y el filtro de texto.</summary>
    /// <param name="docker">El comando que empieza con <c>docker</c>, sin la redirección de la salida de error.</param>
    /// <param name="opciones">Cómo se acota el registro.</param>
    /// <param name="seguir">Si sigue lo que llega en lugar de terminar.</param>
    /// <returns>La lectura sin filtro queda como el comando solo, porque el ejecutor ya escala por permiso; el resto va con sonda y en <c>sh -c</c>.</returns>
    private static string Armar(string docker, OpcionesDeRegistro opciones, bool seguir)
    {
        if (!seguir && !opciones.TieneFiltro)
        {
            return $"{docker} 2>&1";
        }

        var guion = new StringBuilder(SondaDePermiso);

        if (!opciones.TieneFiltro)
        {
            guion.Append("exec $s ").Append(docker).Append(" 2>&1\n");
            return ShellPosix.ComoUnSoloComando(guion.ToString());
        }

        var carga = new StringBuilder(seguir ? VigilanteDeEntrada : string.Empty)
            .Append(docker).Append(" 2>&1 | ").Append(Filtro(opciones.Texto!))
            .Append(seguir ? "\n" : "; exit 0\n");

        guion.Append("exec $s sh -c ").Append(ShellPosix.EntreComillas(carga.ToString())).Append('\n');

        return ShellPosix.ComoUnSoloComando(guion.ToString());
    }

    /// <summary>El filtro de líneas por texto: sin distinguir mayúsculas, como texto literal y sin retener líneas.</summary>
    /// <param name="texto">El texto que tienen que contener las líneas.</param>
    /// <returns>El comando <c>grep</c> con el texto entre comillas.</returns>
    internal static string Filtro(string texto) =>
        $"grep -i -F --line-buffered -- {ShellPosix.EntreComillas(texto)}";

    /// <summary>Si la salida es sólo el rechazo de permiso de la sonda y nada más.</summary>
    /// <param name="salida">La salida del comando.</param>
    /// <returns>True si hay al menos una línea y todas son la denegación del socket de Docker.</returns>
    public static bool EsSoloElRechazo(string salida)
    {
        var lineas = salida
            .ReplaceLineEndings("\n")
            .Split('\n')
            .Select(l => l.Trim())
            .Where(l => l.Length > 0)
            .ToList();

        return lineas.Count > 0 && lineas.All(ComandosDeCompose.EsDenegacionDelSocket);
    }

    /// <summary>Si la línea es el rechazo de permiso del socket de Docker, sin depender de la redacción de cada versión.</summary>
    /// <param name="linea">Una línea de la salida.</param>
    /// <returns>True si es la denegación.</returns>
    public static bool EsRechazo(string linea) => ComandosDeCompose.EsDenegacionDelSocket(linea);
}
