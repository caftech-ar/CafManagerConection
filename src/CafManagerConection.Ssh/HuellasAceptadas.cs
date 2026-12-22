namespace CafManagerConection.Ssh;

/// <summary>Recuerda las huellas de host que el usuario aceptó mientras vive una vista; el rechazo no se recuerda, así cada intento vuelve a preguntar.</summary>
public sealed class HuellasAceptadas
{
    private readonly object _candado = new();
    private readonly Dictionary<string, HostKeyDecision> _aceptadas = new(StringComparer.Ordinal);

    /// <summary>Resuelve una huella con la decisión recordada o, si no hay ninguna, preguntando.</summary>
    /// <param name="huella">La huella presentada por el servidor, con formato <c>SHA256:base64</c>.</param>
    /// <param name="preguntar">Muestra el diálogo y devuelve la decisión del usuario; sólo se invoca si la huella no fue aceptada antes.</param>
    /// <returns>La decisión recordada, o la que devolvió <paramref name="preguntar"/>.</returns>
    public HostKeyDecision Resolver(string huella, Func<HostKeyDecision> preguntar)
    {
        lock (_candado)
        {
            if (_aceptadas.TryGetValue(huella, out var recordada))
            {
                return recordada;
            }
        }

        var decision = preguntar();

        if (decision != HostKeyDecision.Reject)
        {
            lock (_candado)
            {
                _aceptadas[huella] = decision;
            }
        }

        return decision;
    }

    /// <summary>Elige la huella conocida que se muestra en el diálogo.</summary>
    /// <param name="vigente">La huella guardada hoy para la conexión, que puede haberse aprendido después de armar el pedido.</param>
    /// <param name="alArmarElPedido">La huella que traía el pedido al armarse.</param>
    /// <returns>La vigente si hay una; si no, la del pedido.</returns>
    public static string? Conocida(string? vigente, string? alArmarElPedido) =>
        string.IsNullOrWhiteSpace(vigente) ? alArmarElPedido : vigente;
}
