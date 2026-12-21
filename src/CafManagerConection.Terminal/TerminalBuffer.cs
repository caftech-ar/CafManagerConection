using System.Text;

namespace CafManagerConection.Terminal;

[Flags]
public enum CellFlags : ushort
{
    None = 0,
    Bold = 1,
    Underline = 2,
    Inverse = 4,
    Dim = 8,
    Italic = 16,
    Strike = 32,
    Hidden = 64,
    Blink = 128,

    /// <summary>Primera mitad de un carácter de dos columnas (CJK, emoji).</summary>
    Wide = 256,

    /// <summary>Segunda mitad de un carácter ancho: no se dibuja ni se copia.</summary>
    WideTail = 512,
}

public struct TerminalCell
{
    public char Char;

    /// <summary>El texto entero de la celda cuando no entra en un <see cref="char"/>: pares sustitutos o marcas combinantes.</summary>
    public string? Extra;

    public int Foreground;
    public int Background;
    public CellFlags Flags;

    public const int DefaultColor = -1;

    /// <summary>Bit que marca un color de 24 bits; los 24 de abajo son el RGB.</summary>
    public const int RgbFlag = 0x1000000;

    public static int Rgb(int r, int g, int b) =>
        RgbFlag | (Math.Clamp(r, 0, 255) << 16) | (Math.Clamp(g, 0, 255) << 8) | Math.Clamp(b, 0, 255);

    public static TerminalCell Empty => new()
    {
        Char = ' ',
        Foreground = DefaultColor,
        Background = DefaultColor,
        Flags = CellFlags.None,
    };

    /// <summary>Lo que aporta la celda al copiar: nada si es la cola de un carácter ancho.</summary>
    public readonly void AppendTo(StringBuilder sb)
    {
        if (Flags.HasFlag(CellFlags.WideTail))
        {
            return;
        }

        if (Extra is not null)
        {
            sb.Append(Extra);
        }
        else
        {
            sb.Append(Char == '\0' ? ' ' : Char);
        }
    }
}

/// <summary>Lo que guarda DECSC: cada pantalla tiene el suyo, como en xterm.</summary>
public sealed record CursorGuardado(
    int X, int Y, int Foreground, int Background, CellFlags Flags,
    bool G0Grafico, bool G1Grafico, bool UsandoG1, bool OriginMode, bool WrapPending);

public sealed class TerminalBuffer
{
    private TerminalCell[,] _cells;
    private readonly List<TerminalCell[]> _scrollback = [];
    private bool[] _tabs;

    private int _cursorX;
    private int _cursorY;

    public TerminalBuffer(int columns, int rows, int scrollbackLimit = 10_000)
    {
        Columns = Math.Max(1, columns);
        Rows = Math.Max(1, rows);
        ScrollbackLimit = scrollbackLimit;
        _cells = new TerminalCell[Rows, Columns];
        _tabs = TabsPorOmision(Columns);
        _vistaHistorial = new VistaFinal(this);
        Clear();
    }

    public int Columns { get; private set; }

    public int Rows { get; private set; }

    /// <summary>Ancho de lo que se guarda, que nunca baja: al angostarse la ventana el texto que sale del borde derecho sigue ahí y vuelve al ensanchar.</summary>
    private int AnchoGuardado => _cells.GetLength(1);

    public int ScrollbackLimit { get; set; }

    /// <summary>Columna del cursor, siempre dentro de la pantalla. Moverlo cancela el salto de línea pendiente.</summary>
    public int CursorX
    {
        get => _cursorX;
        set
        {
            _cursorX = value;
            WrapPending = false;
        }
    }

    public int CursorY
    {
        get => _cursorY;
        set
        {
            _cursorY = value;
            WrapPending = false;
        }
    }

    public bool CursorVisible { get; set; } = true;

    /// <summary>
    /// Se escribió la última columna y el salto todavía no se hizo: el cursor queda sobre esa columna y
    /// salta recién con el carácter siguiente. Sin esto, un prompt que llena la línea exacta dejaba una
    /// línea en blanco de más, y un retroceso ahí borraba el carácter equivocado.
    /// </summary>
    public bool WrapPending { get; set; }

    /// <summary>DECAWM (<c>?7</c>): al llegar al borde se sigue en la línea siguiente.</summary>
    public bool AutoWrap { get; set; } = true;

    /// <summary>IRM (modo 4): lo escrito corre a la derecha lo que había.</summary>
    public bool InsertMode { get; set; }

