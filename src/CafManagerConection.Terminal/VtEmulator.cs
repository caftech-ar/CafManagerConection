using System.Text;

namespace CafManagerConection.Terminal;

/// <summary>Forma del cursor que pide la aplicación con DECSCUSR (<c>CSI Ps SP q</c>).</summary>
public enum FormaDeCursor
{
    /// <summary>Cursor en forma de bloque.</summary>
    Bloque,
    /// <summary>Cursor en forma de subrayado.</summary>
    Subrayado,
    /// <summary>Cursor en forma de barra vertical.</summary>
    Barra,
}

/// <summary>
/// Emulador VT100/XTerm: consume el flujo de bytes del servidor y lo aplica sobre un <see cref="TerminalBuffer"/>.
/// El parser sigue la máquina de estados de DEC de Paul Williams: las secuencias que no se reconocen se
/// consumen enteras y no dejan rastro en pantalla.
/// </summary>
public sealed class VtEmulator
{
    private enum State
    {
        Ground,
        Escape,
        EscapeIntermedio,
        Csi,
        CsiIgnorar,
        Osc,

        /// <summary>DCS, SOS, PM y APC: se consumen hasta ST sin interpretarse.</summary>
        Cadena,

        /// <summary>ESC dentro de una cadena: si sigue una barra invertida, es ST.</summary>
        CadenaEscape,
    }

    /// <summary>Juego gráfico de DEC, de <c>0x5f</c> a <c>0x7e</c>: es lo que dibuja los cuadros de ncurses.</summary>
    private const string GraficosDec = " ◆▒␉␌␍␊°±␤␋┘┐┌└┼⎺⎻─⎼⎽├┤┴┬│≤≥π≠£·";

    private const int MaximoDeParametros = 32;
    private const int MaximoDeValores = MaximoDeParametros * 4;
    private const int MaximoDeCadena = 4096;
    private const int MaximoDeCopia = 1 << 20;

    private readonly Decoder _decoder = new UTF8Encoding(false).GetDecoder();
    private readonly char[] _chars = new char[4096];
    private readonly StringBuilder _osc = new();
    private readonly StringBuilder _intermedios = new();

    /// <summary>Los valores de todos los parámetros de la secuencia en curso, con sus subparámetros a continuación.</summary>
    private readonly int[] _valores = new int[MaximoDeValores];

    /// <summary>Dónde empieza cada parámetro en <see cref="_valores"/>; el siguiente al último marca dónde empieza el que se está leyendo.</summary>
    private readonly int[] _inicios = new int[MaximoDeParametros + 1];

    private int _cantidadDeParametros;
    private int _cantidadDeValores;

    private State _state = State.Ground;
    private char _prefijo;
    private int _valor = -1;
    private bool _oscEsValido = true;
    private char _altoPendiente;
    private int _ultimoImpreso = -1;

    private int _foreground = TerminalCell.DefaultColor;
    private int _background = TerminalCell.DefaultColor;
    private CellFlags _flags = CellFlags.None;

    private bool _g0Grafico;
    private bool _g1Grafico;
    private bool _usandoG1;

    /// <summary>El último modo de reporte de mouse que se pidió: cada uno reemplaza al anterior, como en xterm.</summary>
    private ModoDeMouse _modoDeMouse;

    /// <summary>La última codificación de coordenadas que se pidió.</summary>
    private CodificacionDeMouse _codificacionDeMouse;

    private readonly TerminalBuffer _main;
    private TerminalBuffer? _alternate;

    /// <summary>Crea el emulador sobre el búfer de la pantalla principal.</summary>
    /// <param name="buffer">La pantalla principal.</param>
    public VtEmulator(TerminalBuffer buffer)
    {
        _main = buffer;
        Buffer = buffer;
    }

    /// <summary>El búfer activo: la pantalla alternativa si se está viendo, y si no la principal.</summary>
    public TerminalBuffer Buffer { get; private set; }

    /// <summary>La pantalla principal, la que tiene historial, aunque se esté viendo la alternativa.</summary>
    public TerminalBuffer Principal => _main;

    /// <summary>Si se está viendo la pantalla alternativa.</summary>
    public bool EnPantallaAlternativa => _alternate is not null;

    /// <summary>Cuántas veces se reinició el terminal con RIS o con <see cref="Reset"/>; quien lo mira sabe que el estado anterior dejó de valer.</summary>
    public int Reinicios { get; private set; }

    /// <summary>El título que pidió la aplicación remota, o null si no pidió ninguno.</summary>
    public string? Title { get; private set; }

    /// <summary>Modo DECCKM: cambia qué secuencia mandan las flechas.</summary>
    public bool ApplicationCursorKeys { get; private set; }

    /// <summary>Modo 2004: la aplicación remota quiere que el texto pegado llegue marcado.</summary>
    public bool BracketedPaste { get; private set; }

    /// <summary>DECKPAM/DECKPNM: qué secuencia manda el teclado numérico.</summary>
    public bool TecladoNumericoEnModoAplicacion { get; private set; }

    /// <summary>Modo ?1000: reporte de clic y suelte del mouse.</summary>
    public bool MouseTrackingNormal => _modoDeMouse == ModoDeMouse.Normal;

    /// <summary>Modo ?1002: clic, suelte y arrastre con botón apretado.</summary>
    public bool MouseTrackingButtonEvent => _modoDeMouse == ModoDeMouse.Arrastre;

    /// <summary>Modo ?1006: coordenadas del reporte de mouse en formato SGR, sin límite de columnas.</summary>
    public bool MouseTrackingSgr => _codificacionDeMouse == CodificacionDeMouse.Sgr;

    /// <summary>Qué eventos del mouse se reportan: el último modo pedido, o ninguno si se apagó cualquiera.</summary>
    public ModoDeMouse ModoDeMouse => _modoDeMouse;

