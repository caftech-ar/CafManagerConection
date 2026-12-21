using System.Runtime.Versioning;
using System.Text;

namespace CafManagerConection.Terminal;

/// <summary>Tamaño del terminal en celdas.</summary>
/// <param name="Columns">Columnas.</param>
/// <param name="Rows">Filas.</param>
public readonly record struct TerminalSize(int Columns, int Rows);

/// <summary>Control de terminal: dibuja el búfer y traduce el teclado y el mouse.</summary>
[SupportedOSPlatform("windows")]
public sealed class TerminalControl : Control
{
    private readonly VtEmulator _emulator;
    /// <summary>La pantalla que se ve: la principal o, con vim o less, la alternativa.</summary>
    private TerminalBuffer _buffer => _emulator.Buffer;
    private TerminalPalette _palette = TerminalPalette.Dark;

    private Font _font;
    private int _cellWidth;
    private int _cellHeight;

    private int _scrollOffset;
    private bool _cursorOn = true;
    private readonly System.Windows.Forms.Timer _blink;

    private Point? _selectionStart;
    private Point? _selectionEnd;

    private bool _seleccionRectangular;

    private bool _seleccionPorClics;

    internal Action<string> EscribirEnPortapapeles = texto => Clipboard.SetText(texto);

    internal Func<string?> LeerDelPortapapeles =
        () => Clipboard.ContainsText() ? Clipboard.GetText() : null;

    private readonly NavegadorDeBusqueda _busqueda = new();
    private string _textoBuscado = string.Empty;

    /// <summary>Las líneas archivadas cuando se buscó: las que llegaron después pueden reusar una fila del historial y no llevan resaltado.</summary>
    private int _lineasArchivadasAlBuscar;

    private readonly Dictionary<TerminalCell[], List<int>> _indicesPorLineaHistorial = [];

    private readonly Dictionary<int, List<int>> _indicesPorFilaPantalla = [];

    private ContextMenuStrip? _menu;

    /// <summary>Crea el control con su emulador, listo para recibir la salida del servidor.</summary>
    public TerminalControl()
    {
        SetStyle(
            ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.ResizeRedraw |
            ControlStyles.UserPaint |
            ControlStyles.Selectable, true);

        TabStop = true;
        _font = new Font("Cascadia Mono", 10f);
        _emulator = new VtEmulator(new TerminalBuffer(80, 24));
        _emulator.Updated += (_, _) => SafeInvalidate();
        _emulator.ResponseRequested += (_, data) => UserInput?.Invoke(this, data);

        MeasureCell();

        _blink = new System.Windows.Forms.Timer { Interval = 530 };
        _blink.Tick += (_, _) =>
        {
            _cursorOn = !_emulator.CursorParpadea || !_cursorOn;
            InvalidateCursor();
        };
    }

    public event EventHandler<byte[]>? UserInput;

    public event EventHandler<TerminalSize>? SizeChangedInCells;

    /// <summary>Se dispara con cada línea que deja la pantalla y pasa al historial; la pantalla alternativa no llega acá.</summary>
    public event EventHandler<string>? LineaArchivada
    {
        add => _emulator.Principal.LineaArchivada += value;
        remove => _emulator.Principal.LineaArchivada -= value;
    }

    /// <summary>Lo que hay ahora en la pantalla principal, sin el historial: la alternativa de vim o less no es salida que se guarde.</summary>
    public IEnumerable<string> LineasEnPantalla
    {
        get
        {
            var principal = _emulator.Principal;

            for (var fila = 0; fila < principal.Rows; fila++)
            {
                yield return principal.LineText(fila);
            }
        }
    }

    public int Columns => _buffer.Columns;

    public int Rows => _buffer.Rows;

    public string? Title => _emulator.Title;

    public void ApplyTheme(bool dark, string fontFamily, int fontSize, int scrollback)
    {
        _palette = TerminalPalette.For(dark);
        BackColor = _palette.Background;

        var nueva = new Font(fontFamily, fontSize);
        if (nueva.Name != _font.Name || Math.Abs(nueva.Size - _font.Size) > 0.01f)
        {
            DescartarVariantes();
            _font.Dispose();
            _font = nueva;
            MeasureCell();
            RecalculateGrid();
        }
        else
        {
            nueva.Dispose();
        }

        // Va a la principal: con vim abierto _buffer es la alternativa, y le daba historial a la pantalla que no debe tenerlo.
        _emulator.Principal.ScrollbackLimit = scrollback;
        Invalidate();
    }

    internal const float ZoomMinimo = 6f;

    internal const float ZoomMaximo = 32f;

    public float TamanoDeLetra => _font.Size;

    public bool Zoom(float puntos)
    {
        var destino = Math.Clamp(_font.Size + puntos, ZoomMinimo, ZoomMaximo);

        if (Math.Abs(destino - _font.Size) < 0.01f)
        {
            return false;
        }

        var nueva = new Font(_font.Name, destino);

        DescartarVariantes();
        _font.Dispose();
        _font = nueva;

        MeasureCell();
        RecalculateGrid();
        Invalidate();

        return true;
    }

    public void Write(ReadOnlyMemory<byte> data)
    {
        if (IsDisposed || Disposing)
        {
            return;
        }

        if (InvokeRequired)
        {
            BeginInvoke(() => WriteCore(data));
        }
        else
        {
            WriteCore(data);
        }
    }

    private void WriteCore(ReadOnlyMemory<byte> data)
    {
        _emulator.Write(data.Span);

        _scrollOffset = 0;
        AjustarSeleccionAlHistorial();
    }

    /// <summary>Recorta la selección a lo que el historial todavía guarda; si se fue entera, la suelta.</summary>
    private void AjustarSeleccionAlHistorial()
    {
        if (_selectionStart is not { } a || _selectionEnd is not { } b)
        {
            return;
        }

        var primera = _buffer.PrimeraLineaViva;

        if (Math.Max(a.Y, b.Y) < primera)
        {
            LimpiarSeleccion();
            return;
        }

        if (a.Y < primera)
        {
            _selectionStart = new Point(0, primera);
        }

        if (b.Y < primera)
        {
            _selectionEnd = new Point(0, primera);
        }
    }

    private void MeasureCell()
    {
        // Se mide una fila de 20 caracteres y se divide: el margen de un carácter aislado, por 80 columnas, corre el texto varios caracteres.
        const string muestra = "MMMMMMMMMMMMMMMMMMMM";
        var size = TextRenderer.MeasureText(
            muestra, _font, new Size(int.MaxValue, int.MaxValue),
            TextFormatFlags.NoPadding);

        _cellWidth = Math.Max(1, size.Width / muestra.Length);
        _cellHeight = Math.Max(1, size.Height);
    }

