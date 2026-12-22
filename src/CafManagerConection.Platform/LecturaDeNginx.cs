using System.Text.RegularExpressions;

namespace CafManagerConection.Platform;

/// <summary>De qué nginx se lee la configuración: el del host o el de un contenedor.</summary>
/// <param name="Contenedor">El nombre del contenedor; null si es el nginx del host.</param>
/// <param name="Estado">El estado que informó la detección para ese nginx.</param>
public sealed record OrigenDeNginx(string? Contenedor, ServiceState Estado)
{
    /// <summary>Si es el nginx del host.</summary>
    public bool EsHost => Contenedor is null;

    /// <summary>Cómo se nombra la fuente en el panel: <c>host</c> o <c>contenedor nombre</c>.</summary>
    public string Rotulo => Contenedor is null ? "host" : $"contenedor {Contenedor}";

    /// <summary>El origen del nginx instalado en el host.</summary>
    /// <param name="estado">El estado que informó la detección.</param>
    /// <returns>El origen del host.</returns>
    public static OrigenDeNginx DelHost(ServiceState estado) => new(null, estado);

    /// <summary>El origen del nginx de un contenedor que corre.</summary>
    /// <param name="contenedor">El nombre del contenedor.</param>
    /// <returns>El origen de ese contenedor, disponible.</returns>
    public static OrigenDeNginx DeContenedor(string contenedor) => new(contenedor, ServiceState.Available);
}

/// <summary>De dónde salieron los datos de una lectura de nginx.</summary>
public enum FuenteDeLecturaDeNginx
{
    /// <summary>De la salida de <c>nginx -T</c>.</summary>
    NginxT,

    /// <summary>De los archivos de configuración leídos uno por uno, porque <c>nginx -T</c> no rindió sitios.</summary>
    Archivos,
}

/// <summary>Una línea de diagnóstico que nginx imprime al probar la configuración.</summary>
/// <param name="Nivel"><c>emerg</c>, <c>alert</c>, <c>warn</c> o <c>test failed</c>, como lo escribe nginx.</param>
/// <param name="Mensaje">El mensaje sin el archivo y la línea.</param>
/// <param name="Archivo">El archivo que nginx señala; null si no lo dice.</param>
/// <param name="Linea">La línea dentro del archivo; null si no la dice.</param>
public sealed record DiagnosticoDeNginx(string Nivel, string Mensaje, string? Archivo, int? Linea)
{
    /// <summary>Si impide que nginx cargue la configuración: todo menos las advertencias.</summary>
    public bool EsFalla => Nivel != "warn";

    /// <summary>La línea como se muestra: el nivel, el mensaje y dónde ocurrió.</summary>
    public string Texto
    {
        get
        {
            var lugar = Archivo is null ? string.Empty : Linea is null ? $" · {Archivo}" : $" · {Archivo}:{Linea}";

            return Nivel == "test failed"
                ? $"la configuración no pasa nginx -t{lugar}"
                : $"[{Nivel}] {Mensaje}{lugar}";
        }
    }
}

/// <summary>Extrae de la salida de <c>nginx -T</c> los diagnósticos que el panel debe mostrar.</summary>
public static class DiagnosticosDeNginx
{
    private static readonly Regex Linea = new(
        @"^\s*nginx: \[(?<nivel>emerg|alert|warn)\] (?<mensaje>.*?)(?: in (?<archivo>\S+?):(?<linea>\d+))?\s*$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex PruebaFallida = new(
        @"^\s*nginx: configuration file (?<archivo>\S+) test failed\s*$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>Lee las líneas <c>nginx: [emerg]</c>, <c>[alert]</c>, <c>[warn]</c> y <c>test failed</c> de la salida.</summary>
    /// <param name="salida">La salida de <c>nginx -T 2&gt;&amp;1</c>; null o vacía no da diagnósticos.</param>
    /// <returns>Los diagnósticos en el orden de la salida, sin repetir una línea idéntica.</returns>
    public static IReadOnlyList<DiagnosticoDeNginx> Extraer(string? salida)
    {
        var diagnosticos = new List<DiagnosticoDeNginx>();

        foreach (var linea in (salida ?? string.Empty).ReplaceLineEndings("\n").Split('\n'))
        {
            var diagnostico = Leer(linea);

            if (diagnostico is not null && !diagnosticos.Contains(diagnostico))
            {
                diagnosticos.Add(diagnostico);
            }
        }

        return diagnosticos;
    }

    /// <summary>Lee una línea de la salida como diagnóstico.</summary>
    /// <param name="linea">La línea.</param>
    /// <returns>El diagnóstico, o null si la línea no es de ninguno de los cuatro tipos.</returns>
    private static DiagnosticoDeNginx? Leer(string linea)
    {
        if (Linea.Match(linea) is { Success: true } coincidencia)
        {
            return new DiagnosticoDeNginx(
                coincidencia.Groups["nivel"].Value,
                coincidencia.Groups["mensaje"].Value,
                coincidencia.Groups["archivo"].Success ? coincidencia.Groups["archivo"].Value : null,
                coincidencia.Groups["linea"].Success ? int.Parse(coincidencia.Groups["linea"].Value) : null);
        }

        return PruebaFallida.Match(linea) is { Success: true } fallida
            ? new DiagnosticoDeNginx(
                "test failed",
                $"configuration file {fallida.Groups["archivo"].Value} test failed",
                fallida.Groups["archivo"].Value,
                null)
            : null;
    }
}

/// <summary>Lo que se lee de un nginx, de dónde salió y qué dijo nginx al probar su configuración.</summary>
/// <param name="Configuracion">Los sitios y las tablas de nivel http.</param>
/// <param name="Diagnosticos">Las líneas de diagnóstico de <c>nginx -T</c>; vacío si no hubo.</param>
/// <param name="Fuente">Si salió de <c>nginx -T</c> o de los archivos.</param>
/// <param name="ArchivosLeidos">Cuántos archivos se leyeron cuando la fuente son los archivos; 0 si no.</param>
/// <param name="Origen">El nginx del que se leyó.</param>
public sealed record LecturaDeNginx(
    ConfiguracionDeNginx Configuracion,
    IReadOnlyList<DiagnosticoDeNginx> Diagnosticos,
    FuenteDeLecturaDeNginx Fuente,
    int ArchivosLeidos,
    OrigenDeNginx Origen)
{
    /// <summary>Los server web leídos.</summary>
    public IReadOnlyList<NginxSite> Sitios => Configuracion.Sitios;

    /// <summary>Si los datos salieron de los archivos y no de <c>nginx -T</c>.</summary>
    public bool Aproximada => Fuente == FuenteDeLecturaDeNginx.Archivos;
}

/// <summary>Elige de la lista de contenedores los que corren nginx.</summary>
public static class ContenedoresDeNginx
{
    /// <summary>Los orígenes de nginx que corren dentro de contenedores.</summary>
    /// <param name="contenedores">Los contenedores leídos de Docker.</param>
    /// <returns>Un origen por contenedor corriendo con una imagen de nginx y un nombre válido para <c>docker exec</c>; el puerto publicado no cuenta.</returns>
    public static IReadOnlyList<OrigenDeNginx> Origenes(IReadOnlyList<ContainerInfo> contenedores) =>
        contenedores
            .Where(c => c.IsRunning && ControlDeDocker.EsNombreValido(c.Name) && EsImagenDeNginx(c.Image))
            .Select(c => OrigenDeNginx.DeContenedor(c.Name))
            .ToList();

