using CafManagerConection.App.Themes;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.Versioning;
using System.Windows;
using System.Windows.Media;
using CafManagerConection.Ssh;

namespace CafManagerConection.App.Panels;

public enum TipoDeArchivoRemoto
{
    Carpeta,
    Texto,
    Comprimido,
    Ejecutable,
    Imagen,
    Registro,
    Configuracion,
    Generico,
}

/// <summary>Icono y color por tipo de archivo del explorador SFTP.</summary>
public static class IconosDeArchivoRemoto
{
    private static readonly string[] Texto =
        [".txt", ".md", ".markdown", ".csv", ".tsv", ".rst", ".tex", ".adoc"];

    private static readonly string[] SinExtensionQueEsTexto =
        ["readme", "leeme", "license", "licencia", "changelog", "authors", "notice", "makefile"];

    private static readonly string[] Comprimido =
        [".zip", ".tar", ".gz", ".tgz", ".bz2", ".xz", ".zst", ".7z", ".rar", ".deb", ".rpm"];

    private static readonly string[] Ejecutable =
        [".exe", ".msi", ".sh", ".bash", ".zsh", ".bat", ".cmd", ".ps1", ".psm1", ".py", ".rb",
         ".pl", ".jar", ".run", ".appimage"];

    private static readonly string[] Imagen =
        [".png", ".jpg", ".jpeg", ".gif", ".bmp", ".svg", ".webp", ".ico", ".tif", ".tiff"];

    private static readonly string[] Registro = [".log", ".out", ".err", ".journal"];

    private static readonly string[] Configuracion =
        [".conf", ".cfg", ".ini", ".yaml", ".yml", ".json", ".toml", ".xml", ".properties",
         ".service", ".socket", ".repo"];

    public static TipoDeArchivoRemoto Clasificar(string nombre, bool esCarpeta)
    {
        if (esCarpeta)
        {
            return TipoDeArchivoRemoto.Carpeta;
        }

        var extension = Path.GetExtension(nombre).ToLowerInvariant();

        if (extension.Length == 0)
        {
            return SinExtensionQueEsTexto.Contains(nombre.ToLowerInvariant())
                ? TipoDeArchivoRemoto.Texto
                : TipoDeArchivoRemoto.Generico;
        }

        if (EsSufijoDeRotacion(extension))
        {
            var sinRotacion = Clasificar(Path.GetFileNameWithoutExtension(nombre), false);

            return sinRotacion == TipoDeArchivoRemoto.Generico
                ? TipoDeArchivoRemoto.Registro
                : sinRotacion;
        }

        return extension switch
        {
            _ when Texto.Contains(extension) => TipoDeArchivoRemoto.Texto,
            _ when Comprimido.Contains(extension) => TipoDeArchivoRemoto.Comprimido,
            _ when Ejecutable.Contains(extension) => TipoDeArchivoRemoto.Ejecutable,
            _ when Imagen.Contains(extension) => TipoDeArchivoRemoto.Imagen,
            _ when Registro.Contains(extension) => TipoDeArchivoRemoto.Registro,
            _ when Configuracion.Contains(extension) => TipoDeArchivoRemoto.Configuracion,
            _ => TipoDeArchivoRemoto.Generico,
        };
    }

    private static bool EsSufijoDeRotacion(string extension) =>
        extension.Length > 1 && extension[1..].All(char.IsAsciiDigit);

    public static string ClaveDeIcono(TipoDeArchivoRemoto tipo) => tipo switch
    {
        TipoDeArchivoRemoto.Carpeta => IconosDeLaInterfaz.Carpeta,
        TipoDeArchivoRemoto.Texto => IconosDeLaInterfaz.ArchivoTexto,
        TipoDeArchivoRemoto.Comprimido => IconosDeLaInterfaz.ArchivoComprimido,
        TipoDeArchivoRemoto.Ejecutable => IconosDeLaInterfaz.Aplicacion,
        TipoDeArchivoRemoto.Imagen => IconosDeLaInterfaz.ArchivoImagen,
        TipoDeArchivoRemoto.Registro => IconosDeLaInterfaz.ArchivoRegistro,
        TipoDeArchivoRemoto.Configuracion => IconosDeLaInterfaz.Ajustes,
        _ => IconosDeLaInterfaz.PanelArchivos,
    };

    public static string ClaveDePincel(TipoDeArchivoRemoto tipo) => tipo switch
    {
        TipoDeArchivoRemoto.Carpeta => "IconoAmbar",
        TipoDeArchivoRemoto.Texto => "IconoAzul",
        TipoDeArchivoRemoto.Comprimido => "IconoNaranja",
        TipoDeArchivoRemoto.Ejecutable => "IconoVioleta",
        TipoDeArchivoRemoto.Imagen => "IconoRosa",
        TipoDeArchivoRemoto.Registro => "IconoCyan",
        TipoDeArchivoRemoto.Configuracion => "IconoLima",
        _ => "IconoGris",
    };
}

