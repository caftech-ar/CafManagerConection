using System.Runtime.Versioning;

namespace CafManagerConection.Terminal;

/// <summary>Lo que se midió de una fuente candidata: el nombre con que el sistema la resolvió y el ancho de una fila de «i» y de una de «M».</summary>
/// <param name="NombreResuelto">El nombre de la familia que el sistema usó al crearla, que no es el pedido si la sustituyó.</param>
/// <param name="AnchoDeI">Ancho en píxeles de una fila de «i».</param>
/// <param name="AnchoDeM">Ancho en píxeles de una fila de «M», con el mismo largo que la de «i».</param>
internal readonly record struct SondaDeFuente(string NombreResuelto, int AnchoDeI, int AnchoDeM);

/// <summary>Elige la fuente del terminal: una de ancho fijo que esté instalada, para que las columnas de la grilla coincidan con lo que se dibuja.</summary>
[SupportedOSPlatform("windows")]
internal static class ElectorDeFuente
{
    /// <summary>La primera alternativa cuando la pedida no sirve.</summary>
    internal const string Alternativa = "Consolas";

    /// <summary>La última alternativa, que Windows trae siempre.</summary>
    internal const string UltimaAlternativa = "Courier New";

    private const int LargoDeLaMuestra = 10;

    /// <summary>Elige el nombre de la fuente a usar: la pedida si está instalada, el sistema no la sustituyó y es de ancho fijo; si no, Consolas y, si tampoco sirve, Courier New.</summary>
    /// <param name="pedida">El nombre pedido, de las preferencias o fijo en el código.</param>
    /// <param name="sondear">Mide una fuente por su nombre; devuelve null si no se pudo crear.</param>
    /// <returns>El nombre de una fuente de ancho fijo.</returns>
    internal static string Elegir(string? pedida, Func<string, SondaDeFuente?> sondear)
    {
        if (!string.IsNullOrWhiteSpace(pedida) && EsDeAnchoFijo(pedida, sondear))
        {
            return pedida;
        }

        return EsDeAnchoFijo(Alternativa, sondear) ? Alternativa : UltimaAlternativa;
    }

    /// <summary>Si la fuente se creó con el nombre pedido, sin que el sistema la sustituyera, y todos sus caracteres miden lo mismo.</summary>
    /// <param name="nombre">El nombre de la fuente.</param>
    /// <param name="sondear">Mide una fuente por su nombre.</param>
    /// <returns>True si sirve para una grilla de columnas.</returns>
    private static bool EsDeAnchoFijo(string nombre, Func<string, SondaDeFuente?> sondear) =>
        sondear(nombre) is { } sonda
        && string.Equals(sonda.NombreResuelto, nombre, StringComparison.OrdinalIgnoreCase)
        && sonda.AnchoDeM > 0
        && sonda.AnchoDeI == sonda.AnchoDeM;

    /// <summary>Crea la fuente del terminal con el nombre elegido por <see cref="Elegir"/>.</summary>
    /// <param name="pedida">El nombre pedido.</param>
    /// <param name="puntos">El tamaño en puntos.</param>
    /// <returns>La fuente; quien la recibe la libera.</returns>
    internal static Font Crear(string? pedida, float puntos) =>
        new(Elegir(pedida, nombre => Sondear(nombre, puntos)), puntos);

    /// <summary>Crea la fuente con ese nombre y mide una fila de «i» y una de «M».</summary>
    /// <param name="nombre">El nombre de la familia.</param>
    /// <param name="puntos">El tamaño en puntos.</param>
    /// <returns>Lo medido, o null si el sistema no pudo crear la fuente.</returns>
    internal static SondaDeFuente? Sondear(string nombre, float puntos)
    {
        try
        {
            using var fuente = new Font(nombre, puntos);

            return new SondaDeFuente(
                fuente.Name,
                AnchoDeLaFila('i', fuente),
                AnchoDeLaFila('M', fuente));
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    /// <summary>Lo que mide una fila del mismo carácter repetido, sin el margen que el sistema suma a un texto suelto.</summary>
    /// <param name="caracter">El carácter de la muestra.</param>
    /// <param name="fuente">La fuente con que se mide.</param>
    /// <returns>El ancho en píxeles.</returns>
    private static int AnchoDeLaFila(char caracter, Font fuente) =>
        TextRenderer.MeasureText(
            new string(caracter, LargoDeLaMuestra), fuente, new Size(int.MaxValue, int.MaxValue),
            TextFormatFlags.NoPadding).Width;
}
