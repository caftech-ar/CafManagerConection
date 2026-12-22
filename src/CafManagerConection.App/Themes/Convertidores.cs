using CafManagerConection.Domain.Settings;
using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using CafManagerConection.Domain.Connections;
using CafManagerConection.Domain.Sessions;

namespace CafManagerConection.App.Themes;

/// <summary>Convertidores para los enlaces del XAML.</summary>
internal static class Pinceles
{
    /// <summary>Pincel de la paleta activa, con una reserva por si el recurso no está.</summary>
    public static Brush De(string clave)
    {
        if (Application.Current?.TryFindResource(clave) is Brush pincel)
        {
            return pincel;
        }

        return Brushes.Gray;
    }

    /// <summary>Pincel de una clave de la paleta de iconos («azul», «verde»...).</summary>
    public static Brush DeColor(string? clave) => De(PaletaIconos.ClaveDeRecurso(clave));
}

/// <summary>Seminegrita para las carpetas, normal para el resto.</summary>
public sealed class SiNegrita : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is true ? FontWeights.SemiBold : FontWeights.Normal;

    public object ConvertBack(object? value, Type t, object? p, CultureInfo c) =>
        throw new NotSupportedException();
}

public sealed class TextoDeEstado : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value switch
        {
            SessionState.Connected => "Sesión conectada",
            SessionState.Connecting => "Conectando…",
            SessionState.Error => "La sesión falló",
            SessionState.Disconnected => "Sesión desconectada",
            _ => "Sin sesión",
        };

    public object ConvertBack(object? value, Type t, object? p, CultureInfo c) =>
        throw new NotSupportedException();
}

public sealed class PincelPorClave : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        Pinceles.De(value as string ?? "EstadoInactivo");

    public object ConvertBack(object? value, Type t, object? p, CultureInfo c) =>
        throw new NotSupportedException();
}

/// <summary>El pincel de un icono según se haya reconocido o no lo que dibuja.</summary>
/// <remarks>Lo que evita que el icono se vuelva textura no es esconderlo sino apagarlo: con el
/// genérico más tenue, una lista de cuarenta procesos sigue teniendo sólo cinco que se leen.</remarks>
public sealed class PincelDelEnfasis : IValueConverter
{
    /// <summary>La clave del pincel que le toca a un icono según se haya reconocido o no.</summary>
    /// <param name="conocido">Si se reconoció lo que el icono dibuja.</param>
    public static string ClaveDelPincel(bool conocido) => conocido ? "Texto" : "TextoTenue";

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        Pinceles.De(ClaveDelPincel(value is true));

    public object ConvertBack(object? value, Type t, object? p, CultureInfo c) =>
        throw new NotSupportedException();
}

public sealed class ColorDeEstado : IValueConverter
{
    /// <summary>La clave del pincel de la paleta que le toca a un estado de sesión.</summary>
    /// <param name="estado">Estado de la sesión, o <c>null</c> si no hay.</param>
    public static string ClaveDelPincel(SessionState? estado) => estado switch
    {
        SessionState.Connected => "EstadoConectado",
        SessionState.Connecting => "EstadoConectando",
        SessionState.Error => "EstadoError",
        _ => "EstadoInactivo",
    };

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        Pinceles.De(ClaveDelPincel(value as SessionState?));

    public object ConvertBack(object? value, Type t, object? p, CultureInfo c) =>
        throw new NotSupportedException();
}

/// <summary>Contraste entre colores y elección del texto que se lee sobre un fondo.</summary>
public static class Contraste
{
    /// <summary>Contraste mínimo del texto contra su fondo.</summary>
    public const double MinimoDelTexto = 4.5;

    /// <summary>Contraste mínimo de un punto o un elemento gráfico contra su fondo.</summary>
    public const double MinimoDelGrafico = 3.0;

    /// <summary>El blanco con el que se escribe sobre un fondo oscuro.</summary>
    public static Color TextoClaro { get; } = Colors.White;

    /// <summary>El casi negro con el que se escribe sobre un fondo claro.</summary>
    public static Color TextoOscuro { get; } = Color.FromRgb(0x10, 0x10, 0x10);

    /// <summary>Luminancia relativa de un color opaco, según la definición de las pautas de accesibilidad del contenido web.</summary>
    /// <param name="color">Color a medir; el canal alfa se ignora.</param>
    /// <returns>Un valor entre 0 (negro) y 1 (blanco).</returns>
    public static double Luminancia(Color color) =>
        (0.2126 * Linealizar(color.R)) + (0.7152 * Linealizar(color.G)) + (0.0722 * Linealizar(color.B));

    /// <summary>Relación de contraste entre dos colores opacos.</summary>
    /// <param name="a">Un color.</param>
    /// <param name="b">El otro color.</param>
    /// <returns>Un valor entre 1 (iguales) y 21 (negro contra blanco), igual para cualquier orden.</returns>
    public static double Relacion(Color a, Color b)
    {
        var la = Luminancia(a);
        var lb = Luminancia(b);

        return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
    }

    /// <summary>El color con el que se lee mejor un texto sobre el fondo dado: blanco o casi negro.</summary>
    /// <param name="fondo">Color del fondo.</param>
    /// <returns><see cref="TextoClaro"/> o <see cref="TextoOscuro"/>, el que dé mayor contraste.</returns>
    public static Color TextoSobre(Color fondo) =>
        Relacion(fondo, TextoClaro) >= Relacion(fondo, TextoOscuro) ? TextoClaro : TextoOscuro;

    /// <summary>Pasa un canal de 0 a 255 a su valor lineal.</summary>
    /// <param name="canal">Canal de color.</param>
    private static double Linealizar(byte canal)
    {
        var c = canal / 255.0;

        return c <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
    }
}

/// <summary>El pincel del texto que se lee mejor sobre un pincel de fondo: blanco o casi negro.</summary>
public sealed class TextoSobreFondo : IValueConverter
{
    private static readonly Brush PincelClaro = Congelado(Contraste.TextoClaro);
    private static readonly Brush PincelOscuro = Congelado(Contraste.TextoOscuro);

    /// <summary>Elige el pincel del texto según el color del fondo.</summary>
    /// <param name="value">Pincel de fondo; si no es de un solo color, no se elige nada.</param>
    /// <returns>El pincel blanco o casi negro de mayor contraste, o <see cref="DependencyProperty.UnsetValue"/> si el fondo no es de un solo color.</returns>
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is SolidColorBrush { Color: var fondo }
            ? Contraste.TextoSobre(fondo) == Contraste.TextoClaro ? PincelClaro : PincelOscuro
            : DependencyProperty.UnsetValue;

    public object ConvertBack(object? value, Type t, object? p, CultureInfo c) =>
        throw new NotSupportedException();

    /// <summary>Un pincel de un solo color, congelado para compartirlo entre hilos.</summary>
    /// <param name="color">Color del pincel.</param>
    private static Brush Congelado(Color color)
    {
        var pincel = new SolidColorBrush(color);
        pincel.Freeze();

        return pincel;
    }
}
