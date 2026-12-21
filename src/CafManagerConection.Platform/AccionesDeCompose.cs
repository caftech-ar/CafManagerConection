using System.Collections.Concurrent;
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

    /// <summary><c>docker compose stop</c>: detiene los contenedores del stack sin borrarlos.</summary>
    Stop,

    /// <summary><c>docker compose start</c>: arranca los contenedores detenidos; no crea los que faltan.</summary>
    Start,

    /// <summary><c>docker compose restart</c>: reinicia los contenedores sin recrearlos.</summary>
    Restart,
}

public enum DesenlaceDeCompose
{
    Listo,

    /// <summary>Compose se ejecutó y terminó mal: la salida dice por qué.</summary>
    Fallo,

    /// <summary>No se llegó a ejecutar compose: faltaba el archivo, el directorio o algún dato.</summary>
    NoSeEjecuto,
}

/// <summary>Lo que devolvió una acción de compose.</summary>
/// <param name="Desenlace">Si terminó bien, mal o no llegó a ejecutarse.</param>
/// <param name="Texto">La salida combinada, o el motivo si no se ejecutó.</param>
/// <param name="Pasos">Cómo terminó cada paso, como «pull: falló · up -d: no se ejecutó»; vacío si no empezó ninguno.</param>
public sealed record ResultadoDeCompose(DesenlaceDeCompose Desenlace, string Texto, string Pasos = "")
{
    public bool Exito => Desenlace == DesenlaceDeCompose.Listo;
}

/// <summary>Con qué se identifica un proyecto compose para volver a ejecutarlo: nombre, archivos, directorio y archivos de entorno.</summary>
/// <param name="Proyecto">El nombre que va en <c>-p</c>.</param>
/// <param name="Archivos">Rutas absolutas en el servidor, en el orden en que se pasan con <c>-f</c>.</param>
/// <param name="Directorio">El <c>--project-directory</c> original, si se conoce; sin él compose usa el del primer archivo.</param>
/// <param name="ArchivosDeEntorno">Los <c>--env-file</c> con que se levantó; sin ellos compose lee el <c>.env</c> del directorio.</param>
/// <param name="Discrepancia">Por qué no se puede repetir: los contenedores del proyecto se levantaron con datos distintos.</param>
public sealed record DestinoDeCompose(
    string Proyecto,
    IReadOnlyList<string> Archivos,
    string? Directorio,
    IReadOnlyList<string>? ArchivosDeEntorno = null,
    string? Discrepancia = null)
{
    /// <summary>Arma el destino con lo que se sabe del proyecto: los archivos de <c>docker compose ls</c> y, si faltan, los de las etiquetas de sus contenedores.</summary>
    /// <param name="proyecto">El nombre del proyecto compose.</param>
    /// <param name="proyectos">Lo que informó <c>docker compose ls</c>.</param>
    /// <param name="contenedores">Contenedores con sus etiquetas de compose; los de otros proyectos se ignoran.</param>
    /// <returns>El destino, con <see cref="Discrepancia"/> si los contenedores no coinciden.</returns>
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
            .Select(c => Limpio(c.ComposeWorkingDir))
            .FirstOrDefault(d => d is not null);

        var archivos = proyectos
            .FirstOrDefault(p => string.Equals(p.Name, proyecto, StringComparison.Ordinal))
            ?.ConfigFiles ?? [];

        if (archivos.Count == 0)
        {
            archivos = DeLasEtiquetas(propios, c => c.ComposeConfigFiles);
        }

        return new DestinoDeCompose(
            proyecto,
            Completar(archivos, directorio),
            directorio,
            Completar(DeLasEtiquetas(propios, c => c.ComposeEnvironmentFile), directorio),
            DiscrepanciaEntre(proyecto, propios));
    }

    /// <summary>Si la ruta es absoluta en el servidor.</summary>
    /// <param name="ruta">La ruta.</param>
    /// <returns>True si empieza con «/».</returns>
    internal static bool EsAbsoluta(string ruta) => ruta.StartsWith('/');

    /// <summary>Los archivos de la primera etiqueta que traiga alguno.</summary>
    /// <param name="propios">Los contenedores del proyecto.</param>
    /// <param name="etiqueta">Qué etiqueta leer de cada uno.</param>
    /// <returns>Los archivos, separados; vacío si ningún contenedor los informa.</returns>
    private static IReadOnlyList<string> DeLasEtiquetas(
        IReadOnlyList<ContainerInfo> propios, Func<ContainerInfo, string?> etiqueta) =>
        propios
            .Select(c => ComposeParser.SepararArchivos(etiqueta(c)))
            .FirstOrDefault(a => a.Count > 0) ?? [];

    /// <summary>Completa las rutas relativas con el directorio del proyecto, que es lo único contra lo que tienen sentido.</summary>
    /// <param name="rutas">Las rutas como las informa el servidor.</param>
    /// <param name="directorio">El directorio del proyecto, o null si no se conoce.</param>
    /// <returns>Las rutas; las relativas quedan como venían si no hay directorio.</returns>
    private static IReadOnlyList<string> Completar(IReadOnlyList<string> rutas, string? directorio) =>
        rutas
            .Select(a => EsAbsoluta(a) || directorio is null ? a : $"{directorio.TrimEnd('/')}/{a}")
            .ToList();

    /// <summary>Qué etiquetas difieren entre los contenedores del proyecto, con el valor de cada uno.</summary>
    /// <param name="proyecto">El nombre del proyecto, para el mensaje.</param>
    /// <param name="propios">Los contenedores del proyecto.</param>
    /// <returns>El mensaje para el usuario, o null si todos coinciden.</returns>
    private static string? DiscrepanciaEntre(string proyecto, IReadOnlyList<ContainerInfo> propios)
    {
        (string Nombre, Func<ContainerInfo, string?> Valor)[] etiquetas =
        [
            ("working_dir", c => c.ComposeWorkingDir),
            ("config_files", c => c.ComposeConfigFiles),
            ("environment_file", c => c.ComposeEnvironmentFile),
        ];

        var distintas = etiquetas
            .Where(e => propios.Select(c => Limpio(e.Valor(c))).Distinct(StringComparer.Ordinal).Count() > 1)
            .Select(e => $"{e.Nombre}: "
                         + string.Join("; ", propios.Select(c => $"{c.Name} = {Limpio(e.Valor(c)) ?? "—"}")))
            .ToList();

        return distintas.Count == 0
            ? null
            : $"Los contenedores del proyecto «{proyecto}» no se levantaron todos con los mismos "
              + "datos y no se sabe cuáles repetir. No se ejecutó nada.\n"
              + string.Join('\n', distintas);
    }

    /// <summary>El valor sin espacios alrededor.</summary>
    /// <param name="valor">El valor de una etiqueta.</param>
    /// <returns>El valor, o null si está vacío.</returns>
    private static string? Limpio(string? valor) =>
        string.IsNullOrWhiteSpace(valor) ? null : valor.Trim();
}

