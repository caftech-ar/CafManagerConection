namespace CafManagerConection.Domain.Settings;

/// <summary>Compara por componentes numéricos y no como texto: <c>0.0.10</c> es posterior a <c>0.0.9</c>.</summary>
public sealed class VersionDeAplicacion : IComparable<VersionDeAplicacion>, IEquatable<VersionDeAplicacion>
{
    private readonly IReadOnlyList<int> _componentes;

    private VersionDeAplicacion(IReadOnlyList<int> componentes, string? prerelease)
    {
        _componentes = componentes;
        Prerelease = prerelease;
    }

    public IReadOnlyList<int> Componentes => _componentes;

    public string? Prerelease { get; }

    /// <summary>Interpreta un número de versión, con «v» inicial opcional y sin el sufijo de compilación que sigue a «+».</summary>
    /// <param name="texto">El texto a interpretar.</param>
    /// <param name="version">La versión interpretada, o <c>null</c> si el texto no lo es.</param>
    /// <returns><c>true</c> si el texto es una versión válida.</returns>
    public static bool TryParse(string? texto, out VersionDeAplicacion? version)
    {
        version = null;

        if (string.IsNullOrWhiteSpace(texto))
        {
            return false;
        }

        var limpio = texto.Trim();

        if (limpio.StartsWith('v') || limpio.StartsWith('V'))
        {
            limpio = limpio[1..];
        }

        var inicioDeCompilacion = limpio.IndexOf('+');

        if (inicioDeCompilacion >= 0)
        {
            limpio = limpio[..inicioDeCompilacion];
        }

        var indiceGuion = limpio.IndexOf('-');
        string nucleo;
        string? prerelease;

        if (indiceGuion < 0)
        {
            nucleo = limpio;
            prerelease = null;
        }
        else
        {
            nucleo = limpio[..indiceGuion];
            prerelease = limpio[(indiceGuion + 1)..];

            if (prerelease.Length == 0)
            {
                return false;
            }
        }

        var partes = nucleo.Split('.');

        if (partes.Length == 0)
        {
            return false;
        }

        var componentes = new int[partes.Length];

        for (var i = 0; i < partes.Length; i++)
        {
            if (!int.TryParse(
                    partes[i],
                    System.Globalization.NumberStyles.None,
                    System.Globalization.CultureInfo.InvariantCulture,
                    out var componente))
            {
                return false;
            }

            componentes[i] = componente;
        }

        version = new VersionDeAplicacion(componentes, prerelease);
        return true;
    }

    public static VersionDeAplicacion Parse(string texto) =>
        TryParse(texto, out var version)
            ? version!
            : throw new FormatException($"'{texto}' no es un número de versión válido.");

    /// <summary>Ordena por componentes numéricos y, a igual núcleo, la versión final después de sus prerelease y los prerelease por identificadores.</summary>
    /// <param name="otra">La versión contra la que se compara; <c>null</c> es anterior a cualquiera.</param>
    /// <returns>Negativo si es anterior, cero si es igual, positivo si es posterior.</returns>
    public int CompareTo(VersionDeAplicacion? otra)
    {
        if (otra is null)
        {
            return 1;
        }

        var cantidad = Math.Max(_componentes.Count, otra._componentes.Count);

        for (var i = 0; i < cantidad; i++)
        {
            var propio = i < _componentes.Count ? _componentes[i] : 0;
            var ajeno = i < otra._componentes.Count ? otra._componentes[i] : 0;

            if (propio != ajeno)
            {
                return propio.CompareTo(ajeno);
            }
        }

        if (Prerelease is null && otra.Prerelease is null)
        {
            return 0;
        }

        if (Prerelease is null)
        {
            return 1;
        }

        if (otra.Prerelease is null)
        {
            return -1;
        }

        return CompararPrerelease(Prerelease, otra.Prerelease);
    }

    /// <summary>Compara dos sufijos de prerelease identificador por identificador, con los números de cada uno como números.</summary>
    /// <param name="a">El primer sufijo.</param>
    /// <param name="b">El segundo sufijo.</param>
    /// <returns>Negativo, cero o positivo según el orden; cero sólo si los textos son idénticos.</returns>
    private static int CompararPrerelease(string a, string b)
    {
        var propios = a.Split('.');
        var ajenos = b.Split('.');

        for (var i = 0; i < Math.Min(propios.Length, ajenos.Length); i++)
        {
            var orden = CompararIdentificador(propios[i], ajenos[i]);

            if (orden != 0)
            {
                return orden;
            }
        }

        return propios.Length != ajenos.Length
            ? propios.Length.CompareTo(ajenos.Length)
            : Math.Sign(string.CompareOrdinal(a, b));
    }

