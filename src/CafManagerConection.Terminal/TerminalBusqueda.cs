namespace CafManagerConection.Terminal;

/// <summary>Una coincidencia de búsqueda, en el historial o en la pantalla.</summary>
/// <param name="LineaHistorial">La línea del historial donde está, o null si está en la pantalla.</param>
/// <param name="Fila">La fila de la pantalla, o -1 si está en el historial.</param>
/// <param name="Columna">Columna donde empieza, en celdas.</param>
/// <param name="Longitud">Cuántas celdas ocupa.</param>
public readonly record struct TerminalCoincidencia(
    TerminalCell[]? LineaHistorial, int Fila, int Columna, int Longitud)
{
    private readonly IReadOnlyList<TerminalCoincidencia>? _continuaciones;

    /// <summary>Crea una coincidencia que está en una línea del historial.</summary>
    /// <param name="linea">La línea del historial.</param>
    /// <param name="columna">Columna donde empieza, en celdas.</param>
    /// <param name="longitud">Cuántas celdas ocupa.</param>
    /// <returns>La coincidencia, sin fila de pantalla.</returns>
    public static TerminalCoincidencia EnHistorial(TerminalCell[] linea, int columna, int longitud) =>
        new(linea, -1, columna, longitud);

    /// <summary>Crea una coincidencia que está en una fila de la pantalla.</summary>
    /// <param name="fila">La fila de la pantalla.</param>
    /// <param name="columna">Columna donde empieza, en celdas.</param>
    /// <param name="longitud">Cuántas celdas ocupa.</param>
    /// <returns>La coincidencia, sin línea de historial.</returns>
    public static TerminalCoincidencia EnPantalla(int fila, int columna, int longitud) =>
        new(null, fila, columna, longitud);

    /// <summary>Si la coincidencia es del búfer vivo y no del historial.</summary>
    public bool EsPantalla => LineaHistorial is null;

    /// <summary>Número de la línea donde empieza la coincidencia, en la numeración de <see cref="TerminalBuffer.LineasArchivadas"/>; sigue siendo el mismo cuando la fila pasa de la pantalla al historial.</summary>
    public int NumeroDeLinea { get; init; }

    /// <summary>Las partes que siguen en las filas de abajo cuando la coincidencia cruza el borde por el ajuste automático; vacía si cabe en una fila.</summary>
    public IReadOnlyList<TerminalCoincidencia> Continuaciones
    {
        get => _continuaciones ?? [];
        init => _continuaciones = value;
    }

    /// <summary>Si es la misma coincidencia: la misma fila y las mismas columnas de partida; las continuaciones no cuentan.</summary>
    /// <param name="otra">La coincidencia con la que se compara.</param>
    /// <returns>True si es la misma fila, con las mismas columnas de partida.</returns>
    public bool Equals(TerminalCoincidencia otra) =>
        ReferenceEquals(LineaHistorial, otra.LineaHistorial)
        && Fila == otra.Fila
        && Columna == otra.Columna
        && Longitud == otra.Longitud;

    /// <summary>Un código que coincide con <see cref="Equals(TerminalCoincidencia)"/>.</summary>
    /// <returns>El código de la fila y las columnas de partida.</returns>
    public override int GetHashCode() =>
        HashCode.Combine(System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(LineaHistorial), Fila, Columna, Longitud);
}

/// <summary>Busca texto en un búfer de terminal.</summary>
public static class BuscadorDeTerminal
{
    /// <summary>Busca un texto en el historial y en la pantalla del búfer; las filas unidas por el ajuste automático cuentan como una sola línea.</summary>
    /// <param name="buffer">El búfer donde buscar.</param>
    /// <param name="texto">Lo buscado; vacío no encuentra nada.</param>
    /// <returns>Las coincidencias, del historial más viejo a la última fila, con su columna en celdas.</returns>
    public static IReadOnlyList<TerminalCoincidencia> Buscar(TerminalBuffer buffer, string texto) =>
        BuscarDesde(buffer, texto, 0);

