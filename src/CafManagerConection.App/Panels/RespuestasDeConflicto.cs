using CafManagerConection.Ssh;

namespace CafManagerConection.App.Panels;

/// <summary>Contesta los conflictos de nombres de una transferencia de carpetas y recuerda si el usuario canceló o eligió aplicar su respuesta al resto.</summary>
/// <param name="preguntar">Le pregunta al usuario por un archivo; devuelve su elección y si vale para el resto, o null si canceló.</param>
public sealed class RespuestasDeConflicto(
    Func<string, (ConflictResolution Resolution, bool ApplyToAll)?> preguntar)
{
    private ConflictResolution? _paraTodos;

    /// <summary>Indica que el usuario canceló al preguntarle por un conflicto.</summary>
    public bool Cancelado { get; private set; }

    /// <summary>Resuelve qué hacer con un archivo que ya existe en el destino.</summary>
    /// <param name="nombre">La ruta relativa del archivo, tal como se le muestra al usuario.</param>
    /// <returns>La elección recordada si el usuario pidió aplicarla a todos; si no, la que dé al preguntarle. Null si canceló.</returns>
    public ConflictResolution? Resolver(string nombre)
    {
        if (_paraTodos is { } recordada)
        {
            return recordada;
        }

        if (preguntar(nombre) is not { } respuesta)
        {
            Cancelado = true;
            return null;
        }

        if (respuesta.ApplyToAll)
        {
            _paraTodos = respuesta.Resolution;
        }

        return respuesta.Resolution;
    }
}
