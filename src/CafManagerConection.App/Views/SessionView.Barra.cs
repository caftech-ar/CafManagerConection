using System.IO;
using System.Runtime.Versioning;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using CafManagerConection.App.Themes;

namespace CafManagerConection.App.Views;

/// <summary>Barra de acciones de una sesión, que flota arriba al centro, y sus acciones de SSH.</summary>
[SupportedOSPlatform("windows")]
public partial class SessionView
{
    /// <summary>Alto, en píxeles independientes del dispositivo, de la franja de arriba de la sesión que hace aparecer la barra.</summary>
    private const double FranjaQueMuestraLaBarra = 24;

    /// <summary>Cuánto sigue a la vista la barra después de que el puntero sale de ella y de la franja.</summary>
    private const long PermanenciaDeLaBarraMs = 2000;

    /// <summary>Lo que se escribe en la sesión para pasar a root.</summary>
    private const string ComandoDeElevacion = "sudo -i";

    private readonly DispatcherTimer _vigiaDelPuntero = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private long _punteroCercaEnMs;
    private Rect _sesionAlAbrirLaBarra;

    /// <summary>Centra la barra arriba de la sesión y vigila el puntero sólo mientras la sesión está a la vista.</summary>
    private void PrepararBarraFlotante()
    {
        _barraFlotante.CustomPopupPlacementCallback = (barra, sesion, _) =>
            [new CustomPopupPlacement(new Point((sesion.Width - barra.Width) / 2, 0), PopupPrimaryAxis.Horizontal)];

        _vigiaDelPuntero.Tick += (_, _) => VigilarElPuntero();

        _marcoSesion.IsVisibleChanged += (_, _) =>
        {
            if (_marcoSesion.IsVisible)
            {
                _vigiaDelPuntero.Start();
            }
            else
            {
                DejarDeVigilarElPuntero();
            }
        };
    }

    /// <summary>Cierra la barra y deja de vigilar el puntero.</summary>
    private void DejarDeVigilarElPuntero()
    {
        _vigiaDelPuntero.Stop();
        _barraFlotante.IsOpen = false;
    }

    /// <summary>Muestra la barra mientras el puntero está en la franja de arriba de la sesión o sobre la barra, y la esconde un rato después. Windows no le avisa a WPF del puntero sobre la ventana de RDP ni sobre la del terminal.</summary>
    private void VigilarElPuntero()
    {
        var sobreLaBarra = _barraFlotante.IsOpen && _barraSesion.IsMouseOver;

        if (_barraSesion.Visibility != Visibility.Visible
            || PresentationSource.FromVisual(_marcoSesion) is null
            || (Window.GetWindow(this) is not { IsActive: true } && !sobreLaBarra))
        {
            _barraFlotante.IsOpen = false;
            return;
        }

        var sesion = new Rect(
            _marcoSesion.PointToScreen(default),
            _marcoSesion.PointToScreen(new Point(_marcoSesion.ActualWidth, _marcoSesion.ActualHeight)));

        if (_barraFlotante.IsOpen && sesion != _sesionAlAbrirLaBarra)
        {
            _barraFlotante.IsOpen = false;
        }

        var puntero = System.Windows.Forms.Control.MousePosition;
        var enLaSesion = _marcoSesion.PointFromScreen(new Point(puntero.X, puntero.Y));
        var enLaFranja = enLaSesion.X >= 0 && enLaSesion.X <= _marcoSesion.ActualWidth
                         && enLaSesion.Y >= 0 && enLaSesion.Y <= FranjaQueMuestraLaBarra;

        if (enLaFranja || sobreLaBarra)
        {
            _punteroCercaEnMs = Environment.TickCount64;
            _sesionAlAbrirLaBarra = sesion;
            _barraFlotante.IsOpen = true;
        }
        else if (Environment.TickCount64 - _punteroCercaEnMs >= PermanenciaDeLaBarraMs)
        {
            _barraFlotante.IsOpen = false;
        }
    }
    /// <summary>Llena la barra y la muestra. Sólo para sesiones SSH.</summary>
    private void ArmarBarraDeAcciones()
    {
        if (_accionesSesion.Children.Count == 0)
        {
            Armar();
        }

        _barraSesion.Visibility = Visibility.Visible;
    }

