using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Windows;
using System.Windows.Threading;
using CafManagerConection.UseCases.Abstractions;
using DomainDefaults = CafManagerConection.Domain.Settings.Defaults;

namespace CafManagerConection.App.Services;

/// <summary>Copia al portapapeles, con borrado diferido para los secretos.</summary>
[SupportedOSPlatform("windows")]
public sealed class ClipboardService : IClipboardService, IDisposable
{
    public const string FormatoHistorial = "CanIncludeInClipboardHistory";
    public const string FormatoNube = "CanUploadToCloudClipboard";
    public const string FormatoMonitores = "ExcludeClipboardContentFromMonitorProcessing";

    private DispatcherTimer? _reloj;
    private string? _pendiente;

    /// <summary>Avisa qué se copió, para que la interfaz lo informe en la barra de estado.</summary>
    public event EventHandler<string>? Copied;

    /// <summary>Copia un texto no secreto al portapapeles como texto normal.</summary>
    /// <param name="text">Texto a copiar; si es nulo o vacío no se hace nada.</param>
    public void CopyText(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        if (Escribir(text, esSecreto: false))
        {
            Copied?.Invoke(this, "Copiado al portapapeles");
        }
    }

    /// <summary>Copia un secreto excluido del historial y de la nube del portapapeles y programa su borrado.</summary>
    /// <param name="secret">Secreto a copiar; si es nulo o vacío no se hace nada.</param>
    public void CopySecret(string secret)
    {
        if (string.IsNullOrEmpty(secret) || !Escribir(secret, esSecreto: true))
        {
            return;
        }

        _pendiente = secret;

        _reloj?.Stop();

        _reloj = new DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(DomainDefaults.ClipboardClearSeconds),
        };

        _reloj.Tick += (_, _) =>
        {
            _reloj?.Stop();
            Limpiar();
        };

        _reloj.Start();

        Copied?.Invoke(
            this,
            $"Contraseña copiada · se borra en {DomainDefaults.ClipboardClearSeconds} s");
    }

    /// <summary>Borra el secreto sólo si sigue siendo lo último que se copió.</summary>
    private void Limpiar()
    {
        if (_pendiente is null)
        {
            return;
        }

        try
        {
            if (Clipboard.ContainsText() && Clipboard.GetText() == _pendiente)
            {
                Clipboard.Clear();
                Copied?.Invoke(this, "Portapapeles limpiado");
            }
        }
        catch (ExternalException)
        {
        }
        finally
        {
            _pendiente = null;
        }
    }

    /// <summary>Escribe en el portapapeles tolerando que otro proceso lo tenga tomado.</summary>
    /// <param name="texto">Texto a publicar.</param>
    /// <param name="esSecreto">Si es verdadero, el texto se publica excluido del historial y de la nube.</param>
    /// <returns>Verdadero si el portapapeles quedó escrito.</returns>
    private static bool Escribir(string texto, bool esSecreto)
    {
        for (var intento = 0; intento < 2; intento++)
        {
            try
            {
                if (esSecreto)
                {
                    Clipboard.SetDataObject(CrearObjetoSecreto(texto), true);
                }
                else
                {
                    Clipboard.SetText(texto);
                }

                return true;
            }
            catch (ExternalException)
            {
                Thread.Sleep(60);
            }
        }

        return false;
    }

    /// <summary>Arma el objeto de portapapeles con el secreto y los formatos que lo excluyen del historial, de la nube y de los monitores.</summary>
    /// <param name="secreto">Texto secreto a publicar.</param>
    /// <returns>Objeto de datos con el texto Unicode y los tres formatos de exclusión.</returns>
    public static DataObject CrearObjetoSecreto(string secreto)
    {
        var objeto = new DataObject(DataFormats.UnicodeText, secreto);
        objeto.SetData(FormatoHistorial, PalabraDoble(0));
        objeto.SetData(FormatoNube, PalabraDoble(0));
        objeto.SetData(FormatoMonitores, PalabraDoble(1));
        return objeto;
    }

    /// <summary>Codifica un entero de 32 bits como el flujo de 4 bytes que esperan los formatos de exclusión.</summary>
    /// <param name="valor">Valor a codificar.</param>
    /// <returns>Flujo en memoria con el valor en little endian, posicionado al inicio.</returns>
    private static MemoryStream PalabraDoble(int valor) => new(BitConverter.GetBytes(valor));

    public void Dispose()
    {
        _reloj?.Stop();
        _reloj = null;

        Limpiar();
    }
}
