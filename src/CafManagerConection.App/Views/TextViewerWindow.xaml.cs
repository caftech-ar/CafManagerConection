using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using CafManagerConection.App.Services;
using CafManagerConection.Platform;

namespace CafManagerConection.App.Views;

/// <summary>Visor de sólo lectura para texto de un servidor: la configuración efectiva de nginx, un archivo compose o la salida de docker compose, que se va compactando mientras corre. Un registro no se muestra acá: se sigue en vivo en <see cref="VisorDeRegistroWindow"/>.</summary>
[SupportedOSPlatform("windows")]
public partial class TextViewerWindow : Window
{
    private const int FrecuenciaDeVolcadoMs = 200;

    /// <summary>Texto original, tal como lo entregó el servidor. Es lo que se copia.</summary>
    private string _original;

    /// <summary>El texto del documento coloreado, que es donde se busca.</summary>
    private string _mostrado = string.Empty;

    private readonly StringBuilder _pendiente = new();
    private SalidaCompactaDeCompose? _compactada;

    private DispatcherTimer? _volcado;
    private Action? _alCancelar;
    private bool _enVivo;
    private bool _enCurso;

    /// <summary>Crea el visor con el texto ya puesto, coloreado o tal cual.</summary>
    /// <param name="titulo">El título.</param>
    /// <param name="contenido">El texto.</param>
    /// <param name="resaltador">Parte el texto en tramos para colorearlo; null para mostrarlo tal cual.</param>
    private TextViewerWindow(
        string titulo, string contenido, Func<string?, IReadOnlyList<TramoResaltado>>? resaltador)
    {
        InitializeComponent();

        Title = titulo;
        _original = contenido ?? string.Empty;

        if (resaltador is not null)
        {
            MostrarComoCodigo(resaltador);
        }
        else
        {
            MostrarTalCual();
        }
    }

    /// <summary>Sin resaltado: la salida de un comando no es configuración de nginx y colorearla como tal confunde.</summary>
    private void MostrarTalCual()
    {
        _salida.Text = _original;
        _salida.Visibility = Visibility.Visible;
        _codigo.Visibility = Visibility.Collapsed;
    }

    /// <summary>Si el texto está en la caja de salida y no en el documento resaltado.</summary>
    private bool EsSalida => _salida.Visibility == Visibility.Visible;

    /// <summary>Muestra el texto coloreado según los tramos que da el resaltador.</summary>
    /// <param name="resaltador">Parte el texto en tramos.</param>
    private void MostrarComoCodigo(Func<string?, IReadOnlyList<TramoResaltado>> resaltador)
    {
        _mostrado = _original;
        var parrafo = new Paragraph { Margin = new Thickness(0) };
        var tramos = resaltador(_original);

        if (tramos.Count == 0)
        {
            parrafo.Inlines.Add(new Run(_original));
        }
        else
        {
            foreach (var tramo in tramos)
            {
                var texto = _original.Substring(tramo.Desde, tramo.Largo);
                var run = new Run(texto);

                if (PincelDe(tramo.Tipo) is { } pincel)
                {
                    run.Foreground = pincel;
                }

                if (tramo.Tipo == TipoDeTramo.Comentario)
                {
                    run.FontStyle = FontStyles.Italic;
                }

                parrafo.Inlines.Add(run);
            }
        }

        _codigo.Document = new FlowDocument(parrafo)
        {
            PageWidth = 4000,
            FontFamily = _codigo.FontFamily,
            FontSize = 13,
        };
    }

    /// <summary>Muestra la salida de compose compactada y coloreada, y la deja al final.</summary>
    /// <param name="salida">La salida compactada hasta ahora.</param>
    private void MostrarCompactada(SalidaCompactaDeCompose salida)
    {
        var parrafo = new Paragraph { Margin = new Thickness(0) };
        var mostrado = new StringBuilder();

        foreach (var linea in salida.Lineas())
        {
            var run = new Run(linea.Texto + "\n");

            if (ClaveDelTono(linea.Tono) is { } clave)
            {
                run.SetResourceReference(TextElement.ForegroundProperty, clave);
            }

            parrafo.Inlines.Add(run);
            mostrado.Append(linea.Texto).Append('\n');
        }

        _mostrado = mostrado.ToString();
        _codigo.Document = new FlowDocument(parrafo)
        {
            PageWidth = 4000,
            FontFamily = _codigo.FontFamily,
            FontSize = 13,
        };

        _salida.Visibility = Visibility.Collapsed;
        _codigo.Visibility = Visibility.Visible;
        _codigo.ScrollToEnd();
    }

