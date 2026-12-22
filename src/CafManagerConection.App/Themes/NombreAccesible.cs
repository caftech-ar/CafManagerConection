using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Runtime.Versioning;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace CafManagerConection.App.Themes;

/// <summary>Le da a un botón sólo de icono el texto de su ayuda como nombre de automatización.</summary>
/// <remarks>
/// Un botón cuyo contenido es un icono no tiene texto que un lector de pantalla pueda leer. Con
/// <see cref="DesdeLaAyudaProperty"/> puesta en su estilo, el nombre sale de la ayuda y la sigue si
/// la ayuda cambia; un nombre explícito del botón nunca se pisa, y un botón con texto no se toca.
/// </remarks>
[SupportedOSPlatform("windows")]
public static class NombreAccesible
{
    private const int LargoMaximoDeUnGlifo = 2;

    public static readonly DependencyProperty DesdeLaAyudaProperty = DependencyProperty.RegisterAttached(
        "DesdeLaAyuda",
        typeof(bool),
        typeof(NombreAccesible),
        new PropertyMetadata(false, AlCambiar));

    private static readonly DependencyPropertyDescriptor? AyudaDelElemento =
        DependencyPropertyDescriptor.FromProperty(FrameworkElement.ToolTipProperty, typeof(FrameworkElement));

    private static readonly ConditionalWeakTable<FrameworkElement, string> AyudaCopiada = new();

    /// <summary>Lee si el nombre de automatización del elemento sale del texto de su ayuda.</summary>
    /// <param name="elemento">El botón.</param>
    public static bool GetDesdeLaAyuda(FrameworkElement elemento) =>
        (bool)elemento.GetValue(DesdeLaAyudaProperty);

    /// <summary>Hace que el nombre de automatización del elemento salga del texto de su ayuda.</summary>
    /// <param name="elemento">El botón.</param>
    /// <param name="valor"><c>true</c> para copiar la ayuda como nombre; <c>false</c> para dejar de hacerlo.</param>
    public static void SetDesdeLaAyuda(FrameworkElement elemento, bool valor) =>
        elemento.SetValue(DesdeLaAyudaProperty, valor);

    /// <summary>Engancha o suelta el seguimiento de la ayuda cuando el comportamiento se activa o se desactiva.</summary>
    /// <param name="destino">El botón sobre el que se puso la propiedad.</param>
    /// <param name="e">El valor nuevo de la propiedad.</param>
    private static void AlCambiar(DependencyObject destino, DependencyPropertyChangedEventArgs e)
    {
        if (destino is not FrameworkElement elemento)
        {
            return;
        }

        elemento.Loaded -= AlCargar;
        elemento.Unloaded -= AlDescargar;
        AyudaDelElemento?.RemoveValueChanged(elemento, AlCambiarLaAyuda);

        if (e.NewValue is not true)
        {
            return;
        }

        elemento.Loaded += AlCargar;
        elemento.Unloaded += AlDescargar;
        Copiar(elemento);
    }

    /// <summary>Copia la ayuda al mostrarse el botón y empieza a seguir sus cambios.</summary>
    private static void AlCargar(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement elemento)
        {
            return;
        }

        Copiar(elemento);

        AyudaDelElemento?.RemoveValueChanged(elemento, AlCambiarLaAyuda);
        AyudaDelElemento?.AddValueChanged(elemento, AlCambiarLaAyuda);
    }

    /// <summary>Deja de seguir los cambios de la ayuda cuando el botón sale de pantalla.</summary>
    private static void AlDescargar(object sender, RoutedEventArgs e) =>
        AyudaDelElemento?.RemoveValueChanged(sender, AlCambiarLaAyuda);

    /// <summary>Vuelve a copiar la ayuda cuando cambia mientras el botón está a la vista.</summary>
    private static void AlCambiarLaAyuda(object? sender, EventArgs e)
    {
        if (sender is FrameworkElement elemento)
        {
            Copiar(elemento);
        }
    }

    /// <summary>Pone la ayuda como nombre si el elemento es sólo de icono y su nombre no es explícito.</summary>
    /// <param name="elemento">El botón.</param>
    private static void Copiar(FrameworkElement elemento)
    {
        if (!EsSoloDeIcono(elemento)
            || TextoDeLaAyuda(elemento.ToolTip) is not { } ayuda
            || TieneNombreExplicito(elemento))
        {
            return;
        }

        AutomationProperties.SetName(elemento, ayuda);
        AyudaCopiada.AddOrUpdate(elemento, ayuda);
    }

    /// <summary>Dice si el nombre fue puesto por quien armó el botón y no copiado de la ayuda por este comportamiento.</summary>
    /// <param name="elemento">El botón.</param>
    private static bool TieneNombreExplicito(FrameworkElement elemento)
    {
        var actual = AutomationProperties.GetName(elemento);

        return actual.Length > 0
               && !(AyudaCopiada.TryGetValue(elemento, out var copiada)
                    && string.Equals(actual, copiada, StringComparison.Ordinal));
    }

    /// <summary>Dice si el contenido del botón es un icono, o una fila de iconos, o un único símbolo sin letras.</summary>
    /// <param name="elemento">El botón.</param>
    private static bool EsSoloDeIcono(FrameworkElement elemento) =>
        elemento is ContentControl { Content: var contenido } && EsIcono(contenido);

    /// <summary>Dice si un contenido se dibuja sin texto: un icono, una fila de iconos o un símbolo.</summary>
    /// <param name="contenido">Lo que tiene el botón por contenido.</param>
    private static bool EsIcono(object? contenido) => contenido switch
    {
        IconoVectorial => true,
        Panel panel => panel.Children.Count > 0 && panel.Children.OfType<UIElement>().All(EsIcono),
        string texto => EsGlifo(texto),
        _ => false,
    };

    /// <summary>Dice si un texto es un único símbolo, como la cruz de cerrar, y no una palabra.</summary>
    /// <param name="texto">El texto del botón.</param>
    private static bool EsGlifo(string texto) =>
        texto.Length is > 0 and <= LargoMaximoDeUnGlifo && !texto.Any(char.IsLetterOrDigit);

    /// <summary>Saca el texto de una ayuda que sea un texto o un <see cref="ToolTip"/> con texto.</summary>
    /// <param name="ayuda">El valor de la propiedad de ayuda del botón.</param>
    /// <returns>El texto, o <c>null</c> si la ayuda no es un texto o está en blanco.</returns>
    private static string? TextoDeLaAyuda(object? ayuda) => ayuda switch
    {
        string texto when !string.IsNullOrWhiteSpace(texto) => texto,
        ToolTip { Content: string texto } when !string.IsNullOrWhiteSpace(texto) => texto,
        _ => null,
    };
}
