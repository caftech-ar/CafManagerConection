using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using CafManagerConection.Domain.Settings;
using Microsoft.Win32;
using Wpf.Ui.Appearance;
using Wpf.Ui.Markup;

namespace CafManagerConection.App.Services;

/// <summary>Cambia el tema de la aplicación en caliente.</summary>
[SupportedOSPlatform("windows")]
public static class Temas
{
    private const string PaletaClara = "Themes/Paleta.Claro.xaml";
    private const string PaletaOscura = "Themes/Paleta.Oscuro.xaml";

    /// <summary>Última preferencia aplicada.</summary>
    public static AppTheme Actual { get; private set; } = AppTheme.Light;

    /// <summary>Indica si la preferencia aplicada se ve oscura.</summary>
    public static bool EsOscuro => Resolver(Actual);

    /// <summary>Se dispara al terminar <see cref="Aplicar"/>, cuando las paletas nuevas ya están en los recursos de la aplicación.</summary>
    public static event Action? TemaAplicado;

    /// <summary>Si el último tema aplicado se ve oscuro.</summary>
    private static bool _oscuroAplicado;

    /// <summary>El manejador enganchado a los cambios de preferencias de Windows, o null si no se escucha.</summary>
    private static UserPreferenceChangedEventHandler? _escuchaDeWindows;

    /// <summary>Resuelve una preferencia a claro u oscuro concreto.</summary>
    /// <param name="tema">Preferencia a resolver.</param>
    /// <returns>Verdadero si se ve oscura.</returns>
    public static bool Resolver(AppTheme tema) => tema switch
    {
        AppTheme.Dark => true,
        AppTheme.Light => false,
        _ => WindowsPrefiereOscuro(),
    };

    /// <summary>Aplica el tema a WPF-UI, a la paleta, al acento y a la barra de título de las ventanas abiertas, siempre con fondo sólido.</summary>
    /// <param name="tema">Preferencia elegida; <see cref="AppTheme.System"/> acompaña a Windows.</param>
    public static void Aplicar(AppTheme tema)
    {
        Actual = tema;
        _oscuroAplicado = Resolver(tema);

        var temaDeWpfUi = _oscuroAplicado ? ApplicationTheme.Dark : ApplicationTheme.Light;

        ReemplazarPaleta(new ThemesDictionary { Theme = temaDeWpfUi }, d => d is ThemesDictionary);

        var paleta = new ResourceDictionary
        {
            Source = new Uri(temaDeWpfUi == ApplicationTheme.Dark ? PaletaOscura : PaletaClara, UriKind.Relative),
        };

        ReemplazarPaleta(
            paleta,
            d => d.Source?.OriginalString is { } origen
                && (origen.EndsWith(PaletaClara, StringComparison.Ordinal)
                    || origen.EndsWith(PaletaOscura, StringComparison.Ordinal)));

        if (paleta["Primario"] is SolidColorBrush primario)
        {
            ApplicationAccentColorManager.Apply(primario.Color, temaDeWpfUi);
        }

        AplicarColoresDeIconos(_coloresIconos);

        foreach (var ventana in Application.Current.Windows.OfType<Window>())
        {
            AplicarBarraDeTitulo(ventana);
        }

        TemaAplicado?.Invoke();
    }

    /// <summary>Pone <paramref name="nueva"/> en el lugar del diccionario que cumple <paramref name="esLaAnterior"/>, o al final si no hay ninguno.</summary>
    /// <param name="nueva">Diccionario que entra.</param>
    /// <param name="esLaAnterior">Reconoce al diccionario que sale.</param>
    private static void ReemplazarPaleta(ResourceDictionary nueva, Func<ResourceDictionary, bool> esLaAnterior)
    {
        var diccionarios = Application.Current.Resources.MergedDictionaries;

        for (var i = 0; i < diccionarios.Count; i++)
        {
            if (esLaAnterior(diccionarios[i]))
            {
                diccionarios[i] = nueva;
                return;
            }
        }

        diccionarios.Add(nueva);
    }

