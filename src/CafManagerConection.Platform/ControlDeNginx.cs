using CafManagerConection.UseCases.Abstractions;

namespace CafManagerConection.Platform;

/// <summary>Lo que respondió nginx al validar o recargar su configuración.</summary>
/// <param name="Correcto">Si el comando terminó bien.</param>
/// <param name="Salida">Lo que imprimió nginx, o el motivo por el que no se envió nada.</param>
public sealed record ResultadoDeNginx(bool Correcto, string Salida);

/// <summary>Valida y recarga la configuración de un nginx; vive aparte del inventario, que no escribe en el servidor.</summary>
public sealed class ControlDeNginx
{
    private readonly IEjecutorConPrivilegios _runner;
    private readonly string _nginxDelHost;
    private readonly int _timeout;
    private readonly IAppLogger? _logger;
    private readonly Guid _conexion;

    /// <summary>Control de la configuración de nginx sobre un servidor.</summary>
    /// <param name="runner">Ejecuta los comandos, con reintento por sudo.</param>
    /// <param name="nginxDelHost">El nginx del host ya resuelto, con su <c>-c</c> si hace falta; lo averigua la detección del inventario.</param>
    /// <param name="timeoutSeconds">Tiempo límite de cada comando.</param>
    /// <param name="logger">Registro de las acciones; null para no registrar.</param>
    /// <param name="connectionId">La conexión a la que se atribuyen las acciones en el registro.</param>
    public ControlDeNginx(
        IEjecutorConPrivilegios runner,
        string nginxDelHost,
        int timeoutSeconds = 30,
        IAppLogger? logger = null,
        Guid connectionId = default)
    {
        _runner = runner;
        _nginxDelHost = nginxDelHost;
        _timeout = timeoutSeconds;
        _logger = logger;
        _conexion = connectionId;
    }

    /// <summary>Indica si el origen se puede consultar sin que el nombre del contenedor llegue al shell.</summary>
    /// <param name="origen">El nginx a validar o recargar.</param>
    /// <returns><c>true</c> si es el del host o si el nombre de su contenedor es válido.</returns>
    public static bool PuedeEnviarse(OrigenDeNginx origen) =>
        origen.Contenedor is null || ControlDeDocker.EsNombreValido(origen.Contenedor);

    /// <summary>El comando que prueba la configuración de un nginx sin aplicarla.</summary>
    /// <param name="origen">El nginx a probar; el nombre de un contenedor tiene que ser válido.</param>
    /// <param name="nginxDelHost">El nginx del host tal como se invoca.</param>
    /// <returns>Para el host, <c>nginx -t</c> con el PATH ampliado; para un contenedor, <c>docker exec</c>; la salida de error va a la estándar.</returns>
    public static string ComandoDeValidacion(OrigenDeNginx origen, string nginxDelHost) =>
        origen.Contenedor is { } contenedor
            ? $"docker exec {contenedor} nginx -t 2>&1"
            : $"PATH=\"$PATH:{PlatformInventory.RutasDeSistema}\" {nginxDelHost} -t 2>&1";

    /// <summary>El comando que prueba la configuración y, sólo si la prueba sale bien, la recarga.</summary>
    /// <param name="origen">El nginx a recargar; el nombre de un contenedor tiene que ser válido.</param>
    /// <param name="nginxDelHost">El nginx del host tal como se invoca.</param>
    /// <returns>Un único comando, <c>nginx -t &amp;&amp; nginx -s reload</c>, para que la recarga dependa de la prueba de ese mismo momento.</returns>
    public static string ComandoDeRecarga(OrigenDeNginx origen, string nginxDelHost) =>
        origen.Contenedor is { } contenedor
            ? $"docker exec {contenedor} nginx -t 2>&1 && docker exec {contenedor} nginx -s reload 2>&1"
            : $"export PATH=\"$PATH:{PlatformInventory.RutasDeSistema}\"; {nginxDelHost} -t 2>&1 && {nginxDelHost} -s reload 2>&1";

    /// <summary>Prueba la configuración de un nginx con <c>nginx -t</c>.</summary>
    /// <param name="origen">El nginx a probar.</param>
    /// <param name="ct">Cancela la prueba.</param>
    /// <returns>Si la prueba salió bien y lo que imprimió nginx; si el nombre del contenedor no es válido no se envía nada y se informa.</returns>
    public Task<ResultadoDeNginx> ValidarAsync(OrigenDeNginx origen, CancellationToken ct = default) =>
        EjecutarAsync(origen, "nginx -t", ComandoDeValidacion, ct);

    /// <summary>Recarga la configuración de un nginx después de probarla en el mismo comando.</summary>
    /// <param name="origen">El nginx a recargar.</param>
    /// <param name="ct">Cancela la recarga.</param>
    /// <returns>Si la prueba y la recarga salieron bien y lo que imprimió nginx; con una configuración inválida no se recarga y se informa el error.</returns>
    public Task<ResultadoDeNginx> RecargarAsync(OrigenDeNginx origen, CancellationToken ct = default) =>
        EjecutarAsync(origen, "nginx -s reload", ComandoDeRecarga, ct);

    /// <summary>Ejecuta el comando de una acción sobre un nginx, con escalada a sudo.</summary>
    /// <param name="origen">El nginx sobre el que se actúa.</param>
    /// <param name="verbo">Lo que se registra de la acción.</param>
    /// <param name="armar">Arma el comando a partir del origen y del nginx del host.</param>
    /// <param name="ct">Cancela la ejecución.</param>
    /// <returns>El resultado con la salida de nginx; <c>Listo.</c> si el comando no imprimió nada.</returns>
    private async Task<ResultadoDeNginx> EjecutarAsync(
        OrigenDeNginx origen, string verbo, Func<OrigenDeNginx, string, string> armar, CancellationToken ct)
    {
        if (!PuedeEnviarse(origen))
        {
            return new ResultadoDeNginx(
                false, $"«{origen.Contenedor}» no parece un nombre de contenedor y no se envió nada.");
        }

        _logger?.PlatformActionPerformed(_conexion, verbo);

        var (ok, salida, error) = await _runner
            .RunWithSudoAsync(armar(origen, _nginxDelHost), _timeout, ct)
            .ConfigureAwait(false);

        var texto = string.IsNullOrWhiteSpace(salida) ? error : salida;

        return new ResultadoDeNginx(ok, string.IsNullOrWhiteSpace(texto) ? "Listo." : texto.Trim());
    }
}
