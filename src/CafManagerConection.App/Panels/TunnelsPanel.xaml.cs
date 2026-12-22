using System.Runtime.Versioning;
using System.Windows;
using System.Windows.Controls;
using CafManagerConection.App.Bootstrap;
using CafManagerConection.App.Services;
using CafManagerConection.App.Views;
using CafManagerConection.Domain.Connections;
using CafManagerConection.Ssh;
using CafManagerConection.App.Themes;

namespace CafManagerConection.App.Panels;

/// <summary>Túneles definidos para la conexión, con su estado.</summary>
[SupportedOSPlatform("windows")]
public partial class TunnelsPanel : UserControl
{
    public sealed record Fila(
        string Nombre,
        string Local,
        string Remoto,
        string Estado,
        SshTunnel Tunel,
        string Identidad,
        bool IdentidadConocida);

    private readonly TunnelHost _host;
    private readonly CompositionRoot _root;
    private readonly Guid _conexionId;

    public TunnelsPanel(TunnelHost host, CompositionRoot root, Guid conexionId)
    {
        _host = host;
        _root = root;
        _conexionId = conexionId;

        InitializeComponent();

        _host.StatusChanged += (_, _) => Dispatcher.BeginInvoke(() => _ = RefrescarAsync());
    }

    /// <summary>Vuelve a leer los túneles de la conexión y su estado, conservando elegida la fila que ya lo estaba.</summary>
    public async Task RefrescarAsync()
    {
        var definidos = await _root.Tunnels
            .GetForConnectionAsync(_conexionId)
            .ConfigureAwait(true);

        var elegido = (_lista.SelectedItem as Fila)?.Tunel.Id;

        var filas = definidos
            .OrderBy(t => t.Name, StringComparer.OrdinalIgnoreCase)
            .Select(t =>
            {
                var estado = _host.StatusOf(t);

                return new Fila(
                    t.Name,
                    t.LocalPort.ToString(),
                    $"{t.RemoteHost}:{t.RemotePort}",
                    estado.FailureMessage
                        ?? (estado.IsActive ? "activo" : "detenido"),
                    t,
                    // Definido y apagado no es una falla: va tenue, no en rojo.
                    estado.IsActive ? IconosDeLaInterfaz.TunelActivo : IconosDeLaInterfaz.TunelCaido,
                    estado.IsActive);
            })
            .ToList();

        _lista.ItemsSource = filas;
        _lista.SelectedItem = filas.FirstOrDefault(f => f.Tunel.Id == elegido);

        ActualizarAcciones();

        var activos = definidos.Count(t => _host.IsActive(t.Id));

        _resumen.Text = definidos.Count == 0
            ? "No hay túneles definidos. Agregá uno con «Editar…»."
            : $"{activos} de {definidos.Count} túnel(es) activo(s)";
    }

    /// <summary>Recalcula qué acciones admite el túnel elegido cuando cambia la selección.</summary>
    /// <param name="sender">La lista de túneles.</param>
    /// <param name="e">Datos del cambio, que acá no se usan.</param>
    private void AlElegir(object sender, SelectionChangedEventArgs e) => ActualizarAcciones();

    /// <summary>Habilita Levantar sólo con un túnel detenido elegido, Bajar sólo con uno activo y Quitar con cualquiera.</summary>
    private void ActualizarAcciones()
    {
        var fila = _lista.SelectedItem as Fila;
        var acciones = AccionesPara(fila is not null, fila is not null && _host.IsActive(fila.Tunel.Id));

        _levantar.IsEnabled = acciones.Levantar;
        _bajar.IsEnabled = acciones.Bajar;
        _quitar.IsEnabled = acciones.Quitar;
    }

    /// <summary>Decide qué acciones admite la fila elegida: Levantar sólo si está detenida, Bajar sólo si está activa y Quitar si hay una elegida.</summary>
    /// <param name="hayElegido">Si hay una fila elegida.</param>
    /// <param name="activo">Si el túnel de esa fila tiene el reenvío en marcha.</param>
    /// <returns>Qué botones quedan habilitados.</returns>
    public static (bool Levantar, bool Bajar, bool Quitar) AccionesPara(bool hayElegido, bool activo) =>
        (hayElegido && !activo, hayElegido && activo, hayElegido);

    private async void AlLevantar(object sender, RoutedEventArgs e)
    {
        try
        {
            if (_lista.SelectedItem is not Fila fila)
            {
                _resumen.Text = "Elegí un túnel de la lista.";
                return;
            }

            var error = await _host.StartAsync(fila.Tunel).ConfigureAwait(true);

            await RefrescarAsync().ConfigureAwait(true);

            if (error is not null)
            {
                _resumen.Text = error;
            }
        }
        catch (Exception ex)
        {
            Fallar("levantar el túnel", "No se pudo levantar el túnel.", ex);
        }
    }

    private async void AlBajar(object sender, RoutedEventArgs e)
    {
        try
        {
            if (_lista.SelectedItem is not Fila fila)
            {
                _resumen.Text = "Elegí un túnel de la lista.";
                return;
            }

            _host.Stop(fila.Tunel);
            await RefrescarAsync().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            Fallar("bajar el túnel", "No se pudo bajar el túnel.", ex);
        }
    }

    /// <summary>Abre el editor de túneles de la conexión, con el anfitrión de esta sesión para poder bajar lo que se quite.</summary>
    /// <param name="sender">El botón de editar.</param>
    /// <param name="e">Datos del clic, que acá no se usan.</param>
    private async void AlEditar(object sender, RoutedEventArgs e)
    {
        try
        {
            if (Window.GetWindow(this) is not { } ventana)
            {
                return;
            }

            new TunnelEditorWindow(_root, _conexionId, anfitriones: [_host]) { Owner = ventana }
                .ShowDialog();

            await RefrescarAsync().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            Fallar("abrir el editor de túneles", "No se pudo abrir el editor de túneles.", ex);
        }
    }

    /// <summary>Quita el túnel elegido tras confirmarlo, bajando su reenvío si está activo.</summary>
    /// <param name="sender">El botón de quitar.</param>
    /// <param name="e">Datos del clic, que acá no se usan.</param>
    private async void AlQuitar(object sender, RoutedEventArgs e)
    {
        try
        {
            if (_lista.SelectedItem is not Fila fila
                || Window.GetWindow(this) is not { } ventana)
            {
                return;
            }

            var quitado = await ReenvioDelTunel.QuitarAsync(
                    ventana, fila.Tunel, [_host], id => _root.Tunnels.DeleteAsync(id))
                .ConfigureAwait(true);

            if (quitado)
            {
                await RefrescarAsync().ConfigureAwait(true);
            }
        }
        catch (Exception ex)
        {
            Fallar("borrar el túnel", "No se pudo borrar el túnel.", ex);
        }
    }

    private void Fallar(string accion, string mensaje, Exception ex)
    {
        _root.Logger.TechnicalError(accion, ex);
        _resumen.Text = mensaje;
    }
}