    /// <summary>Rehace una búsqueda reusando las coincidencias del historial anteriores a la última línea que podía cambiar, y vuelve a buscar sólo desde ahí: las líneas archivadas desde la búsqueda anterior y la pantalla.</summary>
    /// <param name="buffer">El búfer donde buscar.</param>
    /// <param name="texto">Lo buscado, el mismo de la búsqueda anterior; vacío no encuentra nada.</param>
    /// <param name="anteriores">Las coincidencias de la búsqueda anterior sobre este búfer.</param>
    /// <param name="lineasArchivadasAlBuscar">Cuánto valía <see cref="TerminalBuffer.LineasArchivadas"/> cuando se obtuvieron <paramref name="anteriores"/>.</param>
    /// <returns>Las mismas coincidencias que daría <see cref="Buscar"/>; si el búfer retrocedió o una fila reusada ya no es la de antes, las busca todas de nuevo.</returns>
    public static IReadOnlyList<TerminalCoincidencia> Actualizar(
        TerminalBuffer buffer, string texto, IReadOnlyList<TerminalCoincidencia> anteriores, int lineasArchivadasAlBuscar)
    {
        if (string.IsNullOrEmpty(texto) || buffer.LineasArchivadas < lineasArchivadasAlBuscar)
        {
            return Buscar(buffer, texto);
        }

        var primeraViva = buffer.PrimeraLineaViva;
        var inicio = Math.Max(primeraViva, InicioDeLaLineaAbierta(buffer, lineasArchivadasAlBuscar));
        var resultado = new List<TerminalCoincidencia>();

        foreach (var coincidencia in anteriores)
        {
            if (coincidencia.EsPantalla || coincidencia.NumeroDeLinea >= inicio)
            {
                break;
            }

            if (coincidencia.NumeroDeLinea < primeraViva)
            {
                continue;
            }

            if (!ReferenceEquals(buffer.Scrollback[coincidencia.NumeroDeLinea - primeraViva], coincidencia.LineaHistorial))
            {
                return Buscar(buffer, texto);
            }

            resultado.Add(coincidencia);
        }

        resultado.AddRange(BuscarDesde(buffer, texto, inicio - primeraViva));

        return resultado;
    }

    /// <summary>La primera línea del historial que hay que volver a buscar: la que empieza la línea lógica que seguía en la pantalla cuando se buscó.</summary>
    /// <param name="buffer">El búfer donde buscar.</param>
    /// <param name="lineasArchivadasAlBuscar">Cuántas líneas se habían archivado en la búsqueda anterior; la siguiente era la primera de la pantalla.</param>
    /// <returns>El número de esa línea, que es <paramref name="lineasArchivadasAlBuscar"/> si la última fila archivada ya cerraba su línea.</returns>
    private static int InicioDeLaLineaAbierta(TerminalBuffer buffer, int lineasArchivadasAlBuscar)
    {
        var primeraViva = buffer.PrimeraLineaViva;
        var inicio = lineasArchivadasAlBuscar;

        while (inicio > primeraViva
               && TerminalBuffer.ColumnaDeContinuacion(buffer.Scrollback[inicio - 1 - primeraViva]) >= 0)
        {
            inicio--;
        }

        return inicio;
    }

    /// <summary>Busca desde una fila del historial hasta el final de la pantalla.</summary>
    /// <param name="buffer">El búfer donde buscar.</param>
    /// <param name="texto">Lo buscado; vacío no encuentra nada.</param>
    /// <param name="primeraDelHistorial">Índice de la primera fila del historial que se mira; debe abrir una línea lógica.</param>
    /// <returns>Las coincidencias, del historial más viejo a la última fila.</returns>
    private static List<TerminalCoincidencia> BuscarDesde(TerminalBuffer buffer, string texto, int primeraDelHistorial)
    {
        var resultado = new List<TerminalCoincidencia>();

        if (string.IsNullOrEmpty(texto))
        {
            return resultado;
        }

        var linea = new LineaEnBusqueda(buffer);
        var historial = buffer.Scrollback;
        var primeraViva = buffer.PrimeraLineaViva;

        for (var i = primeraDelHistorial; i < historial.Count; i++)
        {
            if (linea.Agregar(historial[i], -1, primeraViva + i, historial[i]))
            {
                linea.BuscarYVaciar(texto, resultado);
            }
        }

        for (var fila = 0; fila < buffer.Rows; fila++)
        {
            if (linea.Agregar(null, fila, buffer.LineasArchivadas + fila, buffer.FilaDePantalla(fila)))
            {
                linea.BuscarYVaciar(texto, resultado);
            }
        }

        linea.BuscarYVaciar(texto, resultado);

        return resultado;
    }

    /// <summary>Las filas de una línea que continúa por el ajuste automático, con el texto de cada una y la columna de cada carácter.</summary>
    /// <param name="buffer">El búfer de donde salen las filas de la pantalla.</param>
    private sealed class LineaEnBusqueda(TerminalBuffer buffer)
    {
        private readonly List<FilaEnBusqueda> _filas = [];

