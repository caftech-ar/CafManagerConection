namespace CafManagerConection.Platform;

/// <summary>Ubica una línea numerada dentro de un texto.</summary>
public static class LineasDeTexto
{
    /// <summary>El índice del primer carácter de una línea.</summary>
    /// <param name="texto">El texto; null o vacío da 0.</param>
    /// <param name="linea">El número de línea, contando desde 1; uno menor que 1 da la primera.</param>
    /// <returns>El índice del primer carácter de la línea, o el largo del texto si tiene menos líneas.</returns>
    public static int IndiceDeLinea(string? texto, int linea)
    {
        if (string.IsNullOrEmpty(texto))
        {
            return 0;
        }

        var indice = 0;

        for (var actual = 1; actual < linea; actual++)
        {
            var salto = texto.IndexOf('\n', indice);

            if (salto < 0)
            {
                return texto.Length;
            }

            indice = salto + 1;
        }

        return indice;
    }

    /// <summary>El índice del salto de línea que cierra la línea que empieza en una posición.</summary>
    /// <param name="texto">El texto.</param>
    /// <param name="inicio">El índice del primer carácter de la línea.</param>
    /// <returns>El índice del salto de línea, o el largo del texto si es la última.</returns>
    public static int FinDeLinea(string texto, int inicio)
    {
        var salto = texto.IndexOf('\n', Math.Min(inicio, texto.Length));

        return salto < 0 ? texto.Length : salto;
    }
}
