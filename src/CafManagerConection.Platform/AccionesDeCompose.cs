using System.Text;
using CafManagerConection.UseCases.Abstractions;

namespace CafManagerConection.Platform;

public enum AccionDeCompose
{
    /// <summary><c>docker compose pull</c>: baja las imágenes nuevas sin tocar los contenedores.</summary>
    Pull,

    /// <summary><c>docker compose up -d</c>: recrea los contenedores cuya imagen o definición cambió.</summary>
    Up,

    /// <summary>Las dos en orden; si el pull falla, el up no se ejecuta.</summary>
    PullYUp,
}

public enum DesenlaceDeCompose
{
    Listo,

    /// <summary>Compose se ejecutó y terminó mal: la salida dice por qué.</summary>
    Fallo,

    /// <summary>No se llegó a ejecutar compose: faltaba el archivo, el directorio o algún dato.</summary>
    NoSeEjecuto,
}

/// <summary>Lo que devolvió una acción de compose. <c>Texto</c> es la salida combinada, o el motivo si no se ejecutó.</summary>
public sealed record ResultadoDeCompose(DesenlaceDeCompose Desenlace, string Texto)
{
    public bool Exito => Desenlace == DesenlaceDeCompose.Listo;
}

/// <summary>Con qué se identifica un proyecto compose para volver a ejecutarlo: nombre, archivos y directorio del proyecto.</summary>
/// <param name="Proyecto">El nombre que va en <c>-p</c>.</param>
/// <param name="Archivos">Rutas absolutas en el servidor, en el orden en que se pasan con <c>-f</c>.</param>
/// <param name="Directorio">El <c>--project-directory</c> original, si se conoce; sin él compose usa el del primer archivo.</param>
public sealed record DestinoDeCompose(
    string Proyecto, IReadOnlyList<string> Archivos, string? Directorio)
{
    /// <summary>Arma el destino con lo que se sabe del proyecto: los archivos de <c>docker compose ls</c> y, si faltan, los de las etiquetas de sus contenedores.</summary>
    // compose ls no informa el directorio del proyecto: sale de la etiqueta working_dir. Importa
    // porque de ahí se leen el .env y las rutas relativas de los volúmenes.
    public static DestinoDeCompose Resolver(
        string proyecto,
        IReadOnlyList<ComposeProject> proyectos,
        IReadOnlyList<ContainerInfo> contenedores)
    {
        var propios = contenedores
            .Where(c => string.Equals(c.ComposeProject, proyecto, StringComparison.Ordinal))
            .ToList();

        var directorio = propios
            .Select(c => c.ComposeWorkingDir)
            .FirstOrDefault(d => !string.IsNullOrWhiteSpace(d))
            ?.Trim();

        var archivos = proyectos
            .FirstOrDefault(p => string.Equals(p.Name, proyecto, StringComparison.Ordinal))
            ?.ConfigFiles ?? [];

        if (archivos.Count == 0)
        {
            archivos = propios
                .Select(c => ComposeParser.SepararArchivos(c.ComposeConfigFiles))
                .FirstOrDefault(a => a.Count > 0) ?? [];
        }

        // Una ruta relativa sólo tiene sentido contra el directorio del proyecto.
        var absolutos = archivos
            .Select(a => EsAbsoluta(a) || directorio is null ? a : $"{directorio.TrimEnd('/')}/{a}")
            .ToList();

        return new DestinoDeCompose(proyecto, absolutos, directorio);
    }

    internal static bool EsAbsoluta(string ruta) => ruta.StartsWith('/');
}

/// <summary>Arma e interpreta <c>docker compose pull</c> y <c>up -d</c> sobre un proyecto cualquiera del servidor.</summary>
public static class ComandosDeCompose
{
    /// <summary>Lo que imprime el guion cuando falta un archivo o directorio, seguido de la ruta.</summary>
    internal const string MarcaSinArchivo = "cmc:sin-archivo:";

    /// <summary>Código de salida del guion cuando falta un archivo: distinto de los que usa compose.</summary>
    internal const int SalidaSinArchivo = 66;

    public static string Verbo(AccionDeCompose accion) => accion switch
    {
        AccionDeCompose.Pull => "pull",
        AccionDeCompose.Up => "up -d",
        _ => "pull + up -d",
    };

    /// <summary>Lo que impide ejecutar compose sobre este destino, o null si se puede.</summary>
    public static string? Validar(DestinoDeCompose destino)
    {
        // El nombre de proyecto de compose es más estricto que esto; alcanza para que no sea una opción.
        if (!ControlDeDocker.EsNombreValido(destino.Proyecto))
        {
            return $"«{destino.Proyecto}» no parece un nombre de proyecto compose y no se envió nada.";
        }

        if (destino.Archivos.Count == 0)
        {
            return $"No se sabe con qué archivo se levantó el proyecto «{destino.Proyecto}»: "
                   + "ni docker compose ls ni las etiquetas de sus contenedores lo informan. "
                   + "No se ejecutó nada.";
        }

        if (destino.Archivos.FirstOrDefault(a => !DestinoDeCompose.EsAbsoluta(a)) is { } relativa)
        {
            return $"El proyecto «{destino.Proyecto}» declara el archivo «{relativa}» con una ruta "
                   + "relativa y no se conoce su directorio. No se ejecutó nada.";
        }

        if (destino.Directorio is { } dir && !DestinoDeCompose.EsAbsoluta(dir))
        {
            return $"El directorio del proyecto «{destino.Proyecto}» no es una ruta absoluta "
                   + $"(«{dir}»). No se ejecutó nada.";
        }

        return null;
    }