public static class ResumenDeListado
{
    public static string Describir(
        string carpeta, int carpetas, int archivos, int enlacesOmitidos)
    {
        var texto = $"{carpeta} — {carpetas} carpeta(s), {archivos} archivo(s)";

        return enlacesOmitidos == 0
            ? texto
            : $"{texto}, {enlacesOmitidos} enlace(s) simbólico(s) omitido(s)";
    }

    /// <summary>Lo que dice el panel cuando no puede leer una carpeta porque se perdió la conexión SFTP.</summary>
    /// <param name="carpeta">La carpeta que se intentó leer.</param>
    /// <returns>El aviso, con la indicación de cómo reconectar.</returns>
    public static string ConexionPerdida(string carpeta) =>
        $"{carpeta} — se perdió la conexión SFTP con el servidor. Reconectar la abre de nuevo.";

    /// <summary>Frase con que termina la bajada de una carpeta.</summary>
    /// <param name="archivos">Cuántos archivos se guardaron.</param>
    /// <param name="destino">La carpeta local elegida.</param>
    /// <param name="omitidos">Cuántas entradas se dejaron afuera por tener un nombre que Windows no admite.</param>
    /// <param name="fallos">Una línea «archivo: motivo» por cada archivo que falló; null si no hubo ninguno.</param>
    /// <returns>La frase, con el aviso de las omitidas y la cantidad de fallidos con el primer motivo cuando los hubo.</returns>
    public static string DeBajada(
        int archivos, string destino, int omitidos, IReadOnlyList<string>? fallos = null)
    {
        var texto = $"{archivos} archivo(s) guardados en {destino}";

        if (omitidos > 0)
        {
            texto += $", {omitidos} entrada(s) omitida(s) por tener un nombre que Windows no admite";
        }

        return fallos is { Count: > 0 } ? $"{texto}{ConError(fallos)}" : texto;
    }

    /// <summary>Frase con que termina la subida de archivos y carpetas.</summary>
    /// <param name="subidos">Cuántos archivos se subieron.</param>
    /// <param name="destino">La carpeta remota.</param>
    /// <param name="fallos">Una línea «archivo: motivo» por cada archivo o carpeta que falló.</param>
    /// <returns>La frase, con la cantidad de fallidos y el primer motivo cuando los hubo.</returns>
    public static string DeSubida(int subidos, string destino, IReadOnlyList<string> fallos)
    {
        var texto = $"{subidos} archivo(s) subidos a {destino}";

        return fallos.Count == 0 ? texto : $"{texto}{ConError(fallos)}";
    }

    /// <summary>Frase con que termina una bajada que el usuario canceló en un conflicto de nombres.</summary>
    /// <param name="archivos">Cuántos archivos ya se habían guardado.</param>
    /// <param name="destino">La carpeta local elegida.</param>
    /// <returns>La frase, que aclara que no se bajó nada más.</returns>
    public static string BajadaCancelada(int archivos, string destino) =>
        $"Bajada cancelada: {archivos} archivo(s) guardados en {destino}. No se bajó nada más.";

    /// <summary>El texto de ayuda de un resumen con fallos: uno por línea, y cuántos más hay si son demasiados para una ayuda emergente.</summary>
    /// <param name="fallos">Una línea «archivo: motivo» por cada fallo.</param>
    /// <returns>El detalle, o null si no hubo fallos.</returns>
    public static string? DetalleDeFallos(IReadOnlyList<string> fallos)
    {
        if (fallos.Count == 0)
        {
            return null;
        }

        var lineas = fallos.Take(MaximoDeFallosEnLaAyuda).ToList();

        if (fallos.Count > MaximoDeFallosEnLaAyuda)
        {
            lineas.Add($"… y {fallos.Count - MaximoDeFallosEnLaAyuda} más");
        }

        return string.Join(Environment.NewLine, lineas);
    }

    /// <summary>La cantidad de fallos que se listan en la ayuda emergente de un resumen.</summary>
    public const int MaximoDeFallosEnLaAyuda = 50;

    /// <summary>El tramo de un resumen que cuenta los fallidos y da el primer motivo.</summary>
    /// <param name="fallos">Una línea «archivo: motivo» por cada fallo; no puede estar vacía.</param>
    private static string ConError(IReadOnlyList<string> fallos) =>
        $", {fallos.Count} con error. Primer error: {fallos[0]}";

    /// <summary>Frase con que termina una subida que el usuario canceló en un conflicto de nombres.</summary>
    /// <param name="archivos">Cuántos archivos ya se habían subido.</param>
    /// <param name="destino">La carpeta remota.</param>
    /// <returns>La frase, que aclara que no se subió nada más.</returns>
    public static string SubidaCancelada(int archivos, string destino) =>
        $"Subida cancelada: {archivos} archivo(s) subidos a {destino}. No se subió nada más.";

