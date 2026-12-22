using System.Runtime.Versioning;
using System.Windows;
using CafManagerConection.App.Views;
using CafManagerConection.Domain.Connections;
using CafManagerConection.Ssh;

namespace CafManagerConection.App.Services;

/// <summary>Qué pasa con el reenvío en marcha cuando se quita o se edita la definición de un túnel.</summary>
[SupportedOSPlatform("windows")]
public static class ReenvioDelTunel
{
    /// <summary>Dice si el túnel está activo en alguno de los anfitriones.</summary>
    /// <param name="anfitriones">Los anfitriones de las sesiones abiertas de la conexión, o null si no hay ninguna.</param>
    /// <param name="tunelId">Identificador del túnel.</param>
    /// <returns>Verdadero si algún anfitrión tiene el reenvío levantado.</returns>
    public static bool EstaActivo(IEnumerable<TunnelHost>? anfitriones, Guid tunelId) =>
        anfitriones?.Any(a => a.IsActive(tunelId)) == true;

    /// <summary>Dice si un cambio de puerto o de destino obliga a volver a levantar el reenvío.</summary>
    /// <param name="actual">El túnel con los valores con los que arrancó.</param>
    /// <param name="puertoLocal">Puerto local nuevo.</param>
    /// <param name="hostRemoto">Host remoto nuevo.</param>
    /// <param name="puertoRemoto">Puerto remoto nuevo.</param>
    /// <returns>Verdadero si algún dato que usa el reenvío cambió.</returns>
    public static bool CambiaElReenvio(
        SshTunnel actual, int puertoLocal, string hostRemoto, int puertoRemoto) =>
        actual.LocalPort != puertoLocal
        || actual.RemotePort != puertoRemoto
        || !string.Equals(actual.RemoteHost, hostRemoto, StringComparison.OrdinalIgnoreCase);

    /// <summary>Arma el texto de la confirmación de borrar un túnel.</summary>
    /// <param name="nombre">Nombre del túnel.</param>
    /// <param name="puertoLocal">Puerto local que ocupa si está activo.</param>
    /// <param name="activo">Si el túnel está activo ahora.</param>
    /// <returns>El texto a mostrar.</returns>
    public static string TextoDeBaja(string nombre, int puertoLocal, bool activo) =>
        activo
            ? $"Se va a borrar el túnel «{nombre}».\n\n"
              + $"Está activo: primero se lo baja y se libera el puerto local {puertoLocal}."
            : $"Se va a borrar el túnel «{nombre}». No está activo.";

    /// <summary>Arma el aviso que se da al guardar un cambio sobre un túnel activo.</summary>
    /// <param name="nombre">Nombre del túnel.</param>
    /// <returns>El texto a mostrar.</returns>
    public static string AvisoDeCambio(string nombre) =>
        $"El túnel «{nombre}» está activo: el cambio se aplica al volver a levantarlo.";

    /// <summary>Borra la definición y baja el reenvío en todos los anfitriones donde esté activo.</summary>
    /// <param name="tunel">Túnel a quitar.</param>
    /// <param name="anfitriones">Los anfitriones de las sesiones abiertas de la conexión, o null si no hay ninguna.</param>
    /// <param name="borrar">Borra la definición por su identificador.</param>
    /// <exception cref="Exception">Lo que lance <paramref name="borrar"/>; en ese caso el reenvío sigue como estaba.</exception>
    public static async Task BorrarYBajarAsync(
        SshTunnel tunel, IEnumerable<TunnelHost>? anfitriones, Func<Guid, Task> borrar)
    {
        var activos = anfitriones?.Where(a => a.IsActive(tunel.Id)).ToList() ?? [];

        await borrar(tunel.Id).ConfigureAwait(true);

        foreach (var anfitrion in activos)
        {
            anfitrion.Stop(tunel);
        }
    }

    /// <summary>Pide confirmación destructiva y, si se acepta, borra el túnel y baja su reenvío.</summary>
    /// <param name="dueno">Ventana sobre la que se abre la confirmación.</param>
    /// <param name="tunel">Túnel a quitar.</param>
    /// <param name="anfitriones">Los anfitriones de las sesiones abiertas de la conexión, o null si no hay ninguna.</param>
    /// <param name="borrar">Borra la definición por su identificador.</param>
    /// <returns>Verdadero si se quitó; falso si el usuario canceló.</returns>
    /// <exception cref="Exception">Lo que lance <paramref name="borrar"/>.</exception>
    public static async Task<bool> QuitarAsync(
        Window dueno,
        SshTunnel tunel,
        IEnumerable<TunnelHost>? anfitriones,
        Func<Guid, Task> borrar)
    {
        var activo = EstaActivo(anfitriones, tunel.Id);

        if (!MessageWindow.Confirmar(
            dueno,
            "Borrar el túnel",
            TextoDeBaja(tunel.Name, tunel.LocalPort, activo),
            "Borrar",
            destructivo: true))
        {
            return false;
        }

        await BorrarYBajarAsync(tunel, anfitriones, borrar).ConfigureAwait(true);

        return true;
    }
}
