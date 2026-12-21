using System.Globalization;

namespace CafManagerConection.Platform;

/// <summary>Parte un archivo YAML, como un docker-compose.yml, en tramos para colorearlo.</summary>
public static class ResaltadorDeYaml
{
    private static readonly HashSet<string> Constantes = new(StringComparer.OrdinalIgnoreCase)
    {
        "true", "false", "yes", "no", "on", "off", "null", "~",
    };

    /// <summary>Los tramos del texto: claves, valores, constantes, variables de entorno, anclas, comentarios y puntuación.</summary>
    /// <param name="texto">El archivo.</param>
    /// <returns>Los tramos, que juntos cubren el texto entero, en orden y sin superponerse; ninguno si el texto está vacío.</returns>
    public static IReadOnlyList<TramoResaltado> Analizar(string? texto)
    {
        if (string.IsNullOrEmpty(texto))
        {
            return [];
        }

        var tramos = new List<TramoResaltado>();
        int? sangriaDelBloque = null;
        var i = 0;

        while (i < texto.Length)
        {
            var salto = texto.IndexOf('\n', i);
            var siguiente = salto < 0 ? texto.Length : salto + 1;

            sangriaDelBloque = Linea(texto, i, siguiente, sangriaDelBloque, tramos);
            i = siguiente;
        }

        return tramos;
    }

    /// <summary>Agrega los tramos de una línea.</summary>
    /// <param name="texto">El archivo.</param>
    /// <param name="desde">Dónde empieza la línea.</param>
    /// <param name="hasta">Dónde empieza la siguiente, con el salto de línea incluido en esta.</param>
    /// <param name="sangriaDelBloque">La sangría de la línea que abrió un texto en bloque (<c>|</c> o <c>&gt;</c>), o null si no hay uno abierto.</param>
    /// <param name="tramos">Donde se agregan.</param>
    /// <returns>La sangría del texto en bloque que sigue abierto después de la línea, o null.</returns>
    private static int? Linea(string texto, int desde, int hasta, int? sangriaDelBloque, List<TramoResaltado> tramos)
    {
        var fin = FinDelContenido(texto, desde, hasta);
        var sangria = 0;

        while (desde + sangria < fin && texto[desde + sangria] == ' ')
        {
            sangria++;
        }

        var vacia = desde + sangria >= fin;

        Agregar(tramos, desde, sangria, TipoDeTramo.Normal);

        if (sangriaDelBloque is { } bloque && (vacia || sangria > bloque))
        {
            Agregar(tramos, desde + sangria, fin - desde - sangria, TipoDeTramo.Cadena);
            Agregar(tramos, fin, hasta - fin, TipoDeTramo.Normal);
            return sangriaDelBloque;
        }

        var abreBloque = !vacia && Contenido(texto, desde + sangria, fin, tramos);

        Agregar(tramos, fin, hasta - fin, TipoDeTramo.Normal);

        return abreBloque ? sangria : null;
    }

    /// <summary>Dónde termina lo escrito de una línea, sin el salto ni el retorno de carro.</summary>
    /// <param name="texto">El archivo.</param>
    /// <param name="desde">Dónde empieza la línea.</param>
    /// <param name="hasta">Dónde empieza la siguiente.</param>
    /// <returns>La posición del salto, o <paramref name="hasta"/> si la línea no tiene.</returns>
    private static int FinDelContenido(string texto, int desde, int hasta)
    {
        var fin = hasta;

        while (fin > desde && texto[fin - 1] is '\n' or '\r')
        {
            fin--;
        }

        return fin;
    }

    /// <summary>Agrega los tramos de lo escrito en una línea, desde su primer carácter visible.</summary>
    /// <param name="texto">El archivo.</param>
    /// <param name="i">El primer carácter visible.</param>
    /// <param name="fin">Dónde termina lo escrito.</param>
    /// <param name="tramos">Donde se agregan.</param>
    /// <returns>Si la línea abre un texto en bloque.</returns>
    private static bool Contenido(string texto, int i, int fin, List<TramoResaltado> tramos)
    {
        if (texto[i] == '#')
        {
            Agregar(tramos, i, fin - i, TipoDeTramo.Comentario);
            return false;
        }

        if (fin - i >= 3 && texto.AsSpan(i, 3) is "---" or "..." && (fin - i == 3 || texto[i + 3] == ' '))
        {
            Agregar(tramos, i, 3, TipoDeTramo.Puntuacion);
            i += 3;
        }

        while (i < fin && texto[i] == '-' && (i + 1 == fin || texto[i + 1] == ' '))
        {
            Agregar(tramos, i, 1, TipoDeTramo.Puntuacion);
            i = Espacios(texto, i + 1, fin, tramos);
        }

        if (i < fin && FinDeClave(texto, i, fin) is { } dosPuntos)
        {
            Agregar(tramos, i, dosPuntos - i, TipoDeTramo.Directiva);
            Agregar(tramos, dosPuntos, 1, TipoDeTramo.Puntuacion);
            i = dosPuntos + 1;
        }

        return Valor(texto, i, fin, tramos);
    }