    /// <summary>Arma los botones de la barra: primero los inocuos y, tras un separador, los que cortan la sesión o escriben en el servidor.</summary>
    private void Armar()
    {
        Agregar(IconosDeLaInterfaz.CopiarTodo, "Copiar toda la sesión al portapapeles", CopiarTodo);
        Agregar(IconosDeLaInterfaz.GuardarComo, "Guardar toda la sesión en un archivo", GuardarEnArchivo);
        Agregar(IconosDeLaInterfaz.BorrarHistorial, "Borrar el historial de desplazamiento", BorrarHistorial);
        Agregar(
            IconosDeLaInterfaz.Restablecer,
            "Restablecer el terminal, como el comando reset — no toca la conexión",
            RestablecerTerminal);

        Agregar(
            IconosDeLaInterfaz.Paleta,
            "Comandos guardados (Ctrl+Shift+P)",
            AbrirPaleta);

        AgregarHerramientasExternas();
        AgregarSeparador();

        Agregar(IconosDeLaInterfaz.Reconectar, "Reconectar: cierra la conexión y la vuelve a abrir",
            Reconectar);

        Agregar(IconosDeLaInterfaz.Elevar, "Elevar a root con sudo -i", ElevarShell);

        Agregar(
            IconosDeLaInterfaz.ContrasenaDeSudo,
            "Volver a pedir la contraseña de sudo para los paneles del servidor",
            ReabrirElPedidoDeSudo);
    }

    /// <summary>Agrega a la barra una línea vertical fina que separa dos grupos de botones.</summary>
    private void AgregarSeparador()
    {
        var separador = new Border
        {
            Width = 1,
            Height = 14,
            Margin = new Thickness(4, 0, 5, 0),
            VerticalAlignment = VerticalAlignment.Center,
        };

        separador.SetResourceReference(Border.BackgroundProperty, "BordeConsola");
        _accionesSesion.Children.Add(separador);
    }

    /// <summary>Un botón por herramienta externa instalada.</summary>
    private void AgregarHerramientasExternas()
    {
        foreach (var herramienta in _root.Herramientas.Instaladas)
        {
            var nombre = Services.LanzadorExterno.Nombre(herramienta);
            var cual = herramienta;

            var icono = herramienta == Infrastructure.HerramientaExterna.Putty
                ? IconosDeLaInterfaz.TerminalExterna
                : IconosDeLaInterfaz.ArchivosExterno;

            Agregar(icono, $"Abrir este servidor en {nombre}", () => _ = AbrirEnAsync(cual));
        }
    }

    /// <summary>Lanza la herramienta con el host, el puerto, el usuario y la clave de esta sesión, nunca con la contraseña, y avisa hasta que muestra su ventana.</summary>
    /// <param name="herramienta">La herramienta.</param>
    /// <returns>Termina cuando la herramienta mostró su ventana o no se pudo lanzar.</returns>
    private async Task AbrirEnAsync(Infrastructure.HerramientaExterna herramienta)
    {
        if (_peticionSsh is not { } peticion
            || _root.Herramientas.Ruta(herramienta) is not { } ejecutable)
        {
            return;
        }

        var destino = new Infrastructure.DestinoRemoto(
            peticion.Host, peticion.Port, peticion.UserName, peticion.PrivateKeyPath);

        Informar(Services.LanzadorExterno.Abriendo(herramienta));

        var error = await Services.LanzadorExterno.AbrirAsync(herramienta, ejecutable, destino)
            .ConfigureAwait(true);

        Informar(error ?? $"{Services.LanzadorExterno.Nombre(herramienta)} abierto");
    }

    /// <summary>Abre la paleta de comandos sobre esta sesión.</summary>
    private void AbrirPaleta()
    {
        if (Window.GetWindow(this) is not { } ventana)
        {
            return;
        }

        var paleta = new PaletaDeComandosWindow(
            _root,
            _registro.Connection.Name,
            ConnectionId,
            MandarComando)
        {
            Owner = ventana,
        };

        paleta.ShowDialog();
    }

