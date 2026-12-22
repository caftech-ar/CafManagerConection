namespace CafManagerConection.Platform;

/// <summary>La clase de un tramo de un archivo de nginx, para darle color.</summary>
public enum TipoDeTramo
{
    /// <summary>Texto sin significado especial.</summary>
    Normal,

    /// <summary>Una directiva.</summary>
    Directiva,

    /// <summary>Un bloque, como <c>server</c> o <c>location</c>.</summary>
    Bloque,

    /// <summary>Una cadena entre comillas.</summary>
    Cadena,

    /// <summary>Un número.</summary>
    Numero,

    /// <summary>Una variable, como <c>$host</c>.</summary>
    Variable,

    /// <summary>Un comentario.</summary>
    Comentario,

    /// <summary>Una llave, un punto y coma u otro signo de puntuación.</summary>
    Puntuacion,
}

/// <summary>Un tramo de un archivo de nginx con su clase.</summary>
/// <param name="Desde">La posición donde empieza.</param>
/// <param name="Largo">La cantidad de caracteres.</param>
/// <param name="Tipo">La clase del tramo.</param>
public readonly record struct TramoResaltado(int Desde, int Largo, TipoDeTramo Tipo);

/// <summary>Parte un archivo de nginx en tramos para colorearlo.</summary>
// Los tramos cubren el texto completo, en orden y sin superponerse: concatenarlos devuelve el archivo tal cual.
public static class ResaltadorDeNginx
{
    private static readonly HashSet<string> Bloques = new(StringComparer.Ordinal)
    {
        "http", "server", "location", "upstream", "events", "mail", "stream", "map", "if",
        "types", "limit_except", "geo", "split_clients",
    };

    /// <summary>Parte un archivo de nginx en tramos contiguos que cubren el texto completo.</summary>
    /// <param name="texto">El archivo de configuración; null o vacío no da tramos.</param>
    /// <returns>Los tramos en orden, sin superponerse y sin largo cero.</returns>
    public static IReadOnlyList<TramoResaltado> Analizar(string? texto)
    {
        if (string.IsNullOrEmpty(texto))
        {
            return [];
        }

        var tramos = new List<TramoResaltado>();

        // La primera palabra de la sentencia decide: proxy_pass al principio es directiva, después de otra palabra es un valor.
        var esPrimera = true;
        var i = 0;

        while (i < texto.Length)
        {
            var c = texto[i];

            if (c == '#')
            {
                var fin = texto.IndexOf('\n', i);
                var largo = (fin < 0 ? texto.Length : fin) - i;
                tramos.Add(new TramoResaltado(i, largo, TipoDeTramo.Comentario));
                i += largo;
                continue;
            }

            if (c is '"' or '\'')
            {
                var largo = LargoDeCadena(texto, i, c);
                tramos.Add(new TramoResaltado(i, largo, TipoDeTramo.Cadena));
                i += largo;
                esPrimera = false;
                continue;
            }

            if (c is '{' or '}' or ';')
            {
                tramos.Add(new TramoResaltado(i, 1, TipoDeTramo.Puntuacion));
                i++;

                esPrimera = true;
                continue;
            }

            if (c == '$')
            {
                var largo = LargoDeVariable(texto, i);

                tramos.Add(new TramoResaltado(i, largo, TipoDeTramo.Variable));
                i += largo;
                esPrimera = false;
                continue;
            }

            if (char.IsWhiteSpace(c))
            {
                var largo = 1;
                while (i + largo < texto.Length && char.IsWhiteSpace(texto[i + largo]))
                {
                    largo++;
                }

                tramos.Add(new TramoResaltado(i, largo, TipoDeTramo.Normal));
                i += largo;
                continue;
            }

            var fin2 = i;
            while (fin2 < texto.Length
                   && !char.IsWhiteSpace(texto[fin2])
                   && texto[fin2] is not ('{' or '}' or ';'))
            {
                fin2 += texto[fin2] == '$' ? LargoDeVariable(texto, fin2) : 1;
            }

            var palabra = texto[i..fin2];
            var tipo = Clasificar(palabra, esPrimera);

            tramos.Add(new TramoResaltado(i, palabra.Length, tipo));
            i = fin2;
            esPrimera = false;
        }

        return tramos;
    }

    /// <summary>Vuelve a armar el texto a partir de sus tramos.</summary>
    /// <param name="texto">El texto original.</param>
    /// <param name="tramos">Los tramos que lo cubren, en orden.</param>
    /// <returns>El texto concatenando los tramos; igual al original si lo cubren completo.</returns>
    public static string Reconstruir(string texto, IReadOnlyList<TramoResaltado> tramos)
    {
        var sb = new System.Text.StringBuilder(texto.Length);

        foreach (var t in tramos)
        {
            sb.Append(texto.AsSpan(t.Desde, t.Largo));
        }

        return sb.ToString();
    }

    private static TipoDeTramo Clasificar(string palabra, bool esPrimera)
    {
        if (esPrimera)
        {
            return Bloques.Contains(palabra) ? TipoDeTramo.Bloque : TipoDeTramo.Directiva;
        }

        return EsNumero(palabra) ? TipoDeTramo.Numero : TipoDeTramo.Normal;
    }

    private static bool EsNumero(string palabra)
    {
        if (palabra.Length == 0 || !char.IsAsciiDigit(palabra[0]))
        {
            return false;
        }

        var i = 0;
        while (i < palabra.Length && char.IsAsciiDigit(palabra[i]))
        {
            i++;
        }

        return i == palabra.Length
               || (i == palabra.Length - 1 && char.IsAsciiLetter(palabra[i]));
    }

    private static bool EsDeNombre(char c) => char.IsAsciiLetterOrDigit(c) || c == '_';

    /// <summary>Cuántos caracteres ocupa la variable que empieza en un <c>$</c>, con o sin llaves.</summary>
    /// <param name="texto">El archivo completo.</param>
    /// <param name="desde">La posición del <c>$</c>.</param>
    /// <returns>El largo de <c>${nombre}</c> si cierra en la misma palabra; si no, el de <c>$nombre</c>.</returns>
    private static int LargoDeVariable(string texto, int desde)
    {
        if (desde + 1 < texto.Length && texto[desde + 1] == '{')
        {
            var cierre = desde + 2;
            while (cierre < texto.Length && EsDeNombre(texto[cierre]))
            {
                cierre++;
            }

            if (cierre > desde + 2 && cierre < texto.Length && texto[cierre] == '}')
            {
                return cierre - desde + 1;
            }
        }

        var largo = 1;
        while (desde + largo < texto.Length && EsDeNombre(texto[desde + largo]))
        {
            largo++;
        }

        return largo;
    }

    private static int LargoDeCadena(string texto, int desde, char comilla)
    {
        var i = desde + 1;

        while (i < texto.Length && texto[i] != comilla && texto[i] != '\n')
        {
            if (texto[i] == '\\' && i + 1 < texto.Length)
            {
                i++;
            }

            i++;
        }

        return i < texto.Length && texto[i] == comilla
            ? i - desde + 1
            : i - desde;
    }
}
