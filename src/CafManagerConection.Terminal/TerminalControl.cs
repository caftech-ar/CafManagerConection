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

    private readonly Dictionary<TerminalCell[], List<(int Indice, int Columna, int Longitud)>> _indicesPorLineaHistorial = [];

    private readonly Dictionary<int, List<(int Indice, int Columna, int Longitud)>> _indicesPorFilaPantalla = [];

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
        _font = ElectorDeFuente.Crear("Cascadia Mono", 10f);
        _emulator = new VtEmulator(new TerminalBuffer(80, 24));
        _emulator.Updated += (_, _) => SafeInvalidate();
        _emulator.ResponseRequested += (_, data) => UserInput?.Invoke(this, data);
        _emulator.Campana += (_, _) => Destellar();
        _emulator.TituloCambiado += (_, titulo) => TituloCambiado?.Invoke(this, LimpiarTitulo(titulo));
        _emulator.CopiaPedida += (_, texto) => CopiarAlPortapapeles(texto);

        PublicarEnElHiloCreador = PublicarConElContexto;

        _cesion.Tick += (_, _) =>
        {
            _cesion.Stop();
            EjecutarDrenaje();
        };

        _destello.Tick += (_, _) =>
        {
            _destello.Stop();
            _destelloActivo = false;
            Invalidate();
        };

        _demoraDeLaBusqueda.Tick += (_, _) => ActualizarBusquedaPendiente();

        MeasureCell();

        _blink = new System.Windows.Forms.Timer { Interval = 530 };
        _blink.Tick += (_, _) =>
        {
            _cursorOn = !_emulator.CursorParpadea || !_cursorOn;
            InvalidateCursor();
        };
    }

    /// <summary>Se dispara con los bytes que el usuario manda al servidor: teclas, pegado y respuestas del emulador.</summary>
    public event EventHandler<byte[]>? UserInput;

    /// <summary>Se dispara cuando el control cambia de tamaño en celdas.</summary>
    public event EventHandler<TerminalSize>? SizeChangedInCells;

    /// <summary>Se dispara con cada línea que deja la pantalla y pasa al historial; la pantalla alternativa no llega acá.</summary>
    public event EventHandler<string>? LineaArchivada
    {
        add => _emulator.Principal.LineaArchivada += value;
        remove => _emulator.Principal.LineaArchivada -= value;
    }

    /// <summary>Lo que hay ahora en la pantalla principal, sin el historial: la alternativa de vim o less no es salida que se guarde; las filas unidas por el ajuste automático son una sola línea, y la primera suma lo que ya pasó al historial.</summary>
    public IEnumerable<string> LineasEnPantalla
    {
        get => _emulator.Principal.LineasDePantallaSinAvisar();
    }

    /// <summary>Cantidad de columnas de la pantalla.</summary>
    public int Columns => _buffer.Columns;

    /// <summary>Cantidad de filas de la pantalla.</summary>
    public int Rows => _buffer.Rows;

    /// <summary>Si la vista se queda sobre lo que el usuario lee cuando llega salida nueva, en lugar de volver al final; por omisión se queda, y apagarlo da el comportamiento de xterm.</summary>
    [System.ComponentModel.Browsable(false)]
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool ConservarDesplazamiento { get; set; } = true;

    /// <summary>Cuántas filas del historial se subió la vista; 0 si sigue la salida en vivo.</summary>
    internal int FilasDesplazadas => Math.Min(_scrollOffset, _buffer.Scrollback.Count);

    /// <summary>El título que pidió la aplicación remota, o null si no pidió ninguno.</summary>
    public string? Title => _emulator.Title;

    /// <summary>Aplica la paleta, la fuente y el tamaño del historial; si la fuente pedida no está o no es de ancho fijo, usa una de ancho fijo.</summary>
    /// <param name="dark">Si la paleta es la oscura.</param>
    /// <param name="fontFamily">El nombre de la fuente pedida.</param>
    /// <param name="fontSize">El tamaño en puntos.</param>
    /// <param name="scrollback">Cuántas líneas guarda el historial de la pantalla principal.</param>
    public void ApplyTheme(bool dark, string fontFamily, int fontSize, int scrollback)
    {
        _palette = TerminalPalette.For(dark);
        BackColor = _palette.Background;

        var nueva = ElectorDeFuente.Crear(fontFamily, fontSize);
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
        AcotarElDesplazamiento();
        Invalidate();
    }

    internal const float ZoomMinimo = 6f;

    internal const float ZoomMaximo = 32f;

    /// <summary>Tamaño de la fuente en puntos.</summary>
    public float TamanoDeLetra => _font.Size;

    /// <summary>El nombre de la familia de la fuente en uso, que no es la pedida si ésta no servía para la grilla.</summary>
    internal string NombreDeLaFuente => _font.Name;

    /// <summary>El ancho en píxeles de una columna de la grilla.</summary>
    internal int AnchoDeCelda => _cellWidth;

    /// <summary>Cambia el tamaño de la letra dentro de los límites del zoom, conservando la fuente elegida.</summary>
    /// <param name="puntos">Cuántos puntos sumar al tamaño actual; negativo para achicar.</param>
    /// <returns>True si el tamaño cambió; false si ya estaba en el límite.</returns>
    public bool Zoom(float puntos)
    {
        var destino = Math.Clamp(_font.Size + puntos, ZoomMinimo, ZoomMaximo);

        if (Math.Abs(destino - _font.Size) < 0.01f)
        {
            return false;
        }

        var nueva = ElectorDeFuente.Crear(_font.Name, destino);

        DescartarVariantes();
        _font.Dispose();
        _font = nueva;

        MeasureCell();
        RecalculateGrid();
        Invalidate();

        return true;
    }

    /// <summary>Lo que dura como máximo una tanda de procesamiento de salida antes de ceder el hilo de interfaz.</summary>
    internal static readonly TimeSpan PresupuestoDeTanda = TimeSpan.FromMilliseconds(8);

    private readonly object _salidaBloqueo = new();
    private readonly Queue<ReadOnlyMemory<byte>> _salidaPendiente = new();
    private readonly int _hiloCreador = Environment.CurrentManagedThreadId;
    private readonly SynchronizationContext _contextoDelHiloCreador =
        SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();
    private readonly System.Windows.Forms.Timer _cesion = new() { Interval = 1 };
    private bool _drenajePublicado;
    private bool _procesandoSalida;

    /// <summary>Cómo se lleva una acción al hilo que creó el control; las pruebas lo reemplazan.</summary>
    [System.ComponentModel.Browsable(false)]
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal Action<Action> PublicarEnElHiloCreador { get; set; }

    /// <summary>La hora con la que se mide el presupuesto de una tanda; las pruebas la reemplazan.</summary>
    [System.ComponentModel.Browsable(false)]
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal Func<TimeSpan> Reloj { get; set; } = () => System.Diagnostics.Stopwatch.GetElapsedTime(0);

    /// <summary>Si el hilo que llama es el que creó el control.</summary>
    private bool EsElHiloCreador => Environment.CurrentManagedThreadId == _hiloCreador;

    /// <summary>Entrega al terminal la salida del servidor; se procesa siempre en el hilo que creó el control, tenga o no handle.</summary>
    /// <param name="data">Los bytes recibidos; el control los conserva hasta procesarlos.</param>
    public void Write(ReadOnlyMemory<byte> data)
    {
        if (IsDisposed || Disposing)
        {
            return;
        }

        if (EsElHiloCreador && !_procesandoSalida)
        {
            ProcesarEnElHiloCreador(data);
            return;
        }

        bool publicar;

        lock (_salidaBloqueo)
        {
            _salidaPendiente.Enqueue(data);
            publicar = !_drenajePublicado;
            _drenajePublicado = true;
        }

        if (publicar)
        {
            PublicarEnElHiloCreador(EjecutarDrenaje);
        }
    }

    /// <summary>Procesa lo que esperaba en la cola y después el trozo nuevo, para que nada se adelante.</summary>
    /// <param name="data">El trozo que llegó desde el hilo creador.</param>
    private void ProcesarEnElHiloCreador(ReadOnlyMemory<byte> data)
    {
        _procesandoSalida = true;

        try
        {
            while (TomarPendiente() is { } pendiente)
            {
                WriteCore(pendiente);
            }

            WriteCore(data);
        }
        finally
        {
            _procesandoSalida = false;
        }

        ReiniciarParpadeo();
    }

    /// <summary>Saca el trozo más antiguo de la cola.</summary>
    /// <returns>El trozo, o null si la cola está vacía.</returns>
    private ReadOnlyMemory<byte>? TomarPendiente()
    {
        lock (_salidaBloqueo)
        {
            if (_salidaPendiente.TryDequeue(out var trozo))
            {
                return trozo;
            }
        }

        return null;
    }

    /// <summary>Corre en el hilo creador: procesa una tanda y, si queda salida, cede el hilo antes de seguir.</summary>
    private void EjecutarDrenaje()
    {
        var quedaSalida = true;

        try
        {
            quedaSalida = DrenarTanda();
            ReiniciarParpadeo();
        }
        finally
        {
            if (quedaSalida && !IsDisposed)
            {
                _cesion.Start();
            }
        }
    }

    /// <summary>Procesa lo encolado en orden de llegada hasta vaciar la cola o agotar el presupuesto de la tanda.</summary>
    /// <returns>True si quedó salida en la cola para otra tanda.</returns>
    internal bool DrenarTanda()
    {
        var inicio = Reloj();
        var procesados = 0;

        _procesandoSalida = true;

        try
        {
            while (true)
            {
                ReadOnlyMemory<byte> trozo;

                lock (_salidaBloqueo)
                {
                    if (IsDisposed)
                    {
                        _salidaPendiente.Clear();
                    }

                    if (_salidaPendiente.Count == 0)
                    {
                        _drenajePublicado = false;
                        return false;
                    }

                    if (procesados > 0 && Reloj() - inicio >= PresupuestoDeTanda)
                    {
                        return true;
                    }

                    trozo = _salidaPendiente.Dequeue();
                }

                procesados++;
                WriteCore(trozo);
            }
        }
        finally
        {
            _procesandoSalida = false;
        }
    }

    /// <summary>Lleva la acción al hilo creador con el contexto capturado al crear el control.</summary>
    /// <param name="accion">Lo que tiene que correr en ese hilo.</param>
    private void PublicarConElContexto(Action accion)
    {
        try
        {
            _contextoDelHiloCreador.Post(static estado => ((Action)estado!)(), accion);
        }
        catch (Exception ex) when (ex is InvalidOperationException or ObjectDisposedException)
        {
            DescartarSalidaPendiente();
        }
    }

    /// <summary>Suelta la salida que quedó en la cola cuando ya no hay dónde dibujarla.</summary>
    private void DescartarSalidaPendiente()
    {
        lock (_salidaBloqueo)
        {
            _salidaPendiente.Clear();
            _drenajePublicado = false;
        }
    }

    /// <summary>Deja el cursor encendido y reinicia el ciclo de parpadeo, para que no quede apagado justo al teclear o al llegar salida.</summary>
    private void ReiniciarParpadeo()
    {
        var estabaApagado = !_cursorOn;

        _cursorOn = true;

        if (_blink.Enabled)
        {
            _blink.Stop();
            _blink.Start();
        }

        if (estabaApagado)
        {
            InvalidateCursor();
        }
    }

    /// <summary>Largo máximo, en caracteres, del título remoto que se muestra en la pestaña.</summary>
    internal const int LargoMaximoDeTitulo = 60;

    private const int GrosorDelDestello = 3;

    private readonly System.Windows.Forms.Timer _destello = new() { Interval = 120 };
    private bool _destelloActivo;

    /// <summary>Si el marco de la campana está encendido.</summary>
    internal bool DestelloActivo => _destelloActivo;

    /// <summary>Se dispara cuando el servidor fija el título con OSC 0 o 2; lleva el texto limpio y acotado, vacío si lo borró.</summary>
    public event EventHandler<string>? TituloCambiado;

    /// <summary>Quita del título que fijó el servidor los caracteres de control y de formato y lo acota al largo de una pestaña.</summary>
    /// <param name="titulo">El texto tal como llegó.</param>
    /// <returns>El título sin controles, sin espacios en los bordes y de a lo sumo <see cref="LargoMaximoDeTitulo"/> caracteres.</returns>
    internal static string LimpiarTitulo(string titulo)
    {
        var limpio = new StringBuilder(titulo.Length);

        foreach (var c in titulo)
        {
            if (!char.IsControl(c) && char.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.Format)
            {
                limpio.Append(c);
            }
        }

        var texto = limpio.ToString().Trim();

        if (texto.Length <= LargoMaximoDeTitulo)
        {
            return texto;
        }

        var corte = LargoMaximoDeTitulo - 1;

        if (char.IsHighSurrogate(texto[corte - 1]))
        {
            corte--;
        }

        return texto[..corte].TrimEnd() + "…";
    }

    /// <summary>Enciende el marco de la campana por un instante y programa su apagado.</summary>
    private void Destellar()
    {
        _destelloActivo = true;
        _destello.Stop();
        _destello.Start();
        Invalidate();
    }

    /// <summary>Dibuja el marco de la campana sobre el borde del control mientras dura el destello.</summary>
    /// <param name="g">Dónde dibujar.</param>
    private void DibujarDestello(Graphics g)
    {
        if (!_destelloActivo)
        {
            return;
        }

        var pincel = Pincel(_palette.Foreground);

        g.FillRectangle(pincel, 0, 0, Width, GrosorDelDestello);
        g.FillRectangle(pincel, 0, Height - GrosorDelDestello, Width, GrosorDelDestello);
        g.FillRectangle(pincel, 0, 0, GrosorDelDestello, Height);
        g.FillRectangle(pincel, Width - GrosorDelDestello, 0, GrosorDelDestello, Height);
    }

    /// <summary>Pasa un trozo de salida al emulador y deja al día la vista, la selección y la búsqueda.</summary>
    /// <param name="data">Los bytes recibidos del servidor.</param>
    private void WriteCore(ReadOnlyMemory<byte> data)
    {
        var estabaEnAlternativa = _emulator.EnPantallaAlternativa;

        var archivadasAntes = _emulator.Principal.LineasArchivadas;
        var reiniciosAntes = _emulator.Reinicios;

        _emulator.Write(data.Span);

        _scrollOffset = DesplazamientoTrasLaSalida(
            _emulator.Principal.LineasArchivadas - archivadasAntes,
            _emulator.Reinicios != reiniciosAntes);

        AjustarSeleccionAlHistorial();
        RehacerBusquedaAlCambiarLaPantalla(estabaEnAlternativa);
        ProgramarActualizacionDeLaBusqueda();

        if (_enlaceResaltado is not null)
        {
            ActualizarEnlaceBajoElMouse(ModifierKeys.HasFlag(Keys.Control));
        }
    }

    /// <summary>Cuánto queda subida la vista después de procesar un trozo: lo que ya estaba más las líneas que pasaron al historial, sin pasar del historial que hay.</summary>
    /// <param name="lineasArchivadas">Cuántas líneas dejó la pantalla principal durante el trozo.</param>
    /// <param name="huboReinicio">Si el servidor reinició el terminal durante el trozo.</param>
    /// <returns>Las filas que la vista sigue subida; 0 si no se conserva el desplazamiento, si hubo reinicio o si quedó activa la pantalla alternativa.</returns>
    private int DesplazamientoTrasLaSalida(int lineasArchivadas, bool huboReinicio)
    {
        if (!ConservarDesplazamiento || huboReinicio || _scrollOffset <= 0)
        {
            return 0;
        }

        return Math.Clamp(_scrollOffset + lineasArchivadas, 0, _buffer.Scrollback.Count);
    }

    /// <summary>Acota el desplazamiento guardado al historial que existe, para que no sobre cuando el historial se recorta o se achica.</summary>
    private void AcotarElDesplazamiento() =>
        _scrollOffset = Math.Min(_scrollOffset, _buffer.Scrollback.Count);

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

    /// <summary>Ajusta la grilla a las columnas y filas que caben en el control, reservando siempre el ancho de la barra de desplazamiento; avisa si cambió.</summary>
    private void RecalculateGrid()
    {
        if (_cellWidth <= 0 || _cellHeight <= 0 || Width <= 0 || Height <= 0)
        {
            return;
        }

        var columnas = Math.Max(20, (Width - AnchoBarra) / _cellWidth);
        var filas = Math.Max(4, Height / _cellHeight);

        if (columnas == _buffer.Columns && filas == _buffer.Rows)
        {
            return;
        }

        _emulator.Resize(columnas, filas);
        AcotarElDesplazamiento();
        ProgramarActualizacionDeLaBusqueda();
        SizeChangedInCells?.Invoke(this, new TerminalSize(columnas, filas));
        Invalidate();
    }

    /// <summary>Recalcula la grilla de celdas al cambiar el tamaño del control.</summary>
    /// <param name="e">Datos del evento.</param>
    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        RecalculateGrid();
    }

    /// <summary>Si la aplicación pidió el reporte de foco lo manda, y arranca el parpadeo del cursor.</summary>
    /// <param name="e">Datos del evento.</param>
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
        ActualizarEnlaceBajoElMouse(conCtrl: false);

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

            DibujarDestello(g);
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
            var indices = _indicesPorFilaPantalla.GetValueOrDefault(fila);

            DrawCells(g, _buffer.FilaDePantalla(fila), y, pantallaFila, esHistorial: false, indices);
        }
    }

    /// <summary>Dibuja las celdas de una fila por tramos de igual presentación, con selección y coincidencias.</summary>
    /// <param name="g">Superficie de dibujo.</param>
    /// <param name="linea">Las celdas de la fila.</param>
    /// <param name="y">Coordenada vertical de la fila.</param>
    /// <param name="pantallaFila">Fila de la vista, para la selección.</param>
    /// <param name="esHistorial">Si la fila es del historial, que se dibuja desvanecido.</param>
    /// <param name="tramosAqui">Los tramos de las coincidencias de búsqueda que caen en esta fila, con el índice de cada coincidencia, o null si no hay.</param>
    private void DrawCells(
        Graphics g, ReadOnlySpan<TerminalCell> linea, int y, int pantallaFila, bool esHistorial,
        List<(int Indice, int Columna, int Longitud)>? tramosAqui)
    {
        (bool Coincide, bool EsActual) Resaltado(int columna)
        {
            if (tramosAqui is null)
            {
                return (false, false);
            }

            foreach (var (indice, desde, longitud) in tramosAqui)
            {
                if (columna >= desde && columna < desde + longitud)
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
            var enEnlace = EstaEnElEnlace(pantallaFila, x);

            while (x < linea.Length
                   && MismaPresentacion(linea[x], celda)
                   && EstaSeleccionado(pantallaFila, x) == seleccionado
                   && Resaltado(x) == resaltado
                   && EstaEnElEnlace(pantallaFila, x) == enEnlace)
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
            var subrayado = enEnlace || (celda.Flags & CellFlags.Underline) != 0;

            if (subrayado || (celda.Flags & CellFlags.Strike) != 0)
            {
                var trazo = Pincel(tinta);
                var grosor = Math.Max(1, _cellHeight / 16);

                if (subrayado)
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

    /// <summary>Atributos de celda que no cambian cómo se dibuja: no parten un tramo de igual presentación.</summary>
    private const CellFlags FlagsSinEfectoVisual =
        CellFlags.Wide | CellFlags.WideTail | CellFlags.ContinuaEnLaSiguiente;

    /// <summary>Si dos celdas se dibujan igual y pueden ir en un mismo tramo.</summary>
    /// <param name="a">La primera celda.</param>
    /// <param name="b">La segunda celda.</param>
    /// <returns>True si tienen los mismos colores y atributos de dibujo.</returns>
    private static bool MismaPresentacion(TerminalCell a, TerminalCell b) =>
        a.Foreground == b.Foreground && a.Background == b.Background
        && (a.Flags & ~FlagsSinEfectoVisual) == (b.Flags & ~FlagsSinEfectoVisual);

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

    /// <summary>Hace que el control reciba todas las teclas, incluidas las de navegación.</summary>
    /// <param name="keyData">La tecla con sus modificadoras.</param>
    /// <returns>Siempre true.</returns>
    protected override bool IsInputKey(Keys keyData) => true;

    /// <summary>Se pidió ver el diagnóstico, con su atajo de teclado.</summary>
    public event EventHandler? PidioDiagnostico;

    /// <summary>Se pidió la paleta de comandos, con su atajo de teclado.</summary>
    public event EventHandler? PidioPaleta;

    /// <summary>Se pidió la búsqueda, con su atajo de teclado.</summary>
    public event EventHandler? PidioBusqueda;

    /// <summary>Se apretó Ctrl+Tab (1) o Ctrl+Shift+Tab (-1): la aplicación cambia de pestaña y no se manda un tabulador al servidor.</summary>
    public event EventHandler<int>? PidioCambiarDePestana;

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
        PestanaSiguiente,
        PestanaAnterior,
        ZoomMas,
        ZoomMenos,
        ZoomDeOrigen,
        HistorialPaginaArriba,
        HistorialPaginaAbajo,
        HistorialAlPrincipio,
        HistorialAlFinal,
    }

    /// <summary>Decide si una combinación de teclas la atiende la aplicación o se manda al servidor; Ctrl+Tab y Ctrl+Shift+Tab cambian de pestaña, Ctrl+V pega, Ctrl+RePág y Ctrl+AvPág van al servidor y el historial se desplaza con Shift+RePág y Ctrl+Shift+RePág, Inicio o Fin.</summary>
    /// <param name="tecla">La tecla apretada.</param>
    /// <param name="control">Si Ctrl está apretada.</param>
    /// <param name="shift">Si Shift está apretada.</param>
    /// <param name="alt">Si Alt está apretada.</param>
    /// <returns>La acción de la aplicación, o <see cref="AccionDeTeclado.AlServidor"/> si la tecla no se reserva.</returns>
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

        if (tecla == Keys.Tab && control)
        {
            return shift ? AccionDeTeclado.PestanaAnterior : AccionDeTeclado.PestanaSiguiente;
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

        if (control)
        {
            switch (tecla)
            {
                case Keys.V: return AccionDeTeclado.Pegar;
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
        if (e.KeyCode == Keys.ControlKey)
        {
            ActualizarEnlaceBajoElMouse(conCtrl: true);
        }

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
            ReiniciarParpadeo();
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

    /// <summary>Lleva a cabo la acción que la aplicación se quedó en lugar de mandarla al servidor.</summary>
    /// <param name="accion">La acción decidida para la combinación de teclas.</param>
    private void Ejecutar(AccionDeTeclado accion)
    {
        var pagina = Math.Max(1, _buffer.Rows - 1);

        switch (accion)
        {
            case AccionDeTeclado.Diagnostico: PidioDiagnostico?.Invoke(this, EventArgs.Empty); break;
            case AccionDeTeclado.Buscar: PidioBusqueda?.Invoke(this, EventArgs.Empty); break;
            case AccionDeTeclado.Paleta: PidioPaleta?.Invoke(this, EventArgs.Empty); break;
            case AccionDeTeclado.PestanaSiguiente: PidioCambiarDePestana?.Invoke(this, 1); break;
            case AccionDeTeclado.PestanaAnterior: PidioCambiarDePestana?.Invoke(this, -1); break;
            case AccionDeTeclado.Copiar: CopySelection(); break;
            case AccionDeTeclado.Pegar: Paste(); break;
            case AccionDeTeclado.SeleccionarLoVisible: SelectAll(); break;
            case AccionDeTeclado.ZoomMas: AvisarZoom(Zoom(1f)); break;
            case AccionDeTeclado.ZoomMenos: AvisarZoom(Zoom(-1f)); break;
            case AccionDeTeclado.ZoomDeOrigen: PidioZoomDeOrigen?.Invoke(this, EventArgs.Empty); break;
            case AccionDeTeclado.HistorialPaginaArriba: DesplazarElHistorial(pagina); break;
            case AccionDeTeclado.HistorialPaginaAbajo: DesplazarElHistorial(-pagina); break;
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

    /// <summary>Se pidió volver el zoom al tamaño de origen, con su atajo de teclado.</summary>
    public event EventHandler? PidioZoomDeOrigen;

    private char _altaPendiente;

    /// <summary>Decide qué texto viaja al servidor para un carácter tecleado, juntando las dos mitades de un par suplente.</summary>
    /// <param name="caracter">El carácter que entregó el teclado o el IME.</param>
    /// <returns>Los bytes UTF-8 a enviar, o null si hay que esperar la otra mitad o la mitad estaba suelta.</returns>
    internal byte[]? TextoTecleado(char caracter)
    {
        var alta = _altaPendiente;
        _altaPendiente = '\0';

        if (char.IsHighSurrogate(caracter))
        {
            _altaPendiente = caracter;
            return null;
        }

        if (char.IsLowSurrogate(caracter))
        {
            return alta == '\0' ? null : KeyboardMapper.MapText($"{alta}{caracter}", alt: false);
        }

        return KeyboardMapper.MapText(caracter, alt: false);
    }

    /// <summary>Manda al servidor el carácter tecleado; los que no se pueden escribir solos no viajan.</summary>
    /// <param name="e">El carácter tecleado.</param>
    protected override void OnKeyPress(KeyPressEventArgs e)
    {
        if (char.IsControl(e.KeyChar))
        {
            _altaPendiente = '\0';
            return;
        }

        e.Handled = true;

        if (TextoTecleado(e.KeyChar) is not { } bytes)
        {
            return;
        }

        UserInput?.Invoke(this, bytes);
        VolverAlFinal();
        ReiniciarParpadeo();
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

        _enlaceApretado = control && e.Button == MouseButtons.Left
            ? EnlaceEnCelda(ToCell(e.Location))?.Url
            : null;

        // Con la aplicación pidiendo el mouse (mc, htop, vim con mouse=a) el clic es de ella; Shift lo
        // recupera para seleccionar, como en xterm y PuTTY.
        if (ReportaMouse)
        {
            if (!shift && _enlaceApretado is null && BotonDe(e.Button) is { } boton)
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

    /// <summary>Mueve la barra o la selección en curso, o reporta el movimiento a la aplicación que lo pidió; con Ctrl subraya el enlace bajo el mouse.</summary>
    /// <param name="e">Dónde está el mouse.</param>
    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);

        ActualizarEnlaceResaltado(e.Location, ModifierKeys.HasFlag(Keys.Control));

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

        var enlace = _enlaceApretado;
        _enlaceApretado = null;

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
            TerminarSeleccion(e.Button == MouseButtons.Left ? enlace : null);
        }
    }

    /// <summary>Cierra la selección en curso y la copia; un clic sin arrastre la descarta y, si fue con Ctrl sobre un enlace, lo abre.</summary>
    /// <param name="enlace">La dirección sobre la que se apretó con Ctrl, o null.</param>
    internal void TerminarSeleccion(string? enlace = null)
    {
        if (_selectionStart is not { } a || _selectionEnd is not { } b)
        {
            return;
        }

        if (a == b && !_seleccionPorClics)
        {
            LimpiarSeleccion();

            if (enlace is not null)
            {
                AbrirEnlace(enlace);
            }

            return;
        }

        CopySelection();
    }

    /// <summary>Al salir el mouse deja de subrayar el enlace.</summary>
    /// <param name="e">El evento.</param>
    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        ActualizarEnlaceResaltado(new Point(-1, -1), conCtrl: false);
    }

    /// <summary>Al soltar Ctrl deja de subrayar el enlace bajo el mouse.</summary>
    /// <param name="e">La tecla soltada.</param>
    protected override void OnKeyUp(KeyEventArgs e)
    {
        base.OnKeyUp(e);

        if (e.KeyCode == Keys.ControlKey)
        {
            ActualizarEnlaceBajoElMouse(conCtrl: false);
        }
    }

    /// <summary>El enlace subrayado bajo el mouse mientras se aprieta Ctrl.</summary>
    private (string Url, Point Inicio, Point Fin)? _enlaceResaltado;

    /// <summary>El enlace sobre el que se apretó el botón izquierdo con Ctrl; se abre si se suelta sin arrastrar.</summary>
    private string? _enlaceApretado;

    /// <summary>Abre una dirección web en el navegador predeterminado; la prueba lo reemplaza para no lanzar nada.</summary>
    internal Action<string> AbrirEnElNavegador = direccion =>
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(direccion) { UseShellExecute = true })?.Dispose();

    /// <summary>Abre una dirección http o https en el navegador; cualquier otra se descarta y, si el navegador no abre, destella.</summary>
    /// <param name="direccion">La dirección del enlace.</param>
    internal void AbrirEnlace(string direccion)
    {
        if (!DetectorDeEnlaces.EsWeb(direccion))
        {
            return;
        }

        try
        {
            AbrirEnElNavegador(direccion);
        }
        catch (System.ComponentModel.Win32Exception)
        {
            Destellar();
        }
    }

    /// <summary>Subraya el enlace bajo un punto si Ctrl está apretada, lo quita si no, y pone el cursor que corresponde.</summary>
    /// <param name="punto">Dónde está el mouse, en el control.</param>
    /// <param name="conCtrl">Si Ctrl está apretada.</param>
    private void ActualizarEnlaceResaltado(Point punto, bool conCtrl)
    {
        var enLaBarra = HayBarraDeDesplazamiento && CanalDeDesplazamiento.Contains(punto);
        var enlace = conCtrl && !enLaBarra && ClientRectangle.Contains(punto)
            ? EnlaceEnCelda(ToCell(punto))
            : null;

        Cursor = enLaBarra ? Cursors.Default : enlace is null ? Cursors.IBeam : Cursors.Hand;

        if (enlace == _enlaceResaltado)
        {
            return;
        }

        _enlaceResaltado = enlace;
        Invalidate();
    }

    /// <summary>Vuelve a buscar el enlace bajo el mouse cuando cambia Ctrl o el contenido y el mouse sigue quieto.</summary>
    /// <param name="conCtrl">Si Ctrl está apretada.</param>
    private void ActualizarEnlaceBajoElMouse(bool conCtrl)
    {
        if (IsHandleCreated)
        {
            ActualizarEnlaceResaltado(PointToClient(MousePosition), conCtrl);
        }
    }

    /// <summary>Si una celda de la vista es parte del enlace subrayado.</summary>
    /// <param name="pantallaFila">Fila visible.</param>
    /// <param name="columna">Columna de la celda.</param>
    /// <returns>True si la celda va subrayada como enlace.</returns>
    private bool EstaEnElEnlace(int pantallaFila, int columna) =>
        _enlaceResaltado is { } enlace
        && TramoDeFila(NumeroDeLinea(pantallaFila), enlace.Inicio, enlace.Fin, _buffer.Columns - 1, rectangular: false) is { } tramo
        && columna >= tramo.Desde
        && columna <= tramo.Hasta;

    /// <summary>El enlace web que pasa por una celda, entero aunque el ajuste automático lo haya partido en varias filas.</summary>
    /// <param name="celda">Columna y número de línea.</param>
    /// <returns>La dirección y sus celdas de inicio y de fin, o null si la celda no cae en un enlace.</returns>
    internal (string Url, Point Inicio, Point Fin)? EnlaceEnCelda(Point celda)
    {
        if (_buffer.PorNumero(celda.Y) is null)
        {
            return null;
        }

        var (texto, celdas) = LineaConCeldas(celda.Y);
        var indice = celdas.IndexOf(celda);

        if (indice < 0 || DetectorDeEnlaces.EnlaceEn(texto, indice) is not { } enlace)
        {
            return null;
        }

        return (
            texto.Substring(enlace.Inicio, enlace.Largo),
            celdas[enlace.Inicio],
            celdas[enlace.Inicio + enlace.Largo - 1]);
    }

    /// <summary>El texto de la línea a la que pertenece una fila, con las filas que unió el ajuste automático, y la celda de cada carácter.</summary>
    /// <param name="numero">Número de línea de una de sus filas; tiene que existir.</param>
    /// <returns>El texto y, para cada carácter, su columna y número de línea.</returns>
    private (string Texto, List<Point> Celdas) LineaConCeldas(int numero)
    {
        while (_buffer.PorNumero(numero - 1) is { } anterior
               && TerminalBuffer.ColumnaDeContinuacion(anterior) >= 0)
        {
            numero--;
        }

        var texto = new StringBuilder();
        var celdas = new List<Point>();

        while (_buffer.PorNumero(numero) is { } fila)
        {
            var marca = TerminalBuffer.ColumnaDeContinuacion(fila);
            var (parte, columnas) = TerminalBuffer.TextoConColumnas(marca >= 0 ? fila.AsSpan(0, marca + 1) : fila);

            texto.Append(parte);

            foreach (var columna in columnas)
            {
                celdas.Add(new Point(columna, numero));
            }

            if (marca < 0)
            {
                break;
            }

            numero++;
        }

        return (texto.ToString(), celdas);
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

    /// <summary>Cambió el zoom; lleva el tamaño de letra nuevo.</summary>
    public event EventHandler<float>? CambioElZoom;

    /// <summary>Selecciona la palabra del clic, con las filas que unió el ajuste automático si la cruza.</summary>
    /// <param name="celda">Columna y número de línea del clic.</param>
    internal void SeleccionarPalabra(Point celda)
    {
        var linea = _buffer.PorNumero(celda.Y);

        if (linea is null)
        {
            return;
        }

        (_selectionStart, _selectionEnd) = PalabraEntreFilas(celda, linea);
        _seleccionRectangular = false;
        _seleccionPorClics = true;

        Invalidate();
    }

    /// <summary>La palabra que contiene una celda para el doble clic, cruzando los bordes que sólo separa el ajuste automático.</summary>
    /// <param name="celda">Columna y número de línea del clic.</param>
    /// <param name="linea">Las celdas de la fila del clic.</param>
    /// <returns>Dónde empieza y dónde termina la palabra, en columna y número de línea.</returns>
    private (Point Inicio, Point Fin) PalabraEntreFilas(Point celda, TerminalCell[] linea)
    {
        var (inicio, fin) = LimitesDePalabra(linea, celda.X);
        var inicioY = celda.Y;
        var finY = celda.Y;

        if (!EsCeldaDePalabra(linea, Math.Clamp(celda.X, 0, linea.Length - 1)))
        {
            return (new Point(inicio, inicioY), new Point(fin, finY));
        }

        while (inicio == 0
               && _buffer.PorNumero(inicioY - 1) is { } anterior
               && UltimaColumnaDeUnaFilaContinuada(anterior) is >= 0 and var ultima
               && EsCeldaDePalabra(anterior, ultima))
        {
            inicio = LimitesDePalabra(anterior, ultima).Inicio;
            inicioY--;
        }

        var actual = linea;

        while (UltimaColumnaDeUnaFilaContinuada(actual) is >= 0 and var ultimaDeLaFila
               && fin >= ultimaDeLaFila
               && _buffer.PorNumero(finY + 1) is { } siguiente
               && EsCeldaDePalabra(siguiente, 0))
        {
            fin = LimitesDePalabra(siguiente, 0).Fin;
            finY++;
            actual = siguiente;
        }

        return (new Point(inicio, inicioY), new Point(fin, finY));
    }

    /// <summary>La última columna con texto de una fila que sigue en la de abajo por el ajuste automático.</summary>
    /// <param name="fila">Las celdas de la fila.</param>
    /// <returns>La columna, o -1 si la fila no sigue en la de abajo o no tiene texto antes de la marca.</returns>
    private static int UltimaColumnaDeUnaFilaContinuada(TerminalCell[] fila)
    {
        var marca = TerminalBuffer.ColumnaDeContinuacion(fila);

        return marca >= 0 && fila[marca].EsHuecoDeSalto ? marca - 1 : marca;
    }

    /// <summary>Selecciona la línea entera del clic, con todas las filas que unió el ajuste automático.</summary>
    /// <param name="celda">Columna y número de línea del clic.</param>
    internal void SeleccionarLinea(Point celda)
    {
        if (_buffer.PorNumero(celda.Y) is null)
        {
            return;
        }

        var primera = celda.Y;

        while (_buffer.PorNumero(primera - 1) is { } anterior
               && TerminalBuffer.ColumnaDeContinuacion(anterior) >= 0)
        {
            primera--;
        }

        var ultima = celda.Y;
        var final = _buffer.PorNumero(ultima)!;

        while (TerminalBuffer.ColumnaDeContinuacion(final) >= 0
               && _buffer.PorNumero(ultima + 1) is { } siguiente)
        {
            ultima++;
            final = siguiente;
        }

        _selectionStart = new Point(0, primera);
        _selectionEnd = new Point(UltimaColumnaConTexto(final), ultima);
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

    /// <summary>Selecciona todo lo que se ve en pantalla.</summary>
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

        if (EnlaceEnCelda(ToCell(donde)) is { } enlace)
        {
            Agregar("Abrir enlace", "Ctrl+clic", true, () => AbrirEnlace(enlace.Url));
            menu.Items.Add(new ToolStripSeparator());
        }

        Agregar("Copiar", "Ctrl+Ins", HaySeleccion, () =>
        {
            CopySelection();
            LimpiarSeleccion();
        });

        Agregar("Pegar", "Ctrl+V", HayTextoParaPegar(), Paste);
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

    /// <summary>El texto seleccionado, o una cadena vacía si no hay selección.</summary>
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

    /// <summary>Copia la selección al portapapeles; no hace nada si no hay selección ni si el portapapeles no está disponible.</summary>
    public void CopySelection()
    {
        var texto = SelectedText;

        if (texto.Length > 0)
        {
            CopiarAlPortapapeles(texto);
        }
    }

    /// <summary>Copia un texto al portapapeles; si el portapapeles no está disponible, no hace nada.</summary>
    /// <param name="texto">Lo que se copia.</param>
    private void CopiarAlPortapapeles(string texto)
    {
        try
        {
            EscribirEnPortapapeles(texto);
        }
        catch (System.Runtime.InteropServices.ExternalException)
        {
        }
    }

    /// <summary>Desplaza la vista por el historial.</summary>
    /// <param name="lineas">Cuántas filas subir; negativo para bajar. El resultado se limita al historial disponible.</param>
    public void ScrollBy(int lineas)
    {
        _scrollOffset = Math.Clamp(_scrollOffset + lineas, 0, _buffer.Scrollback.Count);
        Invalidate();
    }

    /// <summary>Cuántas coincidencias tiene la búsqueda.</summary>
    public int TotalCoincidencias => _busqueda.Total;

    /// <summary>Posición de la coincidencia actual contada desde uno, o 0 si no hay ninguna.</summary>
    public int CoincidenciaActual => _busqueda.Posicion;

    /// <summary>Se dispara cuando el control rehízo la búsqueda por su cuenta, para que quien muestra el contador lo refresque.</summary>
    public event EventHandler? BusquedaActualizada;

    /// <summary>Busca un texto en lo que se está viendo, resalta las coincidencias y muestra la actual: en la pantalla principal, ella y su historial; en la alternativa, sólo sus filas.</summary>
    /// <param name="texto">Lo buscado; vacío limpia la búsqueda.</param>
    public void Buscar(string texto)
    {
        _textoBuscado = texto;
        RehacerBusqueda();

        if (_busqueda.Actual is { } actual)
        {
            DesplazarACoincidencia(actual);
        }

        Invalidate();
    }

    /// <summary>Repite la búsqueda del texto actual sobre la pantalla que se está viendo, conservando la coincidencia actual si sigue estando.</summary>
    internal void RehacerBusqueda()
    {
        var visible = _buffer;

        _lineasArchivadasAlBuscar = visible.LineasArchivadas;
        _busqueda.Establecer(BuscadorDeTerminal.Buscar(visible, _textoBuscado));
        IndexarCoincidencias();
        Invalidate();
    }

    /// <summary>Lo que se espera, en milisegundos, para rehacer la búsqueda cuando llega salida: junta los trozos que lleguen mientras tanto.</summary>
    internal const int MilisegundosDeDemoraDeLaBusqueda = 150;

    private readonly System.Windows.Forms.Timer _demoraDeLaBusqueda = new() { Interval = MilisegundosDeDemoraDeLaBusqueda };

    /// <summary>Si hay una actualización de la búsqueda esperando que termine la demora.</summary>
    internal bool BusquedaPendiente => _demoraDeLaBusqueda.Enabled;

    /// <summary>Pide rehacer la búsqueda dentro de la demora si hay un texto buscado; los trozos que lleguen antes de que termine comparten la misma actualización.</summary>
    private void ProgramarActualizacionDeLaBusqueda()
    {
        if (_textoBuscado.Length > 0 && !_demoraDeLaBusqueda.Enabled)
        {
            _demoraDeLaBusqueda.Start();
        }
    }

    /// <summary>Rehace la búsqueda sobre lo que cambió desde la anterior y avisa para que se refresque el contador; no hace nada si ya no hay texto buscado.</summary>
    internal void ActualizarBusquedaPendiente()
    {
        _demoraDeLaBusqueda.Stop();

        if (_textoBuscado.Length == 0 || IsDisposed)
        {
            return;
        }

        var visible = _buffer;
        var anterior = _busqueda.Actual;
        var coincidencias = BuscadorDeTerminal.Actualizar(
            visible, _textoBuscado, _busqueda.Coincidencias, _lineasArchivadasAlBuscar);

        _lineasArchivadasAlBuscar = visible.LineasArchivadas;
        _busqueda.Reemplazar(coincidencias, anterior);
        IndexarCoincidencias();
        Invalidate();
        BusquedaActualizada?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Si la aplicación entró o salió de la pantalla alternativa con una búsqueda abierta, la rehace sobre la que quedó activa y avisa.</summary>
    /// <param name="estabaEnAlternativa">Si la pantalla alternativa estaba activa antes de procesar la salida.</param>
    private void RehacerBusquedaAlCambiarLaPantalla(bool estabaEnAlternativa)
    {
        if (_emulator.EnPantallaAlternativa == estabaEnAlternativa || _textoBuscado.Length == 0)
        {
            return;
        }

        RehacerBusqueda();
        BusquedaActualizada?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Pasa a la coincidencia siguiente y la muestra.</summary>
    public void BusquedaSiguiente()
    {
        if (_busqueda.Siguiente() is { } coincidencia)
        {
            DesplazarACoincidencia(coincidencia);
        }

        Invalidate();
    }

    /// <summary>Pasa a la coincidencia anterior y la muestra.</summary>
    public void BusquedaAnterior()
    {
        if (_busqueda.Anterior() is { } coincidencia)
        {
            DesplazarACoincidencia(coincidencia);
        }

        Invalidate();
    }

    /// <summary>Arma por fila, para el dibujo, los tramos de las coincidencias de la búsqueda actual.</summary>
    private void IndexarCoincidencias()
    {
        _indicesPorLineaHistorial.Clear();
        _indicesPorFilaPantalla.Clear();

        var coincidencias = _busqueda.Coincidencias;

        for (var i = 0; i < coincidencias.Count; i++)
        {
            IndexarTramo(i, coincidencias[i]);

            foreach (var continuacion in coincidencias[i].Continuaciones)
            {
                IndexarTramo(i, continuacion);
            }
        }
    }

    /// <summary>Anota en el índice de su fila el tramo de una coincidencia, para resaltarlo al dibujarla.</summary>
    /// <param name="indice">Posición de la coincidencia en la lista de la búsqueda.</param>
    /// <param name="tramo">La parte de la coincidencia que cae en una sola fila.</param>
    private void IndexarTramo(int indice, TerminalCoincidencia tramo)
    {
        List<(int Indice, int Columna, int Longitud)>? lista;

        if (tramo.LineaHistorial is { } linea)
        {
            if (!_indicesPorLineaHistorial.TryGetValue(linea, out lista))
            {
                lista = [];
                _indicesPorLineaHistorial[linea] = lista;
            }
        }
        else if (!_indicesPorFilaPantalla.TryGetValue(tramo.Fila, out lista))
        {
            lista = [];
            _indicesPorFilaPantalla[tramo.Fila] = lista;
        }

        lista.Add((indice, tramo.Columna, tramo.Longitud));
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

    /// <summary>El historial y la pantalla principal como texto, para guardarlo; la pantalla alternativa queda afuera y las filas unidas por el ajuste automático son una sola línea.</summary>
    public string TextoCompleto
    {
        get
        {
            var principal = _emulator.Principal;
            var texto = new StringBuilder();
            var linea = new StringBuilder();

            foreach (var fila in principal.Scrollback)
            {
                AgregarFilaAlTexto(texto, linea, fila);
            }

            for (var fila = 0; fila < principal.Rows; fila++)
            {
                AgregarFilaAlTexto(texto, linea, principal.FilaDePantalla(fila));
            }

            if (linea.Length > 0)
            {
                texto.AppendLine(linea.ToString().TrimEnd());
            }

            return texto.ToString().TrimEnd() + Environment.NewLine;
        }
    }

    /// <summary>Suma una fila a la línea en curso y, si la línea termina con ella, la pasa al texto sin los blancos del final.</summary>
    /// <param name="texto">El texto que se arma, una línea por renglón.</param>
    /// <param name="linea">La línea en curso, que queda vacía cuando se pasa al texto.</param>
    /// <param name="celdas">Las celdas de la fila.</param>
    private static void AgregarFilaAlTexto(StringBuilder texto, StringBuilder linea, ReadOnlySpan<TerminalCell> celdas)
    {
        if (TerminalBuffer.AgregarFilaALinea(linea, celdas))
        {
            texto.AppendLine(linea.ToString().TrimEnd());
            linea.Clear();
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
        ProgramarActualizacionDeLaBusqueda();
        Invalidate();
    }

    /// <summary>Vuelve el terminal a su estado inicial; lo que había en la pantalla principal pasa antes al historial.</summary>
    public void Restablecer()
    {
        var estabaEnAlternativa = _emulator.EnPantallaAlternativa;

        _emulator.Reset();
        _scrollOffset = 0;
        LimpiarSeleccion();
        RehacerBusquedaAlCambiarLaPantalla(estabaEnAlternativa);
        ProgramarActualizacionDeLaBusqueda();
        Invalidate();
    }

    /// <summary>El texto de un rango de la selección, una línea por fila y sin los espacios del final; las filas unidas por el ajuste automático se copian sin salto entre ellas.</summary>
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

            var marca = _seleccionRectangular || numero >= fin.Y
                ? -1
                : TerminalBuffer.ColumnaDeContinuacion(linea);
            var continua = marca >= 0;

            if (continua)
            {
                hasta = Math.Min(hasta, marca);
            }

            if (desde <= hasta)
            {
                var texto = TerminalBuffer.Texto(linea.AsSpan(desde, hasta - desde + 1));
                sb.Append(continua ? texto : texto.TrimEnd(' '));
            }

            if (numero < fin.Y && !continua)
            {
                sb.AppendLine();
            }
        }

        return sb.ToString().TrimEnd();
    }

    /// <summary>Se va a pegar texto de varias líneas sin pegado delimitado: quien escucha puede rechazarlo.</summary>
    public event EventHandler<ConfirmacionDePegado>? PidioConfirmarPegado;

    /// <summary>Datos de la pregunta de confirmación de un pegado de varias líneas.</summary>
    /// <param name="lineas">Cuántas líneas tiene el texto a pegar.</param>
    public sealed class ConfirmacionDePegado(int lineas) : EventArgs
    {
        /// <summary>Cuántas líneas tiene el texto a pegar.</summary>
        public int Lineas { get; } = lineas;

        /// <summary>Si el pegado sigue adelante; es true salvo que quien escucha lo rechace.</summary>
        public bool Aceptado { get; set; } = true;
    }

    /// <summary>Unifica los saltos de línea a CR y descarta ESC, DEL, los controles C0 salvo TAB y CR, y los C1.</summary>
    /// <param name="texto">El texto del portapapeles.</param>
    /// <returns>El texto que puede viajar al servidor sin llevar controles ni la marca de cierre del pegado.</returns>
    internal static string NormalizarPegado(string texto)
    {
        var unificado = texto.Replace("\r\n", "\r").Replace('\n', '\r');
        var limpio = new StringBuilder(unificado.Length);

        foreach (var c in unificado)
        {
            if (!EsControlQueNoSePega(c))
            {
                limpio.Append(c);
            }
        }

        return limpio.ToString();
    }

    /// <summary>Si el carácter es un control que no debe viajar en un pegado: cualquiera menos TAB y CR.</summary>
    /// <param name="c">El carácter.</param>
    /// <returns>True si hay que descartarlo.</returns>
    private static bool EsControlQueNoSePega(char c) =>
        c is not ('\t' or '\r') && (c < ' ' || (c >= '\u007f' && c <= '\u009f'));

    internal static int ContarLineas(string normalizado) =>
        normalizado.TrimEnd('\r').Count(c => c == '\r') + 1;

    internal static byte[] ArmarPegado(string normalizado, bool bracketed) =>
        Encoding.UTF8.GetBytes(bracketed ? $"\x1b[200~{normalizado}\x1b[201~" : normalizado);

    /// <summary>Manda al servidor el texto del portapapeles, pidiendo confirmación si son varias líneas sin pegado entre marcas, y vuelve la vista al final.</summary>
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
        VolverAlFinal();
    }

    /// <summary>Libera los temporizadores, la fuente y el menú.</summary>
    /// <param name="disposing">Si se liberan los recursos administrados.</param>
    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _blink.Stop();
            _blink.Dispose();
            _cesion.Stop();
            _cesion.Dispose();
            _destello.Stop();
            _destello.Dispose();
            _demoraDeLaBusqueda.Stop();
            _demoraDeLaBusqueda.Dispose();
            DescartarSalidaPendiente();
            DescartarVariantes();
            _font.Dispose();
            _menu?.Dispose();
        }

        base.Dispose(disposing);
    }
}
