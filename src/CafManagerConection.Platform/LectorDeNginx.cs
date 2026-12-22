using System.Text;

namespace CafManagerConection.Platform;

/// <summary>Una sentencia de nginx: sus palabras y, si abre llaves, las sentencias de su bloque.</summary>
/// <param name="Palabras">La directiva y sus argumentos sin comillas; vacío en un bloque sin nombre.</param>
/// <param name="Bloque">Las sentencias del bloque; null cuando la sentencia termina en punto y coma.</param>
/// <param name="Linea">La línea del texto, contando desde 1, donde empieza un bloque; 0 en las sentencias que terminan en punto y coma.</param>
internal sealed record DirectivaDeNginx(
    IReadOnlyList<string> Palabras,
    IReadOnlyList<DirectivaDeNginx>? Bloque,
    int Linea = 0)
{
    /// <summary>La primera palabra de la sentencia; vacía en un bloque sin nombre.</summary>
    public string Nombre => Palabras.Count > 0 ? Palabras[0] : string.Empty;

    /// <summary>Las palabras que siguen al nombre.</summary>
    public IEnumerable<string> Argumentos => Palabras.Skip(1);
}

/// <summary>Lee el texto de un archivo de nginx como árbol de sentencias.</summary>
internal static class LectorDeNginx
{
    private const int LimiteDeAnidamiento = 64;

    /// <summary>Lee un archivo de nginx: ignora los comentarios, quita las comillas y agrupa cada bloque.</summary>
    /// <param name="texto">El contenido del archivo; null o vacío no da sentencias.</param>
    /// <returns>Las sentencias del nivel superior; un <c>#</c> sólo abre comentario al inicio de una palabra.</returns>
    public static IReadOnlyList<DirectivaDeNginx> Leer(string? texto)
    {
        if (string.IsNullOrEmpty(texto))
        {
            return [];
        }

        var posicion = 0;

        return LeerBloque(texto, ref posicion, 0, InicioDeLineas(texto));
    }

    /// <summary>Los índices donde empieza cada línea del texto.</summary>
    /// <param name="texto">El contenido del archivo.</param>
    /// <returns>El índice del primer carácter de cada línea, en orden creciente.</returns>
    private static int[] InicioDeLineas(string texto)
    {
        var inicios = new List<int> { 0 };

        for (var i = 0; i < texto.Length; i++)
        {
            if (texto[i] == '\n')
            {
                inicios.Add(i + 1);
            }
        }

        return inicios.ToArray();
    }

    /// <summary>El número de línea de una posición del texto.</summary>
    /// <param name="inicios">Los índices donde empieza cada línea.</param>
    /// <param name="posicion">La posición dentro del texto.</param>
    /// <returns>La línea, contando desde 1.</returns>
    private static int LineaDe(int[] inicios, int posicion)
    {
        var indice = Array.BinarySearch(inicios, posicion);

        return (indice >= 0 ? indice : ~indice - 1) + 1;
    }

    /// <summary>Lee las sentencias hasta la llave que cierra el bloque o hasta el fin del texto.</summary>
    /// <param name="texto">El contenido del archivo.</param>
    /// <param name="i">La posición actual; queda después de la llave de cierre.</param>
    /// <param name="nivel">La profundidad del bloque; pasado el límite, las llaves de apertura se ignoran.</param>
    /// <param name="inicios">Los índices donde empieza cada línea del texto.</param>
    /// <returns>Las sentencias del bloque.</returns>
    private static List<DirectivaDeNginx> LeerBloque(string texto, ref int i, int nivel, int[] inicios)
    {
        var sentencias = new List<DirectivaDeNginx>();
        var palabras = new List<string>();
        var inicioDeSentencia = 0;

        while (true)
        {
            SaltarBlancosYComentarios(texto, ref i);

            if (i >= texto.Length)
            {
                break;
            }

            var c = texto[i];

            if (c == ';')
            {
                i++;
                CerrarSentencia(sentencias, palabras);
            }
            else if (c == '{')
            {
                var linea = LineaDe(inicios, palabras.Count > 0 ? inicioDeSentencia : i);
                i++;

                if (nivel < LimiteDeAnidamiento)
                {
                    var bloque = LeerBloque(texto, ref i, nivel + 1, inicios);
                    sentencias.Add(new DirectivaDeNginx(palabras.ToArray(), bloque, linea));
                    palabras.Clear();
                }
            }
            else if (c == '}')
            {
                i++;
                CerrarSentencia(sentencias, palabras);

                if (nivel > 0)
                {
                    return sentencias;
                }
            }
            else
            {
                if (palabras.Count == 0)
                {
                    inicioDeSentencia = i;
                }

                palabras.Add(LeerPalabra(texto, ref i));
            }
        }

        CerrarSentencia(sentencias, palabras);

        return sentencias;
    }