    private void MandarComando(string texto, bool ejecutar)
    {
        if (_ssh is null || State != Domain.Sessions.SessionState.Connected)
        {
            Informar("La sesión no está conectada");
            return;
        }

        var limpio = texto.Replace("\r\n", "\r").Replace('\n', '\r');
        var salida = ejecutar ? limpio + "\r" : limpio;

        _ssh.Send(Encoding.UTF8.GetBytes(salida));

        Informar(ejecutar ? "Comando enviado" : "Comando escrito en el prompt");
    }

    /// <summary>Manda un texto al prompt de la sesión y, cuando la ventana que lo pidió termina de cerrarse, deja el foco en el terminal para que se revise y se ejecute.</summary>
    /// <param name="texto">Lo que se escribe.</param>
    /// <param name="ejecutar">Si además se aprieta Enter.</param>
    private void EscribirEnElPrompt(string texto, bool ejecutar)
    {
        MandarComando(texto, ejecutar);

        Dispatcher.BeginInvoke(
            System.Windows.Threading.DispatcherPriority.ApplicationIdle,
            new Action(() => _terminal?.Focus()));
    }

    /// <summary>Suma a la barra un botón de icono con su ayuda, que también es su nombre accesible.</summary>
    /// <param name="icono">La clave del icono en <see cref="IconosDeLaInterfaz"/>.</param>
    /// <param name="ayuda">El texto de ayuda del botón.</param>
    /// <param name="accion">Lo que hace al tocarlo.</param>
    private void Agregar(string icono, string ayuda, Action accion)
    {
        var boton = new Button
        {
            Style = (Style)FindResource("AccionDeSesion"),
            Width = 30,
            Padding = new Thickness(0),
            ToolTip = ayuda,
            Content = new IconoVectorial
            {
                Clave = icono,
                Tamano = 15,
                Pincel = new SolidColorBrush(Color.FromRgb(0xD4, 0xD4, 0xD8)),
            },
        };

        System.Windows.Automation.AutomationProperties.SetName(boton, ayuda);
        ToolTipService.SetInitialShowDelay(boton, Panels.PanelInventario.DemoraDeLaAyuda);

        boton.Click += (_, _) => accion();
        _accionesSesion.Children.Add(boton);
    }

    private void CopiarTodo()
    {
        if (_terminal is not { } terminal)
        {
            return;
        }

        var texto = terminal.TextoCompleto;

        try
        {
            Clipboard.SetText(texto);
            Informar($"Copiado: {Lineas(texto)} línea(s) de la sesión");
        }
        catch (System.Runtime.InteropServices.ExternalException)
        {
            Informar("No se pudo copiar: el portapapeles está ocupado");
        }
    }

    private void GuardarEnArchivo()
    {
        if (_terminal is not { } terminal)
        {
            return;
        }

        var dialogo = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Guardar la sesión",
            Filter = "Texto (*.txt)|*.txt|Todos los archivos (*.*)|*.*",
            DefaultExt = ".txt",
            AddExtension = true,
            FileName = $"{Sanear(_registro.Connection.Name)}-"
                       + $"{DateTimeOffset.Now:yyyyMMdd-HHmm}.txt",
        };

        if (dialogo.ShowDialog(Window.GetWindow(this)) != true)
        {
            return;
        }

        var texto = terminal.TextoCompleto;

        try
        {
            File.WriteAllText(dialogo.FileName, texto, new UTF8Encoding(false));

            Informar($"Guardado: {Lineas(texto)} línea(s) en {Path.GetFileName(dialogo.FileName)}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _root.Logger.TechnicalError("guardar la sesión en un archivo", ex);
            Informar("No se pudo guardar el archivo. El motivo quedó en el registro");
        }
    }

    private void BorrarHistorial()
    {
        if (_terminal is not { } terminal)
        {
            return;
        }

        var tenia = terminal.LineasDeHistorial;
        terminal.BorrarHistorial();

        Informar(tenia == 0
            ? "No había historial que borrar"
            : $"Historial borrado: {tenia} línea(s)");
    }