        /// <summary>Una fila de la línea, del historial o de la pantalla, con su texto y la columna de cada carácter.</summary>
        private readonly record struct FilaEnBusqueda(
            TerminalCell[]? Historial, int FilaDePantalla, int NumeroDeLinea, string Texto, int[] Columnas);

        /// <summary>Suma una fila a la línea, cortada en la marca de continuación si la tiene.</summary>
        /// <param name="historial">La fila del historial, o null si es de la pantalla.</param>
        /// <param name="filaDePantalla">Número de la fila en la pantalla; no se usa si es del historial.</param>
        /// <param name="numeroDeLinea">Número de la línea que es la fila, en la numeración de las líneas archivadas.</param>
        /// <param name="celdas">Las celdas de la fila.</param>
        /// <returns>True si la línea termina con esta fila.</returns>
        public bool Agregar(TerminalCell[]? historial, int filaDePantalla, int numeroDeLinea, ReadOnlySpan<TerminalCell> celdas)
        {
            var marca = TerminalBuffer.ColumnaDeContinuacion(celdas);
            var (texto, columnas) = TerminalBuffer.TextoConColumnas(marca >= 0 ? celdas[..(marca + 1)] : celdas);

            _filas.Add(new FilaEnBusqueda(historial, filaDePantalla, numeroDeLinea, texto, columnas));

            return marca < 0;
        }

        /// <summary>Agrega las coincidencias del texto en la línea armada y la deja vacía para la siguiente.</summary>
        /// <param name="buscado">Lo que se busca, sin distinguir mayúsculas.</param>
        /// <param name="resultado">Donde se agregan.</param>
        public void BuscarYVaciar(string buscado, List<TerminalCoincidencia> resultado)
        {
            if (_filas.Count == 0)
            {
                return;
            }

            var cadena = _filas.Count == 1 ? _filas[0].Texto : string.Concat(_filas.Select(f => f.Texto));
            int[]? inicios = null;
            var fila = 0;
            var desde = 0;

            while (true)
            {
                var indice = cadena.IndexOf(buscado, desde, StringComparison.OrdinalIgnoreCase);

                if (indice < 0)
                {
                    break;
                }

                inicios ??= IniciosDeLasFilas();
                resultado.Add(Armar(indice, buscado.Length, inicios, ref fila));
                desde = indice + buscado.Length;
            }

            _filas.Clear();
        }

        /// <summary>Dónde empieza el texto de cada fila dentro del texto de la línea entera.</summary>
        /// <returns>Un inicio por fila, en el orden de las filas.</returns>
        private int[] IniciosDeLasFilas()
        {
            var inicios = new int[_filas.Count];
            var acumulado = 0;

            for (var i = 0; i < inicios.Length; i++)
            {
                inicios[i] = acumulado;
                acumulado += _filas[i].Texto.Length;
            }

            return inicios;
        }

        /// <summary>Arma una coincidencia con una parte por cada fila que abarca, medida en columnas: un carácter ancho ocupa dos y un acento combinado, ninguna.</summary>
        /// <param name="primero">Posición del primer carácter en el texto de la línea.</param>
        /// <param name="largo">Cuántos caracteres tiene lo buscado.</param>
        /// <param name="inicios">Dónde empieza el texto de cada fila.</param>
        /// <param name="fila">La fila donde terminó la coincidencia anterior; avanza con las siguientes.</param>
        /// <returns>La coincidencia, con una continuación por cada fila de abajo que abarca.</returns>
        private TerminalCoincidencia Armar(int primero, int largo, int[] inicios, ref int fila)
        {
            var ultimo = primero + largo - 1;
            var primera = default(TerminalCoincidencia);
            List<TerminalCoincidencia>? continuaciones = null;
            var i = primero;

            while (i <= ultimo)
            {
                while (i >= inicios[fila] + _filas[fila].Texto.Length)
                {
                    fila++;
                }

                var actual = _filas[fila];
                var ultimoDeLaFila = Math.Min(ultimo - inicios[fila], actual.Texto.Length - 1);
                var columna = actual.Columnas[i - inicios[fila]];
                var ultimaColumna = actual.Columnas[ultimoDeLaFila];
                var longitud = ultimaColumna + AnchoEnColumnas(actual, ultimaColumna) - columna;

                var parte = (actual.Historial is { } historial
                    ? TerminalCoincidencia.EnHistorial(historial, columna, longitud)
                    : TerminalCoincidencia.EnPantalla(actual.FilaDePantalla, columna, longitud))
                    with { NumeroDeLinea = actual.NumeroDeLinea };

                if (i == primero)
                {
                    primera = parte;
                }
                else
                {
                    (continuaciones ??= []).Add(parte);
                }

                i = inicios[fila] + ultimoDeLaFila + 1;
            }

            return continuaciones is null ? primera : primera with { Continuaciones = continuaciones };
        }

