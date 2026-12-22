using System.Text.RegularExpressions;

namespace CafManagerConection.Domain.Tests;

public sealed class LecturaDeConnectedDelControlRdpTests
{
    private static readonly Regex LecturaDeConnected = new(
        @"\.Get<(?<tipo>[^>]+)>\(\s*""Connected""\s*\)", RegexOptions.Compiled);

    [Fact]
    public void Connected_se_lee_siempre_como_short()
    {
        var hallazgos = new List<string>();

        foreach (var archivo in Repositorio.ArchivosDe("CafManagerConection.Rdp", "*.cs"))
        {
            var lineas = File.ReadAllLines(archivo);

            for (var i = 0; i < lineas.Length; i++)
            {
                foreach (Match lectura in LecturaDeConnected.Matches(lineas[i]))
                {
                    if (lectura.Groups["tipo"].Value != "short")
                    {
                        hallazgos.Add($"{Path.GetFileName(archivo)}:{i + 1}  →  Get<{lectura.Groups["tipo"].Value}>");
                    }
                }
            }
        }

        Assert.True(
            hallazgos.Count == 0,
            "El control devuelve Connected como short y Get<T> descarta el valor si el tipo no "
            + $"coincide: leerlo con otro tipo da siempre 0.{Environment.NewLine}"
            + string.Join(Environment.NewLine, hallazgos));
    }

    [Fact]
    public void El_guardian_encuentra_al_menos_una_lectura_de_Connected()
    {
        var lecturas = Repositorio.ArchivosDe("CafManagerConection.Rdp", "*.cs")
            .Sum(a => LecturaDeConnected.Matches(File.ReadAllText(a)).Count);

        Assert.True(lecturas >= 2, $"Sólo {lecturas} lectura(s) de Connected: el guardián mira el lugar equivocado.");
    }
}