/// <summary>Arma e interpreta <c>docker compose pull</c> y <c>up -d</c> sobre un proyecto cualquiera del servidor.</summary>
public static class ComandosDeCompose
{
    /// <summary>Lo que imprime el guion cuando falta un archivo o directorio, seguido de la ruta.</summary>
    internal const string MarcaSinArchivo = "cmc:sin-archivo:";

    /// <summary>Código de salida del guion cuando falta un archivo: distinto de los que usa compose.</summary>
    internal const int SalidaSinArchivo = 66;

    /// <summary>Cómo se nombra la acción ante el usuario: el verbo de compose.</summary>
    /// <param name="accion">La acción.</param>
    /// <returns>Como «pull», «up -d», «pull + up -d» o «stop».</returns>
    public static string Verbo(AccionDeCompose accion) => accion switch
    {
        AccionDeCompose.PullYUp => "pull + up -d",
        _ => Verbos(accion)[0],
    };

    /// <summary>Lo que impide ejecutar compose sobre este destino, o null si se puede.</summary>
    public static string? Validar(DestinoDeCompose destino)
    {
        // El nombre de proyecto de compose es más estricto que esto; alcanza para que no sea una opción.
        if (!ControlDeDocker.EsNombreValido(destino.Proyecto))
        {
            return $"«{destino.Proyecto}» no parece un nombre de proyecto compose y no se envió nada.";
        }

        if (destino.Discrepancia is { } discrepancia)
        {
            return discrepancia;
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

        if (destino.ArchivosDeEntorno?.FirstOrDefault(a => !DestinoDeCompose.EsAbsoluta(a)) is { } entorno)
        {
            return $"El proyecto «{destino.Proyecto}» declara el archivo de entorno «{entorno}» con "
                   + "una ruta relativa y no se conoce su directorio. No se ejecutó nada.";
        }

        if (destino.Directorio is { } dir && !DestinoDeCompose.EsAbsoluta(dir))
        {
            return $"El directorio del proyecto «{destino.Proyecto}» no es una ruta absoluta "
                   + $"(«{dir}»). No se ejecutó nada.";
        }

        return null;
    }

    /// <summary>El comienzo de toda línea de compose sobre el destino, sin verbo y sin validar.</summary>
    /// <param name="destino">El proyecto con sus archivos, directorio y archivos de entorno.</param>
    /// <returns><c>docker compose -p … --project-directory … --env-file … -f …</c>, cada valor entrecomillado.</returns>
    public static string Prefijo(DestinoDeCompose destino)
    {
        var linea = new StringBuilder("docker compose -p ")
            .Append(ShellPosix.EntreComillas(destino.Proyecto));

        if (destino.Directorio is { } directorio)
        {
            linea.Append(" --project-directory ").Append(ShellPosix.EntreComillas(directorio));
        }

        foreach (var entorno in destino.ArchivosDeEntorno ?? [])
        {
            linea.Append(" --env-file ").Append(ShellPosix.EntreComillas(entorno));
        }

        foreach (var archivo in destino.Archivos)
        {
            linea.Append(" -f ").Append(ShellPosix.EntreComillas(archivo));
        }

        return linea.ToString();
    }

    /// <summary>El guion que se envía. Antes de llamar a compose comprueba que existan el directorio y cada archivo.</summary>
    /// <param name="accion">Qué pasos se ejecutan.</param>
    /// <param name="destino">El proyecto.</param>
    /// <returns>El guion, con saltos de línea Unix.</returns>
    /// <exception cref="ArgumentException">Si <see cref="Validar"/> encuentra un problema.</exception>
    public static string Armar(AccionDeCompose accion, DestinoDeCompose destino)
    {
        if (Validar(destino) is { } problema)
        {
            throw new ArgumentException(problema, nameof(destino));
        }

        var compose = Prefijo(destino);

        var rutas = string.Join(
            ' ',
            (destino.Directorio is null ? [] : new[] { destino.Directorio })
            .Concat(destino.Archivos)
            .Concat(destino.ArchivosDeEntorno ?? [])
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
        var pasos = Verbos(accion).Select(v => Paso(compose, v));

        guion.Append(string.Join(" &&\necho &&\n", pasos)).Append('\n');

        return guion.ToString();
    }

    /// <summary>Los verbos de compose que ejecuta la acción, en orden.</summary>
    /// <param name="accion">La acción.</param>
    /// <returns>Un verbo por paso, como «pull» y «up -d».</returns>
    private static string[] Verbos(AccionDeCompose accion) => accion switch
    {
        AccionDeCompose.Pull => ["pull"],
        AccionDeCompose.Up => ["up -d"],
        AccionDeCompose.PullYUp => ["pull", "up -d"],
        AccionDeCompose.Stop => ["stop"],
        AccionDeCompose.Start => ["start"],
        AccionDeCompose.Restart => ["restart"],
        _ => throw new ArgumentOutOfRangeException(nameof(accion), accion, null),
    };

    /// <summary>Cuántos pasos llegaron a empezar, según las líneas <c>$ docker compose …</c> que imprime el guion antes de cada uno.</summary>
    /// <param name="accion">La acción que se ejecutó.</param>
    /// <param name="salida">La salida del guion, entera o hasta donde llegó.</param>
    /// <returns>De 0 a la cantidad de pasos de la acción.</returns>
    internal static int PasosQueEmpezaron(AccionDeCompose accion, string salida)
    {
        var lineas = salida
            .ReplaceLineEndings("\n")
            .Split('\n')
            .Select(l => l.Trim())
            .ToHashSet(StringComparer.Ordinal);

        return Verbos(accion).TakeWhile(v => lineas.Contains(Anuncio(v))).Count();
    }

    /// <summary>Un paso del guion: anuncia el verbo y ejecuta compose con la salida de error intercalada.</summary>
    /// <param name="compose">El prefijo de compose.</param>
    /// <param name="verbo">El verbo de compose, como «pull» o «up -d».</param>
    /// <returns>La línea del paso.</returns>
    private static string Paso(string compose, string verbo) =>
        $"echo '{Anuncio(verbo)}' && {compose} {verbo} 2>&1";

    /// <summary>La línea que el guion imprime antes de cada paso.</summary>
    /// <param name="verbo">El verbo de compose, como «pull» o «up -d».</param>
    /// <returns>«$ docker compose» seguido del verbo.</returns>
    private static string Anuncio(string verbo) => $"$ docker compose {verbo}";

    /// <summary>Traduce lo que devolvió el servidor en lo que se le muestra al usuario.</summary>
    /// <param name="accion">La acción que se ejecutó, para saber qué pasos esperar.</param>
    /// <param name="ok">Si el guion terminó bien.</param>
    /// <param name="salida">La salida estándar, que trae la de compose.</param>
    /// <param name="error">La salida de error, o el motivo de un corte.</param>
    /// <returns>El desenlace con el texto y cómo terminó cada paso.</returns>
    public static ResultadoDeCompose Interpretar(
        AccionDeCompose accion, bool ok, string salida, string error)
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
                $"«{ruta}» no está en este servidor. El proyecto figura levantado con ese archivo "
                + "o directorio, pero puede que nunca haya estado acá: pasa con los stacks de "
                + "Portainer, con los levantados desde otra máquina con docker context y con las "
                + "rutas relativas a otro directorio. También puede que lo hayan movido o borrado. "
                + "No se ejecutó nada.");
        }

