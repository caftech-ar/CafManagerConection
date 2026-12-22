namespace CafManagerConection.App.Panels;

/// <summary>Reglas del nombre que se escribe para crear o renombrar una carpeta o un archivo del servidor.</summary>
public static class NombreDeEntradaRemota
{
    /// <summary>Dice por qué un nombre no sirve como nombre simple de una entrada remota.</summary>
    /// <param name="nombre">El texto escrito por el usuario.</param>
    /// <returns>El motivo en español, o null si el nombre es válido.</returns>
    public static string? MotivoDeRechazo(string nombre)
    {
        var recortado = nombre.Trim();

        if (recortado.Length == 0)
        {
            return "Escribí un nombre.";
        }

        if (recortado is "." or "..")
        {
            return "«.» y «..» no son nombres: apuntan a la carpeta actual y a la de arriba.";
        }

        if (recortado.Contains('/'))
        {
            return "El nombre no puede contener «/»: es un nombre y no una ruta.";
        }

        return null;
    }
}