    /// <summary>El recurso de color de cada tono de la salida de compose.</summary>
    /// <param name="tono">El tono.</param>
    /// <returns>La clave del pincel, o null para el color del texto.</returns>
    private static string? ClaveDelTono(TonoDeCompose tono) => tono switch
    {
        TonoDeCompose.EnCurso => "Primario",
        TonoDeCompose.Listo => "EstadoConectado",
        TonoDeCompose.Tenue => "TextoTenue",
        TonoDeCompose.Advertencia => "EstadoConectando",
        TonoDeCompose.Error => "Destructivo",
        _ => null,
    };

    private Brush? PincelDe(TipoDeTramo tipo) => tipo switch
    {
        TipoDeTramo.Comentario => (Brush)FindResource("TextoTenue"),
        TipoDeTramo.Bloque => (Brush)FindResource("IconoVioleta"),
        TipoDeTramo.Directiva => (Brush)FindResource("IconoAzul"),
        TipoDeTramo.Cadena => (Brush)FindResource("IconoLima"),
        TipoDeTramo.Numero => (Brush)FindResource("IconoAmbar"),
        TipoDeTramo.Variable => (Brush)FindResource("IconoCyan"),
        _ => null,
    };

    /// <summary>Busca lo escrito, selecciona y lleva a la vista la primera coincidencia, y deja el foco en el campo de búsqueda.</summary>
    /// <param name="sender">El campo de búsqueda.</param>
    /// <param name="e">El evento.</param>
    private void AlBuscar(object sender, RoutedEventArgs e)
    {
        var texto = _buscar.Text;

        if (EsSalida)
        {
            BuscarEnLaSalida(texto);
            return;
        }

        if (texto.Length == 0)
        {
            QuitarSeleccionDelCodigo();
            _resultado.Text = string.Empty;
            return;
        }

        var i = _mostrado.IndexOf(texto, StringComparison.OrdinalIgnoreCase);

        if (i < 0)
        {
            QuitarSeleccionDelCodigo();
            _resultado.Text = "sin coincidencias";
            return;
        }

        var inicio = PosicionDe(i);
        var fin = PosicionDe(i + texto.Length);

        if (inicio is null || fin is null)
        {
            QuitarSeleccionDelCodigo();
            _resultado.Text = string.Empty;
            return;
        }

        _codigo.Selection.Select(inicio, fin);
        LlevarALaVista(inicio);
        _resultado.Text = "1 coincidencia";
    }

