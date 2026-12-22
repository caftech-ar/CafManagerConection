namespace CafManagerConection.Platform;

/// <summary>Qué tan grave es una línea de registro.</summary>
public enum GravedadDeLinea
{
    /// <summary>Una línea sin marca de problema.</summary>
    Normal,
    /// <summary>Una línea que avisa de algo.</summary>
    Advertencia,
    /// <summary>Una línea de error.</summary>
    Error,
}

/// <summary>Clasifica las líneas que no traen color propio; sólo marcas en inglés y de syslog.</summary>
public static class NivelDeLinea
{
    // Los bordes importan: una ruta como /var/log/error.log aparece en líneas perfectamente normales.
    private static readonly string[] Errores =
    [
        "error", "err", "fatal", "critical", "crit", "alert", "emerg", "panic", "severe",
        "exception", "failed", "failure",
    ];

    private static readonly string[] Advertencias = ["warn", "warning", "notice", "deprecated"];

    private static readonly string[] ValoresSinError = ["nil", "null", "none", "false", "0"];

    private const string FinDeValor = ",;\"')]}";

    /// <summary>Clasifica una línea de registro por las marcas de nivel que trae.</summary>
    /// <param name="linea">La línea; null o en blanco es normal.</param>
    /// <returns>Error si trae una marca de error, Advertencia si sólo trae una de advertencia, Normal si ninguna.</returns>
    public static GravedadDeLinea De(string? linea)
    {
        if (string.IsNullOrWhiteSpace(linea))
        {
            return GravedadDeLinea.Normal;
        }

        // El error gana sobre la advertencia: lo que hay que ver primero es el error.
        return Contiene(linea, Errores) ? GravedadDeLinea.Error
            : Contiene(linea, Advertencias) ? GravedadDeLinea.Advertencia
            : GravedadDeLinea.Normal;
    }

    /// <summary>Si alguna marca aparece como palabra; una ruta o un archivo como <c>/var/log/error.log</c> no cuenta.</summary>
    /// <param name="linea">La línea a revisar.</param>
    /// <param name="marcas">Las marcas que valen, sin distinguir mayúsculas.</param>
    /// <returns>True si alguna aparece con bordes de palabra y no es un valor neutro ni un parámetro de URL.</returns>
    private static bool Contiene(string linea, string[] marcas)
    {
        foreach (var marca in marcas)
        {
            var desde = 0;

            while (desde < linea.Length)
            {
                var i = linea.IndexOf(marca, desde, StringComparison.OrdinalIgnoreCase);

                if (i < 0)
                {
                    break;
                }

                var fin = i + marca.Length;

                if (BordeIzquierdo(linea, i)
                    && BordeDerecho(linea, fin)
                    && !EsParametroDeUrl(linea, i, fin)
                    && !EsValorSinError(linea, marca, fin))
                {
                    return true;
                }

                desde = i + 1;
            }
        }

        return false;
    }

    /// <summary>Si lo que hay antes de la marca la deja como palabra aparte; el guion bajo y la barra son de la palabra, el punto y el guion sólo si siguen pegados a una letra o dígito.</summary>
    /// <param name="linea">La línea.</param>
    /// <param name="i">Dónde empieza la marca.</param>
    /// <returns>True si el borde izquierdo vale; el cambio de minúscula a mayúscula también (DeprecationWarning, System.Exception).</returns>
    private static bool BordeIzquierdo(string linea, int i)
    {
        if (i == 0)
        {
            return true;
        }

        var anterior = linea[i - 1];

        if (char.IsLetterOrDigit(anterior))
        {
            return !char.IsUpper(anterior) && char.IsUpper(linea[i]);
        }

        return anterior switch
        {
            '_' or '/' => false,
            '.' => !EsPalabra(linea, i - 2) || char.IsUpper(linea[i]),
            '-' => !EsPalabra(linea, i - 2),
            _ => true,
        };
    }

    /// <summary>Si lo que hay después de la marca la deja como palabra aparte; el guion bajo es de la palabra, la barra, el punto y el guion sólo si siguen pegados a una letra o dígito.</summary>
    /// <param name="linea">La línea.</param>
    /// <param name="fin">Dónde termina la marca, exclusive.</param>
    /// <returns>True si el borde derecho vale; un cambio a mayúscula también (errorCode).</returns>
    private static bool BordeDerecho(string linea, int fin)
    {
        if (fin >= linea.Length)
        {
            return true;
        }

        var siguiente = linea[fin];

        if (char.IsLetterOrDigit(siguiente))
        {
            return char.IsUpper(siguiente);
        }

        return siguiente switch
        {
            '_' => false,
            '.' or '/' or '-' => !EsPalabra(linea, fin + 1),
            _ => true,
        };
    }

    /// <summary>Si en esa posición hay una letra o un dígito.</summary>
    /// <param name="linea">La línea.</param>
    /// <param name="indice">La posición; fuera de la línea no hay nada.</param>
    /// <returns>True si el carácter es letra o dígito.</returns>
    private static bool EsPalabra(string linea, int indice) =>
        indice >= 0 && indice < linea.Length && char.IsLetterOrDigit(linea[indice]);

    /// <summary>Si la marca es el nombre de un parámetro de una URL, como en <c>/login?error=invalid</c>.</summary>
    /// <param name="linea">La línea.</param>
    /// <param name="inicio">Dónde empieza la marca.</param>
    /// <param name="fin">Dónde termina la marca, exclusive.</param>
    /// <returns>True si va después de «?» o «&amp;» y antes de «=».</returns>
    private static bool EsParametroDeUrl(string linea, int inicio, int fin) =>
        inicio > 0
        && (linea[inicio - 1] is '?' or '&')
        && fin < linea.Length
        && linea[fin] == '=';

    /// <summary>Si es <c>error=</c> o <c>err=</c> con un valor que dice que no hubo error, como <c>error=nil</c>.</summary>
    /// <param name="linea">La línea.</param>
    /// <param name="marca">La marca encontrada.</param>
    /// <param name="fin">Dónde termina la marca, exclusive.</param>
    /// <returns>True si el valor es nil, null, none, false o 0, con o sin comillas.</returns>
    private static bool EsValorSinError(string linea, string marca, int fin)
    {
        if (marca is not ("error" or "err") || fin >= linea.Length || linea[fin] != '=')
        {
            return false;
        }

        var desde = fin + 1;

        if (desde < linea.Length && (linea[desde] is '"' or '\''))
        {
            desde++;
        }

        var hasta = desde;

        while (hasta < linea.Length && !char.IsWhiteSpace(linea[hasta]) && !FinDeValor.Contains(linea[hasta]))
        {
            hasta++;
        }

        var valor = linea.AsSpan(desde, hasta - desde);

        foreach (var sinError in ValoresSinError)
        {
            if (valor.Equals(sinError, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}
