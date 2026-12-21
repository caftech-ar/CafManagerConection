using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Windows;
using Wpf.Ui.Appearance;
using Wpf.Ui.Markup;

namespace CafManagerConection.App.Tests.Themes;

public sealed class PaletasTests
{
    private static readonly string[] Paletas = ["Paleta.Claro.xaml", "Paleta.Oscuro.xaml"];

    /// <summary>Cada color que las paletas piden a WPF-UI existe en su tema claro y en el oscuro.</summary>
    [Fact]
    public void Cada_color_que_las_paletas_piden_a_WPF_UI_existe_en_sus_dos_temas()
    {
        var carpeta = Path.Combine(RaizDelRepositorio(), "src", "CafManagerConection.App", "Themes");
        var faltan = new List<string>();
        var pedidas = 0;

        EnSta(() =>
        {
            RuntimeHelpers.RunClassConstructor(typeof(Application).TypeHandle);

            var temas = new[] { ApplicationTheme.Light, ApplicationTheme.Dark }
                .ToDictionary(t => t, t => new ThemesDictionary { Theme = t });

            foreach (var paleta in Paletas)
            {
                var contenido = File.ReadAllText(Path.Combine(carpeta, paleta));

                var propias = Regex.Matches(contenido, "x:Key=\"([^\"]+)\"")
                    .Select(m => m.Groups[1].Value)
                    .ToHashSet(StringComparer.Ordinal);

                var deWpfUi = Regex.Matches(contenido, @"\{DynamicResource\s+([^}\s]+)\s*\}")
                    .Select(m => m.Groups[1].Value)
                    .Where(clave => !propias.Contains(clave));

                foreach (var clave in deWpfUi)
                {
                    pedidas++;

                    faltan.AddRange(temas
                        .Where(tema => !tema.Value.Contains(clave))
                        .Select(tema => $"{paleta}: {clave} no está en el tema {tema.Key} de WPF-UI"));
                }
            }
        });

        Assert.True(pedidas > 0, "Las paletas no piden ningún color a WPF-UI: la búsqueda no encontró nada.");
        Assert.Empty(faltan);
    }

    /// <summary>Corre la prueba en un hilo STA, que es lo que exige WPF.</summary>
    /// <param name="prueba">Cuerpo de la prueba.</param>
    /// <exception cref="Xunit.Sdk.XunitException">Si la prueba lanzó una excepción.</exception>
    private static void EnSta(Action prueba)
    {
        Exception? falla = null;

        var hilo = new Thread(() =>
        {
            try
            {
                prueba();
            }
            catch (Exception ex)
            {
                falla = ex;
            }
        });

        hilo.SetApartmentState(ApartmentState.STA);
        hilo.Start();
        hilo.Join();

        if (falla is not null)
        {
            throw new Xunit.Sdk.XunitException(falla.ToString());
        }
    }

    /// <summary>Carpeta del repositorio, buscada hacia arriba desde la de la prueba.</summary>
    /// <returns>La ruta de la carpeta que tiene src y tests.</returns>
    /// <exception cref="DirectoryNotFoundException">Si no la encuentra.</exception>
    private static string RaizDelRepositorio()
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

        throw new DirectoryNotFoundException("No se encontró la raíz del repositorio.");
    }
}
