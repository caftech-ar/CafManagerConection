namespace CafManagerConection.Domain.Connections;

/// <summary>Las reglas que impiden que un usuario o una ruta de clave se conviertan en opciones al abrir una herramienta externa.</summary>
public static class ArgumentosAdmisibles
{
    /// <summary>Máximo de caracteres de un nombre de usuario de una conexión SSH.</summary>
    public const int LongitudMaximaDelUsuario = 128;

    /// <summary>Dice por qué un nombre de usuario no se puede pasar a una herramienta externa.</summary>
    /// <param name="usuario">El usuario a revisar; nulo o en blanco significa que no hay usuario propio.</param>
    /// <returns>El motivo en español, o null si el usuario es admisible.</returns>
    public static string? MotivoDelUsuario(string? usuario)
    {
        if (string.IsNullOrWhiteSpace(usuario))
        {
            return null;
        }

        if (usuario.Length > LongitudMaximaDelUsuario)
        {
            return $"El usuario no puede superar los {LongitudMaximaDelUsuario} caracteres.";
        }

        if (usuario[0] == '-')
        {
            return "El usuario no puede empezar con un guion.";
        }

        if (usuario.Any(c => char.IsWhiteSpace(c) || char.IsControl(c)))
        {
            return "El usuario no puede contener espacios.";
        }

        return usuario.Any(c => c is '"' or '\'')
            ? "El usuario no puede contener comillas."
            : null;
    }

    /// <summary>Dice por qué una ruta de clave privada no se puede pasar a una herramienta externa.</summary>
    /// <param name="ruta">La ruta a revisar; nula o vacía significa que no hay clave.</param>
    /// <returns>El motivo en español, o null si la ruta es admisible.</returns>
    public static string? MotivoDeLaRutaDeClave(string? ruta) =>
        ruta is not null && ruta.Contains('"', StringComparison.Ordinal)
            ? "La ruta de la clave privada no puede contener comillas."
            : null;
}
