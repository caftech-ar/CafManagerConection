namespace CafManagerConection.Terminal;

public readonly record struct TerminalCoincidencia(
    TerminalCell[]? LineaHistorial, int Fila, int Columna, int Longitud)
{
    public static TerminalCoincidencia EnHistorial(TerminalCell[] linea, int columna, int longitud) =>
        new(linea, -1, columna, longitud);

    public static TerminalCoincidencia EnPantalla(int fila, int columna, int longitud) =>
        new(null, fila, columna, longitud);

    /// <summary>Si la coincidencia es del búfer vivo y no del historial.</summary>
    public bool EsPantalla => LineaHistorial is null;
}

public static class BuscadorDeTerminal
{
    /// <summary>Busca un texto en el historial y en la pantalla del búfer.</summary>
    /// <param name="buffer">El búfer donde buscar.</param>
    /// <param name="texto">Lo buscado; vacío no encuentra nada.</param>
    /// <returns>Las coincidencias, del historial más viejo a la última fila, con su columna en celdas.</returns>
    public static IReadOnlyList<TerminalCoincidencia> Buscar(TerminalBuffer buffer, string texto)
    {
        var resultado = new List<TerminalCoincidencia>();

        if (string.IsNullOrEmpty(texto))
        {
            return resultado;
        }

        foreach (var linea in buffer.Scrollback)
        {
            BuscarEnLineaDeHistorial(linea, texto, resultado);
        }

        for (var fila = 0; fila < buffer.Rows; fila++)
        {
            BuscarEnFilaDePantalla(buffer, fila, texto, resultado);
        }

        return resultado;
    }

    /// <summary>Agrega las coincidencias de una línea del historial.</summary>
    /// <param name="linea">La línea.</param>
    /// <param name="texto">Lo que se busca, sin distinguir mayúsculas.</param>
    /// <param name="resultado">Donde se agregan.</param>
    private static void BuscarEnLineaDeHistorial(
        TerminalCell[] linea, string texto, List<TerminalCoincidencia> resultado)
    {
        foreach (var (columna, longitud) in EnColumnas(linea, texto))
        {
            resultado.Add(TerminalCoincidencia.EnHistorial(linea, columna, longitud));
        }
    }

    /// <summary>Agrega las coincidencias de una fila de la pantalla.</summary>
    /// <param name="buffer">El búfer.</param>
    /// <param name="fila">La fila de la pantalla.</param>
    /// <param name="texto">Lo que se busca, sin distinguir mayúsculas.</param>
    /// <param name="resultado">Donde se agregan.</param>
    private static void BuscarEnFilaDePantalla(
        TerminalBuffer buffer, int fila, string texto, List<TerminalCoincidencia> resultado)
    {
        foreach (var (columna, longitud) in EnColumnas(buffer.FilaDePantalla(fila), texto))
        {
            resultado.Add(TerminalCoincidencia.EnPantalla(fila, columna, longitud));
        }
    }

    /// <summary>Dónde aparece un texto en una fila, medido en columnas: un carácter ancho ocupa dos y un acento combinado, ninguna.</summary>
    /// <param name="celdas">Las celdas de la fila.</param>
    /// <param name="texto">Lo que se busca, sin distinguir mayúsculas.</param>
    /// <returns>Columna de inicio y cantidad de columnas de cada aparición.</returns>
    private static List<(int Columna, int Longitud)> EnColumnas(ReadOnlySpan<TerminalCell> celdas, string texto)
    {
        var (cadena, columnas) = TerminalBuffer.TextoConColumnas(celdas);
        var resultado = new List<(int, int)>();
        var desde = 0;

        while (true)
        {
            var indice = cadena.IndexOf(texto, desde, StringComparison.OrdinalIgnoreCase);

            if (indice < 0)
            {
                return resultado;
            }

            var ultima = columnas[indice + texto.Length - 1];
            var fin = ultima + ((celdas[ultima].Flags & CellFlags.Wide) != 0 ? 2 : 1);

            resultado.Add((columnas[indice], fin - columnas[indice]));
            desde = indice + texto.Length;
        }
    }
}

public sealed class NavegadorDeBusqueda
{
    private IReadOnlyList<TerminalCoincidencia> _coincidencias = [];
    private int _actual = -1;

    public IReadOnlyList<TerminalCoincidencia> Coincidencias => _coincidencias;

    public int Total => _coincidencias.Count;

    public int IndiceActual => _actual;

    /// <summary>Posición de la coincidencia actual contada desde uno, o 0 si no hay ninguna.</summary>
    public int Posicion => _actual + 1;

    public TerminalCoincidencia? Actual =>
        _actual >= 0 && _actual < _coincidencias.Count ? _coincidencias[_actual] : null;

    public void Establecer(IReadOnlyList<TerminalCoincidencia> coincidencias)
    {
        var previa = Actual;
        _coincidencias = coincidencias;

        _actual = previa is { } p && IndiceDe(p) is var indice && indice >= 0
            ? indice
            : (_coincidencias.Count > 0 ? 0 : -1);
    }

    private int IndiceDe(TerminalCoincidencia buscada)
    {
        for (var i = 0; i < _coincidencias.Count; i++)
        {
            if (_coincidencias[i].Equals(buscada))
            {
                return i;
            }
        }

        return -1;
    }

    public TerminalCoincidencia? Siguiente()
    {
        if (_coincidencias.Count == 0)
        {
            _actual = -1;
            return null;
        }

        _actual = (_actual + 1) % _coincidencias.Count;
        return _coincidencias[_actual];
    }

    public TerminalCoincidencia? Anterior()
    {
        if (_coincidencias.Count == 0)
        {
            _actual = -1;
            return null;
        }

        _actual = _actual <= 0 ? _coincidencias.Count - 1 : _actual - 1;
        return _coincidencias[_actual];
    }
}
