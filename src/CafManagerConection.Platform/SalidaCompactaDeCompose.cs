using System.Globalization;
using System.Text.RegularExpressions;

namespace CafManagerConection.Platform;

/// <summary>Cómo se pinta una línea de la salida compactada de compose.</summary>
public enum TonoDeCompose
{
    /// <summary>Texto sin estado: el color del texto.</summary>
    Normal,

    /// <summary>Algo que todavía avanza, como una descarga.</summary>
    EnCurso,

    /// <summary>Algo que terminó bien.</summary>
    Listo,

    /// <summary>Algo que no hizo falta hacer.</summary>
    Tenue,

    /// <summary>Un aviso o algo que se interrumpió.</summary>
    Advertencia,

    /// <summary>Un error.</summary>
    Error,
}

/// <summary>Una línea de la salida compactada de compose, con su tono.</summary>
/// <param name="Texto">El texto, sin salto final.</param>
/// <param name="Tono">Cómo se pinta.</param>
public readonly record struct LineaDeCompose(string Texto, TonoDeCompose Tono);

/// <summary>La salida de docker compose sin terminal, con una sola línea por servicio, contenedor o capa que se actualiza en su lugar.</summary>
public sealed partial class SalidaCompactaDeCompose
{
    private const string YaEstaba = "Already exists";

    private static readonly HashSet<string> EstadosEnCurso = new(StringComparer.Ordinal)
    {
        "Pulling fs layer", "Verifying Checksum", "Download complete", "Downloading", "Extracting",
        "Waiting", "Pulling", "Creating", "Recreate", "Starting", "Stopping", "Removing",
        "Restarting", "Building",
    };

    private static readonly HashSet<string> EstadosListos = new(StringComparer.Ordinal)
    {
        "Pull complete", "Pulled", "Created", "Recreated", "Started", "Running", "Healthy",
        "Stopped", "Removed", "Restarted", "Built",
    };

    private readonly List<Entrada> _entradas = [];
    private readonly Dictionary<string, Entrada> _porClave = new(StringComparer.Ordinal);
    private readonly HashSet<string> _capasQueYaEstaban = new(StringComparer.Ordinal);
    private Entrada? _contadorDeCapas;

    /// <summary>Suma una línea tal como la imprimió compose.</summary>
    /// <param name="linea">La línea, con o sin el retorno de carro final.</param>
    public void Agregar(string linea)
    {
        var limpia = (linea ?? string.Empty).TrimEnd();

        if (LineaDeEstado().Match(limpia.TrimStart()) is not { Success: true } m)
        {
            _entradas.Add(new Entrada(null, limpia, TonoDeTexto(limpia)));
            return;
        }

        var clave = m.Groups["clave"].Value;
        var estado = m.Groups["estado"].Value;

        if (estado == YaEstaba && CapaDeImagen().IsMatch(clave))
        {
            ContarCapaQueYaEstaba(clave);
            return;
        }

        var texto = estado + Detalle(estado, m.Groups["resto"].Value);

        if (_porClave.TryGetValue(clave, out var entrada))
        {
            entrada.Texto = texto;
            entrada.Tono = TonoDeEstado(estado);
            return;
        }

        entrada = new Entrada(clave, texto, TonoDeEstado(estado));
        _porClave[clave] = entrada;
        _entradas.Add(entrada);
    }

    /// <summary>Lo que se muestra hasta ahora, en el orden en que apareció cada cosa por primera vez, con las claves encolumnadas.</summary>
    /// <returns>Una línea por servicio, contenedor o capa, una por cada línea que no es de estado y una que cuenta las capas que ya estaban.</returns>
    public IReadOnlyList<LineaDeCompose> Lineas()
    {
        var ancho = _porClave.Count == 0 ? 0 : _porClave.Keys.Max(c => c.Length);
        var margen = ancho == 0 ? string.Empty : new string(' ', ancho + 2);

        return _entradas
            .Select(e => new LineaDeCompose(
                e.Clave is { } clave ? $"{clave.PadRight(ancho)}  {e.Texto}"
                : ReferenceEquals(e, _contadorDeCapas) ? margen + e.Texto
                : e.Texto,
                e.Tono))
            .ToList();
    }

    /// <summary>Suma la capa al contador de las que ya estaban en el servidor, que ocupa el lugar de la primera.</summary>
    /// <param name="capa">El identificador corto de la capa.</param>
    private void ContarCapaQueYaEstaba(string capa)
    {
        _capasQueYaEstaban.Add(capa);

        if (_contadorDeCapas is null)
        {
            _contadorDeCapas = new Entrada(null, string.Empty, TonoDeCompose.Tenue);
            _entradas.Add(_contadorDeCapas);
        }

        var n = _capasQueYaEstaban.Count;
        _contadorDeCapas.Texto = n == 1 ? "1 capa ya estaba" : $"{n} capas ya estaban";
    }