    /// <summary>Barra de título y esquinas de la ventana, por DWM. Los atributos que la versión de Windows no conoce devuelven error y se ignoran.</summary>
    /// <param name="ventana">Ventana ya cargada; si todavía no tiene manejador, no se hace nada.</param>
    public static void AplicarBarraDeTitulo(Window ventana)
    {
        if (PresentationSource.FromVisual(ventana) is not HwndSource fuente)
        {
            return;
        }

        var oscuro = EsOscuro ? 1 : 0;

        if (DwmSetWindowAttribute(fuente.Handle, ModoOscuro, ref oscuro, sizeof(int)) != 0)
        {
            DwmSetWindowAttribute(fuente.Handle, ModoOscuroViejo, ref oscuro, sizeof(int));
        }

        var redondeadas = EsquinasRedondeadas;
        DwmSetWindowAttribute(fuente.Handle, PreferenciaDeEsquina, ref redondeadas, sizeof(int));
    }

    /// <summary>DWMWA_USE_IMMERSIVE_DARK_MODE, desde Windows 10 20H1.</summary>
    private const int ModoOscuro = 20;

    /// <summary>El mismo atributo en las versiones anteriores.</summary>
    private const int ModoOscuroViejo = 19;

    /// <summary>DWMWA_WINDOW_CORNER_PREFERENCE, desde Windows 11. Sin él, una ventana con <c>WindowStyle="None"</c> no se redondea sola.</summary>
    private const int PreferenciaDeEsquina = 33;

    /// <summary>DWMWCP_ROUND.</summary>
    private const int EsquinasRedondeadas = 2;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(
        IntPtr ventana, int atributo, ref int valor, int tamano);

    /// <summary>Asigna los colores elegidos a los íconos de cada protocolo.</summary>
    /// <param name="colores">Colores por protocolo; uno desconocido cae en el de por omisión.</param>
    public static void AplicarColoresDeIconos(ColoresDeIconos colores)
    {
        _coloresIconos = colores;

        Reasignar("ProtocoloRdp", colores.Rdp, PaletaIconos.PorOmisionRdp);
        Reasignar("ProtocoloSsh", colores.Ssh, PaletaIconos.PorOmisionSsh);
        Reasignar("ProtocoloWeb", colores.Web, PaletaIconos.PorOmisionWeb);
    }

    private static ColoresDeIconos _coloresIconos = ColoresDeIconos.Default;

    /// <summary>Hace que el recurso <paramref name="destino"/> use el pincel del color elegido.</summary>
    /// <param name="destino">Recurso que cambia.</param>
    /// <param name="clave">Clave del color elegido.</param>
    /// <param name="porOmision">Clave a usar si la elegida no existe.</param>
    private static void Reasignar(string destino, string? clave, string porOmision)
    {
        var color = PaletaIconos.Resolver(clave, porOmision);
        var recurso = "Icono" + char.ToUpperInvariant(color.Clave[0]) + color.Clave[1..];

        if (Application.Current?.TryFindResource(recurso) is System.Windows.Media.Brush pincel)
        {
            Application.Current.Resources[destino] = pincel;
        }
    }

    /// <summary>Rota entre claro, oscuro y acompañar a Windows.</summary>
    public static AppTheme Siguiente() => Actual switch
    {
        AppTheme.Light => AppTheme.Dark,
        AppTheme.Dark => AppTheme.System,
        _ => AppTheme.Light,
    };

    /// <summary>Texto que describe la preferencia.</summary>
    /// <param name="tema">Preferencia a describir.</param>
    /// <returns>El texto para la interfaz.</returns>
    public static string Nombre(AppTheme tema) => tema switch
    {
        AppTheme.Light => "Tema claro",
        AppTheme.Dark => "Tema oscuro",
        _ => "El tema acompaña a Windows",
    };