        var empezaron = PasosQueEmpezaron(accion, salida);
        var pasos = DescribirPasos(accion, empezaron, ok);

        if (ok)
        {
            return new ResultadoDeCompose(
                DesenlaceDeCompose.Listo,
                texto.Length == 0 ? "Compose terminó sin decir nada." : texto,
                pasos);
        }

        if (empezaron == 0)
        {
            return new ResultadoDeCompose(
                DesenlaceDeCompose.NoSeEjecuto,
                "No llegó a empezar ningún paso de compose."
                + (texto.Length == 0 ? string.Empty : $"\n\n{texto}"));
        }

        return new ResultadoDeCompose(
            DesenlaceDeCompose.Fallo,
            texto.Length == 0 ? "Compose terminó con error y no dijo por qué." : texto,
            pasos);
    }

    /// <summary>Una línea con el final de cada paso: el último que empezó es el que decide, los anteriores terminaron bien y los demás no corrieron.</summary>
    /// <param name="accion">La acción que se ejecutó.</param>
    /// <param name="empezaron">Cuántos pasos llegaron a empezar.</param>
    /// <param name="ok">Si el guion terminó bien.</param>
    /// <returns>Como «pull: listo · up -d: falló»; vacío si no empezó ninguno.</returns>
    private static string DescribirPasos(AccionDeCompose accion, int empezaron, bool ok)
    {
        if (empezaron == 0)
        {
            return string.Empty;
        }

        return string.Join(" · ", Verbos(accion).Select((verbo, i) =>
        {
            var final = i < empezaron - 1 || (i == empezaron - 1 && ok) ? "listo"
                : i == empezaron - 1 ? "falló"
                : "no se ejecutó";

            return $"{verbo}: {final}";
        }));
    }

    /// <summary>Junta la salida y la de error en un solo texto, separadas por una línea en blanco.</summary>
    /// <param name="salida">La salida estándar.</param>
    /// <param name="error">La salida de error.</param>
    /// <returns>El texto, sin líneas en blanco al principio ni al final.</returns>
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