    /// <summary>Dónde están los dos puntos que cierran la clave que empieza en <paramref name="i"/>.</summary>
    /// <param name="texto">El archivo.</param>
    /// <param name="i">Dónde empezaría la clave.</param>
    /// <param name="fin">Dónde termina lo escrito de la línea.</param>
    /// <returns>La posición de los dos puntos, o null si ahí no empieza una clave.</returns>
    private static int? FinDeClave(string texto, int i, int fin)
    {
        var j = i;

        if (texto[i] is '"' or '\'')
        {
            j = i + LargoDeCadena(texto, i, fin);
        }
        else if (texto[i] is '[' or '{' or '&' or '*' or '!' or '|' or '>' or '#')
        {
            return null;
        }

        for (; j < fin; j++)
        {
            if (texto[j] == ':' && (j + 1 == fin || texto[j + 1] is ' ' or '\t'))
            {
                return j > i ? j : null;
            }

            if (texto[j] == '#' && texto[j - 1] is ' ' or '\t')
            {
                return null;
            }
        }

        return null;
    }

    /// <summary>Agrega los tramos de un valor: el que sigue a una clave, a un guion o la línea entera.</summary>
    /// <param name="texto">El archivo.</param>
    /// <param name="i">Dónde empieza el valor, con o sin espacios delante.</param>
    /// <param name="fin">Dónde termina lo escrito de la línea.</param>
    /// <param name="tramos">Donde se agregan.</param>
    /// <returns>Si el valor abre un texto en bloque con <c>|</c> o <c>&gt;</c>.</returns>
    private static bool Valor(string texto, int i, int fin, List<TramoResaltado> tramos)
    {
        i = Espacios(texto, i, fin, tramos);

        if (i < fin && texto[i] is '|' or '>' && EsIndicadorDeBloque(texto, i, fin))
        {
            var largo = 1;

            while (i + largo < fin && (texto[i + largo] is '+' or '-' || char.IsAsciiDigit(texto[i + largo])))
            {
                largo++;
            }

            Agregar(tramos, i, largo, TipoDeTramo.Puntuacion);
            i = Espacios(texto, i + largo, fin, tramos);
            Agregar(tramos, i, fin - i, TipoDeTramo.Comentario);
            return true;
        }

        while (i < fin)
        {
            var c = texto[i];

            if (c is ' ' or '\t')
            {
                i = Espacios(texto, i, fin, tramos);
            }
            else if (c == '#' && (i == 0 || texto[i - 1] is ' ' or '\t'))
            {
                Agregar(tramos, i, fin - i, TipoDeTramo.Comentario);
                i = fin;
            }
            else if (c is '"' or '\'')
            {
                var largo = LargoDeCadena(texto, i, fin);
                Cadena(texto, i, i + largo, tramos);
                i += largo;
            }
            else if (c is '[' or ']' or '{' or '}' or ',')
            {
                Agregar(tramos, i, 1, TipoDeTramo.Puntuacion);
                i++;
            }
            else if (c == '$')
            {
                var largo = LargoDeVariable(texto, i, fin);
                Agregar(tramos, i, largo, largo > 1 && texto[i + 1] != '$' ? TipoDeTramo.Variable : TipoDeTramo.Normal);
                i += largo;
            }
            else
            {
                var finDePalabra = FinDePalabra(texto, i, fin);
                Agregar(tramos, i, finDePalabra - i, Clasificar(texto[i..finDePalabra]));
                i = finDePalabra;
            }
        }

        return false;
    }