    /// <summary>Lo que sigue al estado: el avance en porcentaje si trae tamaños, o el resto tal cual.</summary>
    /// <param name="estado">El estado, como «Downloading».</param>
    /// <param name="resto">Lo que compose escribió después del estado.</param>
    /// <returns>El detalle, con el espacio inicial, o vacío.</returns>
    private static string Detalle(string estado, string resto)
    {
        if (estado is "Downloading" or "Extracting"
            && Avance().Match(resto) is { Success: true } a
            && Bytes(a.Groups["hecho"].Value, a.Groups["u1"].Value) is { } hecho
            && Bytes(a.Groups["total"].Value, a.Groups["u2"].Value) is { } total
            && total > 0)
        {
            var porcentaje = (int)Math.Clamp(Math.Floor(hecho / total * 100), 0, 100);

            return $" {porcentaje,3} %  {a.Groups["hecho"].Value}{a.Groups["u1"].Value}"
                   + $"/{a.Groups["total"].Value}{a.Groups["u2"].Value}";
        }

        return resto.TrimEnd();
    }

    /// <summary>Convierte un tamaño de compose a bytes; compose usa múltiplos de 1000.</summary>
    /// <param name="valor">El número, con punto decimal.</param>
    /// <param name="unidad">B, kB, MB, GB o TB.</param>
    /// <returns>Los bytes, o null si el número no se puede leer.</returns>
    private static double? Bytes(string valor, string unidad)
    {
        if (!double.TryParse(valor, NumberStyles.Float, CultureInfo.InvariantCulture, out var n))
        {
            return null;
        }

        return n * unidad switch
        {
            "kB" => 1e3,
            "MB" => 1e6,
            "GB" => 1e9,
            "TB" => 1e12,
            _ => 1,
        };
    }

    /// <summary>El tono de una línea de estado.</summary>
    /// <param name="estado">El estado, como «Pulled».</param>
    /// <returns>El tono que le corresponde.</returns>
    private static TonoDeCompose TonoDeEstado(string estado) => estado switch
    {
        "Error" => TonoDeCompose.Error,
        "Warning" or "Interrupted" => TonoDeCompose.Advertencia,
        "Skipped" or YaEstaba => TonoDeCompose.Tenue,
        _ when EstadosListos.Contains(estado) => TonoDeCompose.Listo,
        _ when EstadosEnCurso.Contains(estado) => TonoDeCompose.EnCurso,
        _ => TonoDeCompose.Normal,
    };

    /// <summary>El tono de una línea que no es de estado, según las marcas de error y advertencia que traiga.</summary>
    /// <param name="linea">La línea.</param>
    /// <returns>El tono que le corresponde.</returns>
    private static TonoDeCompose TonoDeTexto(string linea) => NivelDeLinea.De(linea) switch
    {
        GravedadDeLinea.Error => TonoDeCompose.Error,
        GravedadDeLinea.Advertencia => TonoDeCompose.Advertencia,
        _ => TonoDeCompose.Normal,
    };

    [GeneratedRegex(
        @"^(?<clave>(?:(?:Container|Network|Volume|Image)\s+)?[A-Za-z0-9][\w.:/-]*)\s+"
        + "(?<estado>Pulling fs layer|Verifying Checksum|Download complete|Pull complete|Already exists"
        + "|Downloading|Extracting|Waiting|Pulling|Pulled|Skipped|Interrupted|Error|Warning"
        + "|Creating|Created|Recreated|Recreate|Starting|Started|Running|Healthy|Stopping|Stopped"
        + "|Removing|Removed|Restarting|Restarted|Building|Built)"
        + @"(?<resto>\s.*)?$")]
    private static partial Regex LineaDeEstado();

    [GeneratedRegex("^[0-9a-f]{12}$")]
    private static partial Regex CapaDeImagen();

    [GeneratedRegex(@"(?<hecho>\d+(?:\.\d+)?)\s*(?<u1>[kMGT]?B)/(?<total>\d+(?:\.\d+)?)\s*(?<u2>[kMGT]?B)")]
    private static partial Regex Avance();

    /// <summary>Una línea de la vista: de estado si tiene clave, o tal cual llegó si no.</summary>
    /// <param name="clave">El servicio, contenedor o capa; null para el texto suelto y el contador.</param>
    /// <param name="texto">El estado con su detalle, o la línea entera.</param>
    /// <param name="tono">Cómo se pinta.</param>
    private sealed class Entrada(string? clave, string texto, TonoDeCompose tono)
    {
        public string? Clave { get; } = clave;

        public string Texto { get; set; } = texto;

        public TonoDeCompose Tono { get; set; } = tono;
    }
}
