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

        var temaDeWpfUi = Resolver(tema) ? ApplicationTheme.Dark : ApplicationTheme.Light;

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