/// <summary>Los proyectos compose con una acción en curso, por servidor: dos acciones a la vez sobre el mismo proyecto chocan.</summary>
public static class AccionesDeComposeEnCurso
{
    private static readonly ConcurrentDictionary<(string Servidor, string Proyecto), string> EnCurso = new();

    /// <summary>Marca el proyecto como ocupado, si no lo estaba.</summary>
    /// <param name="servidor">El servidor, como lo nombra la conexión.</param>
    /// <param name="proyecto">El nombre del proyecto compose.</param>
    /// <param name="verbo">Lo que se está ejecutando, para avisarle a quien intente otra.</param>
    /// <returns>Si quedó marcado; false si ya había una acción en curso.</returns>
    public static bool Tomar(string servidor, string proyecto, string verbo) =>
        EnCurso.TryAdd((servidor, proyecto), verbo);

    /// <summary>Libera el proyecto al terminar la acción.</summary>
    /// <param name="servidor">El servidor, como lo nombra la conexión.</param>
    /// <param name="proyecto">El nombre del proyecto compose.</param>
    public static void Soltar(string servidor, string proyecto) =>
        EnCurso.TryRemove((servidor, proyecto), out _);

    /// <summary>Qué se está ejecutando sobre el proyecto.</summary>
    /// <param name="servidor">El servidor, como lo nombra la conexión.</param>
    /// <param name="proyecto">El nombre del proyecto compose.</param>
    /// <returns>El verbo en curso, o null si no hay ninguno.</returns>
    public static string? Que(string servidor, string proyecto) =>
        EnCurso.TryGetValue((servidor, proyecto), out var verbo) ? verbo : null;
}