    /// <summary>DECOM (<c>?6</c>): las posiciones del cursor se cuentan desde la región de desplazamiento.</summary>
    public bool OriginMode { get; set; }

    /// <summary>Fondo con que se rellena lo borrado (BCE): xterm-256color lo declara y mc o htop cuentan con eso.</summary>
    public int FondoDeBorrado { get; set; } = TerminalCell.DefaultColor;

    public CursorGuardado? Guardado { get; set; }

    public IReadOnlyList<TerminalCell[]> Scrollback => _vistaHistorial;

    private readonly VistaFinal _vistaHistorial;

    /// <summary>Las últimas N entradas de una lista, sin copiarlas.</summary>
    private sealed class VistaFinal(TerminalBuffer dueño) : IReadOnlyList<TerminalCell[]>
    {
        private int Desde => Math.Max(0, dueño._scrollback.Count - Count);

        public int Count => Math.Min(dueño._scrollback.Count, dueño.ScrollbackLimit);

        public TerminalCell[] this[int index] => dueño._scrollback[Desde + index];

        public IEnumerator<TerminalCell[]> GetEnumerator()
        {
            for (var i = 0; i < Count; i++)
            {
                yield return this[i];
            }
        }

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() =>
            GetEnumerator();
    }

    /// <summary>Descarta el historial. Lo que está en pantalla no se toca.</summary>
    public void ClearScrollback() => _scrollback.Clear();

    /// <summary>Se dispara con el texto de cada línea que deja la pantalla y pasa al historial.</summary>
    public event EventHandler<string>? LineaArchivada;

    /// <summary>Cuántas líneas dejaron la pantalla desde que arrancó. Nunca baja, aunque el historial se recorte: es el origen de la numeración con la que se ancla la selección.</summary>
    public int LineasArchivadas { get; private set; }

    /// <summary>Número de la línea viva más vieja del historial; lo anterior ya se recortó.</summary>
    public int PrimeraLineaViva => LineasArchivadas - Scrollback.Count;

    /// <summary>La línea que lleva ese número, venga del historial o de la pantalla; <c>null</c> si ya se recortó o todavía no existe.</summary>
    /// <param name="linea">Número de línea, en la numeración de <see cref="LineasArchivadas"/>.</param>
    public TerminalCell[]? PorNumero(int linea)
    {
        if (linea >= LineasArchivadas)
        {
            var fila = linea - LineasArchivadas;

            if (fila >= Rows)
            {
                return null;
            }

            var salida = new TerminalCell[Columns];

            for (var x = 0; x < Columns; x++)
            {
                salida[x] = _cells[fila, x];
            }

            return salida;
        }

        var indice = linea - PrimeraLineaViva;
        var historial = Scrollback;

        return indice >= 0 && indice < historial.Count ? historial[indice] : null;
    }

    public int ScrollTop { get; set; }

    public int ScrollBottom { get; set; }

    public ref TerminalCell At(int row, int column) => ref _cells[row, column];

    private TerminalCell Blanco => new()
    {
        Char = ' ',
        Foreground = TerminalCell.DefaultColor,
        Background = FondoDeBorrado,
        Flags = CellFlags.None,
    };

    public void Clear()
    {
        for (var y = 0; y < Rows; y++)
        {
            ClearLine(y);
        }

        CursorX = 0;
        CursorY = 0;
        ScrollTop = 0;
        ScrollBottom = Rows - 1;
    }

    public void ClearLine(int row, int fromColumn = 0, int toColumn = -1)
    {
        if (row < 0 || row >= Rows)
        {
            return;
        }

        // Sin columna final se borra hasta el ancho guardado: si no, lo que quedó fuera de la vista reaparecería al ensanchar.
        var hasta = toColumn < 0 ? AnchoGuardado - 1 : Math.Min(toColumn, Columns - 1);
        var desde = Math.Max(0, fromColumn);

        if (desde > hasta)
        {
            return;
        }

        // Borrar media celda de un carácter ancho deja la otra mitad huérfana: se borra entera.
        PartirAncho(row, desde);
        PartirAncho(row, hasta + 1);

        var blanco = Blanco;

        for (var x = desde; x <= hasta; x++)
        {
            _cells[row, x] = blanco;
        }
    }

    /// <summary>Si la columna cae en la cola de un carácter ancho, borra las dos mitades.</summary>
    private void PartirAncho(int row, int columna)
    {
        if (columna <= 0 || columna >= AnchoGuardado)
        {
            return;
        }

        if (_cells[row, columna].Flags.HasFlag(CellFlags.WideTail))
        {
            _cells[row, columna - 1] = Blanco;
            _cells[row, columna] = Blanco;
        }
    }

