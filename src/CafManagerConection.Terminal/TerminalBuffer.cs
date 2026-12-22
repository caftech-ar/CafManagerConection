using System.Text;

namespace CafManagerConection.Terminal;

/// <summary>Atributos de dibujo de una celda.</summary>
[Flags]
public enum CellFlags : ushort
{
    /// <summary>Sin atributos.</summary>
    None = 0,
    /// <summary>Negrita.</summary>
    Bold = 1,
    /// <summary>Subrayado.</summary>
    Underline = 2,
    /// <summary>Colores de texto y fondo invertidos.</summary>
    Inverse = 4,
    /// <summary>Atenuado.</summary>
    Dim = 8,
    /// <summary>Cursiva.</summary>
    Italic = 16,
    /// <summary>Tachado.</summary>
    Strike = 32,
    /// <summary>Oculto: el texto no se dibuja.</summary>
    Hidden = 64,
    /// <summary>Parpadeo.</summary>
    Blink = 128,

    /// <summary>Primera mitad de un carácter de dos columnas (CJK, emoji).</summary>
    Wide = 256,

    /// <summary>Segunda mitad de un carácter ancho: no se dibuja ni se copia.</summary>
    WideTail = 512,

    /// <summary>Última celda de una fila que sigue en la fila de abajo por el avance automático de línea.</summary>
    ContinuaEnLaSiguiente = 1024,
}

/// <summary>Una celda de la grilla: su carácter, sus colores y sus atributos.</summary>
public struct TerminalCell
{
    /// <summary>El carácter de la celda.</summary>
    public char Char;

    /// <summary>El texto entero de la celda cuando no entra en un <see cref="char"/>: pares sustitutos o marcas combinantes.</summary>
    public string? Extra;

    /// <summary>Color del texto: un índice de la paleta, un RGB con <see cref="RgbFlag"/> o <see cref="DefaultColor"/>.</summary>
    public int Foreground;
    /// <summary>Color del fondo, con el mismo formato que <see cref="Foreground"/>.</summary>
    public int Background;
    /// <summary>Los atributos de dibujo de la celda.</summary>
    public CellFlags Flags;

    /// <summary>Valor de color que pide el color por omisión del tema.</summary>
    public const int DefaultColor = -1;

    /// <summary>Bit que marca un color de 24 bits; los 24 de abajo son el RGB.</summary>
    public const int RgbFlag = 0x1000000;

    /// <summary>Arma un color de 24 bits.</summary>
    /// <param name="r">Rojo; se limita a 0-255.</param>
    /// <param name="g">Verde; se limita a 0-255.</param>
    /// <param name="b">Azul; se limita a 0-255.</param>
    /// <returns>El color con <see cref="RgbFlag"/> y el RGB empaquetado.</returns>
    public static int Rgb(int r, int g, int b) =>
        RgbFlag | (Math.Clamp(r, 0, 255) << 16) | (Math.Clamp(g, 0, 255) << 8) | Math.Clamp(b, 0, 255);

    /// <summary>Celda en blanco: un espacio con los colores por omisión y sin atributos.</summary>
    public static TerminalCell Empty => new()
    {
        Char = ' ',
        Foreground = DefaultColor,
        Background = DefaultColor,
        Flags = CellFlags.None,
    };

    /// <summary>Si es el hueco que deja en la última columna un carácter ancho que no entró y pasó a la fila de abajo.</summary>
    public readonly bool EsHuecoDeSalto =>
        Char == '\0'
        && Extra is null
        && (Flags & (CellFlags.ContinuaEnLaSiguiente | CellFlags.WideTail)) == CellFlags.ContinuaEnLaSiguiente;

