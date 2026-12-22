using CafManagerConection.Domain.Sessions;

namespace CafManagerConection.App.Services;

/// <summary>Decide qué pasa con el terminal de una sesión SSH que se corta y qué dice la franja que lo acompaña.</summary>
public static class TerminalDeSesionCaida
{
    /// <summary>Dice si el terminal queda a la vista, sin entrada, para poder leer y copiar lo último que mostraba.</summary>
    /// <param name="estado">El estado al que pasó la sesión.</param>
    /// <param name="conectoEnEsteIntento">Si la sesión llegó a Conectada en el intento actual.</param>
    /// <returns>Verdadero sólo si la sesión terminó en error después de haber conectado; falso si falló antes de conectar o si el estado no es un error.</returns>
    public static bool Conservar(SessionState estado, bool conectoEnEsteIntento) =>
        conectoEnEsteIntento && estado == SessionState.Error;

    /// <summary>Compone en una línea el motivo del corte y lo que se puede hacer.</summary>
    /// <param name="fallo">El motivo informado por la sesión, o null si no hubo.</param>
    /// <returns>El mensaje del fallo seguido de la acción sugerida, o un texto genérico si no hay fallo.</returns>
    public static string TextoDeLaFranja(SessionFailure? fallo) =>
        fallo is null
            ? "La sesión se cortó."
            : $"{fallo.UserMessage} {fallo.SuggestedAction}".Trim();
}
