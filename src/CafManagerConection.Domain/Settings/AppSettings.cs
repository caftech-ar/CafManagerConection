namespace CafManagerConection.Domain.Settings;

public enum AppTheme
{
    Light,
    Dark,
    System,
}

/// <summary>Cómo se disponen las pestañas de sesión cuando no entran a lo ancho.</summary>
public enum ModoDePestana
{
    LinealConDesplazamiento,

    LinealConDesplegable,

    EnvueltoEnFilas,
}

public readonly record struct AreaDePantalla(int X, int Y, int Width, int Height);

public sealed record WindowPlacement(int X, int Y, int Width, int Height, bool Maximized)
{
    public static WindowPlacement Default { get; } = new(0, 0, 1280, 800, false);

    /// <summary>Si la geometría se solapa, aunque sea en parte, con algún monitor.</summary>
    public bool EsVisibleEn(IReadOnlyList<AreaDePantalla> pantallas)
    {
        ArgumentNullException.ThrowIfNull(pantallas);

        if (Width <= 0 || Height <= 0)
        {
            return false;
        }

        return pantallas.Any(p =>
            X < p.X + p.Width &&
            X + Width > p.X &&
            Y < p.Y + p.Height &&
            Y + Height > p.Y);
    }
}

public sealed record TerminalPreferences(string FontFamily, int FontSize, int ScrollbackLines)
{
    public static TerminalPreferences Default { get; } = new("Cascadia Mono", 10, 10_000);

    /// <summary>Tope de líneas del historial del terminal: más que eso no se acepta ni se reserva.</summary>
    public const int MaximoDeHistorial = 200_000;

    /// <summary>Acota un tamaño de historial a lo que el terminal admite.</summary>
    /// <param name="lineas">El valor pedido o leído de la base.</param>
    /// <returns>El valor, entre 0 y <see cref="MaximoDeHistorial"/>.</returns>
    public static int AcotarHistorial(int lineas) => Math.Clamp(lineas, 0, MaximoDeHistorial);
}

public static class SettingKeys
{
    public const string WindowX = "window.x";
    public const string WindowY = "window.y";
    public const string WindowWidth = "window.width";
    public const string WindowHeight = "window.height";
    public const string WindowMaximized = "window.maximized";
    public const string Theme = "theme";

    public const string ModoDePestana = "tabs.mode";

    public const string ComandosGuardados = "commands.palette";

    public const string CopiasActivas = "backup.enabled";
    public const string CopiasCarpeta = "backup.folder";
    public const string CopiasCuantas = "backup.keep";

    public const string BitacoraActiva = "sessionlog.enabled";
    public const string BitacoraCarpeta = "sessionlog.folder";
    public const string BitacoraDias = "sessionlog.keepDays";

    public const string FranjaActiva = "metricsbar.enabled";
    public const string FranjaIntervalo = "metricsbar.sampleSeconds";

    /// <summary>Que en este equipo mover una sesión RDP de ventana corta la conexión. Es del equipo, no de la conexión.</summary>
    public const string TrasladoDeVentanaCortaLaSesion = "rdp.windowMoveBreaksSession";

    /// <summary>Última versión cuyas novedades ya se avisaron.</summary>
    public const string NovedadesAvisadas = "updates.novedadesAvisadas";
    public const string TerminalScrollbackLines = "terminal.scrollbackLines";
    public const string TerminalFontFamily = "terminal.fontFamily";
    public const string TerminalFontSize = "terminal.fontSize";

    public const string ClaveDeColorRdp = "icon.color.rdp";
    public const string ClaveDeColorSsh = "icon.color.ssh";
    public const string ClaveDeColorWeb = "icon.color.web";

    public const string TreeExpandedFolders = "tree.expandedFolders";
    public const string TreeSelected = "tree.selected";

    public const string PanelWidths = "panel.widths";

    // Vacío = las que elija el filtro automático.
    public const string InterfacesVisibles = "status.visibleInterfaces";

    /// <summary>Cada cuántos segundos el panel de estado vuelve a leer el servidor.</summary>
    public const string IntervaloDeMuestreo = "status.sampleSeconds";

    public const string ArbolAjusteDeTamano = "tree.fontDelta";
    public const string ArbolMuestraHost = "tree.showHost";

    public const string UltimaConsultaDeVersion = "updates.lastCheckedAt";
    public const string VersionPospuesta = "updates.postponedVersion";
    public const string MomentoDePosposicion = "updates.postponedAt";
}

public sealed record EstadoDelArbol(IReadOnlyList<Guid> CarpetasAbiertas, Guid? Seleccionado);

public static class Defaults
{
    public const int ConnectionTimeoutSeconds = 30;
    public const int SshKeepAliveSeconds = 60;
    public const int MetricsSampleIntervalSeconds = 5;

    // Piso de 2 s porque CPU y red se calculan por diferencia entre dos lecturas.
    public static readonly int[] IntervalosDeMuestreo = [2, 5, 10, 30, 60];
    // Diez y no tres: la lectura de estado es un solo comando de 26 partes (MetricsCollector.Tramos).
    public const int MetricsQueryTimeoutSeconds = 10;
    public const int InventoryQueryTimeoutSeconds = 10;
    public const int ClipboardClearSeconds = 30;
}