    public void Write(char c, int foreground, int background, CellFlags flags) =>
        Write(c, null, 1, foreground, background, flags);

    /// <summary>Escribe un carácter en el cursor y avanza.</summary>
    /// <param name="c">El carácter, o el reemplazo para buscar cuando no entra en un <see cref="char"/>.</param>
    /// <param name="extra">El texto completo cuando no entra en un <see cref="char"/>.</param>
    /// <param name="ancho">Columnas que ocupa: 1 o 2.</param>
    public void Write(char c, string? extra, int ancho, int foreground, int background, CellFlags flags)
    {
        if (CursorY < 0 || CursorY >= Rows)
        {
            return;
        }

        ancho = Columns < 2 ? 1 : Math.Clamp(ancho, 1, 2);

        if (WrapPending && AutoWrap)
        {
            CarriageReturnAndLineFeed();
        }

        // Un ancho que no entra en la última columna salta entero a la línea siguiente.
        if (ancho == 2 && CursorX == Columns - 1)
        {
            if (AutoWrap)
            {
                ClearLine(CursorY, CursorX, CursorX);
                CarriageReturnAndLineFeed();
            }
            else
            {
                ancho = 1;
            }
        }

        if (InsertMode)
        {
            InsertChars(ancho);
        }

        PartirAncho(CursorY, CursorX);
        PartirAncho(CursorY, CursorX + ancho);

        _cells[CursorY, CursorX] = new TerminalCell
        {
            Char = c,
            Extra = extra,
            Foreground = foreground,
            Background = background,
            Flags = ancho == 2 ? flags | CellFlags.Wide : flags & ~(CellFlags.Wide | CellFlags.WideTail),
        };

        if (ancho == 2)
        {
            _cells[CursorY, CursorX + 1] = new TerminalCell
            {
                Char = '\0',
                Foreground = foreground,
                Background = background,
                Flags = (flags & ~CellFlags.Wide) | CellFlags.WideTail,
            };
        }

        var siguiente = CursorX + ancho;

        if (siguiente >= Columns)
        {
            _cursorX = Columns - 1;
            WrapPending = AutoWrap;
        }
        else
        {
            CursorX = siguiente;
        }
    }

    /// <summary>Suma una marca combinante (acento suelto, selector de variante) al último carácter escrito.</summary>
    public void Combinar(string marca)
    {
        if (CursorY < 0 || CursorY >= Rows)
        {
            return;
        }

        var x = WrapPending ? CursorX : CursorX - 1;

        if (x < 0)
        {
            return;
        }

        if (_cells[CursorY, x].Flags.HasFlag(CellFlags.WideTail) && x > 0)
        {
            x--;
        }

        ref var celda = ref _cells[CursorY, x];
        celda.Extra = (celda.Extra ?? celda.Char.ToString()) + marca;
    }

    private void CarriageReturnAndLineFeed()
    {
        CursorX = 0;
        LineFeed();
    }

    public void LineFeed()
    {
        WrapPending = false;

        if (CursorY == ScrollBottom)
        {
            ScrollUp();
        }
        else if (CursorY < Rows - 1)
        {
            CursorY++;
        }
    }

    /// <summary>RI: sube el cursor y, si está en el borde de la región, baja el contenido.</summary>
    public void ReverseIndex()
    {
        if (CursorY == ScrollTop)
        {
            ScrollDown();
        }
        else if (CursorY > 0)
        {
            CursorY--;
        }

        WrapPending = false;
    }

    /// <summary>Desplaza la región activa una línea; la que sale por arriba va al historial.</summary>
    public void ScrollUp(int lines = 1)
    {
        lines = Math.Min(lines, ScrollBottom - ScrollTop + 1);

        for (var n = 0; n < lines; n++)
        {
            if (ScrollTop == 0 && ScrollBottom == Rows - 1)
            {
                ArchivarFila(0);
            }

            var ancho = ScrollBottom - ScrollTop;

            if (ancho > 0)
            {
                var guardado = AnchoGuardado;

                Array.Copy(
                    _cells,
                    (ScrollTop + 1) * guardado,
                    _cells,
                    ScrollTop * guardado,
                    ancho * guardado);
            }

            ClearLine(ScrollBottom);
        }
    }

    public void ScrollDown(int lines = 1)
    {
        lines = Math.Min(lines, ScrollBottom - ScrollTop + 1);

        for (var n = 0; n < lines; n++)
        {
            MoverFilas(ScrollTop, ScrollBottom, abajoDireccion: true);
            ClearLine(ScrollTop);
        }
    }