    /// <summary>Compara dos identificadores: uno solo numérico es anterior a uno con letras, y las cifras de cada tramo se leen como número.</summary>
    /// <param name="a">El primer identificador.</param>
    /// <param name="b">El segundo identificador.</param>
    /// <returns>Negativo, cero o positivo según el orden.</returns>
    private static int CompararIdentificador(string a, string b)
    {
        var aNumerico = a.All(char.IsAsciiDigit);
        var bNumerico = b.All(char.IsAsciiDigit);

        if (aNumerico != bNumerico)
        {
            return aNumerico ? -1 : 1;
        }

        int i = 0, j = 0;

        while (i < a.Length && j < b.Length)
        {
            if (char.IsAsciiDigit(a[i]) && char.IsAsciiDigit(b[j]))
            {
                var finA = FinDeLasCifras(a, i);
                var finB = FinDeLasCifras(b, j);
                var orden = CompararNumeros(a.AsSpan(i, finA - i), b.AsSpan(j, finB - j));

                if (orden != 0)
                {
                    return orden;
                }

                i = finA;
                j = finB;
                continue;
            }

            if (a[i] != b[j])
            {
                return a[i] < b[j] ? -1 : 1;
            }

            i++;
            j++;
        }

        return (a.Length - i).CompareTo(b.Length - j);
    }

    /// <summary>Busca dónde terminan las cifras que empiezan en una posición.</summary>
    /// <param name="texto">El texto.</param>
    /// <param name="desde">La posición de la primera cifra.</param>
    /// <returns>La posición siguiente a la última cifra consecutiva.</returns>
    private static int FinDeLasCifras(string texto, int desde)
    {
        var fin = desde;

        while (fin < texto.Length && char.IsAsciiDigit(texto[fin]))
        {
            fin++;
        }

        return fin;
    }

    /// <summary>Compara dos tramos de cifras como números sin límite de tamaño.</summary>
    /// <param name="a">Las cifras del primero.</param>
    /// <param name="b">Las cifras del segundo.</param>
    /// <returns>Negativo, cero o positivo según el valor numérico.</returns>
    private static int CompararNumeros(ReadOnlySpan<char> a, ReadOnlySpan<char> b)
    {
        a = a.TrimStart('0');
        b = b.TrimStart('0');

        return a.Length != b.Length
            ? a.Length.CompareTo(b.Length)
            : Math.Sign(a.SequenceCompareTo(b));
    }

    public bool Equals(VersionDeAplicacion? otra) => otra is not null && CompareTo(otra) == 0;

    public override bool Equals(object? obj) => Equals(obj as VersionDeAplicacion);

    public override int GetHashCode()
    {
        var acumulado = 0;

        for (var i = 0; i < _componentes.Count; i++)
        {
            if (_componentes[i] != 0)
            {
                acumulado = HashCode.Combine(acumulado, i, _componentes[i]);
            }
        }

        return HashCode.Combine(acumulado, Prerelease);
    }

    public override string ToString() =>
        Prerelease is null ? string.Join('.', _componentes) : $"{string.Join('.', _componentes)}-{Prerelease}";

    public static bool operator ==(VersionDeAplicacion? izquierda, VersionDeAplicacion? derecha) =>
        izquierda is null ? derecha is null : izquierda.Equals(derecha);

    public static bool operator !=(VersionDeAplicacion? izquierda, VersionDeAplicacion? derecha) =>
        !(izquierda == derecha);

    public static bool operator <(VersionDeAplicacion izquierda, VersionDeAplicacion derecha) =>
        izquierda.CompareTo(derecha) < 0;

    public static bool operator >(VersionDeAplicacion izquierda, VersionDeAplicacion derecha) =>
        izquierda.CompareTo(derecha) > 0;

    public static bool operator <=(VersionDeAplicacion izquierda, VersionDeAplicacion derecha) =>
        izquierda.CompareTo(derecha) <= 0;

    public static bool operator >=(VersionDeAplicacion izquierda, VersionDeAplicacion derecha) =>
        izquierda.CompareTo(derecha) >= 0;
}

public static class PoliticaDeActualizaciones
{
    /// <summary>Posponer silencia el aviso hasta el día siguiente y sólo para esa versión.</summary>
    public static bool CorrespondeAvisar(
        VersionDeAplicacion versionDisponible,
        VersionDeAplicacion? versionPospuesta,
        DateTimeOffset? momentoDePosposicion,
        DateTimeOffset ahora)
    {
        ArgumentNullException.ThrowIfNull(versionDisponible);

        if (versionPospuesta is null || momentoDePosposicion is null)
        {
            return true;
        }

        if (versionDisponible != versionPospuesta)
        {
            return true;
        }

        return momentoDePosposicion.Value.LocalDateTime.Date != ahora.LocalDateTime.Date;
    }
}