        /// <summary>Cuántas columnas ocupa la celda de una fila: dos si es la primera mitad de un carácter ancho.</summary>
        /// <param name="fila">La fila.</param>
        /// <param name="columna">La columna de la celda.</param>
        /// <returns>1 o 2.</returns>
        private int AnchoEnColumnas(FilaEnBusqueda fila, int columna)
        {
            var celda = fila.Historial is { } historial
                ? historial[columna]
                : buffer.FilaDePantalla(fila.FilaDePantalla)[columna];

            return (celda.Flags & CellFlags.Wide) != 0 ? 2 : 1;
        }
    }
}

/// <summary>Recorre las coincidencias de una búsqueda y recuerda cuál es la actual.</summary>
public sealed class NavegadorDeBusqueda
{
    private IReadOnlyList<TerminalCoincidencia> _coincidencias = [];
    private int _actual = -1;

    /// <summary>Las coincidencias de la búsqueda.</summary>
    public IReadOnlyList<TerminalCoincidencia> Coincidencias => _coincidencias;

    /// <summary>Cuántas coincidencias hay.</summary>
    public int Total => _coincidencias.Count;

    /// <summary>Índice de la coincidencia actual, o -1 si no hay ninguna.</summary>
    public int IndiceActual => _actual;

    /// <summary>Posición de la coincidencia actual contada desde uno, o 0 si no hay ninguna.</summary>
    public int Posicion => _actual + 1;

    /// <summary>La coincidencia actual, o null si no hay ninguna.</summary>
    public TerminalCoincidencia? Actual =>
        _actual >= 0 && _actual < _coincidencias.Count ? _coincidencias[_actual] : null;

    /// <summary>Reemplaza las coincidencias dejando como actual la misma que antes si sigue en la lista; si no, la primera.</summary>
    /// <param name="coincidencias">La lista nueva.</param>
    public void Establecer(IReadOnlyList<TerminalCoincidencia> coincidencias)
    {
        var previa = Actual;
        _coincidencias = coincidencias;

        _actual = previa is { } p && IndiceDe(p) is var indice && indice >= 0
            ? indice
            : (_coincidencias.Count > 0 ? 0 : -1);
    }

    /// <summary>Reemplaza las coincidencias dejando como actual la que sigue en el mismo lugar del texto aunque haya cambiado de fila; si ya no está, la primera.</summary>
    /// <param name="coincidencias">La lista nueva.</param>
    /// <param name="anterior">La que era la actual antes de rehacer la búsqueda, o null si no había.</param>
    public void Reemplazar(IReadOnlyList<TerminalCoincidencia> coincidencias, TerminalCoincidencia? anterior)
    {
        _coincidencias = coincidencias;

        var indice = anterior is { } previa
            ? IndiceEnElMismoLugar(previa)
            : -1;

        _actual = indice >= 0 ? indice : (coincidencias.Count > 0 ? 0 : -1);
    }

    /// <summary>La posición de la coincidencia que está en la misma línea, columna y largo que otra.</summary>
    /// <param name="buscada">La coincidencia de referencia.</param>
    /// <returns>El índice en la lista actual, o -1 si no hay ninguna en ese lugar.</returns>
    private int IndiceEnElMismoLugar(TerminalCoincidencia buscada)
    {
        for (var i = 0; i < _coincidencias.Count; i++)
        {
            var c = _coincidencias[i];

            if (c.NumeroDeLinea == buscada.NumeroDeLinea && c.Columna == buscada.Columna && c.Longitud == buscada.Longitud)
            {
                return i;
            }
        }

        return -1;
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

    /// <summary>Pasa a la coincidencia siguiente, y de la última vuelve a la primera.</summary>
    /// <returns>La coincidencia que queda como actual, o null si no hay ninguna.</returns>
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

    /// <summary>Pasa a la coincidencia anterior, y de la primera vuelve a la última.</summary>
    /// <returns>La coincidencia que queda como actual, o null si no hay ninguna.</returns>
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
