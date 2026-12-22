using System.Diagnostics;
using System.IO;
using System.Runtime.Versioning;
using CafManagerConection.Infrastructure;

namespace CafManagerConection.App.Services;

/// <summary>Abre una conexión en una herramienta de terceros, como proceso externo.</summary>
[SupportedOSPlatform("windows")]
public static class LanzadorExterno
{
    /// <summary>Cuánto se espera, como mucho, a que la herramienta muestre su primera ventana.</summary>
    private static readonly TimeSpan EsperaDeLaVentana = TimeSpan.FromSeconds(60);

    /// <summary>El nombre de la herramienta tal como se le muestra al usuario.</summary>
    /// <param name="herramienta">La herramienta.</param>
    /// <returns>Como «PuTTY» o «Escritorio remoto».</returns>
    public static string Nombre(HerramientaExterna herramienta) => herramienta switch
    {
        HerramientaExterna.Putty => "PuTTY",
        HerramientaExterna.FileZilla => "FileZilla",
        HerramientaExterna.WinScp => "WinSCP",
        HerramientaExterna.Mstsc => "Escritorio remoto",
        _ => herramienta.ToString(),
    };

    /// <summary>El aviso mientras la herramienta todavía no mostró su ventana.</summary>
    /// <param name="herramienta">La herramienta.</param>
    /// <returns>Como «Abriendo Escritorio remoto… tarda unos segundos en aparecer».</returns>
    public static string Abriendo(HerramientaExterna herramienta) =>
        $"Abriendo {Nombre(herramienta)}… tarda unos segundos en aparecer";

    /// <summary>Lanza la herramienta y espera a que muestre su primera ventana; Escritorio remoto tarda varios segundos.</summary>
    /// <param name="herramienta">La herramienta.</param>
    /// <param name="ejecutable">La ruta del ejecutable.</param>
    /// <param name="destino">El servidor, el puerto, el usuario y la clave, nunca la contraseña.</param>
    /// <returns>El error a mostrar, o null si se lanzó: con su ventana a la vista, ya terminado o vencida la espera.</returns>
    /// <exception cref="ArgumentNullException">Si falta el destino.</exception>
    public static async Task<string?> AbrirAsync(
        HerramientaExterna herramienta, string ejecutable, DestinoRemoto destino)
    {
        ArgumentNullException.ThrowIfNull(destino);

        Process? proceso;

        try
        {
            proceso = Process.Start(ArmarInicio(herramienta, ejecutable, destino));
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException)
        {
            return $"No se pudo abrir {Nombre(herramienta)}: {ex.Message}";
        }

        using (proceso)
        {
            if (proceso is not null)
            {
                await EsperarVentanaAsync(proceso).ConfigureAwait(false);
            }
        }

        return null;
    }

    /// <summary>Arma el inicio del proceso con los argumentos como lista, de modo que ningún valor pueda convertirse en otra opción.</summary>
    /// <param name="herramienta">La herramienta.</param>
    /// <param name="ejecutable">La ruta del ejecutable.</param>
    /// <param name="destino">El servidor, el puerto, el usuario y la clave, nunca la contraseña.</param>
    /// <returns>El inicio de proceso sin shell, con un elemento de <see cref="ProcessStartInfo.ArgumentList"/> por argumento.</returns>
    /// <exception cref="ArgumentNullException">Si falta el destino.</exception>
    public static ProcessStartInfo ArmarInicio(
        HerramientaExterna herramienta, string ejecutable, DestinoRemoto destino)
    {
        var inicio = new ProcessStartInfo
        {
            FileName = ejecutable,
            UseShellExecute = false,
        };

        foreach (var argumento in LineaDeComando.Argumentos(herramienta, destino))
        {
            inicio.ArgumentList.Add(argumento);
        }

        return inicio;
    }

    /// <summary>Espera a que el proceso muestre su primera ventana o termine, hasta <see cref="EsperaDeLaVentana"/>.</summary>
    /// <param name="proceso">El proceso recién lanzado.</param>
    /// <returns>Termina cuando hay ventana, el proceso terminó o venció la espera.</returns>
    private static async Task EsperarVentanaAsync(Process proceso)
    {
        var reloj = Stopwatch.StartNew();

        while (reloj.Elapsed < EsperaDeLaVentana)
        {
            proceso.Refresh();

            if (proceso.HasExited || proceso.MainWindowHandle != 0)
            {
                return;
            }

            await Task.Delay(100).ConfigureAwait(false);
        }
    }
}