    /// <summary>El guion que se envía. Antes de llamar a compose comprueba que existan el directorio y cada archivo.</summary>
    /// <exception cref="ArgumentException">Si <see cref="Validar"/> encuentra un problema.</exception>
    public static string Armar(AccionDeCompose accion, DestinoDeCompose destino)
    {
        if (Validar(destino) is { } problema)
        {
            throw new ArgumentException(problema, nameof(destino));
        }

        var linea = new StringBuilder("docker compose -p ")
            .Append(ShellPosix.EntreComillas(destino.Proyecto));

        if (destino.Directorio is { } directorio)
        {
            linea.Append(" --project-directory ").Append(ShellPosix.EntreComillas(directorio));
        }

        foreach (var archivo in destino.Archivos)
        {
            linea.Append(" -f ").Append(ShellPosix.EntreComillas(archivo));
        }

        var compose = linea.ToString();

        // Las rutas a comprobar van entrecomilladas una por una, igual que en compose.
        var rutas = string.Join(
            ' ',
            (destino.Directorio is null ? destino.Archivos : destino.Archivos.Prepend(destino.Directorio))
            .Select(ShellPosix.EntreComillas));

        // Si la ruta no existe se sube hasta el primer antecesor que sí: si ese no deja entrar, el
        // archivo puede estar y no se ve. Se dice «permission denied» para que el ejecutor
        // reintente con sudo en vez de informar un archivo borrado que no lo está.
        var guion = new StringBuilder()
            .Append("for f in ").Append(rutas).Append("; do\n")
            .Append("  if [ ! -e \"$f\" ]; then\n")
            .Append("    d=$(dirname \"$f\")\n")
            .Append("    while [ ! -e \"$d\" ]; do d=$(dirname \"$d\"); done\n")
            .Append("    if [ ! -x \"$d\" ]; then echo \"permission denied: $d\" >&2; exit 77; fi\n")
            .Append("    echo \"").Append(MarcaSinArchivo).Append("$f\"\n")
            .Append("    exit ").Append(SalidaSinArchivo).Append('\n')
            .Append("  fi\n")
            .Append("done\n");

        // 2>&1 en cada paso: compose escribe el progreso por la salida de error y así llega
        // intercalado con el resto en el orden en que pasó.
        string[] pasos = accion switch
        {
            AccionDeCompose.Pull => [Paso(compose, "pull")],
            AccionDeCompose.Up => [Paso(compose, "up -d")],
            _ => [Paso(compose, "pull"), "echo", Paso(compose, "up -d")],
        };

        guion.Append(string.Join(" &&\n", pasos)).Append('\n');

        return guion.ToString();
    }

    private static string Paso(string compose, string verbo) =>
        $"echo '$ docker compose {verbo}' && {compose} {verbo} 2>&1";

    /// <summary>Traduce lo que devolvió el servidor en lo que se le muestra al usuario.</summary>
    public static ResultadoDeCompose Interpretar(bool ok, string salida, string error)
    {
        var texto = Juntar(salida, error);

        var faltante = salida
            .ReplaceLineEndings("\n")
            .Split('\n')
            .Select(l => l.Trim())
            .FirstOrDefault(l => l.StartsWith(MarcaSinArchivo, StringComparison.Ordinal));

        if (!ok && faltante is not null)
        {
            var ruta = faltante[MarcaSinArchivo.Length..];

            return new ResultadoDeCompose(
                DesenlaceDeCompose.NoSeEjecuto,
                $"«{ruta}» ya no existe en el servidor: el proyecto se levantó con ese archivo o "
                + "directorio y lo movieron o lo borraron. No se ejecutó nada.");
        }

        if (ok)
        {
            return new ResultadoDeCompose(
                DesenlaceDeCompose.Listo,
                texto.Length == 0 ? "Compose terminó sin decir nada." : texto);
        }

        return new ResultadoDeCompose(
            DesenlaceDeCompose.Fallo,
            texto.Length == 0 ? "Compose terminó con error y no dijo por qué." : texto);
    }

    private static string Juntar(string salida, string error)
    {
        var s = (salida ?? string.Empty).ReplaceLineEndings("\n").TrimEnd();
        var e = (error ?? string.Empty).ReplaceLineEndings("\n").Trim();

        if (e.Length == 0)
        {
            return s.Trim('\n');
        }

        return s.Length == 0 ? e : $"{s.Trim('\n')}\n\n{e}";
    }
}
