using CafManagerConection.Domain.Sessions;

namespace CafManagerConection.App.Services;

/// <summary>Compone lo que la barra de estado inferior dice de una sesión: el texto y el recurso de color del punto.</summary>
public static class EstadoDeLaBarra
{
    /// <summary>Lo que dice la barra cuando no hay una sesión que describir.</summary>
    public const string Listo = "Listo";

    /// <summary>Arma el destino de una sesión tal como se lee en la barra.</summary>
    /// <param name="host">El servidor.</param>
    /// <param name="usuario">El usuario efectivo, o null o vacío si no hay.</param>
    /// <returns><c>usuario@host</c>, o sólo el servidor si no hay usuario.</returns>
    public static string Destino(string host, string? usuario) =>
        string.IsNullOrEmpty(usuario) ? host : $"{usuario}@{host}";

    /// <summary>Compone el texto y el color del punto para el estado de una sesión.</summary>
    /// <param name="destino">El destino ya armado con <see cref="Destino"/>.</param>
    /// <param name="estado">El estado de la sesión.</param>
    /// <param name="fallo">El motivo del estado, o null si no hubo.</param>
    /// <returns>El texto de la barra y la clave del recurso de pincel del punto.</returns>
    public static (string Texto, string Recurso) Componer(
        string destino, SessionState estado, SessionFailure? fallo) =>
        estado switch
        {
            SessionState.Connected => ($"Conectado · {destino}", "EstadoConectado"),
            SessionState.Connecting => ($"Conectando a {destino}…", "EstadoConectando"),
            SessionState.Error => ($"Error · {fallo?.UserMessage ?? "sin detalle"}", "EstadoError"),
            _ => ($"Desconectado · {destino}", "EstadoInactivo"),
        };
}