    /// <summary>Evita que Enter en el campo de búsqueda active el botón por defecto y cierre el visor.</summary>
    /// <param name="sender">El campo de búsqueda.</param>
    /// <param name="e">La tecla pulsada.</param>
    private void AlTeclearEnBusqueda(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
        }
    }

    /// <summary>Deja el documento resaltado sin nada seleccionado.</summary>
    private void QuitarSeleccionDelCodigo() =>
        _codigo.Selection.Select(_codigo.Document.ContentStart, _codigo.Document.ContentStart);

    /// <summary>Desplaza el documento resaltado, sin darle el foco, hasta que la posición quede visible y centrada en lo que falte.</summary>
    /// <param name="posicion">Dónde empieza la coincidencia.</param>
    private void LlevarALaVista(TextPointer posicion)
    {
        var caracter = posicion.GetCharacterRect(LogicalDirection.Forward);

        if (caracter.IsEmpty)
        {
            return;
        }

        if (caracter.Top < 0 || caracter.Bottom > _codigo.ViewportHeight)
        {
            _codigo.ScrollToVerticalOffset(
                _codigo.VerticalOffset + caracter.Top - _codigo.ViewportHeight / 2);
        }

        if (caracter.Left < 0 || caracter.Right > _codigo.ViewportWidth)
        {
            _codigo.ScrollToHorizontalOffset(
                _codigo.HorizontalOffset + caracter.Left - _codigo.ViewportWidth / 2);
        }
    }

    /// <summary>Selecciona la primera coincidencia en la caja de salida sin quitarle el foco al campo de búsqueda.</summary>
    /// <param name="texto">Lo buscado; vacío limpia la selección.</param>
    private void BuscarEnLaSalida(string texto)
    {
        var i = texto.Length == 0 ? -1 : _salida.Text.IndexOf(texto, StringComparison.OrdinalIgnoreCase);

        if (i < 0)
        {
            _salida.Select(0, 0);
            _resultado.Text = texto.Length == 0 ? string.Empty : "sin coincidencias";
            return;
        }

        _salida.Select(i, texto.Length);
        _salida.ScrollToLine(_salida.GetLineIndexFromCharacterIndex(i));
        _resultado.Text = "1 coincidencia";
    }

    /// <summary>La posición del documento que corresponde a un carácter del texto original.</summary>
    /// <param name="indice">Índice en el texto original; el largo del texto da el final.</param>
    /// <returns>La posición, o null si el índice queda fuera del documento.</returns>
    private TextPointer? PosicionDe(int indice)
    {
        var puntero = _codigo.Document.ContentStart;
        var restante = indice;

        while (puntero is not null)
        {
            if (puntero.GetPointerContext(LogicalDirection.Forward) == TextPointerContext.Text)
            {
                var largo = puntero.GetTextRunLength(LogicalDirection.Forward);

                if (restante <= largo)
                {
                    return puntero.GetPositionAtOffset(restante, LogicalDirection.Forward);
                }

                restante -= largo;
            }

            puntero = puntero.GetNextContextPosition(LogicalDirection.Forward);
        }

        return null;
    }

    /// <summary>Copia el texto entero al portapapeles; si el portapapeles está tomado, no hace nada.</summary>
    /// <param name="sender">El botón.</param>
    /// <param name="e">El evento.</param>
    private void AlCopiar(object sender, RoutedEventArgs e)
    {
        try
        {
            Clipboard.SetText(EsSalida ? _salida.Text : _original);
        }
        catch (COMException)
        {
        }
    }

    /// <summary>Muestra un archivo de configuración con resaltado de sintaxis, en modal y sin seguir nada.</summary>
    /// <param name="owner">La ventana dueña.</param>
    /// <param name="titulo">El título.</param>
    /// <param name="contenido">El texto de la configuración.</param>
    /// <param name="linea">La línea donde se posiciona el visor, contando desde 1; 0 o 1 lo deja al comienzo.</param>
    public static void Mostrar(Window owner, string titulo, string contenido, int linea = 0)
    {
        var ventana = new TextViewerWindow(titulo, contenido, ResaltadorDeNginx.Analizar) { Owner = owner };

        if (linea > 1)
        {
            ventana.Loaded += (_, _) => ventana.UbicarEnLaLinea(linea);
        }

        ventana.ShowDialog();
    }

    /// <summary>Selecciona una línea del texto y la trae a la vista.</summary>
    /// <param name="linea">El número de línea, contando desde 1.</param>
    private void UbicarEnLaLinea(int linea)
    {
        var inicio = LineasDeTexto.IndiceDeLinea(_mostrado, linea);
        var fin = LineasDeTexto.FinDeLinea(_mostrado, inicio);

        if (PosicionDe(inicio) is not { } desde || PosicionDe(fin) is not { } hasta)
        {
            return;
        }

        _codigo.Selection.Select(desde, hasta);
        _codigo.UpdateLayout();
        _codigo.ScrollToVerticalOffset(
            _codigo.VerticalOffset + desde.GetCharacterRect(LogicalDirection.Forward).Top);
    }

    /// <summary>Muestra la salida de un comando tal como llegó, sin resaltado, y la deja al final.</summary>
    /// <param name="owner">La ventana dueña.</param>
    /// <param name="titulo">El título.</param>
    /// <param name="salida">La salida entera.</param>
    public static void MostrarSalida(Window owner, string titulo, string salida)
    {
        var ventana = new TextViewerWindow(titulo, salida, resaltador: null) { Owner = owner };

        // Lo que importa de un pull o un up es cómo terminó, y eso está abajo.
        ventana.Loaded += (_, _) => ventana._salida.ScrollToEnd();
        ventana.ShowDialog();
    }

    /// <summary>Muestra un archivo YAML, como un docker-compose.yml, coloreado y desde el comienzo.</summary>
    /// <param name="owner">La ventana dueña.</param>
    /// <param name="titulo">El título.</param>
    /// <param name="contenido">El texto del archivo.</param>
    public static void MostrarArchivo(Window owner, string titulo, string contenido) =>
        new TextViewerWindow(titulo, contenido, ResaltadorDeYaml.Analizar) { Owner = owner }.ShowDialog();

    /// <summary>Abre el visor sin bloquear, para ir mostrando compactada la salida de docker compose mientras corre.</summary>
    /// <param name="owner">La ventana dueña.</param>
    /// <param name="titulo">El título mientras corre.</param>
    /// <param name="alCancelar">Corta el comando: se llama al tocar Cancelar o al cerrar la ventana, después de confirmarlo.</param>
    /// <returns>El visor abierto, para pasarle las líneas con <see cref="Agregar"/> y el final con <see cref="Terminar"/>.</returns>
    public static TextViewerWindow AbrirEnVivo(Window owner, string titulo, Action alCancelar)
    {
        var ventana = new TextViewerWindow(titulo, string.Empty, resaltador: null)
        {
            Owner = owner,
            _alCancelar = alCancelar,
            _enVivo = true,
            _enCurso = true,
            _compactada = new SalidaCompactaDeCompose(),
        };

        ventana.MostrarCompactada(ventana._compactada);
        ventana._nota.Text = "En curso: cada servicio y cada capa se actualiza en su línea.";
        ventana._cancelar.Visibility = Visibility.Visible;
        ventana._volcado = new DispatcherTimer(
            TimeSpan.FromMilliseconds(FrecuenciaDeVolcadoMs),
            DispatcherPriority.Background,
            (_, _) => ventana.Volcar(),
            ventana.Dispatcher);

        ventana.Closing += ventana.AlCerrarse;
        ventana.Closed += (_, _) => ventana._volcado.Stop();
        ventana.Show();

        return ventana;
    }

    /// <summary>Suma una línea a la salida en vivo; se puede llamar desde cualquier hilo.</summary>
    /// <param name="linea">La línea, sin el salto final.</param>
    public void Agregar(string linea)
    {
        lock (_pendiente)
        {
            _pendiente.Append(linea).Append('\n');
        }
    }

    /// <summary>Deja el visor en vivo como texto fijo, con el título y el texto finales.</summary>
    /// <param name="titulo">El título con cómo terminó.</param>
    /// <param name="texto">La salida entera con el error o el motivo del corte; reemplaza lo que se fue mostrando y es lo que se copia.</param>
    public void Terminar(string titulo, string texto)
    {
        _enCurso = false;
        _volcado?.Stop();

        lock (_pendiente)
        {
            _pendiente.Clear();
        }

        _original = texto ?? string.Empty;
        _compactada = new SalidaCompactaDeCompose();

        foreach (var linea in _original.ReplaceLineEndings("\n").Split('\n'))
        {
            _compactada.Agregar(linea);
        }

        MostrarCompactada(_compactada);
        Title = titulo;
        _nota.Text = "Terminó. «Copiar todo» copia la salida completa, sin compactar.";
        _cancelar.Visibility = Visibility.Collapsed;
    }

    /// <summary>Suma a la vista compactada lo que llegó desde el último volcado.</summary>
    private void Volcar()
    {
        string texto;

        lock (_pendiente)
        {
            if (_pendiente.Length == 0 || _compactada is null)
            {
                return;
            }

            texto = _pendiente.ToString();
            _pendiente.Clear();
        }

        _original += texto;

        foreach (var linea in texto[..^1].Split('\n'))
        {
            _compactada.Agregar(linea);
        }

        MostrarCompactada(_compactada);
    }

    /// <summary>Pregunta antes de cortar un comando que sigue corriendo.</summary>
    /// <returns>Si se confirmó el corte.</returns>
    private bool ConfirmarCorte() =>
        Dialogos.Confirmar(
            this,
            "¿Cancelar?",
            "Se corta la conexión con el servidor. Lo que el comando ya hizo queda hecho y no se "
            + "puede asegurar en qué punto se detiene.",
            "Cancelar el comando",
            destructivo: true);

    /// <summary>Corta el comando en curso, después de confirmarlo.</summary>
    /// <param name="sender">El botón.</param>
    /// <param name="e">El evento.</param>
    private void AlCancelar(object sender, RoutedEventArgs e)
    {
        if (!_enCurso || !ConfirmarCorte())
        {
            return;
        }

        _cancelar.IsEnabled = false;
        _nota.Text = "Cancelando…";
        _alCancelar?.Invoke();
    }

    /// <summary>Cierra el visor en vivo; el modal lo cierra el propio botón, que cancela el diálogo.</summary>
    /// <param name="sender">El botón.</param>
    /// <param name="e">El evento.</param>
    private void AlCerrar(object sender, RoutedEventArgs e)
    {
        if (_enVivo)
        {
            Close();
        }
    }

    /// <summary>Si el comando sigue corriendo, pregunta antes de cerrar y lo corta; si no se confirma, la ventana queda abierta.</summary>
    /// <param name="sender">La ventana.</param>
    /// <param name="e">Permite cancelar el cierre.</param>
    private void AlCerrarse(object? sender, CancelEventArgs e)
    {
        if (!_enCurso)
        {
            return;
        }

        if (!ConfirmarCorte())
        {
            e.Cancel = true;
            return;
        }

        _enCurso = false;
        _alCancelar?.Invoke();
    }
}