    /// <summary>Cómo viajan las coordenadas: la última codificación pedida.</summary>
    public CodificacionDeMouse CodificacionDeMouse => _codificacionDeMouse;

    /// <summary>Modo ?1004: la aplicación quiere enterarse cuando el terminal gana o pierde el foco.</summary>
    public bool ReportarFoco { get; private set; }

    /// <summary>LNM (modo 20): el salto de línea también vuelve al principio.</summary>
    public bool SaltoConRetorno { get; private set; }

    /// <summary>La forma de cursor que pidió la aplicación.</summary>
    public FormaDeCursor FormaDeCursor { get; private set; } = FormaDeCursor.Bloque;

    /// <summary>Si el cursor parpadea.</summary>
    public bool CursorParpadea { get; private set; } = true;

    /// <summary>Se dispara cuando el emulador procesó datos y la pantalla cambió.</summary>
    public event EventHandler? Updated;

    /// <summary>Se dispara con los bytes de una respuesta que el emulador debe mandar al servidor.</summary>
    public event EventHandler<byte[]>? ResponseRequested;

    /// <summary>Llegó BEL.</summary>
    public event EventHandler? Campana;

    /// <summary>El servidor fijó un título distinto con OSC 0 o 2; lleva el texto tal como llegó.</summary>
    public event EventHandler<string>? TituloCambiado;

    /// <summary>El servidor pidió con OSC 52 copiar un texto al portapapeles; lleva el texto ya decodificado y nunca vacío.</summary>
    public event EventHandler<string>? CopiaPedida;

