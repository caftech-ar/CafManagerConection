namespace CafManagerConection.App.Tests;

/// <summary>Lee los archivos fuente de la aplicación para comprobar lo que ninguna prueba sin ventana alcanza a ver.</summary>
internal static class FuenteDeLaAplicacion
{
    /// <summary>Lee un archivo del proyecto de la aplicación.</summary>
    /// <param name="relativa">Ruta dentro del proyecto, con barras normales, por ejemplo <c>Views/MessageWindow.xaml</c>.</param>
    /// <returns>El texto del archivo.</returns>
    /// <exception cref="DirectoryNotFoundException">Si no se encuentra la raíz del repositorio.</exception>
    public static string Leer(string relativa) =>
        File.ReadAllText(Path.Combine(
            Raiz(), "src", "CafManagerConection.App", relativa.Replace('/', Path.DirectorySeparatorChar)));

    /// <summary>Busca la raíz del repositorio subiendo desde el directorio de salida.</summary>
    /// <returns>La ruta de la raíz.</returns>
    /// <exception cref="DirectoryNotFoundException">Si no se encuentra.</exception>
    private static string Raiz()
    {
        var directorio = new DirectoryInfo(AppContext.BaseDirectory);

        while (directorio is not null)
        {
            if (Directory.Exists(Path.Combine(directorio.FullName, "src"))
                && Directory.Exists(Path.Combine(directorio.FullName, "tests")))
            {
                return directorio.FullName;
            }

            directorio = directorio.Parent;
        }

        throw new DirectoryNotFoundException(
            $"No se encontró la raíz del repositorio subiendo desde {AppContext.BaseDirectory}.");
    }
}