    /// <summary>Si el nombre de una imagen es el de una de nginx.</summary>
    /// <param name="imagen">La imagen como la informa Docker, con registro y etiqueta opcionales, por ejemplo <c>nginx:alpine</c>.</param>
    /// <returns>Verdadero si el nombre de la imagen, sin registro ni etiqueta, lo reconoce <see cref="AplicacionesConocidas"/> como nginx.</returns>
    public static bool EsImagenDeNginx(string? imagen)
    {
        if (string.IsNullOrWhiteSpace(imagen))
        {
            return false;
        }

        var nombre = imagen[(imagen.LastIndexOf('/') + 1)..];
        var corte = nombre.IndexOfAny([':', '@']);

        return AplicacionesConocidas.Reconocer(corte < 0 ? nombre : nombre[..corte])?.Nombre == "nginx";
    }
}

/// <summary>Arma el aviso único que el panel de nginx muestra sobre la tabla.</summary>
public static class AvisosDeNginx
{
    private const int MaximoDeDiagnosticos = 5;

    /// <summary>Reúne en un texto lo que el usuario tiene que saber antes de fiarse de la tabla.</summary>
    /// <param name="lecturas">Una entrada por nginx consultado con el resultado de su lectura.</param>
    /// <param name="conErrores">Si se incluyen las lecturas que fallaron; se apaga cuando el panel ya muestra ese error.</param>
    /// <returns>Una línea por aviso: nginx parado, la configuración que no pasa <c>nginx -t</c>, sus diagnósticos y la lectura aproximada; null si no hay nada que avisar.</returns>
    public static string? Armar(
        IReadOnlyList<(OrigenDeNginx Origen, InventoryResult<LecturaDeNginx> Resultado)> lecturas,
        bool conErrores = true)
    {
        var lineas = new List<string>();

        foreach (var (origen, resultado) in lecturas)
        {
            var prefijo = lecturas.Count > 1 || !origen.EsHost ? $"{origen.Rotulo}: " : string.Empty;

            if (origen.EsHost && origen.Estado == ServiceState.NotRunning)
            {
                lineas.Add(prefijo + ServerCapabilities.Explicar("nginx", ServiceState.NotRunning));
            }

            if (!resultado.Success)
            {
                if (conErrores && resultado.Error is { Length: > 0 } error)
                {
                    lineas.Add(prefijo + error);
                }

                continue;
            }

            lineas.AddRange(AvisosDeLaLectura(resultado.Value!).Select(l => prefijo + l));
        }

        return lineas.Count == 0 ? null : string.Join(Environment.NewLine, lineas);
    }

    /// <summary>Los avisos que salen de una lectura lograda.</summary>
    /// <param name="lectura">La lectura.</param>
    /// <returns>Las líneas, en el orden en que se muestran.</returns>
    private static IEnumerable<string> AvisosDeLaLectura(LecturaDeNginx lectura)
    {
        if (lectura.Diagnosticos.Any(d => d.EsFalla))
        {
            yield return "La configuración no pasa nginx -t.";
        }

        foreach (var diagnostico in lectura.Diagnosticos.Where(d => d.Nivel != "test failed").Take(MaximoDeDiagnosticos))
        {
            yield return diagnostico.Texto;
        }

        var restantes = lectura.Diagnosticos.Count(d => d.Nivel != "test failed") - MaximoDeDiagnosticos;

        if (restantes > 0)
        {
            yield return $"… y {restantes} diagnóstico(s) más de nginx.";
        }

        if (lectura.Aproximada)
        {
            yield return $"lectura aproximada: nginx -T no se pudo ejecutar · {lectura.ArchivosLeidos} archivo(s) leído(s)";
        }
    }
}
