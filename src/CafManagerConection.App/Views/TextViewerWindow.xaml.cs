using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using CafManagerConection.Platform;

namespace CafManagerConection.App.Views;

/// <summary>Visor de sólo lectura para texto estático de un servidor, como la configuración efectiva de nginx. Un registro no se muestra acá: se sigue en vivo en <see cref="VisorDeRegistroWindow"/>.</summary>
[SupportedOSPlatform("windows")]
public partial class TextViewerWindow : Window
{
    /// <summary>Texto original, tal como lo entregó el servidor. Es lo que se copia.</summary>
    private readonly string _original;

    private TextViewerWindow(string titulo, string contenido, bool resaltarNginx = true)
    {
        InitializeComponent();

        Title = titulo;
        _original = contenido ?? string.Empty;

        if (resaltarNginx)
        {
            MostrarComoCodigo();
        }
        else
        {
            MostrarTalCual();
        }
    }

    /// <summary>Sin resaltado: la salida de un comando no es configuración de nginx y colorearla como tal confunde.</summary>
    private void MostrarTalCual() =>
        _codigo.Document = new FlowDocument(
            new Paragraph(new Run(_original)) { Margin = new Thickness(0) })
        {
            PageWidth = 4000,
            FontFamily = _codigo.FontFamily,
            FontSize = 13,
        };

    private void MostrarComoCodigo()
    {
        var parrafo = new Paragraph { Margin = new Thickness(0) };
        var tramos = ResaltadorDeNginx.Analizar(_original);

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

    private void AlBuscar(object sender, RoutedEventArgs e)
    {
        var texto = _buscar.Text;

        if (texto.Length == 0)
        {
            _codigo.Selection.Select(_codigo.Document.ContentStart, _codigo.Document.ContentStart);
            _resultado.Text = string.Empty;
            return;
        }

        var i = _original.IndexOf(texto, StringComparison.OrdinalIgnoreCase);

        if (i < 0)
        {
            _resultado.Text = "sin coincidencias";
            return;
        }

        var inicio = _codigo.Document.ContentStart.GetPositionAtOffset(i + 1, LogicalDirection.Forward);
        var fin = inicio?.GetPositionAtOffset(texto.Length, LogicalDirection.Forward);

        if (inicio is null || fin is null)
        {
            _resultado.Text = string.Empty;
            return;
        }

        _codigo.Selection.Select(inicio, fin);
        _codigo.Focus();
        _resultado.Text = "1 coincidencia";
    }

    private void AlCopiar(object sender, RoutedEventArgs e)
    {
        try
        {
            Clipboard.SetText(_original);
        }
        catch (COMException)
        {
        }
    }

    /// <summary>Muestra un archivo de configuración con resaltado de sintaxis, en modal y sin seguir nada.</summary>
    public static void Mostrar(Window owner, string titulo, string contenido) =>
        new TextViewerWindow(titulo, contenido) { Owner = owner }.ShowDialog();

    /// <summary>Muestra la salida de un comando tal como llegó, sin resaltado, y la deja al final.</summary>
    public static void MostrarSalida(Window owner, string titulo, string salida)
    {
        var ventana = new TextViewerWindow(titulo, salida, resaltarNginx: false) { Owner = owner };

        // Lo que importa de un pull o un up es cómo terminó, y eso está abajo.
        ventana.Loaded += (_, _) => ventana._codigo.ScrollToEnd();
        ventana.ShowDialog();
    }
}