    private void RecalculateGrid()
    {
        if (_cellWidth <= 0 || _cellHeight <= 0 || Width <= 0 || Height <= 0)
        {
            return;
        }

        var columnas = Math.Max(20, Width / _cellWidth);
        var filas = Math.Max(4, Height / _cellHeight);

        if (columnas == _buffer.Columns && filas == _buffer.Rows)
        {
            return;
        }

        _emulator.Resize(columnas, filas);
        SizeChangedInCells?.Invoke(this, new TerminalSize(columnas, filas));
        Invalidate();
    }

    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        RecalculateGrid();
    }

    protected override void OnGotFocus(EventArgs e)
    {
        base.OnGotFocus(e);

        if (_emulator.ReportarFoco)
        {
            UserInput?.Invoke(this, "\x1b[I"u8.ToArray());
        }

        _cursorOn = true;
        _blink.Start();
        InvalidateCursor();
    }

    /// <summary>Al perder el foco deja de parpadear, suelta los botones reportados y se lo avisa a la aplicación si lo pidió.</summary>
    /// <param name="e">El evento.</param>
    protected override void OnLostFocus(EventArgs e)
    {
        base.OnLostFocus(e);
        _blink.Stop();
        SoltarBotonesReportados(todos: true);

        if (_emulator.ReportarFoco)
        {
            UserInput?.Invoke(this, "\x1b[O"u8.ToArray());
        }

        InvalidateCursor();
    }

    /// <summary>Dibuja las filas visibles con sus resaltados, el cursor y la barra de desplazamiento.</summary>
    /// <param name="e">Dónde dibujar.</param>
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        var clip = e.ClipRectangle;

        g.Clear(_palette.Background);

        var desplazado = Math.Min(_scrollOffset, _buffer.Scrollback.Count);

        var filaDesde = _cellHeight > 0 ? Math.Max(0, clip.Top / _cellHeight) : 0;
        var filaHasta = _cellHeight > 0
            ? Math.Min(_buffer.Rows - 1, (clip.Bottom - 1) / _cellHeight)
            : _buffer.Rows - 1;

        try
        {
            for (var fila = filaDesde; fila <= filaHasta; fila++)
            {
                DibujarFila(g, fila, desplazado);
            }

            DrawCursor(g, desplazado);

            if (clip.IntersectsWith(CanalDeDesplazamiento))
            {
                DrawBarraDesplazamiento(g);
            }
        }
        finally
        {
            DescartarPinceles();
        }
    }

    private readonly Dictionary<int, SolidBrush> _pinceles = [];

    /// <summary>El pincel de un color para el pintado en curso; se reusa hasta que el pintado termina.</summary>
    /// <param name="color">El color, comparado por su valor ARGB.</param>
    private SolidBrush Pincel(Color color)
    {
        if (!_pinceles.TryGetValue(color.ToArgb(), out var pincel))
        {
            pincel = new SolidBrush(color);
            _pinceles[color.ToArgb()] = pincel;
        }

        return pincel;
    }

    /// <summary>Libera los pinceles del pintado que terminó.</summary>
    private void DescartarPinceles()
    {
        foreach (var pincel in _pinceles.Values)
        {
            pincel.Dispose();
        }

        _pinceles.Clear();
    }

    private const int AnchoBarra = 9;

    private const int AltoMinimoPulgar = 26;

    private bool _arrastrandoBarra;
    private int _agarreEnPulgar;

    internal int TotalFilasDesplazables => _buffer.Scrollback.Count + _buffer.Rows;

    internal bool HayBarraDeDesplazamiento => _buffer.Scrollback.Count > 0 && Height > 0;

    internal Rectangle CanalDeDesplazamiento => new(Width - AnchoBarra, 0, AnchoBarra, Height);

    internal Rectangle PulgarDeDesplazamiento
    {
        get
        {
            var historial = _buffer.Scrollback.Count;
            var total = TotalFilasDesplazables;

            var alto = Math.Max(
                AltoMinimoPulgar,
                (int)Math.Round(Height * (_buffer.Rows / (double)total)));

            alto = Math.Min(alto, Height);

            var recorrido = Height - alto;
            var primeraVisible = historial - Math.Min(_scrollOffset, historial);

            var y = historial == 0
                ? 0
                : (int)Math.Round(recorrido * (primeraVisible / (double)historial));

            return new Rectangle(Width - AnchoBarra, y, AnchoBarra, alto);
        }
    }

    private void DrawBarraDesplazamiento(Graphics g)
    {
        if (!HayBarraDeDesplazamiento)
        {
            return;
        }

        using var canal = new SolidBrush(Color.FromArgb(34, _palette.Foreground));
        using var tinta = new SolidBrush(
            Color.FromArgb(_arrastrandoBarra ? 185 : 120, _palette.Foreground));

        g.FillRectangle(canal, CanalDeDesplazamiento);

        var pulgar = PulgarDeDesplazamiento;
        pulgar.Inflate(-2, 0);

        var antes = g.SmoothingMode;
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;

        using (var camino = Redondeado(pulgar, pulgar.Width / 2))
        {
            g.FillPath(tinta, camino);
        }

        g.SmoothingMode = antes;
    }

    private static System.Drawing.Drawing2D.GraphicsPath Redondeado(Rectangle r, int radio)
    {
        var camino = new System.Drawing.Drawing2D.GraphicsPath();
        var d = Math.Max(1, radio) * 2;

        if (d >= r.Height || d >= r.Width)
        {
            camino.AddRectangle(r);
            return camino;
        }

        camino.AddArc(r.X, r.Y, d, d, 180, 90);
        camino.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        camino.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        camino.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        camino.CloseFigure();

        return camino;
    }

    /// <summary>Desplaza el historial para que el pulgar de la barra quede a esa altura.</summary>
    /// <param name="arriba">Borde de arriba del pulgar, en píxeles del control.</param>
    internal void DesplazarPorPulgar(int arriba)
    {
        var historial = _buffer.Scrollback.Count;
        var recorrido = Height - PulgarDeDesplazamiento.Height;

        if (historial == 0 || recorrido <= 0)
        {
            return;
        }

        LimpiarSeleccion();

        var proporcion = Math.Clamp(arriba / (double)recorrido, 0, 1);
        var primeraVisible = (int)Math.Round(proporcion * historial);

        _scrollOffset = Math.Clamp(historial - primeraVisible, 0, historial);
        Invalidate();
    }

    /// <summary>Dibuja una fila de la vista, sea del historial o de la pantalla según cuánto se desplazó.</summary>
    /// <param name="g">Superficie de dibujo.</param>
    /// <param name="pantallaFila">Fila de la vista, desde arriba.</param>
    /// <param name="desplazado">Cuántas filas del historial se ven arriba.</param>
    private void DibujarFila(Graphics g, int pantallaFila, int desplazado)
    {
        var y = pantallaFila * _cellHeight;
        var desdeHistorial = desplazado - pantallaFila;

        if (desdeHistorial > 0)
        {
            var historial = _buffer.Scrollback;
            var indice = historial.Count - desdeHistorial;

            if (indice < 0 || indice >= historial.Count)
            {
                return;
            }

            var linea = historial[indice];
            var anteriorALaBusqueda = _buffer.PrimeraLineaViva + indice < _lineasArchivadasAlBuscar;
            var indices = anteriorALaBusqueda ? _indicesPorLineaHistorial.GetValueOrDefault(linea) : null;

            DrawCells(g, linea, y, pantallaFila, esHistorial: true, indices);
            return;
        }

        var fila = pantallaFila - desplazado;

        if (fila >= 0 && fila < _buffer.Rows)
        {
            var indices = _emulator.EnPantallaAlternativa ? null : _indicesPorFilaPantalla.GetValueOrDefault(fila);

            DrawCells(g, _buffer.FilaDePantalla(fila), y, pantallaFila, esHistorial: false, indices);
        }
    }

    /// <summary>Dibuja las celdas de una fila por tramos de igual presentación, con selección y coincidencias.</summary>
    /// <param name="g">Superficie de dibujo.</param>
    /// <param name="linea">Las celdas de la fila.</param>
    /// <param name="y">Coordenada vertical de la fila.</param>
    /// <param name="pantallaFila">Fila de la vista, para la selección.</param>
    /// <param name="esHistorial">Si la fila es del historial, que se dibuja desvanecido.</param>
    /// <param name="indicesAqui">Índices de las coincidencias de búsqueda de esta fila, o null si no hay.</param>
    private void DrawCells(
        Graphics g, ReadOnlySpan<TerminalCell> linea, int y, int pantallaFila, bool esHistorial, List<int>? indicesAqui)
    {
        (bool Coincide, bool EsActual) Resaltado(int columna)
        {
            if (indicesAqui is null)
            {
                return (false, false);
            }

            foreach (var indice in indicesAqui)
            {
                var coincidencia = _busqueda.Coincidencias[indice];

                if (columna >= coincidencia.Columna && columna < coincidencia.Columna + coincidencia.Longitud)
                {
                    return (true, indice == _busqueda.IndiceActual);
                }
            }

            return (false, false);
        }

        var x = 0;

        while (x < linea.Length)
        {
            var inicio = x;
            var celda = linea[x];

            var seleccionado = EstaSeleccionado(pantallaFila, x);
            var resaltado = Resaltado(x);

            while (x < linea.Length
                   && MismaPresentacion(linea[x], celda)
                   && EstaSeleccionado(pantallaFila, x) == seleccionado
                   && Resaltado(x) == resaltado)
            {
                x++;
            }

            var frente = _palette.Resolve(celda.Foreground, false, celda.Flags);
            var fondo = _palette.Resolve(celda.Background, true, celda.Flags);

            if (((celda.Flags & CellFlags.Inverse) != 0) ^ seleccionado)
            {
                (frente, fondo) = (fondo, frente);
            }

            if ((celda.Flags & CellFlags.Dim) != 0)
            {
                frente = TerminalPalette.Mezclar(fondo, frente, 160 / 255.0);
            }

            var desvanecido = esHistorial;

            if (resaltado.Coincide)
            {
                fondo = resaltado.EsActual ? _palette.FondoCoincidenciaActual : _palette.FondoCoincidencia;
                frente = _palette.TextoSobreCoincidencia;
                desvanecido = false;
            }

            var rect = new Rectangle(inicio * _cellWidth, y, (x - inicio) * _cellWidth, _cellHeight);

            if (fondo != _palette.Background)
            {
                g.FillRectangle(Pincel(fondo), rect);
            }

            if ((celda.Flags & CellFlags.Hidden) != 0)
            {
                continue;
            }

            var tinta = desvanecido ? TerminalPalette.Mezclar(fondo, frente, 210 / 255.0) : frente;
            var fuente = FuenteCon(celda.Flags);

            DibujarTramo(g, linea, inicio, x, y, fuente, tinta);

            // Subrayado y tachado se trazan sobre el tramo entero: con la fuente quedaban cortados en los espacios y en lo que se dibuja de a un carácter.
            if ((celda.Flags & (CellFlags.Underline | CellFlags.Strike)) != 0)
            {
                var trazo = Pincel(tinta);
                var grosor = Math.Max(1, _cellHeight / 16);

                if ((celda.Flags & CellFlags.Underline) != 0)
                {
                    g.FillRectangle(trazo, rect.X, rect.Bottom - (2 * grosor), rect.Width, grosor);
                }

                if ((celda.Flags & CellFlags.Strike) != 0)
                {
                    g.FillRectangle(trazo, rect.X, rect.Y + (_cellHeight / 2), rect.Width, grosor);
                }
            }
        }
    }

    /// <summary>Dibuja un tramo de igual presentación: lo que la fuente cubre va como una sola cadena y lo demás, cada carácter en su columna.</summary>
    /// <param name="g">Superficie de dibujo.</param>
    /// <param name="linea">Las celdas de la fila.</param>
    /// <param name="desde">Primera columna del tramo.</param>
    /// <param name="hasta">Columna siguiente a la última del tramo.</param>
    /// <param name="y">Coordenada vertical de la fila.</param>
    /// <param name="fuente">Fuente con el estilo del tramo.</param>
    /// <param name="tinta">Color del texto.</param>
    private void DibujarTramo(Graphics g, ReadOnlySpan<TerminalCell> linea, int desde, int hasta, int y, Font fuente, Color tinta)
    {
        const TextFormatFlags formato = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix;

        var largo = hasta - desde;
        Span<char> cadena = largo <= 512 ? stackalloc char[largo] : new char[largo];
        var hayCubiertos = false;
        var hayAparte = false;

        for (var i = 0; i < largo; i++)
        {
            var c = linea[desde + i];

            if (CubiertoPorLaFuente(c))
            {
                cadena[i] = c.Char;
                hayCubiertos |= c.Char != ' ';
            }
            else
            {
                cadena[i] = ' ';
                hayAparte |= !EsVacia(c);
            }
        }

        if (hayCubiertos)
        {
            TextRenderer.DrawText(g, cadena, fuente, new Point(desde * _cellWidth, y), tinta, formato);
        }

        if (!hayAparte)
        {
            return;
        }

        for (var i = desde; i < hasta; i++)
        {
            var c = linea[i];

            if (CubiertoPorLaFuente(c) || EsVacia(c))
            {
                continue;
            }

            var ancho = (c.Flags & CellFlags.Wide) != 0 ? 2 : 1;
            var celda = new Rectangle(i * _cellWidth, y, _cellWidth * ancho, _cellHeight);

            if (c.Extra is null && DibujoDeCaja.Dibujar(g, c.Char, celda, tinta, Pincel))
            {
                continue;
            }

            TextRenderer.DrawText(
                g, c.Extra ?? c.Char.ToString(), fuente, celda, tinta,
                formato | TextFormatFlags.HorizontalCenter | TextFormatFlags.Top);
        }
    }

    /// <summary>Si la celda se puede dibujar dentro de una cadena sin correr las columnas que siguen: de U+0020 a U+017F, sin controles.</summary>
    /// <param name="c">La celda.</param>
    private static bool CubiertoPorLaFuente(TerminalCell c) =>
        c.Extra is null
        && c.Char is (>= ' ' and < '\x7f') or (>= '\u00a0' and <= '\u017f')
        && (c.Flags & (CellFlags.Wide | CellFlags.WideTail)) == 0;

    /// <summary>Si la celda no dibuja nada: un blanco, un nulo o la segunda mitad de un carácter ancho.</summary>
    /// <param name="c">La celda.</param>
    private static bool EsVacia(TerminalCell c) =>
        (c.Flags & CellFlags.WideTail) != 0 || (c.Extra is null && c.Char is ' ' or '\0');

    private readonly Dictionary<FontStyle, Font> _variantes = [];

    private Font FuenteCon(CellFlags flags)
    {
        var estilo = FontStyle.Regular;
        if (flags.HasFlag(CellFlags.Bold)) { estilo |= FontStyle.Bold; }
        if (flags.HasFlag(CellFlags.Italic)) { estilo |= FontStyle.Italic; }

        if (estilo == FontStyle.Regular)
        {
            return _font;
        }

        if (!_variantes.TryGetValue(estilo, out var fuente))
        {
            fuente = new Font(_font, estilo);
            _variantes[estilo] = fuente;
        }

        return fuente;
    }

    private void DescartarVariantes()
    {
        foreach (var fuente in _variantes.Values)
        {
            fuente.Dispose();
        }

        _variantes.Clear();
    }

    private static bool MismaPresentacion(TerminalCell a, TerminalCell b) =>
        a.Foreground == b.Foreground && a.Background == b.Background
        && (a.Flags & ~(CellFlags.Wide | CellFlags.WideTail)) == (b.Flags & ~(CellFlags.Wide | CellFlags.WideTail));

    private Rectangle RectanguloDelCursor()
    {
        var x = Math.Clamp(_buffer.CursorX, 0, _buffer.Columns - 1);
        var y = Math.Clamp(_buffer.CursorY, 0, _buffer.Rows - 1);
        var ancho = _buffer.At(y, x).Flags.HasFlag(CellFlags.Wide) ? 2 : 1;

        return new Rectangle(x * _cellWidth, y * _cellHeight, _cellWidth * ancho, _cellHeight);
    }

    /// <summary>Dibuja el cursor con la forma pedida; nada si está oculto o se está mirando el historial.</summary>
    /// <param name="g">Dónde dibujar.</param>
    /// <param name="desplazado">Cuántas líneas se subió en el historial.</param>
    private void DrawCursor(Graphics g, int desplazado)
    {
        if (!_buffer.CursorVisible || desplazado > 0)
        {
            return;
        }

        var rect = RectanguloDelCursor();

        // Sin foco se dibuja el contorno, como PuTTY: así se ve dónde quedó el cursor al volver.
        if (!Focused)
        {
            using var pluma = new Pen(_palette.Foreground);
            g.DrawRectangle(pluma, rect.X, rect.Y, rect.Width - 1, rect.Height - 1);
            return;
        }

        if (!_cursorOn)
        {
            return;
        }

        var brush = Pincel(_palette.Foreground);

        switch (_emulator.FormaDeCursor)
        {
            case FormaDeCursor.Subrayado:
                g.FillRectangle(brush, rect.X, rect.Bottom - 2, rect.Width, 2);
                return;

            case FormaDeCursor.Barra:
                g.FillRectangle(brush, rect.X, rect.Y, 2, rect.Height);
                return;
        }

        g.FillRectangle(brush, rect);

        var bajo = _buffer.At(Math.Clamp(_buffer.CursorY, 0, _buffer.Rows - 1), Math.Clamp(_buffer.CursorX, 0, _buffer.Columns - 1));

        if ((bajo.Flags & (CellFlags.Hidden | CellFlags.WideTail)) != 0)
        {
            return;
        }

        if (bajo.Extra is null && DibujoDeCaja.Dibujar(g, bajo.Char, rect, _palette.Background, Pincel))
        {
            return;
        }

        TextRenderer.DrawText(
            g, bajo.Extra ?? bajo.Char.ToString(), FuenteCon(bajo.Flags), rect, _palette.Background,
            TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.HorizontalCenter | TextFormatFlags.Top);
    }

    private void InvalidateCursor()
    {
        if (!IsHandleCreated || _cellWidth <= 0)
        {
            return;
        }

        var rect = RectanguloDelCursor();
        rect.Inflate(1, 1);
        Invalidate(rect);
    }

    private void SafeInvalidate()
    {
        if (IsDisposed || !IsHandleCreated)
        {
            return;
        }

        if (InvokeRequired)
        {
            BeginInvoke(Invalidate);
        }
        else
        {
            Invalidate();
        }
    }

    protected override bool IsInputKey(Keys keyData) => true;

    public event EventHandler? PidioDiagnostico;

    public event EventHandler? PidioPaleta;

    public event EventHandler? PidioBusqueda;

    /// <summary>Combinaciones que la aplicación se queda en lugar de mandarlas al servidor.</summary>
    internal enum AccionDeTeclado
    {
        AlServidor,
        Diagnostico,
        Buscar,
        Copiar,
        Pegar,
        SeleccionarLoVisible,
        Paleta,
        ZoomMas,
        ZoomMenos,
        ZoomDeOrigen,
        HistorialPaginaArriba,
        HistorialPaginaAbajo,
        HistorialLineaArriba,
        HistorialLineaAbajo,
        HistorialAlPrincipio,
        HistorialAlFinal,
    }

    internal static AccionDeTeclado DecidirTeclado(Keys tecla, bool control, bool shift, bool alt)
    {
        if (alt)
        {
            return AccionDeTeclado.AlServidor;
        }

        if (tecla == Keys.F12 && !control && !shift)
        {
            return AccionDeTeclado.Diagnostico;
        }

        if (tecla == Keys.Insert)
        {
            return (control, shift) switch
            {
                (true, false) => AccionDeTeclado.Copiar,
                (false, true) => AccionDeTeclado.Pegar,
                _ => AccionDeTeclado.AlServidor,
            };
        }

        if (control && shift)
        {
            switch (tecla)
            {
                case Keys.C: return AccionDeTeclado.Copiar;
                case Keys.V: return AccionDeTeclado.Pegar;
                case Keys.A: return AccionDeTeclado.SeleccionarLoVisible;
                case Keys.P: return AccionDeTeclado.Paleta;
                case Keys.F: return AccionDeTeclado.Buscar;

                case Keys.PageUp or Keys.Home: return AccionDeTeclado.HistorialAlPrincipio;
                case Keys.PageDown or Keys.End: return AccionDeTeclado.HistorialAlFinal;
            }
        }

        if (shift && !control && tecla is Keys.PageUp or Keys.PageDown)
        {
            return tecla == Keys.PageUp
                ? AccionDeTeclado.HistorialPaginaArriba
                : AccionDeTeclado.HistorialPaginaAbajo;
        }

        if (control && !shift && tecla is Keys.PageUp or Keys.PageDown)
        {
            return tecla == Keys.PageUp
                ? AccionDeTeclado.HistorialLineaArriba
                : AccionDeTeclado.HistorialLineaAbajo;
        }

        if (control)
        {
            switch (tecla)
            {
                case Keys.Add or Keys.Oemplus: return AccionDeTeclado.ZoomMas;
                case Keys.Subtract or Keys.OemMinus: return AccionDeTeclado.ZoomMenos;
                case Keys.D0 or Keys.NumPad0: return AccionDeTeclado.ZoomDeOrigen;
            }
        }

        return AccionDeTeclado.AlServidor;
    }

    /// <summary>Traduce la tecla a lo que espera el servidor y la manda; las que son de Windows siguen de largo.</summary>
    /// <param name="e">La tecla y sus modificadoras.</param>
    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (!KeyboardMapper.DebeIrAlServidor(e.KeyCode, e.Control, e.Alt, e.Shift))
        {
            return;
        }

        var accion = DecidirTeclado(e.KeyCode, e.Control, e.Shift, e.Alt);

        if (accion != AccionDeTeclado.AlServidor)
        {
            Ejecutar(accion);
            e.Handled = e.SuppressKeyPress = true;
            return;
        }

        var bytes = KeyboardMapper.Map(
            e.KeyCode, e.Control, e.Alt, e.Shift,
            _emulator.ApplicationCursorKeys, _emulator.TecladoNumericoEnModoAplicacion);

        // Alt sola (no AltGr, que llega como Ctrl+Alt) es Meta: ESC y el carácter que daría la tecla sin Alt.
        if (bytes is null && e.Alt && !e.Control && CaracterDeLaTecla(e.KeyCode, e.Shift) is { } texto)
        {
            bytes = KeyboardMapper.MapText(texto, alt: true);
        }

        if (bytes is not null)
        {
            UserInput?.Invoke(this, bytes);
            e.Handled = e.SuppressKeyPress = true;
            VolverAlFinal();
        }
    }

    /// <summary>Lo que escribiría la tecla con el diseño de teclado actual, sin Alt ni Ctrl.</summary>
    /// <param name="tecla">La tecla apretada.</param>
    /// <param name="shift">Si Shift está apretada.</param>
    /// <returns>El texto, o null si la tecla no escribe nada.</returns>
    private static string? CaracterDeLaTecla(Keys tecla, bool shift)
    {
        var estado = new byte[256];

        if (shift)
        {
            estado[(int)Keys.ShiftKey] = 0x80;
        }

        if (Control.IsKeyLocked(Keys.CapsLock))
        {
            estado[(int)Keys.CapsLock] = 0x01;
        }

        var salida = new StringBuilder(8);
        var layout = NativeMethods.GetKeyboardLayout(0);
        var escaneo = NativeMethods.MapVirtualKeyEx((uint)tecla, 0, layout);

        // El bit 2 de los flags evita que ToUnicodeEx altere el estado de las teclas muertas.
        var n = NativeMethods.ToUnicodeEx((uint)tecla, escaneo, estado, salida, salida.Capacity, 4, layout);

        if (n <= 0)
        {
            return null;
        }

        var texto = salida.ToString(0, n);

        return texto.Length > 0 && !char.IsControl(texto[0]) ? texto : null;
    }

    private static class NativeMethods
    {
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        public static extern IntPtr GetKeyboardLayout(uint idThread);

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        public static extern uint MapVirtualKeyEx(uint uCode, uint uMapType, IntPtr dwhkl);

        [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        public static extern int ToUnicodeEx(
            uint wVirtKey, uint wScanCode, byte[] lpKeyState, StringBuilder pwszBuff, int cchBuff, uint wFlags, IntPtr dwhkl);
    }

    /// <summary>Al teclear, la vista vuelve a lo último, como en PuTTY.</summary>
    private void VolverAlFinal()
    {
        if (_scrollOffset != 0)
        {
            _scrollOffset = 0;
            Invalidate();
        }
    }

    private void Ejecutar(AccionDeTeclado accion)
    {
        var pagina = Math.Max(1, _buffer.Rows - 1);

        switch (accion)
        {
            case AccionDeTeclado.Diagnostico: PidioDiagnostico?.Invoke(this, EventArgs.Empty); break;
            case AccionDeTeclado.Buscar: PidioBusqueda?.Invoke(this, EventArgs.Empty); break;
            case AccionDeTeclado.Paleta: PidioPaleta?.Invoke(this, EventArgs.Empty); break;
            case AccionDeTeclado.Copiar: CopySelection(); break;
            case AccionDeTeclado.Pegar: Paste(); break;
            case AccionDeTeclado.SeleccionarLoVisible: SelectAll(); break;
            case AccionDeTeclado.ZoomMas: AvisarZoom(Zoom(1f)); break;
            case AccionDeTeclado.ZoomMenos: AvisarZoom(Zoom(-1f)); break;
            case AccionDeTeclado.ZoomDeOrigen: PidioZoomDeOrigen?.Invoke(this, EventArgs.Empty); break;
            case AccionDeTeclado.HistorialPaginaArriba: DesplazarElHistorial(pagina); break;
            case AccionDeTeclado.HistorialPaginaAbajo: DesplazarElHistorial(-pagina); break;
            case AccionDeTeclado.HistorialLineaArriba: DesplazarElHistorial(1); break;
            case AccionDeTeclado.HistorialLineaAbajo: DesplazarElHistorial(-1); break;
            case AccionDeTeclado.HistorialAlPrincipio: DesplazarElHistorial(int.MaxValue / 2); break;
            case AccionDeTeclado.HistorialAlFinal: DesplazarElHistorial(int.MinValue / 2); break;
        }
    }

    internal void AvisarZoom(bool cambio)
    {
        if (cambio)
        {
            CambioElZoom?.Invoke(this, TamanoDeLetra);
        }
    }

    public event EventHandler? PidioZoomDeOrigen;

    protected override void OnKeyPress(KeyPressEventArgs e)
    {
        if (char.IsControl(e.KeyChar))
        {
            return;
        }

        UserInput?.Invoke(this, KeyboardMapper.MapText(e.KeyChar, alt: false));
        e.Handled = true;
        VolverAlFinal();
    }

    // Con la barra y el punto entre los separadores, /etc/nginx/nginx.conf se partiría al doble clic en vez de seleccionarse entero.
    private const string Separadores = " \t\"'`()[]{}<>,;|*!?$&^#\\";

    /// <summary>Si el carácter forma parte de una palabra para el doble clic.</summary>
    /// <param name="c">El carácter.</param>
    /// <returns>False para los separadores y la celda vacía.</returns>
    internal static bool EsDePalabra(char c) => !Separadores.Contains(c) && c != '\0';

    /// <summary>Si la celda de esa columna forma parte de una palabra; la segunda mitad de un ancho cuenta como su carácter.</summary>
    /// <param name="linea">La línea.</param>
    /// <param name="x">La columna.</param>
    private static bool EsCeldaDePalabra(TerminalCell[] linea, int x)
    {
        var celda = (linea[x].Flags & CellFlags.WideTail) != 0 && x > 0 ? linea[x - 1] : linea[x];

        return celda.Extra is not null || EsDePalabra(celda.Char);
    }

    /// <summary>Las columnas de la palabra que contiene una columna, para el doble clic.</summary>
    /// <param name="linea">La línea.</param>
    /// <param name="columna">La columna del clic.</param>
    /// <returns>Primera y última columna; las dos iguales si ahí no hay palabra.</returns>
    internal static (int Inicio, int Fin) LimitesDePalabra(TerminalCell[] linea, int columna)
    {
        if (linea.Length == 0)
        {
            return (0, 0);
        }

        var c = Math.Clamp(columna, 0, linea.Length - 1);

        if (!EsCeldaDePalabra(linea, c))
        {
            return (c, c);
        }

        var inicio = c;
        while (inicio > 0 && EsCeldaDePalabra(linea, inicio - 1))
        {
            inicio--;
        }

        var fin = c;
        while (fin < linea.Length - 1 && EsCeldaDePalabra(linea, fin + 1))
        {
            fin++;
        }

        return (inicio, fin);
    }

    internal static int UltimaColumnaConTexto(TerminalCell[] linea)
    {
        for (var i = linea.Length - 1; i >= 0; i--)
        {
            if (linea[i].Char is not (' ' or '\0'))
            {
                return i;
            }
        }

        return 0;
    }

    private long _ultimoClic;
    private Point _puntoDelClic;
    private int _clicsSeguidos;

    private int ContarClics(Point celda)
    {
        var ahora = Environment.TickCount64;

        var seguido = ahora - _ultimoClic <= SystemInformation.DoubleClickTime
                      && celda == _puntoDelClic;

        _clicsSeguidos = seguido ? _clicsSeguidos + 1 : 1;
        _ultimoClic = ahora;
        _puntoDelClic = celda;

        return _clicsSeguidos;
    }

    /// <summary>Empieza a arrastrar la barra, reporta el clic a la aplicación que pidió el mouse o empieza una selección.</summary>
    /// <param name="e">El botón y dónde.</param>
    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        Focus();

        if (e.Button == MouseButtons.Left
            && HayBarraDeDesplazamiento
            && CanalDeDesplazamiento.Contains(e.Location))
        {
            var pulgar = PulgarDeDesplazamiento;

            if (pulgar.Contains(e.Location))
            {
                _arrastrandoBarra = true;
                _agarreEnPulgar = e.Y - pulgar.Y;
            }
            else
            {
                _arrastrandoBarra = true;
                _agarreEnPulgar = pulgar.Height / 2;
                DesplazarPorPulgar(e.Y - _agarreEnPulgar);
            }

            Invalidate();
            return;
        }

        var shift = ModifierKeys.HasFlag(Keys.Shift);
        var control = ModifierKeys.HasFlag(Keys.Control);

        // Con la aplicación pidiendo el mouse (mc, htop, vim con mouse=a) el clic es de ella; Shift lo
        // recupera para seleccionar, como en xterm y PuTTY.
        if (ReportaMouse)
        {
            if (!shift && BotonDe(e.Button) is { } boton)
            {
                LimpiarSeleccion();

                if (!_botonesReportados.Contains(boton))
                {
                    _botonesReportados.Add(boton);
                }

                ReportarMouse(EventoDeMouse.Presion, boton, e.Location);
                return;
            }

            shift = false;
        }

        var clics = e.Button == MouseButtons.Left ? ContarClics(ToCell(e.Location)) : 1;

        switch (DecidirMouse(e.Button, shift, control, clics))
        {
            case AccionDeMouse.EmpezarSeleccion:
                _selectionStart = ToCell(e.Location);
                _selectionEnd = _selectionStart;
                _seleccionRectangular = control;
                _seleccionPorClics = false;
                Invalidate();
                break;

            case AccionDeMouse.ExtenderSeleccion:
                _selectionStart ??= ToCell(e.Location);
                _selectionEnd = ToCell(e.Location);
                _seleccionPorClics = false;
                Invalidate();
                break;

            case AccionDeMouse.SeleccionarPalabra:
                SeleccionarPalabra(ToCell(e.Location));
                break;

            case AccionDeMouse.SeleccionarLinea:
                SeleccionarLinea(ToCell(e.Location));
                break;

            case AccionDeMouse.Pegar:
                Paste();
                break;

            case AccionDeMouse.Menu:
                MostrarMenu(e.Location);
                break;
        }
    }

    private readonly List<BotonDeMouse> _botonesReportados = [];
    private readonly AcumuladorDeRueda _rueda = new();
    private Point _ultimaCeldaReportada = new(-1, -1);

    /// <summary>La aplicación pidió el mouse y se está viendo la pantalla en vivo, no el historial.</summary>
    private bool ReportaMouse => _emulator.ModoDeMouse != ModoDeMouse.Ninguno && _scrollOffset == 0;

    private static BotonDeMouse? BotonDe(MouseButtons boton) => boton switch
    {
        MouseButtons.Left => BotonDeMouse.Izquierdo,
        MouseButtons.Middle => BotonDeMouse.Medio,
        MouseButtons.Right => BotonDeMouse.Derecho,
        _ => null,
    };

    private Point CeldaDePantalla(Point p) => new(
        Math.Clamp(p.X / Math.Max(1, _cellWidth), 0, _buffer.Columns - 1),
        Math.Clamp(p.Y / Math.Max(1, _cellHeight), 0, _buffer.Rows - 1));

    private void ReportarMouse(EventoDeMouse evento, BotonDeMouse boton, Point punto)
    {
        var celda = CeldaDePantalla(punto);
        _ultimaCeldaReportada = celda;

        var bytes = ReporteDeMouse.Armar(
            _emulator.ModoDeMouse, _emulator.CodificacionDeMouse, evento, boton,
            celda.X, celda.Y,
            ModifierKeys.HasFlag(Keys.Shift), ModifierKeys.HasFlag(Keys.Alt), ModifierKeys.HasFlag(Keys.Control));

        if (bytes is not null)
        {
            UserInput?.Invoke(this, bytes);
        }
    }

    /// <summary>Qué hace cada botón del mouse dentro del área de texto.</summary>
    internal enum AccionDeMouse
    {
        Ninguna,
        EmpezarSeleccion,
        ExtenderSeleccion,
        SeleccionarPalabra,
        SeleccionarLinea,
        Pegar,
        Menu,
    }

    internal static AccionDeMouse DecidirMouse(MouseButtons boton, bool shift, bool control, int clics)
    {
        switch (boton)
        {
            case MouseButtons.Left:
                if (shift)
                {
                    return AccionDeMouse.ExtenderSeleccion;
                }

                return clics switch
                {
                    2 => AccionDeMouse.SeleccionarPalabra,
                    >= 3 => AccionDeMouse.SeleccionarLinea,
                    _ => AccionDeMouse.EmpezarSeleccion,
                };

            case MouseButtons.Middle:
                return AccionDeMouse.ExtenderSeleccion;

            case MouseButtons.Right:
                return control ? AccionDeMouse.Menu : AccionDeMouse.Pegar;

            default:
                return AccionDeMouse.Ninguna;
        }
    }

    /// <summary>Mueve la barra o la selección en curso, o reporta el movimiento a la aplicación que lo pidió.</summary>
    /// <param name="e">Dónde está el mouse.</param>
    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);

        Cursor = HayBarraDeDesplazamiento && CanalDeDesplazamiento.Contains(e.Location)
            ? Cursors.Default
            : Cursors.IBeam;

        if (_arrastrandoBarra)
        {
            DesplazarPorPulgar(e.Y - _agarreEnPulgar);
            return;
        }

        if (ReportaMouse && (_botonesReportados.Count > 0 || e.Button == MouseButtons.None))
        {
            // Sólo al cambiar de celda: el movimiento en píxeles inundaba el canal.
            if (CeldaDePantalla(e.Location) != _ultimaCeldaReportada)
            {
                var arrastrado = _botonesReportados.Count > 0 ? _botonesReportados[0] : BotonDeMouse.Ninguno;
                ReportarMouse(EventoDeMouse.Movimiento, arrastrado, e.Location);
            }

            return;
        }

        if (e.Button == MouseButtons.Left && _selectionStart is not null)
        {
            AcompanarSeleccion(e.Y);

            _selectionEnd = ToCell(e.Location);
            Invalidate();
        }
    }

    private void AcompanarSeleccion(int y)
    {
        if (y < 0)
        {
            ScrollBy(1 + (-y / Math.Max(1, _cellHeight)));
        }
        else if (y > Height)
        {
            ScrollBy(-(1 + ((y - Height) / Math.Max(1, _cellHeight))));
        }
    }

    /// <summary>Termina el arrastre de la barra o la selección, o reporta el suelte a la aplicación.</summary>
    /// <param name="e">El botón y dónde.</param>
    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);

        if (_arrastrandoBarra)
        {
            _arrastrandoBarra = false;
            Invalidate();
            return;
        }

        if (BotonDe(e.Button) is { } suelto && _botonesReportados.Remove(suelto))
        {
            if (ReportaMouse)
            {
                ReportarMouse(EventoDeMouse.Suelte, suelto, e.Location);
            }

            return;
        }

        if (e.Button is MouseButtons.Left or MouseButtons.Middle)
        {
            TerminarSeleccion();
        }
    }

    /// <summary>Cierra la selección en curso y la copia; un clic sin arrastre la descarta.</summary>
    internal void TerminarSeleccion()
    {
        if (_selectionStart is not { } a || _selectionEnd is not { } b)
        {
            return;
        }

        if (a == b && !_seleccionPorClics)
        {
            LimpiarSeleccion();
            return;
        }

        CopySelection();
    }

    /// <summary>Informa el suelte de los botones que la aplicación cree apretados cuando el suelte real no va a llegar.</summary>
    /// <param name="todos">Soltarlos todos; si no, sólo los que ya no están apretados.</param>
    private void SoltarBotonesReportados(bool todos)
    {
        var apretados = MouseButtons;

        foreach (var boton in _botonesReportados.ToArray())
        {
            var fisico = boton switch
            {
                BotonDeMouse.Izquierdo => MouseButtons.Left,
                BotonDeMouse.Medio => MouseButtons.Middle,
                BotonDeMouse.Derecho => MouseButtons.Right,
                _ => MouseButtons.None,
            };

            if (!todos && (apretados & fisico) != 0)
            {
                continue;
            }

            _botonesReportados.Remove(boton);

            if (ReportaMouse)
            {
                ReportarMouse(EventoDeMouse.Suelte, boton, PointToClient(MousePosition));
            }
        }
    }

    /// <summary>Si se perdió la captura, suelta los botones que se le habían reportado a la aplicación.</summary>
    /// <param name="e">El evento.</param>
    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        base.OnMouseCaptureChanged(e);

        if (!Capture)
        {
            SoltarBotonesReportados(todos: false);
        }
    }

    /// <summary>La rueda va a la aplicación si pidió el mouse o está en pantalla alternativa; si no, desplaza el historial.</summary>
    /// <param name="e">El giro.</param>
    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);

        var giro = _rueda.Sumar(e.Delta);

        if (giro == 0)
        {
            return;
        }

        var arriba = giro > 0;
        var muescas = Math.Abs(giro);

        if (ModifierKeys.HasFlag(Keys.Control))
        {
            if (Zoom(arriba ? muescas : -muescas))
            {
                CambioElZoom?.Invoke(this, TamanoDeLetra);
            }

            return;
        }

        if (!ModifierKeys.HasFlag(Keys.Shift))
        {
            if (ReportaMouse)
            {
                for (var i = 0; i < muescas; i++)
                {
                    ReportarMouse(EventoDeMouse.Presion, arriba ? BotonDeMouse.RuedaArriba : BotonDeMouse.RuedaAbajo, e.Location);
                }

                return;
            }

            // La pantalla alternativa no tiene historial: la rueda se vuelve flechas, y less, man o vim se desplazan.
            if (_emulator.EnPantallaAlternativa)
            {
                UserInput?.Invoke(this, KeyboardMapper.FlechasDeRueda(arriba, 3 * muescas, _emulator.ApplicationCursorKeys));
                return;
            }
        }

        DesplazarElHistorial(arriba ? 3 * muescas : -3 * muescas);
    }

    /// <summary>Desplaza el historial a pedido del usuario, soltando la selección que hubiera.</summary>
    /// <param name="lineas">Cuántas líneas subir, o bajar si es negativo.</param>
    internal void DesplazarElHistorial(int lineas)
    {
        // Va acá y no en ScrollBy: AcompanarSeleccion también lo llama, y ahí la selección se extiende.
        LimpiarSeleccion();
        ScrollBy(lineas);
    }

    public event EventHandler<float>? CambioElZoom;

    private void SeleccionarPalabra(Point celda)
    {
        var linea = _buffer.PorNumero(celda.Y);

        if (linea is null)
        {
            return;
        }

        var (inicio, fin) = LimitesDePalabra(linea, celda.X);

        _selectionStart = new Point(inicio, celda.Y);
        _selectionEnd = new Point(fin, celda.Y);
        _seleccionRectangular = false;
        _seleccionPorClics = true;

        Invalidate();
    }

    private void SeleccionarLinea(Point celda)
    {
        var linea = _buffer.PorNumero(celda.Y);

        if (linea is null)
        {
            return;
        }

        _selectionStart = new Point(0, celda.Y);
        _selectionEnd = new Point(UltimaColumnaConTexto(linea), celda.Y);
        _seleccionRectangular = false;
        _seleccionPorClics = true;

        Invalidate();
    }

    private bool HaySeleccion => _selectionStart is not null && _selectionEnd is not null;

    private bool HayTextoParaPegar()
    {
        try
        {
            return !string.IsNullOrEmpty(LeerDelPortapapeles());
        }
        catch (System.Runtime.InteropServices.ExternalException)
        {
            return false;
        }
    }

    private void LimpiarSeleccion()
    {
        _selectionStart = null;
        _selectionEnd = null;
        _seleccionRectangular = false;
        _seleccionPorClics = false;
        Invalidate();
    }

    public void SelectAll()
    {
        _selectionStart = new Point(0, NumeroDeLinea(0));
        _selectionEnd = new Point(_buffer.Columns - 1, NumeroDeLinea(_buffer.Rows - 1));
        _seleccionRectangular = false;
        _seleccionPorClics = true;
        Invalidate();
    }

    private void MostrarMenu(Point donde)
    {
        _menu?.Dispose();

        var menu = new ContextMenuStrip
        {
            BackColor = _palette.Background,
            ForeColor = _palette.Foreground,
            ShowImageMargin = false,

            Renderer = new MenuOscuro(_palette),
            Font = new Font("Segoe UI", 9f),
        };

        void Agregar(string texto, string atajo, bool habilitado, Action accion)
        {
            var item = new ToolStripMenuItem(texto)
            {
                ShortcutKeyDisplayString = atajo,
                Enabled = habilitado,
            };

            item.Click += (_, _) => accion();
            menu.Items.Add(item);
        }

        Agregar("Copiar", "Ctrl+Ins", HaySeleccion, () =>
        {
            CopySelection();
            LimpiarSeleccion();
        });

        Agregar("Pegar", "Shift+Ins", HayTextoParaPegar(), Paste);
        menu.Items.Add(new ToolStripSeparator());
        Agregar("Seleccionar lo visible", "Ctrl+Shift+A", true, SelectAll);

        _menu = menu;
        menu.Show(this, donde);
    }

    /// <summary>Orden de lectura: primero por fila, después por columna.</summary>
    private static bool Precede(Point a, Point b) =>
        a.Y < b.Y || (a.Y == b.Y && a.X <= b.X);

    /// <summary>Punto del mouse a celda seleccionable: la Y es número de línea, no fila de pantalla.</summary>
    /// <param name="p">Punto en píxeles dentro del control.</param>
    private Point ToCell(Point p) => new(
        Math.Clamp(p.X / Math.Max(1, _cellWidth), 0, _buffer.Columns - 1),
        NumeroDeLinea(Math.Clamp(p.Y / Math.Max(1, _cellHeight), 0, _buffer.Rows - 1)));

    /// <summary>Qué línea muestra una fila de la pantalla. Anclar la selección acá es lo que la deja sobrevivir al desplazamiento.</summary>
    /// <param name="pantallaFila">Fila visible, de 0 a <c>Rows - 1</c>.</param>
    private int NumeroDeLinea(int pantallaFila) =>
        _buffer.LineasArchivadas
        - Math.Min(_scrollOffset, _buffer.Scrollback.Count)
        + pantallaFila;

    /// <summary>En qué fila de la pantalla cae una línea; fuera de rango si no se ve.</summary>
    /// <param name="linea">Número de línea.</param>
    private int FilaDeLinea(int linea) =>
        linea
        - _buffer.LineasArchivadas
        + Math.Min(_scrollOffset, _buffer.Scrollback.Count);

    // Pintado y copia resolvían la selección por separado y se copiaba algo distinto de lo marcado.
    internal static (int Desde, int Hasta)? TramoDeFila(
        int fila, Point inicio, Point fin, int ultimaColumna, bool rectangular)
    {
        if (fila < inicio.Y || fila > fin.Y)
        {
            return null;
        }

        if (rectangular)
        {
            return (Math.Min(inicio.X, fin.X), Math.Max(inicio.X, fin.X));
        }

        var desde = fila == inicio.Y ? inicio.X : 0;
        var hasta = fila == fin.Y ? fin.X : ultimaColumna;

        return (desde, hasta);
    }

    private bool EstaSeleccionado(int fila, int columna)
    {
        if (_selectionStart is not { } a || _selectionEnd is not { } b)
        {
            return false;
        }

        var (inicio, fin) = Precede(a, b) ? (a, b) : (b, a);

        var tramo = TramoDeFila(
            NumeroDeLinea(fila), inicio, fin, _buffer.Columns - 1, _seleccionRectangular);

        return tramo is { } t && columna >= t.Desde && columna <= t.Hasta;
    }

    public string SelectedText
    {
        get
        {
            if (_selectionStart is not { } a || _selectionEnd is not { } b)
            {
                return string.Empty;
            }

            return ArmarTexto(Precede(a, b) ? (a, b) : (b, a));
        }
    }

    public void CopySelection()
    {
        var texto = SelectedText;

        if (texto.Length == 0)
        {
            return;
        }

        try
        {
            EscribirEnPortapapeles(texto);
        }
        catch (System.Runtime.InteropServices.ExternalException)
        {
        }
    }

    public void ScrollBy(int lineas)
    {
        _scrollOffset = Math.Clamp(_scrollOffset + lineas, 0, _buffer.Scrollback.Count);
        Invalidate();
    }

    public int TotalCoincidencias => _busqueda.Total;

    public int CoincidenciaActual => _busqueda.Posicion;

    /// <summary>Busca un texto en la pantalla principal y su historial, resalta las coincidencias y muestra la última.</summary>
    /// <param name="texto">Lo buscado; vacío limpia la búsqueda.</param>
    public void Buscar(string texto)
    {
        _textoBuscado = texto;
        _lineasArchivadasAlBuscar = _emulator.Principal.LineasArchivadas;
        _busqueda.Establecer(BuscadorDeTerminal.Buscar(_emulator.Principal, texto));
        IndexarCoincidencias();

        if (_busqueda.Actual is { } actual)
        {
            DesplazarACoincidencia(actual);
        }

        Invalidate();
    }

    public void BusquedaSiguiente()
    {
        if (_busqueda.Siguiente() is { } coincidencia)
        {
            DesplazarACoincidencia(coincidencia);
        }

        Invalidate();
    }

    public void BusquedaAnterior()
    {
        if (_busqueda.Anterior() is { } coincidencia)
        {
            DesplazarACoincidencia(coincidencia);
        }

        Invalidate();
    }

    private void IndexarCoincidencias()
    {
        _indicesPorLineaHistorial.Clear();
        _indicesPorFilaPantalla.Clear();

        var coincidencias = _busqueda.Coincidencias;

        for (var i = 0; i < coincidencias.Count; i++)
        {
            var coincidencia = coincidencias[i];

            if (coincidencia.LineaHistorial is { } linea)
            {
                if (!_indicesPorLineaHistorial.TryGetValue(linea, out var lista))
                {
                    lista = [];
                    _indicesPorLineaHistorial[linea] = lista;
                }

                lista.Add(i);
            }
            else
            {
                if (!_indicesPorFilaPantalla.TryGetValue(coincidencia.Fila, out var lista))
                {
                    lista = [];
                    _indicesPorFilaPantalla[coincidencia.Fila] = lista;
                }

                lista.Add(i);
            }
        }
    }

    /// <summary>Desplaza la vista hasta que la coincidencia quede a la vista.</summary>
    /// <param name="coincidencia">La coincidencia elegida.</param>
    private void DesplazarACoincidencia(TerminalCoincidencia coincidencia)
    {
        if (coincidencia.LineaHistorial is { } linea)
        {
            var scrollback = _buffer.Scrollback;
            var indice = -1;
            var hasta = Math.Min(scrollback.Count, _lineasArchivadasAlBuscar - _buffer.PrimeraLineaViva);

            for (var i = 0; i < hasta; i++)
            {
                if (ReferenceEquals(scrollback[i], linea))
                {
                    indice = i;
                    break;
                }
            }

            if (indice < 0)
            {
                return;
            }

            _scrollOffset = Math.Clamp(scrollback.Count - indice, 0, scrollback.Count);
        }
        else
        {
            _scrollOffset = 0;
        }
    }

    /// <summary>El historial y la pantalla principal como texto, para guardarlo; la pantalla alternativa queda afuera.</summary>
    public string TextoCompleto
    {
        get
        {
            var principal = _emulator.Principal;
            var sb = new StringBuilder();

            foreach (var linea in principal.Scrollback)
            {
                sb.AppendLine(TerminalBuffer.Texto(linea).TrimEnd(' '));
            }

            foreach (var linea in LineasEnPantalla)
            {
                sb.AppendLine(linea);
            }

            return sb.ToString().TrimEnd() + Environment.NewLine;
        }
    }

    /// <summary>Cuántas líneas guarda el historial de la pantalla principal.</summary>
    public int LineasDeHistorial => _emulator.Principal.Scrollback.Count;

    /// <summary>Descarta el historial de la pantalla principal; lo que está en pantalla no se toca.</summary>
    public void BorrarHistorial()
    {
        _emulator.Principal.ClearScrollback();
        _scrollOffset = 0;
        LimpiarSeleccion();
        Invalidate();
    }

    public void Restablecer()
    {
        _emulator.Reset();
        _scrollOffset = 0;
        LimpiarSeleccion();
        Invalidate();
    }

    /// <summary>El texto de un rango de la selección, una línea por fila y sin los espacios del final.</summary>
    /// <param name="rango">Inicio y fin, en columna y número de línea.</param>
    /// <returns>El texto con saltos de línea.</returns>
    private string ArmarTexto((Point Inicio, Point Fin) rango)
    {
        var (inicio, fin) = rango;
        var sb = new StringBuilder();

        // Recorre líneas y no filas de pantalla: la selección puede abarcar lo que ya no se ve.
        for (var numero = inicio.Y; numero <= fin.Y; numero++)
        {
            var linea = _buffer.PorNumero(numero);

            if (linea is null)
            {
                continue;
            }

            if (TramoDeFila(numero, inicio, fin, linea.Length - 1, _seleccionRectangular)
                is not { } tramo)
            {
                continue;
            }

            var desde = Math.Max(0, tramo.Desde);
            var hasta = Math.Min(tramo.Hasta, linea.Length - 1);

            if (desde < linea.Length && (linea[desde].Flags & CellFlags.WideTail) != 0 && desde > 0)
            {
                desde--;
            }

            if (desde <= hasta)
            {
                sb.Append(TerminalBuffer.Texto(linea.AsSpan(desde, hasta - desde + 1)).TrimEnd(' '));
            }

            if (numero < fin.Y)
            {
                sb.AppendLine();
            }
        }

        return sb.ToString().TrimEnd();
    }

    public event EventHandler<ConfirmacionDePegado>? PidioConfirmarPegado;

    public sealed class ConfirmacionDePegado(int lineas) : EventArgs
    {
        public int Lineas { get; } = lineas;

        public bool Aceptado { get; set; } = true;
    }

    /// <summary>Normaliza CRLF a CR; sin esto cada línea pegada llega duplicada.</summary>
    internal static string NormalizarPegado(string texto) =>
        texto.Replace("\r\n", "\r").Replace('\n', '\r');

    internal static int ContarLineas(string normalizado) =>
        normalizado.TrimEnd('\r').Count(c => c == '\r') + 1;

    internal static byte[] ArmarPegado(string normalizado, bool bracketed) =>
        Encoding.UTF8.GetBytes(bracketed ? $"\x1b[200~{normalizado}\x1b[201~" : normalizado);

    public void Paste()
    {
        string? crudo;

        try
        {
            crudo = LeerDelPortapapeles();
        }
        catch (System.Runtime.InteropServices.ExternalException)
        {
            return;
        }

        if (string.IsNullOrEmpty(crudo))
        {
            return;
        }

        var texto = NormalizarPegado(crudo);
        var bracketed = _emulator.BracketedPaste;

        if (!bracketed && ContarLineas(texto) > 1)
        {
            var pregunta = new ConfirmacionDePegado(ContarLineas(texto));
            PidioConfirmarPegado?.Invoke(this, pregunta);

            if (!pregunta.Aceptado)
            {
                return;
            }
        }

        UserInput?.Invoke(this, ArmarPegado(texto, bracketed));
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _blink.Stop();
            _blink.Dispose();
            DescartarVariantes();
            _font.Dispose();
            _menu?.Dispose();
        }

        base.Dispose(disposing);
    }
}