    private void RestablecerTerminal()
    {
        _terminal?.Restablecer();
        Informar("Terminal restablecido");
    }

    /// <summary>Pide confirmar sobre la ventana que contiene la vista y, si el usuario acepta, reconecta la sesión.</summary>
    public void Reconectar()
    {
        if (Window.GetWindow(this) is { } ventana)
        {
            Reconectar(ventana);
        }
    }

    /// <summary>Pide confirmar sobre la ventana dada y, si el usuario acepta, cierra la conexión de la sesión y la vuelve a abrir, sea SSH o RDP.</summary>
    /// <param name="dueno">Ventana dueña de la confirmación.</param>
    public void Reconectar(Window dueno)
    {
        var confirmado = Services.Dialogos.Confirmar(
            dueno,
            "¿Reconectar la sesión?",
            TextoDeReconexion(_registro.Connection.Protocol),
            "Reconectar");

        if (confirmado)
        {
            _ = ReconectarAsync();
        }
    }

    /// <summary>Arma el aviso de la confirmación de reconectar, sin hablar del terminal cuando la sesión es de escritorio remoto.</summary>
    /// <param name="protocolo">Protocolo de la sesión que se reconecta.</param>
    /// <returns>El texto de la confirmación.</returns>
    public static string TextoDeReconexion(Domain.Connections.Protocol protocolo) =>
        protocolo == Domain.Connections.Protocol.Rdp
            ? "Se cierra la conexión con el escritorio remoto y se abre de nuevo. "
              + "Lo que no tengas guardado en esa sesión puede perderse."
            : "Se cierra la conexión con el servidor y se abre de nuevo. Lo que esté corriendo en "
              + "esta sesión se corta, y el contenido del terminal se pierde.";

    /// <summary>Si el usuario confirma, escribe en la sesión el comando que eleva el shell a root.</summary>
    private void ElevarShell()
    {
        if (_ssh is null || State != Domain.Sessions.SessionState.Connected)
        {
            Informar("La sesión no está conectada");
            return;
        }

        if (!ConfirmarElevacion())
        {
            return;
        }

        if (_ssh is not { } ssh || State != Domain.Sessions.SessionState.Connected)
        {
            Informar("La sesión ya no está conectada");
            return;
        }

        ssh.Send(Encoding.UTF8.GetBytes(ComandoDeElevacion + "\r"));
        _root.Logger.PlatformActionPerformed(ConnectionId, ComandoDeElevacion);
        Informar($"Enviado «{ComandoDeElevacion}»");
    }

    /// <summary>Muestra el comando que se va a escribir en la sesión y pregunta si se envía.</summary>
    /// <returns><c>true</c> si el usuario confirmó; <c>false</c> si canceló o no hay ventana donde preguntar.</returns>
    private bool ConfirmarElevacion() =>
        Window.GetWindow(this) is { } ventana
        && Services.Dialogos.Confirmar(
            ventana,
            "¿Elevar a root?",
            $"Se escribe «{ComandoDeElevacion}» y Enter en la sesión, sea lo que sea que haya en "
            + "pantalla: un editor o un intérprete abierto lo recibiría como texto.",
            "Elevar");

    /// <summary>Habilita un pedido más de la contraseña de sudo, que si no se pide una sola vez por sesión.</summary>
    private void ReabrirElPedidoDeSudo()
    {
        ContrasenaDeSudoDeLaSesion().PermitirOtroIntento();

        Informar("Se va a volver a pedir la contraseña de sudo cuando un panel la necesite");
    }

    private void Informar(string mensaje)
    {
        _terminal?.Focus();
        Dispatcher.BeginInvoke(() => Informo?.Invoke(this, mensaje));
    }

    private static int Lineas(string texto) =>
        texto.Length == 0 ? 0 : texto.Count(c => c == '\n');

    /// <summary>Deja el nombre usable como nombre de archivo.</summary>
    private static string Sanear(string nombre)
    {
        var limpio = new string(
            [.. nombre.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '-' : c)]);

        return limpio.Trim().Length == 0 ? "sesion" : limpio.Trim();
    }
}