    /// <summary>Lo que aporta la celda al copiar: nada si es la cola de un carácter ancho o el hueco de un salto.</summary>
    public readonly void AppendTo(StringBuilder sb)
    {
        if ((Flags & CellFlags.WideTail) != 0 || EsHuecoDeSalto)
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

/// <summary>La grilla de la terminal: la pantalla, el historial y el cursor, con las operaciones de edición que usa el emulador.</summary>
public sealed class TerminalBuffer
{
    /// <summary>Cuántas marcas combinantes admite una celda sobre su carácter base.</summary>
    public const int MaximoDeMarcasPorCelda = 5;

    /// <summary>La pantalla: una referencia por fila, cada una con al menos <see cref="Columns"/> celdas.</summary>
    private TerminalCell[][] _cells;
    private bool[] _tabs;

    /// <summary>El historial en anillo: la fila más vieja está en <see cref="_primeraDelAnillo"/>.</summary>
    private TerminalCell[][] _anillo = [];
    private int _primeraDelAnillo;
    private int _filasEnAnillo;
    private int _scrollbackLimit;

    private int _cursorX;
    private int _cursorY;

    /// <summary>Crea un búfer vacío del tamaño pedido.</summary>
    /// <param name="columns">Columnas; al menos 1.</param>
    /// <param name="rows">Filas; al menos 1.</param>
    /// <param name="scrollbackLimit">Cuántas líneas guarda el historial.</param>
    public TerminalBuffer(int columns, int rows, int scrollbackLimit = 10_000)
    {
        Columns = Math.Max(1, columns);
        Rows = Math.Max(1, rows);
        ScrollbackLimit = scrollbackLimit;
        _cells = FilasEnBlanco(Rows, Columns);
        _tabs = TabsPorOmision(Columns);
        _vistaHistorial = new VistaFinal(this);
        Clear();
    }

    /// <summary>Cantidad de columnas de la pantalla.</summary>
    public int Columns { get; private set; }

    /// <summary>Cantidad de filas de la pantalla.</summary>
    public int Rows { get; private set; }

    /// <summary>Cuántas celdas guarda una fila de la pantalla, que puede pasar de <see cref="Columns"/>: al angostarse la ventana el texto que sale del borde derecho sigue ahí y vuelve al ensanchar.</summary>
    /// <param name="fila">Fila de la pantalla.</param>
    /// <returns>El largo de la fila guardada.</returns>
    internal int AnchoGuardadoDeLaFila(int fila) => _cells[fila].Length;

    /// <summary>Crea una fila con todas las celdas iguales.</summary>
    /// <param name="ancho">Cuántas celdas tiene la fila.</param>
    /// <param name="relleno">La celda con que se llena.</param>
    /// <returns>La fila nueva.</returns>
    private static TerminalCell[] NuevaFila(int ancho, TerminalCell relleno)
    {
        var fila = new TerminalCell[ancho];
        Array.Fill(fila, relleno);
        return fila;
    }

    /// <summary>Crea las filas de una pantalla vacía.</summary>
    /// <param name="filas">Cuántas filas.</param>
    /// <param name="ancho">Cuántas celdas tiene cada fila.</param>
    /// <returns>Las filas, cada una con celdas vacías.</returns>
    private static TerminalCell[][] FilasEnBlanco(int filas, int ancho)
    {
        var pantalla = new TerminalCell[filas][];

        for (var y = 0; y < filas; y++)
        {
            pantalla[y] = NuevaFila(ancho, TerminalCell.Empty);
        }

        return pantalla;
    }

    /// <summary>Devuelve la fila con al menos el ancho pedido, agregando celdas vacías a la derecha si le faltan.</summary>
    /// <param name="fila">La fila.</param>
    /// <param name="ancho">El ancho mínimo.</param>
    /// <returns>La misma fila si alcanza; si no, una copia más ancha.</returns>
    private static TerminalCell[] ConAnchoMinimo(TerminalCell[] fila, int ancho)
    {
        if (fila.Length >= ancho)
        {
            return fila;
        }

        var ancha = NuevaFila(ancho, TerminalCell.Empty);
        fila.CopyTo(ancha, 0);
        return ancha;
    }

    /// <summary>Tope de líneas del historial: el anillo reserva una referencia por línea de capacidad apenas se asigna.</summary>
    public const int MaximoDeHistorial = 200_000;

    /// <summary>Cuántas líneas guarda el historial, entre 0 y <see cref="MaximoDeHistorial"/>. Al bajarlo se descartan las más viejas.</summary>
    public int ScrollbackLimit
    {
        get => _scrollbackLimit;
        set
        {
            var capacidad = Math.Clamp(value, 0, MaximoDeHistorial);
            _scrollbackLimit = capacidad;

            if (capacidad == _anillo.Length)
            {
                return;
            }

            var conservadas = Math.Min(_filasEnAnillo, capacidad);
            var nuevo = new TerminalCell[capacidad][];

            for (var i = 0; i < conservadas; i++)
            {
                nuevo[i] = FilaDelAnillo(_filasEnAnillo - conservadas + i);
            }

            _anillo = nuevo;
            _primeraDelAnillo = 0;
            _filasEnAnillo = conservadas;
        }
    }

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

    /// <summary>Fila del cursor, desde 0; moverlo cancela el salto pendiente.</summary>
    public int CursorY
    {
        get => _cursorY;
        set
        {
            _cursorY = value;
            WrapPending = false;
        }
    }

    /// <summary>Si el cursor se dibuja.</summary>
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

    /// <summary>El cursor guardado con DECSC, o null si no hay ninguno.</summary>
    public CursorGuardado? Guardado { get; set; }

    /// <summary>El historial de filas que salieron de la pantalla, de la más vieja a la más nueva.</summary>
    public IReadOnlyList<TerminalCell[]> Scrollback => _vistaHistorial;

    private readonly VistaFinal _vistaHistorial;

    /// <summary>El historial de la más vieja a la más nueva, sin copiarlo.</summary>
    private sealed class VistaFinal(TerminalBuffer dueño) : IReadOnlyList<TerminalCell[]>
    {
        public int Count => dueño._filasEnAnillo;

        public TerminalCell[] this[int index] => dueño.FilaDelAnillo(index);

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
    public void ClearScrollback()
    {
        Array.Clear(_anillo);
        _primeraDelAnillo = 0;
        _filasEnAnillo = 0;
    }

    /// <summary>La fila número <paramref name="indice"/> del historial, contando desde la más vieja.</summary>
    /// <param name="indice">Entre 0 y la cantidad de filas guardadas.</param>
    private TerminalCell[] FilaDelAnillo(int indice) =>
        _anillo[(_primeraDelAnillo + indice) % _anillo.Length];

    /// <summary>Se dispara con el texto de cada línea que deja la pantalla y pasa al historial.</summary>
    public event EventHandler<string>? LineaArchivada;

    /// <summary>Cuántas líneas dejaron la pantalla desde que arrancó. Es el origen de la numeración con la que se ancla la selección: no baja al recortarse el historial, sólo al volver filas del historial a la pantalla, y así cada línea conserva su número.</summary>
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

            return _cells[fila].AsSpan(0, Columns).ToArray();
        }

        var indice = linea - PrimeraLineaViva;
        var historial = Scrollback;

        return indice >= 0 && indice < historial.Count ? historial[indice] : null;
    }

    /// <summary>Primera fila de la región de desplazamiento, desde 0.</summary>
    public int ScrollTop { get; set; }

    /// <summary>Última fila de la región de desplazamiento, desde 0, inclusive.</summary>
    public int ScrollBottom { get; set; }

    /// <summary>La celda de una posición de la pantalla, para leerla o cambiarla en el lugar.</summary>
    /// <param name="row">Fila, desde 0.</param>
    /// <param name="column">Columna, desde 0.</param>
    /// <returns>Una referencia a la celda.</returns>
    public ref TerminalCell At(int row, int column) => ref _cells[row][column];

    /// <summary>Las celdas visibles de una fila de la pantalla, sin copiarlas.</summary>
    /// <param name="fila">Fila de la pantalla, entre 0 y <see cref="Rows"/>.</param>
    /// <returns>Una vista que deja de valer si el búfer cambia de tamaño.</returns>
    internal ReadOnlySpan<TerminalCell> FilaDePantalla(int fila) =>
        new(_cells[fila], 0, Columns);

    private TerminalCell Blanco => new()
    {
        Char = ' ',
        Foreground = TerminalCell.DefaultColor,
        Background = FondoDeBorrado,
        Flags = CellFlags.None,
    };

    /// <summary>Borra la pantalla y deja el cursor arriba a la izquierda con la región de desplazamiento completa.</summary>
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

    /// <summary>Rellena de blancos un tramo de una fila; no hace nada si la fila no existe.</summary>
    /// <param name="row">Fila, desde 0.</param>
    /// <param name="fromColumn">Primera columna a borrar, desde 0.</param>
    /// <param name="toColumn">Última columna a borrar, inclusive; con un valor negativo se borra hasta el ancho guardado de la fila.</param>
    public void ClearLine(int row, int fromColumn = 0, int toColumn = -1)
    {
        if (row < 0 || row >= Rows)
        {
            return;
        }

        // Sin columna final se borra hasta el ancho guardado: si no, lo que quedó fuera de la vista reaparecería al ensanchar.
        var hasta = toColumn < 0 ? _cells[row].Length - 1 : Math.Min(toColumn, Columns - 1);
        var desde = Math.Max(0, fromColumn);

        if (desde > hasta)
        {
            return;
        }

        // Borrar media celda de un carácter ancho deja la otra mitad huérfana: se borra entera.
        PartirAncho(row, desde);
        PartirAncho(row, hasta + 1);

        _cells[row].AsSpan(desde, hasta - desde + 1).Fill(Blanco);
    }

    /// <summary>Si la columna cae en la cola de un carácter ancho, borra las dos mitades.</summary>
    private void PartirAncho(int row, int columna)
    {
        if (columna <= 0 || columna >= _cells[row].Length)
        {
            return;
        }

        if ((_cells[row][columna].Flags & CellFlags.WideTail) != 0)
        {
            _cells[row][columna - 1] = Blanco;
            _cells[row][columna] = Blanco;
        }
    }

    /// <summary>Escribe un carácter de una columna en el cursor y avanza.</summary>
    /// <param name="c">El carácter.</param>
    /// <param name="foreground">Color de la letra.</param>
    /// <param name="background">Color del fondo.</param>
    /// <param name="flags">Atributos de la celda.</param>
    public void Write(char c, int foreground, int background, CellFlags flags) =>
        Write(c, null, 1, foreground, background, flags);

    /// <summary>Escribe un carácter en el cursor y avanza.</summary>
    /// <param name="c">El carácter, o el reemplazo para buscar cuando no entra en un <see cref="char"/>.</param>
    /// <param name="extra">El texto completo cuando no entra en un <see cref="char"/>.</param>
    /// <param name="ancho">Columnas que ocupa: 1 o 2.</param>
    /// <param name="foreground">Color de la letra, de la paleta o con <see cref="TerminalCell.RgbFlag"/>.</param>
    /// <param name="background">Color del fondo, de la paleta o con <see cref="TerminalCell.RgbFlag"/>.</param>
    /// <param name="flags">Atributos de la celda.</param>
    public void Write(char c, string? extra, int ancho, int foreground, int background, CellFlags flags)
    {
        if (CursorY < 0 || CursorY >= Rows)
        {
            return;
        }

        ancho = Columns < 2 ? 1 : Math.Clamp(ancho, 1, 2);

        if (WrapPending && AutoWrap)
        {
            SaltarPorAvanceAutomatico();
        }

        // Un ancho que no entra en la última columna salta entero a la línea siguiente.
        if (ancho == 2 && CursorX == Columns - 1)
        {
            if (AutoWrap)
            {
                ClearLine(CursorY, CursorX, CursorX);
                ref var hueco = ref _cells[CursorY][CursorX];
                hueco.Char = '\0';
                hueco.Flags |= CellFlags.ContinuaEnLaSiguiente;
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

        var x = CursorX;
        var colaAlEmpezar = (_cells[CursorY][x].Flags & CellFlags.WideTail) != 0;
        var colaAlTerminar = x + ancho < _cells[CursorY].Length && (_cells[CursorY][x + ancho].Flags & CellFlags.WideTail) != 0;

        if (colaAlEmpezar || colaAlTerminar)
        {
            PartirAncho(CursorY, x);
            PartirAncho(CursorY, x + ancho);
        }

        _cells[CursorY][CursorX] = new TerminalCell
        {
            Char = c,
            Extra = extra,
            Foreground = foreground,
            Background = background,
            Flags = ancho == 2 ? flags | CellFlags.Wide : flags & ~(CellFlags.Wide | CellFlags.WideTail),
        };

        if (ancho == 2)
        {
            _cells[CursorY][CursorX + 1] = new TerminalCell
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

    /// <summary>Escribe un tramo de caracteres de una columna desde el cursor y avanza, con el mismo resultado que escribirlos de a uno.</summary>
    /// <param name="tramo">Caracteres ASCII imprimibles, ya traducidos.</param>
    /// <param name="foreground">Color del texto.</param>
    /// <param name="background">Color del fondo.</param>
    /// <param name="flags">Atributos; los de carácter ancho se ignoran.</param>
    public void WriteAscii(ReadOnlySpan<char> tramo, int foreground, int background, CellFlags flags)
    {
        if (!AutoWrap || InsertMode || Columns < 2)
        {
            foreach (var c in tramo)
            {
                Write(c, null, 1, foreground, background, flags);
            }

            return;
        }

        var plantilla = new TerminalCell
        {
            Foreground = foreground,
            Background = background,
            Flags = flags & ~(CellFlags.Wide | CellFlags.WideTail),
        };

        while (!tramo.IsEmpty && CursorY >= 0 && CursorY < Rows)
        {
            if (WrapPending)
            {
                SaltarPorAvanceAutomatico();
            }

            var x = CursorX;
            var cabe = Math.Min(tramo.Length, Columns - x);

            PartirAncho(CursorY, x);
            PartirAncho(CursorY, x + cabe);

            for (var i = 0; i < cabe; i++)
            {
                ref var celda = ref _cells[CursorY][x + i];
                celda = plantilla;
                celda.Char = tramo[i];
            }

            if (x + cabe >= Columns)
            {
                _cursorX = Columns - 1;
                WrapPending = true;
            }
            else
            {
                CursorX = x + cabe;
            }

            tramo = tramo[cabe..];
        }
    }

    /// <summary>Suma una marca combinante (acento suelto, selector de variante) al último carácter escrito; pasadas <see cref="MaximoDeMarcasPorCelda"/>, se descarta.</summary>
    /// <param name="marca">La marca, como texto: puede ocupar dos <see cref="char"/>.</param>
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

        if ((_cells[CursorY][x].Flags & CellFlags.WideTail) != 0 && x > 0)
        {
            x--;
        }

        ref var celda = ref _cells[CursorY][x];

        if (CantidadDeMarcas(celda.Extra) >= MaximoDeMarcasPorCelda)
        {
            return;
        }

        celda.Extra = (celda.Extra ?? celda.Char.ToString()) + marca;
    }

    /// <summary>Cuántas marcas combinantes lleva el texto de una celda, sin contar el carácter base.</summary>
    /// <param name="texto">El <see cref="TerminalCell.Extra"/> de la celda, o null si no tiene.</param>
    /// <returns>La cantidad de códigos Unicode después del primero.</returns>
    private static int CantidadDeMarcas(string? texto)
    {
        var codigos = 0;

        foreach (var _ in (texto ?? string.Empty).EnumerateRunes())
        {
            codigos++;
        }

        return Math.Max(0, codigos - 1);
    }

    private void CarriageReturnAndLineFeed()
    {
        CursorX = 0;
        LineFeed();
    }

    /// <summary>Marca la fila del cursor como continuada en la de abajo y pasa a ella por el avance automático de línea.</summary>
    private void SaltarPorAvanceAutomatico()
    {
        _cells[CursorY][Columns - 1].Flags |= CellFlags.ContinuaEnLaSiguiente;
        CarriageReturnAndLineFeed();
    }

    /// <summary>Baja el cursor una fila; si está al pie de la región de desplazamiento, desplaza la región hacia arriba.</summary>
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

    /// <summary>Desplaza la región activa hacia arriba; si la región empieza en la primera fila, las filas que salen van al historial.</summary>
    /// <param name="lines">Cuántas filas se desplaza; se recorta al alto de la región.</param>
    public void ScrollUp(int lines = 1)
    {
        var alto = ScrollBottom - ScrollTop + 1;
        lines = Math.Min(lines, alto);

        if (lines <= 0)
        {
            return;
        }

        if (ScrollTop == 0)
        {
            for (var y = 0; y < lines; y++)
            {
                ArchivarFila(y, retiraLaFila: true);
            }
        }

        RotarFilas(ScrollTop, alto, lines);
        LimpiarFilas(ScrollBottom - lines + 1, lines);
    }

    /// <summary>Desplaza la región activa hacia abajo; las filas que entran por arriba quedan en blanco.</summary>
    /// <param name="lines">Cuántas filas se desplaza; se recorta al alto de la región.</param>
    public void ScrollDown(int lines = 1)
    {
        var alto = ScrollBottom - ScrollTop + 1;
        lines = Math.Min(lines, alto);

        if (lines <= 0)
        {
            return;
        }

        RotarFilas(ScrollTop, alto, alto - lines);
        LimpiarFilas(ScrollTop, lines);
    }

    /// <summary>Rota un tramo de filas hacia arriba moviendo sólo referencias: las que salen por el borde superior del tramo quedan al final y ninguna fila queda referenciada dos veces.</summary>
    /// <param name="desde">Primera fila del tramo.</param>
    /// <param name="cantidad">Cuántas filas tiene el tramo; con una o menos no hay nada que rotar.</param>
    /// <param name="corrimiento">Cuántas posiciones suben las filas; se toma módulo <paramref name="cantidad"/>.</param>
    private void RotarFilas(int desde, int cantidad, int corrimiento)
    {
        if (cantidad <= 1)
        {
            return;
        }

        corrimiento %= cantidad;

        if (corrimiento == 0)
        {
            return;
        }

        Array.Reverse(_cells, desde, corrimiento);
        Array.Reverse(_cells, desde + corrimiento, cantidad - corrimiento);
        Array.Reverse(_cells, desde, cantidad);
    }

    /// <summary>Deja en blanco filas consecutivas con el fondo de borrado actual; una fila más ancha que la pantalla se reemplaza por una del ancho actual.</summary>
    /// <param name="desde">Primera fila que se limpia.</param>
    /// <param name="cantidad">Cuántas filas se limpian.</param>
    private void LimpiarFilas(int desde, int cantidad)
    {
        for (var y = desde; y < desde + cantidad; y++)
        {
            if (_cells[y].Length == Columns)
            {
                ClearLine(y);
            }
            else
            {
                _cells[y] = NuevaFila(Columns, Blanco);
            }
        }
    }

    /// <summary>IL: fuera de la región de desplazamiento no hace nada; adentro, deja el cursor en la primera columna.</summary>
    /// <param name="count">Cuántas líneas en blanco se insertan en la fila del cursor.</param>
    public void InsertLines(int count)
    {
        if (CursorY < ScrollTop || CursorY > ScrollBottom)
        {
            return;
        }

        var resto = ScrollBottom - CursorY + 1;
        count = Math.Min(count, resto);

        if (count > 0)
        {
            RotarFilas(CursorY, resto, resto - count);
            LimpiarFilas(CursorY, count);
        }

        CursorX = 0;
    }

    /// <summary>DL: fuera de la región de desplazamiento no hace nada; adentro, deja el cursor en la primera columna.</summary>
    /// <param name="count">Cuántas líneas se borran desde la fila del cursor.</param>
    public void DeleteLines(int count)
    {
        if (CursorY < ScrollTop || CursorY > ScrollBottom)
        {
            return;
        }

        var resto = ScrollBottom - CursorY + 1;
        count = Math.Min(count, resto);

        if (count > 0)
        {
            RotarFilas(CursorY, resto, count);
            LimpiarFilas(ScrollBottom - count + 1, count);
        }

        CursorX = 0;
    }

    /// <summary>DCH. Corre dentro del ancho visible: tomar del ancho guardado traía a la vista texto viejo que había quedado oculto al angostar.</summary>
    /// <param name="count">Cuántas columnas se borran desde el cursor.</param>
    public void DeleteChars(int count)
    {
        var fin = Columns;
        var y = CursorY;

        if (y < 0 || y >= Rows)
        {
            return;
        }

        var continuaba = (_cells[y][fin - 1].Flags & CellFlags.ContinuaEnLaSiguiente) != 0;
        _cells[y][fin - 1].Flags &= ~CellFlags.ContinuaEnLaSiguiente;

        PartirAncho(y, CursorX);
        PartirAncho(y, Math.Min(fin, CursorX + count));

        for (var x = CursorX; x < fin; x++)
        {
            var origen = x + count;
            _cells[y][x] = origen < fin ? _cells[y][origen] : Blanco;
        }

        ConservarContinuacion(y, continuaba);
        WrapPending = false;
    }

    /// <summary>Vuelve a marcar como continuada la última columna visible de una fila cuyas celdas se corrieron dentro de ella.</summary>
    /// <param name="fila">Fila de la pantalla.</param>
    /// <param name="continuaba">Si la fila estaba marcada antes de correr las celdas.</param>
    private void ConservarContinuacion(int fila, bool continuaba)
    {
        if (continuaba)
        {
            _cells[fila][Columns - 1].Flags |= CellFlags.ContinuaEnLaSiguiente;
        }
    }

    /// <summary>Inserta blancos en el cursor y corre el resto de la línea a la derecha; lo que pasa del borde se pierde.</summary>
    /// <param name="count">Cuántas columnas insertar.</param>
    public void InsertChars(int count)
    {
        var fin = Columns;
        var y = CursorY;

        if (y < 0 || y >= Rows)
        {
            return;
        }

        var continuaba = (_cells[y][fin - 1].Flags & CellFlags.ContinuaEnLaSiguiente) != 0;

        PartirAncho(y, CursorX);

        for (var x = fin - 1; x >= CursorX; x--)
        {
            var origen = x - count;
            _cells[y][x] = origen >= CursorX ? _cells[y][origen] : Blanco;
        }

        // Un carácter ancho que quedó partido en el borde derecho se borra.
        if ((_cells[y][fin - 1].Flags & CellFlags.Wide) != 0)
        {
            _cells[y][fin - 1] = Blanco;
        }

        ConservarContinuacion(y, continuaba);
        WrapPending = false;
    }

    /// <summary>ECH: borra sin correr nada.</summary>
    public void EraseChars(int count) =>
        ClearLine(CursorY, CursorX, Math.Min(Columns - 1, CursorX + count - 1));

    /// <summary>Repone las tabulaciones cada ocho columnas.</summary>
    public void ResetTabs() => _tabs = TabsPorOmision(_tabs.Length);

    /// <summary>Pone una tabulación en la columna del cursor.</summary>
    public void SetTab() => _tabs[Math.Clamp(CursorX, 0, _tabs.Length - 1)] = true;

    /// <summary>Quita la tabulación de la columna del cursor.</summary>
    public void ClearTab() => _tabs[Math.Clamp(CursorX, 0, _tabs.Length - 1)] = false;

    /// <summary>Quita todas las tabulaciones.</summary>
    public void ClearAllTabs() => Array.Clear(_tabs);

    /// <summary>Mueve el cursor a la tabulación siguiente, sin pasar de la última columna.</summary>
    /// <param name="veces">Cuántas tabulaciones avanzar.</param>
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

    /// <summary>Mueve el cursor a la tabulación anterior, sin pasar de la primera columna.</summary>
    /// <param name="veces">Cuántas tabulaciones retroceder.</param>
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

    /// <summary>Cambia el tamaño de la pantalla conservando las últimas filas y el ancho de lo escrito; al aumentar las filas trae del final del historial las que alcancen, arriba de la pantalla, y baja el cursor otro tanto.</summary>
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
            ArchivarFila(y, retiraLaFila: true);
        }

        var recuperadas = TraerDelHistorial(rows - Rows);
        var nuevo = new TerminalCell[rows][];

        for (var y = 0; y < rows; y++)
        {
            var origen = y - recuperadas.Length + primera;

            nuevo[y] = y < recuperadas.Length
                ? ConAnchoMinimo(recuperadas[y], columns)
                : origen < Rows
                    ? ConAnchoMinimo(_cells[origen], columns)
                    : NuevaFila(columns, TerminalCell.Empty);
        }

        if (columns > _tabs.Length)
        {
            var tabs = TabsPorOmision(columns);
            Array.Copy(_tabs, tabs, _tabs.Length);
            _tabs = tabs;
        }

        _cells = nuevo;
        Columns = columns;
        Rows = rows;
        CursorX = Math.Min(CursorX, columns - 1);
        CursorY = Math.Clamp(CursorY - primera + recuperadas.Length, 0, rows - 1);
        ScrollTop = 0;
        ScrollBottom = rows - 1;

        if (Guardado is { } g)
        {
            Guardado = g with
            {
                X = Math.Min(g.X, columns - 1),
                Y = Math.Clamp(g.Y - primera + recuperadas.Length, 0, rows - 1),
                WrapPending = false,
            };
        }
    }

    /// <summary>Desde qué fila de la pantalla actual arranca la pantalla nueva al cambiar de alto.</summary>
    /// <param name="filas">Cuántas filas va a tener la pantalla nueva.</param>
    /// <returns>Cuántas filas de arriba salen; las de abajo, con el cursor, son las que se conservan.</returns>
    private int PrimeraFilaQueSobrevive(int filas) =>
        Math.Clamp(CursorY - (filas - 1), 0, Math.Max(0, Rows - filas));

    /// <summary>Si la celda es relleno sin nada que guardar: un blanco con los atributos y los colores por omisión.</summary>
    /// <param name="celda">La celda.</param>
    /// <returns>True si no hay nada que archivar en ella.</returns>
    private static bool EsRelleno(in TerminalCell celda) =>
        celda.Char is (' ' or '\0')
        && celda.Extra is null
        && celda.Flags == CellFlags.None
        && celda.Foreground == TerminalCell.DefaultColor
        && celda.Background == TerminalCell.DefaultColor;

    /// <summary>Las celdas guardadas de una fila de la pantalla, con el ancho guardado, sin copiarlas.</summary>
    /// <param name="fila">Fila de la pantalla.</param>
    /// <returns>Una vista que deja de valer si el búfer cambia de tamaño.</returns>
    private ReadOnlySpan<TerminalCell> FilaGuardada(int fila) => _cells[fila];

    /// <summary>Agrega una fila como la más nueva del historial, sin copiarla.</summary>
    /// <param name="fila">La fila que pasa al historial.</param>
    /// <returns>La fila más vieja, que sale del historial cuando estaba lleno; null si había lugar.</returns>
    private TerminalCell[]? UbicarEnElAnillo(TerminalCell[] fila)
    {
        if (_filasEnAnillo < _anillo.Length)
        {
            _anillo[(_primeraDelAnillo + _filasEnAnillo) % _anillo.Length] = fila;
            _filasEnAnillo++;
            return null;
        }

        var vieja = _anillo[_primeraDelAnillo];

        _anillo[_primeraDelAnillo] = fila;
        _primeraDelAnillo = (_primeraDelAnillo + 1) % _anillo.Length;
        return vieja;
    }

    /// <summary>Pasa una fila de la pantalla al historial sin copiarla y deja en su lugar una en blanco, que reusa la que el historial descarta cuando coincide el ancho.</summary>
    /// <param name="fila">Fila de la pantalla que sale.</param>
    /// <returns>La fila ya ubicada como la más nueva del historial.</returns>
    private TerminalCell[] CederFilaAlAnillo(int fila)
    {
        var cedida = _cells[fila];
        var descartada = UbicarEnElAnillo(cedida);

        if (descartada is not null && descartada.Length == Columns)
        {
            Array.Fill(descartada, Blanco);
            _cells[fila] = descartada;
        }
        else
        {
            _cells[fila] = NuevaFila(Columns, Blanco);
        }

        return cedida;
    }

    /// <summary>Saca la fila más nueva del historial.</summary>
    /// <returns>La fila, que deja de estar en el historial.</returns>
    private TerminalCell[] RetirarUltimaDelAnillo()
    {
        var indice = (_primeraDelAnillo + _filasEnAnillo - 1) % _anillo.Length;
        var fila = _anillo[indice];

        _anillo[indice] = null!;
        _filasEnAnillo--;
        return fila;
    }

    /// <summary>Saca del final del historial hasta la cantidad pedida de filas y baja <see cref="LineasArchivadas"/> otro tanto, para que cada línea conserve su número.</summary>
    /// <param name="maximo">Cuántas filas se quieren; cero o menos no trae ninguna.</param>
    /// <returns>Las filas que había, de la más vieja a la más nueva.</returns>
    private TerminalCell[][] TraerDelHistorial(int maximo)
    {
        var cantidad = Math.Clamp(maximo, 0, _filasEnAnillo);
        var filas = new TerminalCell[cantidad][];

        for (var i = cantidad - 1; i >= 0; i--)
        {
            filas[i] = RetirarUltimaDelAnillo();
        }

        LineasArchivadas -= cantidad;
        return filas;
    }

    /// <summary>Manda una fila de la pantalla al historial, sin el relleno de la derecha; si sigue en la de abajo por el ajuste automático, avisa la línea recién cuando termina, y una línea ya avisada no se avisa dos veces.</summary>
    /// <param name="fila">Fila de la pantalla que se archiva.</param>
    /// <param name="cierraLinea">Si la línea termina con esta fila aunque esté marcada como continuada.</param>
    /// <param name="retiraLaFila">Si la fila sale de la pantalla al archivarse: con contenido hasta la última columna guardada, pasa al historial sin copiarse.</param>
    private void ArchivarFila(int fila, bool cierraLinea = false, bool retiraLaFila = false)
    {
        if (_anillo.Length == 0 && LineaArchivada is null)
        {
            LineasArchivadas++;
            return;
        }

        var guardada = FilaGuardada(fila);

        // Se archiva hasta la última columna con contenido: con 220 columnas y celdas de 24 bytes, el relleno cuesta ~5 KB por línea.
        var ultimaConContenido = 0;

        for (var x = guardada.Length - 1; x > 0; x--)
        {
            if (!EsRelleno(guardada[x]))
            {
                ultimaConContenido = x;
                break;
            }
        }

        var continua = !cierraLinea
            && _anillo.Length > 0
            && ColumnaDeContinuacion(guardada[..(ultimaConContenido + 1)]) >= 0;
        var anteriores = LineaArchivada is not null && !continua ? TextoPendienteDelHistorial() : string.Empty;
        TerminalCell[] salida;

        if (retiraLaFila && _anillo.Length > 0 && ultimaConContenido + 1 == guardada.Length)
        {
            salida = CederFilaAlAnillo(fila);
        }
        else
        {
            salida = FilaParaArchivar(ultimaConContenido + 1);
            guardada[..salida.Length].CopyTo(salida);
        }

        if (cierraLinea && ColumnaDeContinuacion(salida) is >= 0 and var marca)
        {
            salida[marca].Flags &= ~CellFlags.ContinuaEnLaSiguiente;
        }

        var numero = LineasArchivadas++;

        if (!continua && numero >= _lineasAvisadas && LineaArchivada is { } suscriptos)
        {
            _lineasAvisadas = LineasArchivadas;
            suscriptos(this, anteriores + Texto(salida));
        }
    }

    /// <summary>Cuántas líneas, contadas desde el origen de <see cref="LineasArchivadas"/>, ya se avisaron por <see cref="LineaArchivada"/>: las que vuelven del historial a la pantalla no se avisan de nuevo al archivarse otra vez.</summary>
    private int _lineasAvisadas;

    /// <summary>Las líneas de la pantalla que todavía no se avisaron por <see cref="LineaArchivada"/>: las filas que volvieron del historial ya se avisaron y no se repiten; las filas unidas por el ajuste automático son una sola línea, y la primera suma lo que quedó en el historial.</summary>
    /// <returns>Una cadena por línea, sin los blancos del final.</returns>
    public List<string> LineasDePantallaSinAvisar()
    {
        var yaAvisadas = Math.Clamp(_lineasAvisadas - LineasArchivadas, 0, Rows);
        var lineas = new List<string>();
        var linea = new StringBuilder(yaAvisadas > 0 ? string.Empty : TextoPendienteDelHistorial());

        for (var fila = yaAvisadas; fila < Rows; fila++)
        {
            if (AgregarFilaALinea(linea, FilaDePantalla(fila)))
            {
                lineas.Add(linea.ToString().TrimEnd());
                linea.Clear();
            }
        }

        if (linea.Length > 0)
        {
            lineas.Add(linea.ToString().TrimEnd());
        }

        return lineas;
    }

    /// <summary>Manda al historial las filas de la pantalla hasta la última con texto, para que lo que está por borrarse no se pierda; una pantalla igual a la última archivada no se repite.</summary>
    public void ArchivarPantalla()
    {
        var textos = new string[Rows];
        var ultima = -1;

        for (var fila = 0; fila < Rows; fila++)
        {
            textos[fila] = LineText(fila);

            if (textos[fila].Length > 0)
            {
                ultima = fila;
            }
        }

        if (ultima < 0)
        {
            return;
        }

        var contenido = textos[..(ultima + 1)];

        if (_ultimaPantallaArchivada is { } anterior
            && LineasArchivadas == _lineasTrasLaUltimaPantalla
            && anterior.AsSpan().SequenceEqual(contenido))
        {
            return;
        }

        for (var fila = 0; fila <= ultima; fila++)
        {
            ArchivarFila(fila, cierraLinea: fila == ultima);
        }

        _ultimaPantallaArchivada = contenido;
        _lineasTrasLaUltimaPantalla = LineasArchivadas;
    }

    private string[]? _ultimaPantallaArchivada;
    private int _lineasTrasLaUltimaPantalla;

    /// <summary>La columna de la marca de continuación de una fila: la última celda con texto si es la que sigue en la fila de abajo.</summary>
    /// <param name="celdas">Las celdas de la fila, de la pantalla o del historial.</param>
    /// <returns>La columna de la celda marcada, o -1 si la fila no sigue en la de abajo o hay texto después de la marca.</returns>
    public static int ColumnaDeContinuacion(ReadOnlySpan<TerminalCell> celdas)
    {
        for (var x = celdas.Length - 1; x >= 0; x--)
        {
            if ((celdas[x].Flags & CellFlags.ContinuaEnLaSiguiente) != 0)
            {
                return x;
            }

            if (celdas[x].Extra is not null || celdas[x].Char is not (' ' or '\0'))
            {
                return -1;
            }
        }

        return -1;
    }

    /// <summary>Suma a una línea el texto de una fila, cortado en la marca de continuación si la tiene.</summary>
    /// <param name="linea">La línea que se arma.</param>
    /// <param name="celdas">Las celdas de la fila.</param>
    /// <returns>True si la línea termina con esta fila; false si sigue en la de abajo.</returns>
    public static bool AgregarFilaALinea(StringBuilder linea, ReadOnlySpan<TerminalCell> celdas)
    {
        var marca = ColumnaDeContinuacion(celdas);

        linea.Append(Texto(marca >= 0 ? celdas[..(marca + 1)] : celdas));

        return marca < 0;
    }

    /// <summary>El texto de las últimas filas del historial que siguen en la fila de abajo por el ajuste automático.</summary>
    /// <returns>Esas filas unidas, o vacío si la última del historial cerró su línea.</returns>
    public string TextoPendienteDelHistorial()
    {
        var desde = _filasEnAnillo;

        while (desde > 0 && ColumnaDeContinuacion(FilaDelAnillo(desde - 1)) >= 0)
        {
            desde--;
        }

        if (desde == _filasEnAnillo)
        {
            return string.Empty;
        }

        var linea = new StringBuilder();

        for (var i = desde; i < _filasEnAnillo; i++)
        {
            AgregarFilaALinea(linea, FilaDelAnillo(i));
        }

        return linea.ToString();
    }

    /// <summary>Hace lugar en el historial para una fila nueva; con el historial lleno, sale la más vieja y se reusa si mide igual.</summary>
    /// <param name="largo">Cuántas celdas va a tener la fila.</param>
    /// <returns>La fila, ya ubicada como la más nueva del historial, para llenar.</returns>
    private TerminalCell[] FilaParaArchivar(int largo)
    {
        if (_anillo.Length == 0)
        {
            return new TerminalCell[largo];
        }

        if (_filasEnAnillo < _anillo.Length)
        {
            var nueva = new TerminalCell[largo];
            _anillo[(_primeraDelAnillo + _filasEnAnillo) % _anillo.Length] = nueva;
            _filasEnAnillo++;
            return nueva;
        }

        var vieja = _anillo[_primeraDelAnillo];
        var salida = vieja.Length == largo ? vieja : new TerminalCell[largo];

        _anillo[_primeraDelAnillo] = salida;
        _primeraDelAnillo = (_primeraDelAnillo + 1) % _anillo.Length;
        return salida;
    }

    /// <summary>El texto de una fila tal como se copiaría: sin colas de anchos y con los caracteres completos.</summary>
    /// <param name="celdas">Las celdas de una fila o de un tramo.</param>
    public static string Texto(ReadOnlySpan<TerminalCell> celdas)
    {
        var sb = new StringBuilder(celdas.Length);

        foreach (var celda in celdas)
        {
            celda.AppendTo(sb);
        }

        return sb.ToString();
    }

    /// <summary>El texto de una fila tal como se copiaría, con la columna de la que sale cada carácter.</summary>
    /// <param name="celdas">Las celdas de la fila.</param>
    /// <returns>El texto y, para cada carácter del texto, la columna de su celda.</returns>
    public static (string Texto, int[] Columnas) TextoConColumnas(ReadOnlySpan<TerminalCell> celdas)
    {
        var sb = new StringBuilder(celdas.Length);
        var columnas = new List<int>(celdas.Length);

        for (var x = 0; x < celdas.Length; x++)
        {
            var antes = sb.Length;
            celdas[x].AppendTo(sb);

            for (var i = antes; i < sb.Length; i++)
            {
                columnas.Add(x);
            }
        }

        return (sb.ToString(), columnas.ToArray());
    }

    /// <summary>El texto de una fila de la pantalla, sin los blancos del final.</summary>
    /// <param name="row">Fila de la pantalla.</param>
    /// <returns>El texto, o vacío si la fila no existe.</returns>
    public string LineText(int row) =>
        row < 0 || row >= Rows ? string.Empty : Texto(FilaDePantalla(row)).TrimEnd();
}
