using System.Runtime.Versioning;
using CafManagerConection.Domain.Connections;

namespace CafManagerConection.Infrastructure;

public enum HerramientaExterna
{
    Putty,

    FileZilla,

    WinScp,

    Mstsc,
}

public static class ProtocolosDeHerramienta
{
    /// <summary>Si la herramienta sirve para abrir una conexión de ese protocolo.</summary>
    /// <param name="herramienta">La herramienta externa.</param>
    /// <param name="protocolo">El protocolo de la conexión.</param>
    public static bool Atiende(HerramientaExterna herramienta, Protocol protocolo) =>
        herramienta switch
        {
            HerramientaExterna.Putty or HerramientaExterna.FileZilla or HerramientaExterna.WinScp =>
                protocolo == Protocol.Ssh,

            HerramientaExterna.Mstsc => protocolo == Protocol.Rdp,

            _ => false,
        };
}

// No hay campo para la contraseña a propósito: lo que va en la línea de comandos queda visible en la lista de procesos de la máquina.
public sealed record DestinoRemoto(
    string Host,
    int Puerto,
    string? Usuario = null,
    string? RutaDeClave = null);

public static class LineaDeComando
{
    /// <summary>Arma los argumentos con que se abre la herramienta, uno por elemento y sin comillas a mano: quien lanza el proceso los cita.</summary>
    /// <param name="herramienta">La herramienta externa.</param>
    /// <param name="destino">El servidor, el puerto, el usuario y la clave, nunca la contraseña.</param>
    /// <returns>Los argumentos en el orden en que se pasan al proceso; el destino de PuTTY va al final.</returns>
    /// <exception cref="ArgumentNullException">Si falta el destino.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Si la herramienta no está soportada.</exception>
    public static IReadOnlyList<string> Argumentos(HerramientaExterna herramienta, DestinoRemoto destino)
    {
        ArgumentNullException.ThrowIfNull(destino);

        return herramienta switch
        {
            HerramientaExterna.Putty => Putty(destino),
            HerramientaExterna.FileZilla => FileZilla(destino),
            HerramientaExterna.WinScp => WinScp(destino),
            HerramientaExterna.Mstsc => Mstsc(destino),
            _ => throw new ArgumentOutOfRangeException(nameof(herramienta)),
        };
    }

    /// <summary>Arma los argumentos de PuTTY con <c>-ssh</c> explícito, puerto, clave y usuario, y el host al final.</summary>
    /// <param name="d">El destino a abrir.</param>
    /// <returns>Los argumentos de PuTTY.</returns>
    private static List<string> Putty(DestinoRemoto d)
    {
        var argumentos = new List<string>
        {
            "-ssh",
            "-P",
            d.Puerto.ToString(System.Globalization.CultureInfo.InvariantCulture),
        };

        if (!string.IsNullOrWhiteSpace(d.RutaDeClave))
        {
            argumentos.Add("-i");
            argumentos.Add(d.RutaDeClave);
        }

        if (!string.IsNullOrWhiteSpace(d.Usuario))
        {
            argumentos.Add("-l");
            argumentos.Add(d.Usuario);
        }

        argumentos.Add(d.Host);

        return argumentos;
    }

    /// <summary>Arma el destino de mstsc, que no lleva usuario porque lo pide su propio cuadro de credenciales.</summary>
    /// <param name="d">El destino a abrir.</param>
    /// <returns>El argumento <c>/v:</c> con el host entre corchetes si es IPv6.</returns>
    private static List<string> Mstsc(DestinoRemoto d) => [$"/v:{HostConCorchetes(d.Host)}:{d.Puerto}"];

    /// <summary>Arma la dirección sftp de FileZilla, que no lleva clave porque no la toma por línea de comandos.</summary>
    /// <param name="d">El destino a abrir.</param>
    /// <returns>La dirección sftp como único argumento.</returns>
    private static List<string> FileZilla(DestinoRemoto d) => [Url(d)];