    /// <summary>Símbolo del botón de tema para la preferencia.</summary>
    /// <param name="tema">Preferencia a representar.</param>
    /// <returns>Un carácter.</returns>
    public static string Glifo(AppTheme tema) => tema switch
    {
        AppTheme.Light => "☀",
        AppTheme.Dark => "☾",
        _ => "◐",
    };

    /// <summary>Texto de ayuda del botón del tema: dice cuál está activo y que un clic lo cambia.</summary>
    /// <param name="tema">Preferencia aplicada.</param>
    /// <param name="oscuro">Si lo que se ve es oscuro; sólo cuenta cuando la preferencia acompaña a Windows.</param>
    /// <returns>El texto de la ayuda.</returns>
    public static string Ayuda(AppTheme tema, bool oscuro) => tema switch
    {
        AppTheme.Light => "Tema: claro. Un clic lo cambia.",
        AppTheme.Dark => "Tema: oscuro. Un clic lo cambia.",
        _ => $"Tema: acompañar a Windows (ahora {(oscuro ? "oscuro" : "claro")}). Un clic lo cambia.",
    };

    /// <summary>Dice si un cambio de preferencias de Windows obliga a reaplicar el tema.</summary>
    /// <param name="preferencia">Preferencia aplicada en la aplicación.</param>
    /// <param name="categoria">Categoría del cambio que avisó Windows.</param>
    /// <param name="oscuroAplicado">Si lo que se ve ahora en la aplicación es oscuro.</param>
    /// <param name="windowsOscuro">Si Windows está ahora en modo oscuro.</param>
    /// <returns>Verdadero sólo si la preferencia acompaña a Windows, el cambio es general y el modo de Windows difiere del aplicado.</returns>
    public static bool DebeReaplicar(
        AppTheme preferencia, UserPreferenceCategory categoria, bool oscuroAplicado, bool windowsOscuro) =>
        preferencia == AppTheme.System
        && categoria == UserPreferenceCategory.General
        && oscuroAplicado != windowsOscuro;

    /// <summary>Empieza a reaplicar el tema cuando Windows cambia su modo, devolviendo la ejecución al hilo de la interfaz. No hace nada si ya está escuchando.</summary>
    public static void EscucharACambiosDeWindows()
    {
        if (_escuchaDeWindows is not null)
        {
            return;
        }

        var despachador = Application.Current.Dispatcher;

        _escuchaDeWindows = (_, e) =>
        {
            var categoria = e.Category;
            despachador.BeginInvoke(new Action(() => ReaplicarAlCambiarWindows(categoria)));
        };

        SystemEvents.UserPreferenceChanged += _escuchaDeWindows;
    }

    /// <summary>Deja de escuchar los cambios de modo de Windows.</summary>
    public static void DejarDeEscucharACambiosDeWindows()
    {
        if (_escuchaDeWindows is null)
        {
            return;
        }

        SystemEvents.UserPreferenceChanged -= _escuchaDeWindows;
        _escuchaDeWindows = null;
    }

    /// <summary>Reaplica la preferencia vigente si el cambio de Windows modificó el modo que debe verse.</summary>
    /// <param name="categoria">Categoría del cambio que avisó Windows.</param>
    private static void ReaplicarAlCambiarWindows(UserPreferenceCategory categoria)
    {
        if (DebeReaplicar(Actual, categoria, _oscuroAplicado, WindowsPrefiereOscuro()))
        {
            Aplicar(Actual);
        }
    }

    /// <summary>Lee si Windows tiene elegido el modo oscuro para las aplicaciones.</summary>
    /// <returns>Verdadero si lo tiene; falso también si no se puede leer.</returns>
    private static bool WindowsPrefiereOscuro()
    {
        try
        {
            using var clave = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");

            return clave?.GetValue("AppsUseLightTheme") is int claro && claro == 0;
        }
        catch (Exception)
        {
            return false;
        }
    }
}