    /// <summary>Agrega a las sentencias la que juntaron las palabras pendientes, si hay alguna.</summary>
    /// <param name="sentencias">Las sentencias del bloque.</param>
    /// <param name="palabras">Las palabras pendientes; quedan vacías.</param>
    private static void CerrarSentencia(List<DirectivaDeNginx> sentencias, List<string> palabras)
    {
        if (palabras.Count == 0)
        {
            return;
        }

        sentencias.Add(new DirectivaDeNginx(palabras.ToArray(), null));
        palabras.Clear();
    }

    /// <summary>Avanza sobre los espacios y los comentarios hasta el inicio de la próxima palabra.</summary>
    /// <param name="texto">El contenido del archivo.</param>
    /// <param name="i">La posición actual; queda en el primer carácter que no es blanco ni comentario.</param>
    private static void SaltarBlancosYComentarios(string texto, ref int i)
    {
        while (i < texto.Length)
        {
            if (char.IsWhiteSpace(texto[i]))
            {
                i++;
            }
            else if (texto[i] == '#')
            {
                var fin = texto.IndexOf('\n', i);
                i = fin < 0 ? texto.Length : fin;
            }
            else
            {
                return;
            }
        }
    }

    /// <summary>Lee la palabra que empieza en la posición actual, entre comillas o hasta su terminador.</summary>
    /// <param name="texto">El contenido del archivo.</param>
    /// <param name="i">La posición del primer carácter de la palabra; queda después de ella.</param>
    /// <returns>La palabra sin comillas.</returns>
    private static string LeerPalabra(string texto, ref int i)
    {
        if (texto[i] is '"' or '\'')
        {
            return LeerCitada(texto, ref i, texto[i]);
        }

        var inicio = i;
        i++;

        while (i < texto.Length && !EsFinDePalabra(texto, i))
        {
            i++;
        }

        return texto[inicio..i];
    }

    /// <summary>Si el carácter termina una palabra sin comillas: un blanco, un punto y coma o una llave que no abre <c>${nombre}</c>.</summary>
    /// <param name="texto">El contenido del archivo.</param>
    /// <param name="i">La posición del carácter, nunca la primera de la palabra.</param>
    /// <returns>Verdadero si la palabra termina antes de ese carácter.</returns>
    private static bool EsFinDePalabra(string texto, int i) =>
        char.IsWhiteSpace(texto[i])
        || texto[i] == ';'
        || (texto[i] == '{' && texto[i - 1] != '$');

    /// <summary>Lee una palabra entre comillas, con la barra invertida escapando la comilla y la barra.</summary>
    /// <param name="texto">El contenido del archivo.</param>
    /// <param name="i">La posición de la comilla de apertura; queda después de la de cierre.</param>
    /// <param name="comilla">El carácter que abre y cierra.</param>
    /// <returns>El contenido sin las comillas.</returns>
    private static string LeerCitada(string texto, ref int i, char comilla)
    {
        var valor = new StringBuilder();
        i++;

        while (i < texto.Length && texto[i] != comilla)
        {
            if (texto[i] == '\\' && i + 1 < texto.Length && texto[i + 1] is '"' or '\'' or '\\')
            {
                i++;
            }

            valor.Append(texto[i]);
            i++;
        }

        if (i < texto.Length)
        {
            i++;
        }

        return valor.ToString();
    }
}