    /// <summary>Arma la dirección sftp de WinSCP y, si hay clave, el parámetro <c>/privatekey=</c>.</summary>
    /// <param name="d">El destino a abrir.</param>
    /// <returns>La dirección con barra final y, si corresponde, la clave privada.</returns>
    private static List<string> WinScp(DestinoRemoto d)
    {
        var argumentos = new List<string> { Url(d, barraFinal: true) };

        if (!string.IsNullOrWhiteSpace(d.RutaDeClave))
        {
            argumentos.Add($"/privatekey={d.RutaDeClave}");
        }

        return argumentos;
    }

    /// <summary>Arma la dirección sftp con el usuario escapado para que viaje como parte de la dirección.</summary>
    /// <param name="d">El destino a abrir.</param>
    /// <param name="barraFinal">Si la dirección termina en barra.</param>
    /// <returns>La dirección sftp sin comillas.</returns>
    private static string Url(DestinoRemoto d, bool barraFinal = false)
    {
        var credencial = string.IsNullOrWhiteSpace(d.Usuario)
            ? string.Empty
            : $"{Uri.EscapeDataString(d.Usuario)}@";

        var final = barraFinal ? "/" : string.Empty;

        return $"sftp://{credencial}{d.Host}:{d.Puerto}{final}";
    }

    /// <summary>Pone entre corchetes un host IPv6 para que sus dos puntos no se confundan con los del puerto.</summary>
    /// <param name="host">El host tal como se guardó.</param>
    /// <returns>El host con corchetes si tiene dos puntos y aún no los lleva; si no, el mismo host.</returns>
    private static string HostConCorchetes(string host) =>
        host.Contains(':', StringComparison.Ordinal) && !host.StartsWith('[')
            ? $"[{host}]"
            : host;
}

[SupportedOSPlatform("windows")]
public sealed class BuscadorDeHerramientas(Func<string, bool> existe)
{
    private readonly Func<string, bool> _existe = existe;

    public static BuscadorDeHerramientas DelSistema { get; } = new(File.Exists);

    public string? Buscar(HerramientaExterna herramienta) =>
        DesdeElRegistro(herramienta) ?? Candidatas(herramienta).FirstOrDefault(_existe);

    // Las dos carpetas de programas: PuTTY y WinSCP se distribuyen en 32 y en 64 bits y las dos instalaciones pueden convivir.
    internal static IEnumerable<string> Candidatas(HerramientaExterna herramienta)
    {
        if (herramienta == HerramientaExterna.Mstsc)
        {
            // Viene con Windows: no está en Archivos de programa ni en App Paths.
            return
            [
                Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.System), "mstsc.exe"),
            ];
        }

        var programas = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
        };

        var relativas = herramienta switch
        {
            HerramientaExterna.Putty => new[] { @"PuTTY\putty.exe" },
            HerramientaExterna.FileZilla => new[]
            {
                @"FileZilla FTP Client\filezilla.exe",
                @"FileZilla\filezilla.exe",
            },
            HerramientaExterna.WinScp => new[] { @"WinSCP\WinSCP.exe" },
            _ => [],
        };

        return from raiz in programas
               where !string.IsNullOrEmpty(raiz)
               from relativa in relativas
               select Path.Combine(raiz, relativa);
    }

    /// <summary>Lo que dice el registro en <c>App Paths</c>, donde Windows guarda dónde quedó cada programa instalado.</summary>
    private string? DesdeElRegistro(HerramientaExterna herramienta)
    {
        var exe = herramienta switch
        {
            HerramientaExterna.Putty => "putty.exe",
            HerramientaExterna.FileZilla => "filezilla.exe",
            HerramientaExterna.WinScp => "WinSCP.exe",
            _ => null,
        };

        if (exe is null)
        {
            return null;
        }

        try
        {
            using var clave = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(
                $@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\{exe}");

            return clave?.GetValue(null) is string ruta
                   && ruta.Length > 0
                   && _existe(ruta.Trim('"'))
                ? ruta.Trim('"')
                : null;
        }
        catch (Exception)
        {
            return null;
        }
    }
}