    private void MoverFilas(int arriba, int abajo, bool abajoDireccion)
    {
        var guardado = AnchoGuardado;

        if (abajoDireccion)
        {
            for (var y = abajo; y > arriba; y--)
            {
                for (var x = 0; x < guardado; x++)
                {
                    _cells[y, x] = _cells[y - 1, x];
                }
            }
        }
        else
        {
            for (var y = arriba; y < abajo; y++)
            {
                for (var x = 0; x < guardado; x++)
                {
                    _cells[y, x] = _cells[y + 1, x];
                }
            }
        }
    }

    /// <summary>IL: fuera de la región de desplazamiento no hace nada; adentro, deja el cursor en la primera columna.</summary>
    public void InsertLines(int count)
    {
        if (CursorY < ScrollTop || CursorY > ScrollBottom)
        {
            return;
        }

        count = Math.Min(count, ScrollBottom - CursorY + 1);

        for (var n = 0; n < count; n++)
        {
            MoverFilas(CursorY, ScrollBottom, abajoDireccion: true);
            ClearLine(CursorY);
        }

        CursorX = 0;
    }

    public void DeleteLines(int count)
    {
        if (CursorY < ScrollTop || CursorY > ScrollBottom)
        {
            return;
        }

        count = Math.Min(count, ScrollBottom - CursorY + 1);

        for (var n = 0; n < count; n++)
        {
            MoverFilas(CursorY, ScrollBottom, abajoDireccion: false);
            ClearLine(ScrollBottom);
        }

        CursorX = 0;
    }

    /// <summary>DCH. Corre dentro del ancho visible: tomar del ancho guardado traía a la vista texto viejo que había quedado oculto al angostar.</summary>
    public void DeleteChars(int count)
    {
        var fin = Columns;
        var y = CursorY;

        if (y < 0 || y >= Rows)
        {
            return;
        }

        PartirAncho(y, CursorX);
        PartirAncho(y, Math.Min(fin, CursorX + count));

        for (var x = CursorX; x < fin; x++)
        {
            var origen = x + count;
            _cells[y, x] = origen < fin ? _cells[y, origen] : Blanco;
        }

        WrapPending = false;
    }

    public void InsertChars(int count)
    {
        var fin = Columns;
        var y = CursorY;

        if (y < 0 || y >= Rows)
        {
            return;
        }

        PartirAncho(y, CursorX);

        for (var x = fin - 1; x >= CursorX; x--)
        {
            var origen = x - count;
            _cells[y, x] = origen >= CursorX ? _cells[y, origen] : Blanco;
        }

        // Un carácter ancho que quedó partido en el borde derecho se borra.
        if (_cells[y, fin - 1].Flags.HasFlag(CellFlags.Wide))
        {
            _cells[y, fin - 1] = Blanco;
        }

        WrapPending = false;
    }

    /// <summary>ECH: borra sin correr nada.</summary>
    public void EraseChars(int count) =>
        ClearLine(CursorY, CursorX, Math.Min(Columns - 1, CursorX + count - 1));

    /// <summary>Repone las tabulaciones cada ocho columnas.</summary>
    public void ResetTabs() => _tabs = TabsPorOmision(AnchoGuardado);

    public void SetTab() => _tabs[Math.Clamp(CursorX, 0, _tabs.Length - 1)] = true;

    public void ClearTab() => _tabs[Math.Clamp(CursorX, 0, _tabs.Length - 1)] = false;

    public void ClearAllTabs() => Array.Clear(_tabs);

    public void TabForward(int veces = 1)
    {
        var x = CursorX;

        for (var n = 0; n < veces && x < Columns - 1; n++)
        {
            x++;

            while (x < Columns - 1 && !_tabs[x])
            {
                x++;
            }
        }

        CursorX = Math.Min(x, Columns - 1);
    }

    public void TabBackward(int veces = 1)
    {
        var x = CursorX;

        for (var n = 0; n < veces && x > 0; n++)
        {
            x--;

            while (x > 0 && !_tabs[x])
            {
                x--;
            }
        }

        CursorX = Math.Max(0, x);
    }

    private static bool[] TabsPorOmision(int ancho)
    {
        var tabs = new bool[Math.Max(1, ancho)];

        for (var x = 8; x < tabs.Length; x += 8)
        {
            tabs[x] = true;
        }

        return tabs;
    }