    public static string ConfirmacionDeSubida(string carpeta, string servidor, int elementos) =>
        $"Se van a subir {elementos} elemento(s) a «{carpeta}» en {servidor}."
        + Environment.NewLine
        + "Nada se transfiere hasta que lo confirmes.";
}

/// <summary>Un nivel del árbol remoto que sólo se lee cuando se despliega.</summary>
[SupportedOSPlatform("windows")]
public sealed class NodoRemoto : INotifyPropertyChanged
{
    private const string TextoDelMarcador = "Cargando…";

    private const string TextoDelFallo = "No se pudo leer la carpeta. Actualizar la vuelve a leer.";

    private bool _expandido;

    public NodoRemoto(
        string nombre,
        string ruta,
        bool esCarpeta,
        string tamano = "",
        string modificado = "")
    {
        Nombre = nombre;
        Ruta = ruta;
        EsCarpeta = esCarpeta;
        Tamano = tamano;
        Modificado = modificado;
        Tipo = IconosDeArchivoRemoto.Clasificar(nombre, esCarpeta);

        if (esCarpeta)
        {
            CargaPendiente = true;
            Hijos.Add(new NodoRemoto());
        }
    }

    private NodoRemoto() : this(TextoDelMarcador)
    {
    }

    private NodoRemoto(string textoDelMarcador)
    {
        Nombre = textoDelMarcador;
        Ruta = string.Empty;
        Tamano = string.Empty;
        Modificado = string.Empty;
        EsMarcador = true;
        Tipo = TipoDeArchivoRemoto.Generico;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public event EventHandler? SolicitaCarga;

    public string Nombre { get; }

    public string Ruta { get; }

    public bool EsCarpeta { get; }

    public bool EsMarcador { get; }

    public string Tamano { get; }

    public string Modificado { get; }

    public TipoDeArchivoRemoto Tipo { get; }

    public ObservableCollection<NodoRemoto> Hijos { get; } = [];

    public NodoRemoto? Padre { get; private set; }

    public bool CargaPendiente { get; private set; }

    /// <summary>Indica que el último intento de leer la carpeta falló y el nivel sigue sin cargarse.</summary>
    public bool CargaFallida { get; private set; }

    public string ClaveDePincel => IconosDeArchivoRemoto.ClaveDePincel(Tipo);

    public string ClaveDeIcono => IconosDeArchivoRemoto.ClaveDeIcono(Tipo);

    public string Detalle => EsCarpeta ? Ruta : $"{Ruta} — {Tamano} — {Modificado}";

    public string CarpetaDeDestino =>
        EsCarpeta ? Ruta : Padre?.Ruta ?? RutaRemota.Padre(Ruta);

    public bool Expandido
    {
        get => _expandido;
        set
        {
            if (_expandido == value)
            {
                return;
            }

            _expandido = value;
            Notificar();

            if (value && CargaPendiente)
            {
                PedirCarga();
            }
        }
    }

    public void Completar(IEnumerable<NodoRemoto> hijos)
    {
        Hijos.Clear();

        foreach (var hijo in hijos)
        {
            hijo.Padre = this;
            Hijos.Add(hijo);
        }

        CargaPendiente = false;
        CargaFallida = false;
        Notificar(nameof(CargaPendiente));
    }

    /// <summary>Deja la carpeta lista para reintentar: reemplaza el marcador de carga por un aviso de que no se pudo leer y conserva la carga pendiente.</summary>
    public void MarcarFallo()
    {
        Hijos.Clear();
        Hijos.Add(new NodoRemoto(TextoDelFallo));
        CargaPendiente = true;
        CargaFallida = true;
        Notificar(nameof(CargaPendiente));
    }

    public void Recargar()
    {
        Hijos.Clear();
        Hijos.Add(new NodoRemoto());
        CargaPendiente = true;
        CargaFallida = false;
        Notificar(nameof(CargaPendiente));

        if (_expandido)
        {
            SolicitaCarga?.Invoke(this, EventArgs.Empty);
        }
    }

    public void Desplegar()
    {
        if (!_expandido)
        {
            Expandido = true;
        }
        else if (CargaPendiente)
        {
            PedirCarga();
        }
    }

    /// <summary>Avisa que hay que leer el nivel, y si el intento anterior había fallado vuelve a mostrar el marcador de carga.</summary>
    private void PedirCarga()
    {
        if (CargaFallida)
        {
            CargaFallida = false;
            Hijos.Clear();
            Hijos.Add(new NodoRemoto());
        }

        SolicitaCarga?.Invoke(this, EventArgs.Empty);
    }

    private void Notificar([CallerMemberName] string? propiedad = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propiedad));
}
