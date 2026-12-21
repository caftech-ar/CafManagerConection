namespace CafManagerConection.UseCases.Abstractions;

// RunAsync se declara una sola vez y la hereda quien agrega privilegios. Estaba repetida en dos
// proyectos con la misma firma, y eso obligaba a Ssh a referenciar a Platform y a dos adaptadores
// de App a escribir el mismo cuerpo dos veces.
public interface IEjecutorRemoto
{
    Task<(bool Success, string Output, string Error)> RunAsync(
        string command, int timeoutSeconds, CancellationToken ct = default);
}

/// <summary>Un ejecutor que además sabe reintentar con <c>sudo</c>. Sólo para lecturas.</summary>
public interface IEjecutorConPrivilegios : IEjecutorRemoto
{
    Task<(bool Success, string Output, string Error)> RunWithSudoAsync(
        string command, int timeoutSeconds, CancellationToken ct = default);

    /// <summary>Ejecuta un comando largo con el mismo reintento que <see cref="RunWithSudoAsync"/> y entrega cada línea de la salida.</summary>
    /// <param name="command">El guion a ejecutar.</param>
    /// <param name="timeoutSeconds">Tiempo límite de cada intento.</param>
    /// <param name="alRecibir">Recibe cada línea de la salida de cada intento, desde otro hilo.</param>
    /// <param name="escalarSi">Recibe la salida del intento sin privilegios y decide si se reintenta con sudo; null reintenta siempre que falte permiso. Esta versión lo ignora.</param>
    /// <param name="ct">Cancela la ejecución.</param>
    /// <returns>El resultado del último intento; si se cortó, la salida que alcanzó a llegar.</returns>
    /// <remarks>Esta versión espera a que el comando termine y entrega las líneas al final; quien tenga un canal propio las entrega a medida que llegan.</remarks>
    async Task<(bool Success, string Output, string Error)> EjecutarEnVivoAsync(
        string command,
        int timeoutSeconds,
        Action<string> alRecibir,
        Func<string, bool>? escalarSi = null,
        CancellationToken ct = default)
    {
        var r = await RunWithSudoAsync(command, timeoutSeconds, ct).ConfigureAwait(false);
        var salida = (r.Output ?? string.Empty).ReplaceLineEndings("\n").TrimEnd('\n');

        if (salida.Length > 0)
        {
            foreach (var linea in salida.Split('\n'))
            {
                alRecibir(linea);
            }
        }

        return r;
    }
}

/// <summary>Canal propio para comandos que no terminan y van entregando líneas, como <c>docker logs -f</c> o <c>tail -F</c>.</summary>
public interface ISeguidorDeRegistro
{
    /// <summary>Entrega cada línea a <paramref name="onLinea"/> sin esperar a que el comando termine.</summary>
    /// <returns>Lo que hay que desechar para cerrar el canal y la conexión que lo sostiene.</returns>
    Task<IAsyncDisposable> SeguirAsync(
        string command,
        Action<string> onLinea,
        Action<string?> onCerrado,
        CancellationToken ct = default);
}
