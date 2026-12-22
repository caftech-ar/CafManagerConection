using System.Runtime.Versioning;
using System.Windows;

namespace CafManagerConection.App.Services;

/// <summary>Acota la altura de una ventana que se ajusta a su contenido para que no pase del área de trabajo.</summary>
[SupportedOSPlatform("windows")]
public static class AlturaDeVentana
{
    /// <summary>Calcula la altura máxima que puede tener la ventana.</summary>
    /// <param name="areaDeTrabajo">Alto del área de trabajo de la pantalla, en unidades independientes del dispositivo.</param>
    /// <returns>El alto del área de trabajo, o sin tope si el dato no es un número positivo.</returns>
    public static double Maxima(double areaDeTrabajo) =>
        areaDeTrabajo > 0 ? areaDeTrabajo : double.PositiveInfinity;

    /// <summary>Fija como altura máxima de la ventana el área de trabajo de la pantalla principal.</summary>
    /// <param name="ventana">La ventana a acotar.</param>
    public static void Acotar(Window ventana) =>
        ventana.MaxHeight = Maxima(SystemParameters.WorkArea.Height);
}