    /// <summary>Interpreta lo que mandó el servidor, en UTF-8, y lo aplica al búfer activo.</summary>
    /// <param name="data">Los bytes; una secuencia o un carácter partido entre dos llamadas sigue en la próxima.</param>
    public void Write(ReadOnlySpan<byte> data)
    {
        if (data.Length == 0)
        {
            return;
        }

        while (!data.IsEmpty)
        {
            _decoder.Convert(data, _chars, flush: false, out var bytesUsados, out var count, out _);

            for (var i = 0; i < count; i++)
            {
                var fin = FinDelTramoAscii(i, count);

                if (fin > i)
                {
                    Buffer.WriteAscii(_chars.AsSpan(i, fin - i), _foreground, _background, _flags);
                    _ultimoImpreso = _chars[fin - 1];
                    _altoPendiente = '\0';
                    i = fin - 1;
                }
                else
                {
                    ProcesarUtf16(_chars[i]);
                }
            }

            data = data[bytesUsados..];
        }

        Updated?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Cambia el tamaño de las dos pantallas: redimensionar sólo la activa dejaba la principal con el tamaño viejo al salir de vim o htop.</summary>
    public void Resize(int columnas, int filas)
    {
        _main.Resize(columnas, filas);
        _alternate?.Resize(columnas, filas);
    }

    private void ProcesarUtf16(char c)
    {
        if (char.IsHighSurrogate(c))
        {
            _altoPendiente = c;
            return;
        }

        if (char.IsLowSurrogate(c))
        {
            if (_altoPendiente != '\0')
            {
                var codigo = char.ConvertToUtf32(_altoPendiente, c);
                _altoPendiente = '\0';
                Process(codigo);
            }

            return;
        }

        _altoPendiente = '\0';
        Process(c);
    }

    /// <summary>Avanza la máquina de estados con un carácter.</summary>
    /// <param name="c">El punto de código.</param>
    private void Process(int c)
    {
        if (c is 0x18 or 0x1a)
        {
            _osc.Clear();
            _state = State.Ground;
            return;
        }

        switch (_state)
        {
            case State.Ground:
                Ground(c);
                break;

            case State.Escape:
                Escape(c);
                break;

            case State.EscapeIntermedio:
                EscapeIntermedio(c);
                break;

            case State.Csi:
                Csi(c);
                break;

            case State.CsiIgnorar:
                CsiIgnorar(c);
                break;

            case State.Osc:
                Osc(c);
                break;

            case State.Cadena:
                Cadena(c);
                break;

            case State.CadenaEscape:
                if (c == '\\')
                {
                    _state = State.Ground;
                }
                else
                {
                    // Un ESC suelto dentro de la cadena la corta y empieza otra secuencia.
                    EmpezarEscape();
                    Escape(c);
                }

                break;
        }
    }

    /// <summary>Controles C0 (y los C1 de 8 bits) que se ejecutan aunque haya una secuencia a medias.</summary>
    private bool Control(int c)
    {
        switch (c)
        {
            case 0x1b:
                EmpezarEscape();
                return true;

            case '\r':
                Buffer.CursorX = 0;
                return true;

            case '\n' or '\v' or '\f':
                Buffer.LineFeed();
                if (SaltoConRetorno)
                {
                    Buffer.CursorX = 0;
                }

                return true;

            case '\b':
                Buffer.CursorX = Math.Max(0, Buffer.CursorX - 1);
                return true;

            case '\t':
                Buffer.TabForward();
                return true;

            case '\a':
                Campana?.Invoke(this, EventArgs.Empty);
                return true;

            case 0x0e:
                _usandoG1 = true;
                return true;

            case 0x0f:
                _usandoG1 = false;
                return true;

            case 0x84:
                Buffer.LineFeed();
                return true;

            case 0x85:
                Buffer.CursorX = 0;
                Buffer.LineFeed();
                return true;

            case 0x88:
                Buffer.SetTab();
                return true;

            case 0x8d:
                Buffer.ReverseIndex();
                return true;

            case 0x9b:
                EmpezarCsi();
                return true;

            case 0x9d:
                EmpezarOsc();
                return true;

            case 0x90 or 0x98 or 0x9e or 0x9f:
                _state = State.Cadena;
                return true;

            case < 0x20 or 0x7f or (>= 0x80 and < 0xa0):
                return true;

            default:
                return false;
        }
    }

    private void EmpezarEscape()
    {
        _intermedios.Clear();
        _state = State.Escape;
    }

    /// <summary>Deja la secuencia CSI vacía, lista para juntar prefijo, parámetros e intermedios.</summary>
    private void EmpezarCsi()
    {
        _prefijo = '\0';
        _intermedios.Clear();
        _cantidadDeParametros = 0;
        _cantidadDeValores = 0;
        _inicios[0] = 0;
        _valor = -1;
        _state = State.Csi;
    }

    private void EmpezarOsc()
    {
        _osc.Clear();
        _oscEsValido = true;
        _state = State.Osc;
    }

    private void Ground(int c)
    {
        if (Control(c))
        {
            return;
        }

        Imprimir(c);
    }

    /// <summary>Escribe un carácter imprimible en el cursor, con su ancho y el juego de caracteres activo.</summary>
    /// <param name="c">El punto de código.</param>
    private void Imprimir(int c)
    {
        var ancho = AnchoDeCaracter.De(c);

        if (ancho == 0)
        {
            Buffer.Combinar(char.ConvertFromUtf32(c));
            return;
        }

        _ultimoImpreso = c;

        if (c <= 0xFFFF)
        {
            Buffer.Write(Traducir((char)c), null, ancho, _foreground, _background, _flags);
        }
        else
        {
            Buffer.Write('\uFFFD', char.ConvertFromUtf32(c), ancho, _foreground, _background, _flags);
        }
    }

    /// <summary>Hasta dónde llega, desde <paramref name="desde"/>, un tramo de ASCII imprimible que se puede escribir de una vez: sin secuencia en curso ni juego gráfico de DEC.</summary>
    /// <param name="desde">Primer índice en el bloque decodificado.</param>
    /// <param name="hasta">Índice siguiente al último carácter decodificado.</param>
    /// <returns>El índice siguiente al tramo; igual a <paramref name="desde"/> si no hay tramo.</returns>
    private int FinDelTramoAscii(int desde, int hasta)
    {
        if (_state != State.Ground || (_usandoG1 ? _g1Grafico : _g0Grafico))
        {
            return desde;
        }

        var fin = desde;

        while (fin < hasta && _chars[fin] is >= ' ' and <= '~')
        {
            fin++;
        }

        return fin;
    }

    private char Traducir(char c) =>
        (_usandoG1 ? _g1Grafico : _g0Grafico) && c is >= '\x5f' and <= '\x7e'
            ? GraficosDec[c - '\x5f']
            : c;

    /// <summary>Atiende el carácter que sigue a ESC.</summary>
    /// <param name="c">El punto de código.</param>
    private void Escape(int c)
    {
        if (c == 0x1b)
        {
            EmpezarEscape();
            return;
        }

        if (c < 0x20)
        {
            Control(c);
            return;
        }

        if (c is >= 0x20 and <= 0x2f)
        {
            AgregarIntermedio(c);
            _state = State.EscapeIntermedio;
            return;
        }

        _state = State.Ground;

        switch (c)
        {
            case '[':
                EmpezarCsi();
                break;

            case ']':
                EmpezarOsc();
                break;

            case 'P' or 'X' or '^' or '_':
                _state = State.Cadena;
                break;

            case '=':
                TecladoNumericoEnModoAplicacion = true;
                break;

            case '>':
                TecladoNumericoEnModoAplicacion = false;
                break;

            case '7':
                GuardarCursor();
                break;

            case '8':
                RestaurarCursor();
                break;

            case 'D':
                Buffer.LineFeed();
                break;

            case 'E':
                Buffer.CursorX = 0;
                Buffer.LineFeed();
                break;

            case 'H':
                Buffer.SetTab();
                break;

            case 'M':
                Buffer.ReverseIndex();
                break;

            case 'c':
                Reset();
                break;
        }
    }

    /// <summary>Atiende el carácter que sigue a un ESC con intermedio, como la elección de juego de caracteres.</summary>
    /// <param name="c">El punto de código.</param>
    private void EscapeIntermedio(int c)
    {
        if (c == 0x1b)
        {
            EmpezarEscape();
            return;
        }

        if (c < 0x20)
        {
            Control(c);
            return;
        }

        if (c is >= 0x20 and <= 0x2f)
        {
            AgregarIntermedio(c);
            return;
        }

        _state = State.Ground;

        var intermedio = _intermedios.Length > 0 ? _intermedios[0] : '\0';

        switch (intermedio)
        {
            case '(':
                _g0Grafico = c == '0';
                break;

            case ')':
                _g1Grafico = c == '0';
                break;

            case '#' when c == '8':
                Decaln();
                break;
        }
    }

    /// <summary>Guarda un intermedio de una secuencia ESC; pasado el tope se descarta.</summary>
    /// <param name="c">El intermedio, entre <c>0x20</c> y <c>0x2f</c>.</param>
    private void AgregarIntermedio(int c)
    {
        if (_intermedios.Length < MaximoDeParametros)
        {
            _intermedios.Append((char)c);
        }
    }

    /// <summary>DECALN (<c>ESC # 8</c>): llena la pantalla de "E" para alinear el monitor.</summary>
    private void Decaln()
    {
        for (var y = 0; y < Buffer.Rows; y++)
        {
            for (var x = 0; x < Buffer.Columns; x++)
            {
                Buffer.At(y, x) = new TerminalCell
                {
                    Char = 'E',
                    Foreground = TerminalCell.DefaultColor,
                    Background = TerminalCell.DefaultColor,
                    Flags = CellFlags.None,
                };
            }
        }

        Buffer.ScrollTop = 0;
        Buffer.ScrollBottom = Buffer.Rows - 1;
        Buffer.CursorX = 0;
        Buffer.CursorY = 0;
    }

    /// <summary>Junta parámetros e intermedios de una secuencia CSI y la ejecuta al llegar el final.</summary>
    /// <param name="c">El punto de código.</param>
    private void Csi(int c)
    {
        switch (c)
        {
            case 0x1b:
                EmpezarEscape();
                return;

            case < 0x20:
                Control(c);
                return;

            case 0x7f:
                return;

            case >= '0' and <= '9':
                _valor = Math.Min(65535, (Math.Max(0, _valor) * 10) + (c - '0'));
                return;

            case ':':
                AgregarValor(_valor);
                _valor = -1;
                return;

            case ';':
                CerrarParametro();
                return;

            case >= '<' and <= '?':
                if (_cantidadDeValores == 0 && _valor < 0 && _prefijo == '\0' && _intermedios.Length == 0)
                {
                    _prefijo = (char)c;
                }
                else
                {
                    _state = State.CsiIgnorar;
                }

                return;

            case >= 0x20 and <= 0x2f when _intermedios.Length < MaximoDeParametros:
                _intermedios.Append((char)c);
                return;

            case >= 0x40 and <= 0x7e:
                if (_valor >= 0 || _cantidadDeValores > 0)
                {
                    CerrarParametro();
                }

                _state = State.Ground;
                DespacharCsi((char)c);
                return;

            default:
                _state = State.CsiIgnorar;
                return;
        }
    }

    /// <summary>Suma un valor al parámetro que se está leyendo; pasado el tope se descarta.</summary>
    /// <param name="valor">El número leído, o -1 si vino vacío.</param>
    private void AgregarValor(int valor)
    {
        if (_cantidadDeValores < MaximoDeValores)
        {
            _valores[_cantidadDeValores++] = valor;
        }
    }

    /// <summary>Cierra el parámetro que se está leyendo; pasado el tope de parámetros se descarta entero.</summary>
    private void CerrarParametro()
    {
        AgregarValor(_valor);

        if (_cantidadDeValores > _inicios[_cantidadDeParametros] && _cantidadDeParametros < MaximoDeParametros)
        {
            _inicios[++_cantidadDeParametros] = _cantidadDeValores;
        }
        else
        {
            _cantidadDeValores = _inicios[_cantidadDeParametros];
        }

        _valor = -1;
    }

    private void CsiIgnorar(int c)
    {
        if (c == 0x1b)
        {
            EmpezarEscape();
        }
        else if (c < 0x20)
        {
            Control(c);
        }
        else if (c is >= 0x40 and <= 0x7e)
        {
            _state = State.Ground;
        }
    }

    /// <summary>El parámetro principal número <paramref name="i"/>; -1 si vino vacío o no vino.</summary>
    private int Crudo(int i) => i < _cantidadDeParametros ? _valores[_inicios[i]] : -1;

    /// <summary>El parámetro número <paramref name="i"/> con sus subparámetros: el primero es el principal.</summary>
    /// <param name="i">Índice del parámetro; tiene que ser menor que la cantidad leída.</param>
    private ReadOnlySpan<int> Parametro(int i) =>
        _valores.AsSpan(_inicios[i], _inicios[i + 1] - _inicios[i]);

    /// <summary>El parámetro con el valor por omisión de las secuencias de movimiento: vacío o cero valen <paramref name="omision"/>.</summary>
    private int Arg(int i, int omision = 1)
    {
        var v = Crudo(i);
        return v <= 0 ? omision : v;
    }

    private void DespacharCsi(char final)
    {
        var intermedio = _intermedios.Length > 0 ? _intermedios[0] : '\0';

        switch (_prefijo, intermedio, final)
        {
            case ('\0', '\0', _):
                CsiComun(final);
                break;

            case ('?', '\0', 'h'):
                ModosDec(true);
                break;

            case ('?', '\0', 'l'):
                ModosDec(false);
                break;

            case ('?', '\0', 'n') when Crudo(0) == 6:
                Respond($"\x1b[?{FilaReportada()};{Buffer.CursorX + 1}R");
                break;

            case ('?', '\0', 'J'):
                EraseInDisplay(Math.Max(0, Crudo(0)));
                break;

            case ('?', '\0', 'K'):
                EraseInLine(Math.Max(0, Crudo(0)));
                break;

            case ('>', '\0', 'c'):
                // DA secundario: se contesta como PuTTY. Contestar el primario acá confundía a vim.
                Respond("\x1b[>0;136;0c");
                break;

            case ('\0', ' ', 'q'):
                Decscusr(Math.Max(0, Crudo(0)));
                break;

            case ('\0', '!', 'p'):
                ReinicioSuave();
                break;

            case ('?', '$', 'p'):
                Respond($"\x1b[?{Math.Max(0, Crudo(0))};{EstadoDeModoDec(Crudo(0))}$y");
                break;

                // Lo demás (modifyOtherKeys con '>', DECSCA, XTVERSION...) se consume sin efecto.
        }
    }

    /// <summary>Ejecuta una secuencia CSI sin prefijo.</summary>
    /// <param name="final">El carácter final de la secuencia.</param>
    private void CsiComun(char final)
    {
        var b = Buffer;

        switch (final)
        {
            case 'A': b.CursorY = Math.Max(b.CursorY >= b.ScrollTop ? b.ScrollTop : 0, b.CursorY - Arg(0)); break;
            case 'B' or 'e': b.CursorY = Math.Min(b.CursorY <= b.ScrollBottom ? b.ScrollBottom : b.Rows - 1, b.CursorY + Arg(0)); break;
            case 'C' or 'a': b.CursorX = Math.Min(b.Columns - 1, b.CursorX + Arg(0)); break;
            case 'D': b.CursorX = Math.Max(0, b.CursorX - Arg(0)); break;

            case 'E':
                b.CursorY = Math.Min(b.CursorY <= b.ScrollBottom ? b.ScrollBottom : b.Rows - 1, b.CursorY + Arg(0));
                b.CursorX = 0;
                break;

            case 'F':
                b.CursorY = Math.Max(b.CursorY >= b.ScrollTop ? b.ScrollTop : 0, b.CursorY - Arg(0));
                b.CursorX = 0;
                break;

            case 'G' or '`':
                b.CursorX = Math.Clamp(Arg(0) - 1, 0, b.Columns - 1);
                break;

            case 'd':
                IrAFila(Arg(0) - 1);
                break;

            case 'H' or 'f':
                IrAFila(Arg(0) - 1);
                b.CursorX = Math.Clamp(Arg(1) - 1, 0, b.Columns - 1);
                break;

            case 'I': b.TabForward(Arg(0)); break;
            case 'Z': b.TabBackward(Arg(0)); break;

            case 'g':
                switch (Math.Max(0, Crudo(0)))
                {
                    case 0: b.ClearTab(); break;
                    case 3: b.ClearAllTabs(); break;
                }

                break;

            case 'J': EraseInDisplay(Math.Max(0, Crudo(0))); break;
            case 'K': EraseInLine(Math.Max(0, Crudo(0))); break;

            case 'L': b.InsertLines(Arg(0)); break;
            case 'M': b.DeleteLines(Arg(0)); break;
            case 'P': b.DeleteChars(Arg(0)); break;
            case '@': b.InsertChars(Arg(0)); break;
            case 'X': b.EraseChars(Arg(0)); break;

            case 'S': b.ScrollUp(Arg(0)); break;
            case 'T' when _cantidadDeParametros <= 1: b.ScrollDown(Arg(0)); break;

            case 'b' when _ultimoImpreso >= 0:
                for (var i = Math.Min(Arg(0), 65535); i > 0; i--)
                {
                    Imprimir(_ultimoImpreso);
                }

                break;

            case 'm': ApplyGraphics(); break;

            case 'r':
                {
                    var arriba = Math.Clamp(Arg(0) - 1, 0, b.Rows - 1);
                    var abajo = Math.Clamp(Arg(1, b.Rows) - 1, 0, b.Rows - 1);

                    // Una región de menos de dos filas es inválida y xterm la ignora.
                    if (arriba < abajo)
                    {
                        b.ScrollTop = arriba;
                        b.ScrollBottom = abajo;
                        b.CursorX = 0;
                        b.CursorY = b.OriginMode ? arriba : 0;
                    }

                    break;
                }

            case 'h': ModosAnsi(true); break;
            case 'l': ModosAnsi(false); break;

            case 's': GuardarCursor(); break;
            case 'u': RestaurarCursor(); break;

            case 'n':
                switch (Crudo(0))
                {
                    case 5: Respond("\x1b[0n"); break;
                    case 6: Respond($"\x1b[{FilaReportada()};{b.CursorX + 1}R"); break;
                }

                break;

            case 'c' when Crudo(0) <= 0:
                Respond("\x1b[?6c");
                break;

            case 't':
                switch (Crudo(0))
                {
                    case 18: Respond($"\x1b[8;{b.Rows};{b.Columns}t"); break;
                    case 11: Respond("\x1b[1t"); break;
                }

                break;
        }
    }

    private int FilaReportada() =>
        Buffer.CursorY + 1 - (Buffer.OriginMode ? Buffer.ScrollTop : 0);

    /// <summary>Posiciona en una fila: con DECOM la cuenta arranca en la región y no puede salir de ella.</summary>
    private void IrAFila(int fila)
    {
        var b = Buffer;

        b.CursorY = b.OriginMode
            ? Math.Clamp(fila + b.ScrollTop, b.ScrollTop, b.ScrollBottom)
            : Math.Clamp(fila, 0, b.Rows - 1);
    }

    private void Decscusr(int estilo)
    {
        (FormaDeCursor, CursorParpadea) = estilo switch
        {
            0 or 1 => (FormaDeCursor.Bloque, true),
            2 => (FormaDeCursor.Bloque, false),
            3 => (FormaDeCursor.Subrayado, true),
            4 => (FormaDeCursor.Subrayado, false),
            5 => (FormaDeCursor.Barra, true),
            6 => (FormaDeCursor.Barra, false),
            _ => (FormaDeCursor, CursorParpadea),
        };
    }

    /// <summary>Activa o desactiva los modos ANSI pedidos (SM y RM).</summary>
    /// <param name="activar">True para SM, false para RM.</param>
    private void ModosAnsi(bool activar)
    {
        for (var i = 0; i < _cantidadDeParametros; i++)
        {
            switch (Crudo(i))
            {
                case 4:
                    Buffer.InsertMode = activar;
                    break;

                case 20:
                    SaltoConRetorno = activar;
                    break;
            }
        }
    }

    /// <summary>Activa o desactiva los modos privados DEC pedidos (DECSET y DECRST).</summary>
    /// <param name="activar">True para DECSET, false para DECRST.</param>
    private void ModosDec(bool activar)
    {
        for (var i = 0; i < _cantidadDeParametros; i++)
        {
            switch (Crudo(i))
            {
                case 1:
                    ApplicationCursorKeys = activar;
                    break;

                case 6:
                    Buffer.OriginMode = activar;
                    Buffer.CursorX = 0;
                    Buffer.CursorY = activar ? Buffer.ScrollTop : 0;
                    break;

                case 7:
                    Buffer.AutoWrap = activar;
                    break;

                case 12:
                    CursorParpadea = activar;
                    break;

                case 25:
                    Buffer.CursorVisible = activar;
                    break;

                case 47:
                    UseAlternateScreen(activar, limpiarAlEntrar: false);
                    break;

                case 1047:
                    UseAlternateScreen(activar, limpiarAlEntrar: true);
                    break;

                case 1048:
                    if (activar) { GuardarCursor(); } else { RestaurarCursor(); }
                    break;

                case 1049:
                    if (activar)
                    {
                        GuardarCursor();
                        UseAlternateScreen(true, limpiarAlEntrar: true);
                    }
                    else
                    {
                        UseAlternateScreen(false, limpiarAlEntrar: false);
                        RestaurarCursor();
                    }

                    break;

                case 2004:
                    BracketedPaste = activar;
                    break;

                case 9: _modoDeMouse = activar ? ModoDeMouse.X10 : ModoDeMouse.Ninguno; break;
                case 1000: _modoDeMouse = activar ? ModoDeMouse.Normal : ModoDeMouse.Ninguno; break;
                case 1002: _modoDeMouse = activar ? ModoDeMouse.Arrastre : ModoDeMouse.Ninguno; break;
                case 1003: _modoDeMouse = activar ? ModoDeMouse.Todo : ModoDeMouse.Ninguno; break;
                case 1004: ReportarFoco = activar; break;
                case 1005: CambiarCodificacion(CodificacionDeMouse.Utf8, activar); break;
                case 1006: CambiarCodificacion(CodificacionDeMouse.Sgr, activar); break;
                case 1015: CambiarCodificacion(CodificacionDeMouse.Urxvt, activar); break;
            }
        }
    }

    /// <summary>Pide o suelta una codificación de coordenadas: pedirla reemplaza a la anterior y soltarla sólo vale si es la vigente, como en xterm.</summary>
    /// <param name="codificacion">La codificación del modo.</param>
    /// <param name="activar">Si el modo se pidió o se soltó.</param>
    private void CambiarCodificacion(CodificacionDeMouse codificacion, bool activar)
    {
        if (activar)
        {
            _codificacionDeMouse = codificacion;
        }
        else if (_codificacionDeMouse == codificacion)
        {
            _codificacionDeMouse = CodificacionDeMouse.X10;
        }
    }

    /// <summary>Respuesta a DECRQM: 1 activo, 2 apagado, 0 desconocido.</summary>
    private int EstadoDeModoDec(int modo)
    {
        bool? estado = modo switch
        {
            1 => ApplicationCursorKeys,
            6 => Buffer.OriginMode,
            7 => Buffer.AutoWrap,
            12 => CursorParpadea,
            25 => Buffer.CursorVisible,
            47 or 1047 or 1049 => EnPantallaAlternativa,
            9 => _modoDeMouse == ModoDeMouse.X10,
            1000 => _modoDeMouse == ModoDeMouse.Normal,
            1002 => _modoDeMouse == ModoDeMouse.Arrastre,
            1003 => _modoDeMouse == ModoDeMouse.Todo,
            1004 => ReportarFoco,
            1005 => _codificacionDeMouse == CodificacionDeMouse.Utf8,
            1006 => _codificacionDeMouse == CodificacionDeMouse.Sgr,
            1015 => _codificacionDeMouse == CodificacionDeMouse.Urxvt,
            2004 => BracketedPaste,
            _ => null,
        };

        return estado switch
        {
            true => 1,
            false => 2,
            null => 0,
        };
    }

    private void GuardarCursor() =>
        Buffer.Guardado = new CursorGuardado(
            Buffer.CursorX, Buffer.CursorY, _foreground, _background, _flags,
            _g0Grafico, _g1Grafico, _usandoG1, Buffer.OriginMode, Buffer.WrapPending);

    /// <summary>Restaura cursor, atributos y modo de origen guardados con DECSC; sin nada guardado, vuelve a los valores iniciales.</summary>
    private void RestaurarCursor()
    {
        if (Buffer.Guardado is not { } g)
        {
            Buffer.OriginMode = false;
            Buffer.CursorX = 0;
            Buffer.CursorY = 0;
            _foreground = TerminalCell.DefaultColor;
            _background = TerminalCell.DefaultColor;
            _flags = CellFlags.None;
            _g0Grafico = false;
            _g1Grafico = false;
            _usandoG1 = false;
            Buffer.FondoDeBorrado = TerminalCell.DefaultColor;
            return;
        }

        Buffer.CursorX = Math.Clamp(g.X, 0, Buffer.Columns - 1);
        Buffer.CursorY = Math.Clamp(g.Y, 0, Buffer.Rows - 1);
        Buffer.WrapPending = g.WrapPending;
        Buffer.OriginMode = g.OriginMode;
        _foreground = g.Foreground;
        _background = g.Background;
        _flags = g.Flags;
        _g0Grafico = g.G0Grafico;
        _g1Grafico = g.G1Grafico;
        _usandoG1 = g.UsandoG1;
        Buffer.FondoDeBorrado = _background;
    }

    /// <summary>Entra a la pantalla alternativa o vuelve a la principal; al volver, apaga el mouse por si el programa que la usaba no lo hizo.</summary>
    /// <param name="usar">True para entrar a la alternativa; false para volver a la principal.</param>
    /// <param name="limpiarAlEntrar">Si al entrar se borra lo que la alternativa tenía.</param>
    private void UseAlternateScreen(bool usar, bool limpiarAlEntrar)
    {
        if (usar)
        {
            if (_alternate is null)
            {
                _alternate = new TerminalBuffer(_main.Columns, _main.Rows, scrollbackLimit: 0);
            }
            else if (limpiarAlEntrar)
            {
                _alternate.Clear();
            }

            if (Buffer != _alternate)
            {
                _alternate.CursorX = _main.CursorX;
                _alternate.CursorY = _main.CursorY;
            }

            CopiarModos(_main, _alternate);
            Buffer = _alternate;
        }
        else
        {
            if (_alternate is null)
            {
                return;
            }

            CopiarModos(_alternate, _main);
            _alternate = null;
            Buffer = _main;
            ApagarMouse();
        }

        Buffer.FondoDeBorrado = _background;
    }

    /// <summary>Deja de reportar el mouse y vuelve a la codificación de las coordenadas por omisión.</summary>
    private void ApagarMouse()
    {
        _modoDeMouse = ModoDeMouse.Ninguno;
        _codificacionDeMouse = CodificacionDeMouse.X10;
    }

    private static void CopiarModos(TerminalBuffer desde, TerminalBuffer hacia)
    {
        hacia.AutoWrap = desde.AutoWrap;
        hacia.InsertMode = desde.InsertMode;
        hacia.CursorVisible = desde.CursorVisible;
    }

    /// <summary>ED: borra parte de la pantalla o toda; antes de borrarla entera en la principal, archiva lo que había.</summary>
    /// <param name="mode">0 desde el cursor, 1 hasta el cursor, 2 toda la pantalla, 3 el historial.</param>
    private void EraseInDisplay(int mode)
    {
        var b = Buffer;

        switch (mode)
        {
            case 0:
                b.ClearLine(b.CursorY, b.CursorX);
                for (var y = b.CursorY + 1; y < b.Rows; y++)
                {
                    b.ClearLine(y);
                }

                break;

            case 1:
                b.ClearLine(b.CursorY, 0, b.CursorX);
                for (var y = 0; y < b.CursorY; y++)
                {
                    b.ClearLine(y);
                }

                break;

            case 2:
                if (!EnPantallaAlternativa)
                {
                    b.ArchivarPantalla();
                }

                for (var y = 0; y < b.Rows; y++)
                {
                    b.ClearLine(y);
                }

                break;

            case 3:
                b.ClearScrollback();
                break;
        }

        b.WrapPending = false;
    }

    private void EraseInLine(int mode)
    {
        var b = Buffer;

        switch (mode)
        {
            case 0: b.ClearLine(b.CursorY, b.CursorX); break;
            case 1: b.ClearLine(b.CursorY, 0, b.CursorX); break;
            case 2: b.ClearLine(b.CursorY); break;
        }

        b.WrapPending = false;
    }

    /// <summary>Atributos gráficos (SGR): colores y estilos. Acepta los subparámetros con dos puntos (<c>38:2::r:g:b</c>, <c>4:3</c>).</summary>
    private void ApplyGraphics()
    {
        if (_cantidadDeParametros == 0)
        {
            _valor = 0;
            CerrarParametro();
        }

        for (var i = 0; i < _cantidadDeParametros; i++)
        {
            var p = Parametro(i);
            var code = Math.Max(0, p[0]);

            switch (code)
            {
                case 0:
                    _foreground = TerminalCell.DefaultColor;
                    _background = TerminalCell.DefaultColor;
                    _flags = CellFlags.None;
                    break;

                case 1: _flags |= CellFlags.Bold; break;
                case 2: _flags |= CellFlags.Dim; break;
                case 3: _flags |= CellFlags.Italic; break;

                case 4:
                    if (p.Length > 1 && p[1] == 0)
                    {
                        _flags &= ~CellFlags.Underline;
                    }
                    else
                    {
                        _flags |= CellFlags.Underline;
                    }

                    break;

                case 5 or 6: _flags |= CellFlags.Blink; break;
                case 7: _flags |= CellFlags.Inverse; break;
                case 8: _flags |= CellFlags.Hidden; break;
                case 9: _flags |= CellFlags.Strike; break;
                case 21: _flags |= CellFlags.Underline; break;
                case 22: _flags &= ~(CellFlags.Bold | CellFlags.Dim); break;
                case 23: _flags &= ~CellFlags.Italic; break;
                case 24: _flags &= ~CellFlags.Underline; break;
                case 25: _flags &= ~CellFlags.Blink; break;
                case 27: _flags &= ~CellFlags.Inverse; break;
                case 28: _flags &= ~CellFlags.Hidden; break;
                case 29: _flags &= ~CellFlags.Strike; break;

                case >= 30 and <= 37: _foreground = code - 30; break;
                case >= 40 and <= 47: _background = code - 40; break;
                case >= 90 and <= 97: _foreground = code - 90 + 8; break;
                case >= 100 and <= 107: _background = code - 100 + 8; break;

                case 39: _foreground = TerminalCell.DefaultColor; break;
                case 49: _background = TerminalCell.DefaultColor; break;

                case 38 or 48 or 58:
                    {
                        var color = LeerColorExtendido(ref i);

                        if (color is { } c)
                        {
                            if (code == 38) { _foreground = c; }
                            else if (code == 48) { _background = c; }
                        }

                        break;
                    }
            }
        }

        Buffer.FondoDeBorrado = _background;
    }

    /// <summary>Lee <c>5;n</c> o <c>2;r;g;b</c>, sea en parámetros sueltos o como subparámetros.</summary>
    private int? LeerColorExtendido(ref int i)
    {
        var p = Parametro(i);

        if (p.Length > 1)
        {
            // Forma con dos puntos: 38:5:n, 38:2:r:g:b o 38:2:espacio:r:g:b.
            switch (p[1])
            {
                case 5 when p.Length > 2:
                    return Math.Clamp(p[2], 0, 255);

                case 2 when p.Length >= 6:
                    return TerminalCell.Rgb(Math.Max(0, p[3]), Math.Max(0, p[4]), Math.Max(0, p[5]));

                case 2 when p.Length == 5:
                    return TerminalCell.Rgb(Math.Max(0, p[2]), Math.Max(0, p[3]), Math.Max(0, p[4]));

                default:
                    return null;
            }
        }

        switch (Crudo(i + 1))
        {
            case 5 when i + 2 < _cantidadDeParametros:
                {
                    var indice = Math.Clamp(Crudo(i + 2), 0, 255);
                    i += 2;
                    return indice;
                }

            case 2 when i + 4 < _cantidadDeParametros:
                {
                    var rgb = TerminalCell.Rgb(Math.Max(0, Crudo(i + 2)), Math.Max(0, Crudo(i + 3)), Math.Max(0, Crudo(i + 4)));
                    i += 4;
                    return rgb;
                }

            default:
                return null;
        }
    }

    private void Osc(int c)
    {
        // El terminador ST son 2 bytes (ESC y barra invertida): volviendo a Ground, la barra invertida caía como texto y se imprimía suelta.
        if (c is '\a' or 0x9c || c == 0x1b)
        {
            AplicarOsc();
            _osc.Clear();
            _state = c == 0x1b ? State.CadenaEscape : State.Ground;
            return;
        }

        if (c < 0x20)
        {
            return;
        }

        if (_osc.Length < MaximoDelOsc)
        {
            if (c < 0x10000)
            {
                _osc.Append((char)c);
            }
            else
            {
                _osc.Append(char.ConvertFromUtf32(c));
            }
        }
        else
        {
            _oscEsValido = false;
        }
    }

    private void AplicarOsc()
    {
        if (!_oscEsValido)
        {
            return;
        }

        var texto = _osc.ToString();
        var corte = texto.IndexOf(';', StringComparison.Ordinal);

        if (corte < 0 || !int.TryParse(texto[..corte], out var comando))
        {
            return;
        }

        if (comando is 0 or 2)
        {
            var nuevo = texto[(corte + 1)..];

            if (nuevo != Title)
            {
                Title = nuevo;
                TituloCambiado?.Invoke(this, nuevo);
            }
        }
        else if (comando == 52)
        {
            PedirCopia(texto[(corte + 1)..]);
        }
    }

    /// <summary>Cuántos caracteres admite el OSC en curso: un pedido de copia lleva el texto entero en base64.</summary>
    private int MaximoDelOsc =>
        _osc.Length >= 3 && _osc[0] == '5' && _osc[1] == '2' && _osc[2] == ';' ? MaximoDeCopia : MaximoDeCadena;

    /// <summary>Avisa el texto que el servidor pidió copiar con OSC 52; la consulta del portapapeles, los datos vacíos y el base64 inválido se descartan.</summary>
    /// <param name="argumentos">Lo que sigue a «52;»: los destinos, un punto y coma y el texto en base64.</param>
    private void PedirCopia(string argumentos)
    {
        var corte = argumentos.IndexOf(';', StringComparison.Ordinal);

        if (corte < 0)
        {
            return;
        }

        var datos = argumentos[(corte + 1)..];
        var bytes = new byte[(datos.Length + 3) / 4 * 3];

        if (datos.Length == 0 || !Convert.TryFromBase64String(datos, bytes, out var escritos))
        {
            return;
        }

        var copia = Encoding.UTF8.GetString(bytes, 0, escritos);

        if (copia.Length > 0)
        {
            CopiaPedida?.Invoke(this, copia);
        }
    }

    private void Cadena(int c)
    {
        if (c == 0x1b)
        {
            _state = State.CadenaEscape;
        }
        else if (c == 0x9c)
        {
            _state = State.Ground;
        }
    }

    /// <summary>DECSTR: vuelve los modos y atributos a su valor inicial sin borrar la pantalla.</summary>
    private void ReinicioSuave()
    {
        _foreground = TerminalCell.DefaultColor;
        _background = TerminalCell.DefaultColor;
        _flags = CellFlags.None;
        _g0Grafico = false;
        _g1Grafico = false;
        _usandoG1 = false;
        ApplicationCursorKeys = false;
        TecladoNumericoEnModoAplicacion = false;
        Buffer.CursorVisible = true;
        Buffer.AutoWrap = true;
        Buffer.InsertMode = false;
        Buffer.OriginMode = false;
        Buffer.ScrollTop = 0;
        Buffer.ScrollBottom = Buffer.Rows - 1;
        Buffer.Guardado = null;
        Buffer.FondoDeBorrado = TerminalCell.DefaultColor;
    }

    /// <summary>Vuelve al estado inicial del terminal, como RIS; lo que había en la pantalla principal pasa antes al historial.</summary>
    public void Reset()
    {
        Reinicios++;
        _main.ArchivarPantalla();
        _foreground = TerminalCell.DefaultColor;
        _background = TerminalCell.DefaultColor;
        _flags = CellFlags.None;
        ApplicationCursorKeys = false;
        BracketedPaste = false;
        TecladoNumericoEnModoAplicacion = false;
        ApagarMouse();
        ReportarFoco = false;
        SaltoConRetorno = false;
        FormaDeCursor = FormaDeCursor.Bloque;
        CursorParpadea = true;
        _g0Grafico = false;
        _g1Grafico = false;
        _usandoG1 = false;
        _ultimoImpreso = -1;
        _alternate = null;
        _state = State.Ground;
        Buffer = _main;
        Buffer.FondoDeBorrado = TerminalCell.DefaultColor;
        Buffer.CursorVisible = true;
        Buffer.AutoWrap = true;
        Buffer.InsertMode = false;
        Buffer.OriginMode = false;
        Buffer.Guardado = null;
        Buffer.ResetTabs();
        Buffer.Clear();
    }

    private void Respond(string text) =>
        ResponseRequested?.Invoke(this, Encoding.ASCII.GetBytes(text));
}
