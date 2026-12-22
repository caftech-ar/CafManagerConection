using System.Globalization;
using System.Runtime.Versioning;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace CafManagerConection.App.Themes;

/// <summary>Muestra el texto completo en una ayuda emergente cuando un TextBlock lo tiene recortado.</summary>
[SupportedOSPlatform("windows")]
public static class AyudaDeTextoRecortado
{
    /// <summary>Cuánto tarda en aparecer la ayuda emergente, en milisegundos.</summary>
    public const int DemoraDeLaAyuda = 200;

    private const double Tolerancia = 0.5;

    private const double AnchoMaximoDeLaAyuda = 520;

    public static readonly DependencyProperty ActivaProperty = DependencyProperty.RegisterAttached(
        "Activa",
        typeof(bool),
        typeof(AyudaDeTextoRecortado),
        new PropertyMetadata(false, AlCambiarActiva));

    /// <summary>Lee si el TextBlock muestra su texto completo en una ayuda cuando está recortado.</summary>
    /// <param name="texto">El TextBlock.</param>
    public static bool GetActiva(TextBlock texto) => (bool)texto.GetValue(ActivaProperty);

    /// <summary>Fija si el TextBlock muestra su texto completo en una ayuda cuando está recortado.</summary>
    /// <param name="texto">El TextBlock.</param>
    /// <param name="valor">Verdadero para activar la ayuda.</param>
    public static void SetActiva(TextBlock texto, bool valor) =>
        texto.SetValue(ActivaProperty, valor);

    /// <summary>Dice si el texto dibujado es más grande que el lugar que tiene y por eso se ve recortado.</summary>
    /// <param name="texto">El TextBlock ya dibujado.</param>
    /// <returns>Verdadero si el texto entero no entra: más ancho que el control, o más alto que su altura máxima si ajusta líneas.</returns>
    public static bool NoEntra(TextBlock texto)
    {
        if (texto.Text.Length == 0 || texto.ActualWidth <= 0)
        {
            return false;
        }

        var medido = new FormattedText(
            texto.Text,
            CultureInfo.CurrentCulture,
            texto.FlowDirection,
            new Typeface(texto.FontFamily, texto.FontStyle, texto.FontWeight, texto.FontStretch),
            texto.FontSize,
            Brushes.Black,
            null,
            TextOptions.GetTextFormattingMode(texto),
            VisualTreeHelper.GetDpi(texto).PixelsPerDip);

        if (texto.TextWrapping == TextWrapping.NoWrap)
        {
            return Excede(medido.WidthIncludingTrailingWhitespace, texto.ActualWidth);
        }

        if (double.IsInfinity(texto.MaxHeight))
        {
            return false;
        }

        medido.MaxTextWidth = texto.ActualWidth;

        return Excede(medido.Height, texto.ActualHeight);
    }

    /// <summary>Compara lo que el texto necesita con lo que se ve, con una tolerancia por redondeo.</summary>
    /// <param name="necesario">Lo que ocupa el texto entero.</param>
    /// <param name="visible">Lo que ocupa el control.</param>
    /// <returns>Verdadero si lo necesario supera lo visible por más que la tolerancia.</returns>
    public static bool Excede(double necesario, double visible) => necesario > visible + Tolerancia;

    /// <summary>Engancha la ayuda al TextBlock cuando se activa y la suelta cuando se desactiva.</summary>
    /// <param name="destino">El elemento cuya propiedad cambió.</param>
    /// <param name="e">El cambio.</param>
    private static void AlCambiarActiva(DependencyObject destino, DependencyPropertyChangedEventArgs e)
    {
        if (destino is not TextBlock texto)
        {
            return;
        }

        texto.ToolTipOpening -= AlAbrirLaAyuda;

        if (e.NewValue is not true)
        {
            return;
        }

        texto.ToolTipOpening += AlAbrirLaAyuda;
        texto.ToolTip ??= string.Empty;
        ToolTipService.SetInitialShowDelay(texto, DemoraDeLaAyuda);
    }

    /// <summary>Arma la ayuda al abrirse con el texto entero si está recortado; si entra, cancela la apertura.</summary>
    /// <param name="origen">El TextBlock.</param>
    /// <param name="e">La apertura, que se cancela si no hay nada que mostrar.</param>
    private static void AlAbrirLaAyuda(object origen, ToolTipEventArgs e)
    {
        if (origen is not TextBlock texto)
        {
            return;
        }

        if (!NoEntra(texto))
        {
            e.Handled = true;
            return;
        }

        texto.ToolTip = new TextBlock
        {
            Text = texto.Text,
            TextWrapping = TextWrapping.Wrap,
            MaxWidth = AnchoMaximoDeLaAyuda,
        };
    }
}
