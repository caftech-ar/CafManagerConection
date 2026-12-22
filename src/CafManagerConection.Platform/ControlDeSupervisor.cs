using System.Buffers;
using System.Text.RegularExpressions;
using CafManagerConection.UseCases.Abstractions;

namespace CafManagerConection.Platform;

/// <summary>Qué se le pide a un proceso de supervisord.</summary>
public enum AccionDeProceso
{
    /// <summary>Arrancar el proceso.</summary>
    Iniciar,
    /// <summary>Detener el proceso.</summary>
    Detener,
    /// <summary>Reiniciar el proceso.</summary>
    Reiniciar,
}

// Aparte de PlatformInventory: la garantía de sólo lectura del inventario es que no tiene métodos de escritura.
/// <summary>Acciones sobre los procesos de supervisord de un servidor.</summary>
public sealed class ControlDeSupervisor
{
    private readonly IEjecutorConPrivilegios _runner;
    private readonly string _supervisorctl;
    private readonly int _timeout;
    private readonly IAppLogger? _logger;
    private readonly Guid _conexion;

    /// <summary>Control de los procesos de supervisord sobre un servidor.</summary>
    /// <param name="runner">Ejecuta los comandos, con reintento por sudo.</param>
    /// <param name="supervisorctl">Ya resuelto, con su <c>-c</c> si hace falta; lo averigua la detección del inventario.</param>
    /// <param name="timeoutSeconds">Tiempo límite de cada comando.</param>
    /// <param name="logger">Registro de las acciones; null para no registrar.</param>
    /// <param name="connectionId">La conexión a la que se atribuyen las acciones en el registro.</param>
    public ControlDeSupervisor(
        IEjecutorConPrivilegios runner,
        string supervisorctl,
        int timeoutSeconds = 20,
        IAppLogger? logger = null,
        Guid connectionId = default)
    {
        _runner = runner;
        _supervisorctl = supervisorctl;
        _timeout = timeoutSeconds;
        _logger = logger;
        _conexion = connectionId;
    }

    /// <summary>El nombre viene de <c>supervisorctl status</c> y termina en una línea con sudo.</summary>
    // Los dos puntos y el asterisco se aceptan: supervisor nombra grupo:proceso y grupo:*.
    private static readonly Regex NombreValido = new(
        @"^[A-Za-z0-9][A-Za-z0-9_.:*-]{0,127}\z", RegexOptions.Compiled);

    /// <summary>Indica si el nombre empieza con un carácter alfanumérico y sólo trae los que admite supervisor, de modo que no pueda leerse como opción de supervisorctl.</summary>
    /// <param name="nombre">El nombre de proceso o de grupo, con su asterisco si es <c>grupo:*</c>.</param>
    /// <returns><c>true</c> si el nombre es seguro de pasar en la línea de comandos.</returns>
    public static bool EsNombreValido(string? nombre) =>
        nombre is not null && NombreValido.IsMatch(nombre);

    private const int LargoMaximoDeRuta = 4096;

    private static readonly SearchValues<char> CaracteresDeShell = SearchValues.Create("\"'$`\\");

    /// <summary>Indica si el texto es una ruta absoluta que puede citarse sin que el shell la interprete.</summary>
    /// <param name="ruta">La ruta que informó el servidor.</param>
    /// <returns><c>true</c> si empieza con <c>/</c>, no pasa de 4096 caracteres y no trae comillas, signo de dólar, acento grave, barra invertida ni caracteres de control.</returns>
    public static bool EsRutaValida(string? ruta) =>
        ruta is { Length: > 1 and <= LargoMaximoDeRuta }
        && ruta[0] == '/'
        && ruta.AsSpan().IndexOfAny(CaracteresDeShell) < 0
        && !ruta.Any(char.IsControl);

    /// <summary>Arma el comando de supervisorctl citando cada ruta que informó el servidor.</summary>
    /// <param name="binario">La ruta absoluta de supervisorctl; si no es válida se usa <c>supervisorctl</c> del PATH.</param>
    /// <param name="configuracion">La ruta absoluta de la configuración; si no es válida no se pasa <c>-c</c>.</param>
    /// <returns>El comando listo para anteponerlo a un verbo; <c>supervisorctl</c> a secas si no hay ninguna ruta válida.</returns>
    public static string ArmarSupervisorctl(string? binario, string? configuracion)
    {
        var comando = EsRutaValida(binario) ? ShellPosix.EntreComillas(binario!) : "supervisorctl";

        return EsRutaValida(configuracion)
            ? $"{comando} -c {ShellPosix.EntreComillas(configuracion!)}"
            : comando;
    }

    /// <summary>Ejecuta una acción sobre un proceso de supervisord.</summary>
    /// <param name="accion">Iniciar, detener o reiniciar.</param>
    /// <param name="proceso">El nombre del proceso en supervisord.</param>
    /// <param name="ct">Cancela la ejecución.</param>
    /// <returns>El texto que contestó supervisorctl, o el error si el nombre no es válido o supervisord no contestó.</returns>
    public async Task<InventoryResult<string>> EjecutarAsync(
        AccionDeProceso accion, string proceso, CancellationToken ct = default)
    {
        if (!EsNombreValido(proceso))
        {
            return InventoryResult<string>.Fail(
                $"El nombre «{proceso}» no parece un proceso de supervisord y no se envió nada.");
        }

        var verbo = accion switch
        {
            AccionDeProceso.Iniciar => "start",
            AccionDeProceso.Detener => "stop",
            _ => "restart",
        };

        // Se registra la acción y no el nombre del proceso: es contenido de sesión.
        _logger?.PlatformActionPerformed(_conexion, $"supervisorctl {verbo}");

        var (ok, salida, error) = await _runner
            .RunWithSudoAsync($"{_supervisorctl} {verbo} {proceso}", _timeout, ct)
            .ConfigureAwait(false);

        var texto = string.IsNullOrWhiteSpace(salida) ? error : salida;

        return string.IsNullOrWhiteSpace(texto)
            ? ok
                ? InventoryResult<string>.Ok("Listo.")
                : InventoryResult<string>.Fail("supervisord no contestó nada.")
            : InventoryResult<string>.Ok(texto.Trim());
    }
}