    /// <summary>Si el <c>|</c> o <c>&gt;</c> abre un texto en bloque: después sólo puede haber indicadores, espacios o un comentario.</summary>
    /// <param name="texto">El archivo.</param>
    /// <param name="i">La posición del indicador.</param>
    /// <param name="fin">Dónde termina lo escrito de la línea.</param>
    /// <returns>Verdadero si abre un texto en bloque.</returns>
    private static bool EsIndicadorDeBloque(string texto, int i, int fin)
    {
        for (var j = i + 1; j < fin; j++)
        {
            if (texto[j] == '#' && texto[j - 1] is ' ' or '\t')
            {
                return true;
            }

            if (texto[j] is not ('+' or '-' or ' ' or '\t') && !char.IsAsciiDigit(texto[j]))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Agrega una cadena entre comillas, con las variables de entorno que tenga adentro como variables.</summary>
    /// <param name="texto">El archivo.</param>
    /// <param name="desde">La comilla que abre.</param>
    /// <param name="hasta">Después de la comilla que cierra, o el fin de la línea si no cierra.</param>
    /// <param name="tramos">Donde se agregan.</param>
    private static void Cadena(string texto, int desde, int hasta, List<TramoResaltado> tramos)
    {
        var tramo = desde;
        var i = desde + 1;

        while (i < hasta)
        {
            if (texto[i] != '$')
            {
                i++;
                continue;
            }

            var largo = LargoDeVariable(texto, i, hasta);

            if (largo > 1 && texto[i + 1] != '$')
            {
                Agregar(tramos, tramo, i - tramo, TipoDeTramo.Cadena);
                Agregar(tramos, i, largo, TipoDeTramo.Variable);
                tramo = i + largo;
            }

            i += largo;
        }

        Agregar(tramos, tramo, hasta - tramo, TipoDeTramo.Cadena);
    }

    /// <summary>El largo de una cadena entre comillas, con las comillas; las dobles admiten barra invertida y las simples, comilla duplicada.</summary>
    /// <param name="texto">El archivo.</param>
    /// <param name="desde">La comilla que abre.</param>
    /// <param name="fin">Dónde termina lo escrito de la línea.</param>
    /// <returns>El largo hasta la comilla que cierra, o hasta el fin de la línea si no cierra.</returns>
    private static int LargoDeCadena(string texto, int desde, int fin)
    {
        var comilla = texto[desde];
        var i = desde + 1;

        while (i < fin)
        {
            if (comilla == '"' && texto[i] == '\\' && i + 1 < fin)
            {
                i += 2;
            }
            else if (comilla == '\'' && texto[i] == '\'' && i + 1 < fin && texto[i + 1] == '\'')
            {
                i += 2;
            }
            else if (texto[i] == comilla)
            {
                return i - desde + 1;
            }
            else
            {
                i++;
            }
        }

        return fin - desde;
    }

    /// <summary>El largo de una variable de entorno de compose: <c>${NOMBRE}</c>, <c>${NOMBRE:-valor}</c>, <c>$NOMBRE</c>, o el <c>$$</c> que la escapa.</summary>
    /// <param name="texto">El archivo.</param>
    /// <param name="i">La posición del signo pesos.</param>
    /// <param name="fin">Hasta dónde se puede leer.</param>
    /// <returns>El largo; 1 si el signo pesos va solo.</returns>
    private static int LargoDeVariable(string texto, int i, int fin)
    {
        if (i + 1 >= fin)
        {
            return 1;
        }

        if (texto[i + 1] == '$')
        {
            return 2;
        }

        if (texto[i + 1] == '{')
        {
            var cierre = texto.IndexOf('}', i + 2, fin - i - 2);
            return cierre < 0 ? fin - i : cierre - i + 1;
        }

        var largo = 1;

        while (i + largo < fin && (char.IsAsciiLetterOrDigit(texto[i + largo]) || texto[i + largo] == '_'))
        {
            largo++;
        }

        return largo;
    }

    /// <summary>Dónde termina una palabra suelta de un valor.</summary>
    /// <param name="texto">El archivo.</param>
    /// <param name="i">Dónde empieza.</param>
    /// <param name="fin">Dónde termina lo escrito de la línea.</param>
    /// <returns>La posición del primer espacio, separador o signo pesos.</returns>
    private static int FinDePalabra(string texto, int i, int fin)
    {
        var j = i + 1;

        while (j < fin && texto[j] is not (' ' or '\t' or ',' or '[' or ']' or '{' or '}' or '$'))
        {
            j++;
        }

        return j;
    }

    /// <summary>Qué es una palabra suelta de un valor.</summary>
    /// <param name="palabra">La palabra.</param>
    /// <returns>Ancla, alias o etiqueta; constante o número; o texto común.</returns>
    private static TipoDeTramo Clasificar(string palabra)
    {
        if (palabra.Length > 1 && palabra[0] is '&' or '*' or '!')
        {
            return TipoDeTramo.Bloque;
        }

        return Constantes.Contains(palabra) || EsNumero(palabra) ? TipoDeTramo.Numero : TipoDeTramo.Normal;
    }

    /// <summary>Si la palabra es un número entero o decimal, con o sin signo.</summary>
    /// <param name="palabra">La palabra.</param>
    /// <returns>Verdadero si es un número.</returns>
    private static bool EsNumero(string palabra) =>
        (palabra[0] is '+' or '-' or '.' || char.IsAsciiDigit(palabra[0]))
        && double.TryParse(palabra, NumberStyles.Float, CultureInfo.InvariantCulture, out _);

    /// <summary>Agrega los espacios y tabulaciones seguidos como texto común.</summary>
    /// <param name="texto">El archivo.</param>
    /// <param name="i">Dónde empiezan.</param>
    /// <param name="fin">Hasta dónde se puede leer.</param>
    /// <param name="tramos">Donde se agregan.</param>
    /// <returns>La posición después del último espacio.</returns>
    private static int Espacios(string texto, int i, int fin, List<TramoResaltado> tramos)
    {
        var j = i;

        while (j < fin && texto[j] is ' ' or '\t')
        {
            j++;
        }

        Agregar(tramos, i, j - i, TipoDeTramo.Normal);
        return j;
    }

    /// <summary>Agrega un tramo si tiene largo.</summary>
    /// <param name="tramos">Donde se agrega.</param>
    /// <param name="desde">Dónde empieza.</param>
    /// <param name="largo">Cuánto mide; si es cero no se agrega.</param>
    /// <param name="tipo">Qué es.</param>
    private static void Agregar(List<TramoResaltado> tramos, int desde, int largo, TipoDeTramo tipo)
    {
        if (largo > 0)
        {
            tramos.Add(new TramoResaltado(desde, largo, tipo));
        }
    }
}
