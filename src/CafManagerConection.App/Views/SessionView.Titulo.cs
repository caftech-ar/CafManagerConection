using System.Runtime.Versioning;
using CafManagerConection.Terminal;

namespace CafManagerConection.App.Views;

/// <summary>El título que el servidor fija para la sesión SSH.</summary>
[SupportedOSPlatform("windows")]
public partial class SessionView
{
    /// <summary>El título que fijó el servidor con OSC 0 o 2, ya limpio y acotado; vacío si no fijó ninguno.</summary>
    public string TituloRemoto { get; private set; } = string.Empty;

    /// <summary>Se dispara cuando cambia <see cref="TituloRemoto"/>.</summary>
    public event EventHandler? TituloRemotoCambiado;

    /// <summary>Descarta el título de la conexión anterior y escucha los del terminal nuevo.</summary>
    /// <param name="terminal">El terminal de la sesión que arranca.</param>
    private void EnlazarElTituloRemoto(TerminalControl terminal)
    {
        TituloRemoto = string.Empty;
        terminal.TituloCambiado += AlCambiarElTituloRemoto;
    }

    /// <summary>Guarda el título nuevo y avisa si es distinto del anterior.</summary>
    /// <param name="sender">El terminal.</param>
    /// <param name="titulo">El título ya limpio; vacío si el servidor lo borró.</param>
    private void AlCambiarElTituloRemoto(object? sender, string titulo)
    {
        if (titulo == TituloRemoto)
        {
            return;
        }

        TituloRemoto = titulo;
        TituloRemotoCambiado?.Invoke(this, EventArgs.Empty);
    }
}
