using System.Text.RegularExpressions;

namespace CafManagerConection.Terminal;

/// <summary>Reconoce en el texto de una línea las direcciones web que se pueden abrir en el navegador.</summary>
internal static partial class DetectorDeEnlaces
{
    private const string PuntuacionFinal = ".,;:!?";

    [GeneratedRegex(@"(?<![\w/])https?://[\x21-\x7E-[<>""'`]]+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Candidato();

    /// <summary>El enlace que pasa por una posición del texto.</summary>
    /// <param name="texto">El texto de una línea.</param>
    /// <param name="indice">La posición, en caracteres desde el principio del texto.</param>
    /// <returns>Dónde empieza el enlace y cuántos caracteres tiene, o null si la posición no cae en uno.</returns>
    internal static (int Inicio, int Largo)? EnlaceEn(string texto, int indice)
    {
        foreach (Match candidato in Candidato().Matches(texto))
        {
            if (indice < candidato.Index)
            {
                break;
            }

            var largo = LargoSinCola(candidato.Value);

            if (indice < candidato.Index + largo && EsWeb(candidato.Value[..largo]))
            {
                return (candidato.Index, largo);
            }
        }

        return null;
    }

    /// <summary>Si el texto es una dirección http o https completa, con servidor.</summary>
    /// <param name="direccion">El texto a revisar.</param>
    /// <returns>True si se puede abrir en el navegador.</returns>
    internal static bool EsWeb(string direccion) =>
        Uri.TryCreate(direccion, UriKind.Absolute, out var uri)
        && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
        && uri.Host.Length > 0;

    /// <summary>El largo del candidato sin la puntuación de la oración ni los cierres que no abrió.</summary>
    /// <param name="candidato">Lo que reconoció la expresión.</param>
    /// <returns>Cuántos caracteres del principio son la dirección.</returns>
    private static int LargoSinCola(string candidato)
    {
        var largo = candidato.Length;

        while (largo > 0
               && (PuntuacionFinal.Contains(candidato[largo - 1])
                   || CierraSinAbrir(candidato.AsSpan(0, largo))))
        {
            largo--;
        }

        return largo;
    }

    /// <summary>Si el texto termina en un paréntesis, corchete o llave que cierra más de lo que abrió.</summary>
    /// <param name="texto">El candidato recortado hasta ahora.</param>
    /// <returns>True si el último carácter sobra.</returns>
    private static bool CierraSinAbrir(ReadOnlySpan<char> texto)
    {
        var cierre = texto[^1];
        var apertura = cierre switch
        {
            ')' => '(',
            ']' => '[',
            '}' => '{',
            _ => '\0',
        };

        return apertura != '\0' && texto.Count(apertura) < texto.Count(cierre);
    }
}