    /// <summary>Cambia el tamaño de la pantalla conservando las últimas filas y el ancho de lo escrito.</summary>
    /// <param name="columns">Columnas visibles.</param>
    /// <param name="rows">Filas visibles.</param>
    public void Resize(int columns, int rows)
    {
        columns = Math.Max(1, columns);
        rows = Math.Max(1, rows);

        if (columns == Columns && rows == Rows)
        {
            return;
        }

        var primera = PrimeraFilaQueSobrevive(rows);

        for (var y = 0; y < primera; y++)
        {
            ArchivarFila(y);
        }

        var anterior = AnchoGuardado;
        var guardado = Math.Max(columns, anterior);
        var nuevo = new TerminalCell[rows, guardado];

        for (var y = 0; y < rows; y++)
        {
            var origen = y + primera;

            for (var x = 0; x < guardado; x++)
            {
                nuevo[y, x] = origen < Rows && x < anterior
                    ? _cells[origen, x]
                    : TerminalCell.Empty;
            }
        }

        if (guardado != _tabs.Length)
        {
            var tabs = TabsPorOmision(guardado);
            Array.Copy(_tabs, tabs, Math.Min(_tabs.Length, tabs.Length));
            _tabs = tabs;
        }

        _cells = nuevo;
        Columns = columns;
        Rows = rows;
        CursorX = Math.Min(CursorX, columns - 1);
        CursorY = Math.Clamp(CursorY - primera, 0, rows - 1);
        ScrollTop = 0;
        ScrollBottom = rows - 1;

        if (Guardado is { } g)
        {
            Guardado = g with
            {
                X = Math.Min(g.X, columns - 1),
                Y = Math.Clamp(g.Y - primera, 0, rows - 1),
                WrapPending = false,
            };
        }
    }

    /// <summary>Desde qué fila de la pantalla actual arranca la pantalla nueva al cambiar de alto.</summary>
    /// <param name="filas">Cuántas filas va a tener la pantalla nueva.</param>
    /// <returns>Cuántas filas de arriba salen; las de abajo, con el cursor, son las que se conservan.</returns>
    private int PrimeraFilaQueSobrevive(int filas) =>
        Math.Clamp(CursorY - (filas - 1), 0, Math.Max(0, Rows - filas));

    /// <summary>Manda una fila de la pantalla al historial, sin el relleno de la derecha.</summary>
    /// <param name="fila">Fila de la pantalla que se archiva.</param>
    private void ArchivarFila(int fila)
    {
        // Se archiva hasta la última columna con contenido: con 220 columnas y celdas de 24 bytes, el relleno cuesta ~5 KB por línea.
        var ultimaConContenido = 0;

        for (var x = AnchoGuardado - 1; x > 0; x--)
        {
            var celda = _cells[fila, x];
            var esRelleno = celda.Char is (' ' or '\0')
                && celda.Extra is null
                && celda.Flags == CellFlags.None
                && celda.Foreground == TerminalCell.DefaultColor
                && celda.Background == TerminalCell.DefaultColor;

            if (!esRelleno)
            {
                ultimaConContenido = x;
                break;
            }
        }

        var salida = new TerminalCell[ultimaConContenido + 1];

        for (var x = 0; x < salida.Length; x++)
        {
            salida[x] = _cells[fila, x];
        }

        _scrollback.Add(salida);
        LineasArchivadas++;

        if (LineaArchivada is { } suscriptos)
        {
            suscriptos(this, Texto(salida));
        }

        // Se recorta por tandas del 10 %: con el tope en 10.000 líneas, quitar el primer elemento en cada línea movía 10.000 elementos.
        var margen = Math.Max(ScrollbackLimit / 10, 1);

        if (_scrollback.Count > ScrollbackLimit + margen)
        {
            _scrollback.RemoveRange(0, _scrollback.Count - ScrollbackLimit);
        }
    }

    /// <summary>El texto de una fila tal como se copiaría: sin colas de anchos y con los caracteres completos.</summary>
    public static string Texto(IEnumerable<TerminalCell> celdas)
    {
        var sb = new StringBuilder();

        foreach (var celda in celdas)
        {
            celda.AppendTo(sb);
        }

        return sb.ToString();
    }

    public string LineText(int row)
    {
        if (row < 0 || row >= Rows)
        {
            return string.Empty;
        }

        var sb = new StringBuilder(Columns);
        for (var x = 0; x < Columns; x++)
        {
            _cells[row, x].AppendTo(sb);
        }

        return sb.ToString().TrimEnd();
    }
}
