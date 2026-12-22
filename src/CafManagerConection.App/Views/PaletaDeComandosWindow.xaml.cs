using System.ComponentModel;
using System.Runtime.Versioning;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using CafManagerConection.App.Bootstrap;
using CafManagerConection.Domain.Settings;

namespace CafManagerConection.App.Views;

/// <summary>Paleta de comandos guardados: elegir, editar y enviar.</summary>
[SupportedOSPlatform("windows")]
public partial class PaletaDeComandosWindow : Window
{
    private readonly CompositionRoot _root;
    private readonly Guid? _conexion;
    private readonly Action<string, bool>? _mandarALaSesion;

    private PaletaDeComandos _paleta = new();
    private ComandoGuardado? _elegido;
    private bool _cargando;
    private bool _cerrandoTrasEnviar;

    /// <summary>Arma la paleta, la deja lista para cargar los comandos guardados y engancha el teclado y el cierre.</summary>
    /// <param name="root">Raíz de composición, de la que sale la lista guardada.</param>
    /// <param name="nombreDelServidor">Nombre de la sesión a la que se envía, o <c>null</c> si no hay.</param>
    /// <param name="conexion">Conexión de la sesión, o <c>null</c> si la paleta se abrió sin sesión.</param>
    /// <param name="enviar">Qué hacer con un comando: su texto y si se ejecuta; <c>null</c> si no hay sesión.</param>
    public PaletaDeComandosWindow(
        CompositionRoot root,
        string? nombreDelServidor,
        Guid? conexion,
        Action<string, bool>? enviar)
    {
        _root = root;
        _conexion = conexion;
        _mandarALaSesion = enviar;

        InitializeComponent();

        _destino.Text = nombreDelServidor is { Length: > 0 }
            ? $"Sesión: {nombreDelServidor}"
            : "Sin sesión · sólo administrar la lista";

        _soloEsta.Visibility = conexion is null ? Visibility.Collapsed : Visibility.Visible;

        Loaded += async (_, _) => await CargarAsync().ConfigureAwait(true);
        PreviewKeyDown += AlPresionarTecla;
        Closing += AlCerrar;
    }

    /// <summary>Lee los comandos guardados, llena la lista y deja el foco en el filtro.</summary>
    private async Task CargarAsync()
    {
        _paleta = await _root.AppSettings.GetCommandPaletteAsync().ConfigureAwait(true);
        Refrescar();
        _filtro.Focus();
    }

    /// <summary>Recarga la lista según el filtro y vuelve a marcar el comando indicado si sigue a la vista, sin tocar el editor.</summary>
    /// <param name="seleccionar">Identidad del comando a marcar, o <c>null</c> para no marcar ninguno.</param>
    private void Refrescar(Guid? seleccionar = null)
    {
        _cargando = true;

        var visibles = _paleta.Visibles(_conexion, _filtro.Text);
        _lista.ItemsSource = visibles;

        _lista.SelectedItem = seleccionar is { } id
            ? visibles.FirstOrDefault(c => c.Id == id)
            : null;

        _cargando = false;

        MostrarListaVacia(visibles.Count);
        ActualizarBotones();
    }

    /// <summary>Muestra el texto tenue que explica por qué la lista no tiene filas, o lo esconde si las tiene.</summary>
    /// <param name="filas">Cuántas filas tiene la lista.</param>
    private void MostrarListaVacia(int filas)
    {
        _listaVacia.Text = string.IsNullOrWhiteSpace(_filtro.Text)
            ? "Todavía no hay comandos"
            : "Ningún comando coincide";

        _listaVacia.Visibility = filas == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Vacía el editor y deja la paleta sin comando elegido.</summary>
    private void Limpiar()
    {
        _cargando = true;

        _elegido = null;
        _nombre.Text = string.Empty;
        _comando.Text = string.Empty;
        _soloEsta.IsChecked = false;

        _cargando = false;
        ActualizarBotones();
    }

    private void ActualizarBotones()
    {
        var hayComando = !string.IsNullOrWhiteSpace(_comando.Text);
        var haySesion = _mandarALaSesion is not null;

        _enviar.IsEnabled = hayComando && haySesion;
        _escribir.IsEnabled = hayComando && haySesion;

        _guardar.IsEnabled = hayComando && !string.IsNullOrWhiteSpace(_nombre.Text);
        _borrar.IsEnabled = _elegido is not null;
    }

    /// <summary>Recarga la lista con lo que coincide con el filtro, sin tocar lo que hay en el editor.</summary>
    private void AlFiltrar(object sender, TextChangedEventArgs e)
    {
        if (!_cargando)
        {
            _aviso.Visibility = Visibility.Collapsed;
            Refrescar(_elegido?.Id);
        }
    }

    /// <summary>Carga en el editor la fila elegida, tras confirmar el descarte si había cambios sin guardar.</summary>
    private void AlElegir(object sender, SelectionChangedEventArgs e)
    {
        if (_cargando || _lista.SelectedItem is not ComandoGuardado elegido)
        {
            return;
        }

        if (!ConfirmarDescarte())
        {
            RestaurarEleccion();
            return;
        }

        Cargar(elegido);
    }

    /// <summary>Pone el comando en el editor y lo deja como el elegido.</summary>
    /// <param name="elegido">El comando guardado a editar.</param>
    private void Cargar(ComandoGuardado elegido)
    {
        _cargando = true;

        _aviso.Visibility = Visibility.Collapsed;
        _elegido = elegido;
        _nombre.Text = elegido.Nombre;
        _comando.Text = elegido.Comando;
        _soloEsta.IsChecked = !elegido.EsGlobal;

        _cargando = false;
        ActualizarBotones();
    }

    /// <summary>Vuelve a marcar en la lista el comando que está en el editor, o ninguno si no está a la vista.</summary>
    private void RestaurarEleccion()
    {
        _cargando = true;

        _lista.SelectedItem = _elegido is { } actual
            ? _lista.Items.OfType<ComandoGuardado>().FirstOrDefault(c => c.Id == actual.Id)
            : null;

        _cargando = false;
    }

    /// <summary>Dice si lo escrito en el editor difiere de lo guardado.</summary>
    private bool HayCambiosEnElEditor() =>
        PaletaDeComandos.HayCambiosSinGuardar(
            _elegido, _nombre.Text, _comando.Text, _soloEsta.IsChecked == true);

    /// <summary>Pregunta si se descartan los cambios del editor; sin cambios no pregunta y confirma.</summary>
    /// <returns><c>true</c> si se puede seguir; <c>false</c> si el usuario eligió seguir editando.</returns>
    private bool ConfirmarDescarte() =>
        !HayCambiosEnElEditor()
        || MessageWindow.Confirmar(
            this,
            "¿Descartar los cambios?",
            "Lo que escribiste en el editor todavía no se guardó. Si seguís, se pierde.",
            "Descartar",
            "Seguir editando",
            destructivo: true);

    /// <summary>Pide confirmar el descarte antes de cerrar con cambios sin guardar; no pregunta al cerrar tras enviar un comando.</summary>
    private void AlCerrar(object? sender, CancelEventArgs e)
    {
        if (!_cerrandoTrasEnviar && !ConfirmarDescarte())
        {
            e.Cancel = true;
        }
    }

    private void AlDobleClic(object sender, MouseButtonEventArgs e)
    {
        if (_lista.SelectedItem is ComandoGuardado)
        {
            AlEnviar(sender, new RoutedEventArgs());
        }
    }

    private void AlEditar(object sender, RoutedEventArgs e)
    {
        if (!_cargando)
        {
            ActualizarBotones();
        }
    }

    /// <summary>Deja el editor vacío para un comando nuevo, tras confirmar el descarte si había cambios sin guardar.</summary>
    private void AlNuevo(object sender, RoutedEventArgs e)
    {
        if (!ConfirmarDescarte())
        {
            return;
        }

        _lista.SelectedItem = null;
        Limpiar();
        _nombre.Focus();
    }

    /// <summary>Guarda lo del editor como comando nuevo o como cambio del elegido, y lo deja como lo guardado.</summary>
    private async void AlGuardar(object sender, RoutedEventArgs e)
    {
        var conexion = _soloEsta.IsChecked == true ? _conexion : null;

        if (_elegido is { } existente)
        {
            _paleta.Actualizar(existente with
            {
                Nombre = _nombre.Text,
                Comando = _comando.Text,
                Conexion = conexion,
            });

            _elegido = _paleta.Todos.FirstOrDefault(c => c.Id == existente.Id) ?? existente;
        }
        else if (_paleta.Agregar(_nombre.Text, _comando.Text, conexion) is { } nuevo)
        {
            _elegido = nuevo;
        }

        await _root.AppSettings.SaveCommandPaletteAsync(_paleta).ConfigureAwait(true);
        Refrescar(_elegido?.Id);
    }

    private async void AlBorrar(object sender, RoutedEventArgs e)
    {
        if (_elegido is not { } elegido)
        {
            return;
        }

        var confirmado = Services.Dialogos.Confirmar(
            this,
            "¿Borrar el comando?",
            $"Se borra «{elegido.Nombre}» de la lista. La sesión no se toca.",
            "Borrar",
            destructivo: true);

        if (!confirmado)
        {
            return;
        }

        _paleta.Quitar(elegido.Id);
        await _root.AppSettings.SaveCommandPaletteAsync(_paleta).ConfigureAwait(true);

        Limpiar();
        Refrescar();
    }

    private void AlEscribir(object sender, RoutedEventArgs e) => Mandar(ejecutar: false);

    private void AlEnviar(object sender, RoutedEventArgs e) => Mandar(ejecutar: true);

    /// <summary>Envía el texto del editor a la sesión y cierra la ventana; sin sesión o sin texto muestra el motivo y no cierra.</summary>
    /// <param name="ejecutar">Si se agrega el retorno de carro para ejecutarlo, o se deja escrito en el prompt.</param>
    private void Mandar(bool ejecutar)
    {
        if (_mandarALaSesion is null)
        {
            Avisar("No hay una sesión a la que enviar: esta ventana se abrió sólo para administrar la lista.");
            return;
        }

        var texto = _comando.Text;

        if (string.IsNullOrWhiteSpace(texto))
        {
            Avisar("El comando está vacío: no hay nada que enviar.");
            return;
        }

        _mandarALaSesion(texto, ejecutar);

        _cerrandoTrasEnviar = true;
        Close();
    }

    /// <summary>Muestra bajo el filtro el motivo por el que una tecla no hizo lo esperado.</summary>
    /// <param name="motivo">Texto que se muestra.</param>
    private void Avisar(string motivo)
    {
        _aviso.Text = motivo;
        _aviso.Visibility = Visibility.Visible;
    }

    /// <summary>Marca en la lista la fila indicada y la trae a la vista, sin mover el foco.</summary>
    /// <param name="indice">Posición de la fila; fuera de la lista no hace nada.</param>
    private void ElegirFila(int indice)
    {
        if (indice < 0 || indice >= _lista.Items.Count)
        {
            return;
        }

        _lista.SelectedIndex = indice;

        if (_lista.SelectedItem is { } fila)
        {
            _lista.ScrollIntoView(fila);
        }
    }

    /// <summary>Resuelve Enter: enviar lo elegido o, si no hay nada elegido, elegir el primer resultado.</summary>
    /// <param name="ejecutar">Si el comando se ejecuta o sólo se escribe en el prompt.</param>
    private void AlApretarEnter(bool ejecutar)
    {
        switch (PaletaDeComandos.AccionParaEnter(_lista.SelectedIndex, _lista.Items.Count))
        {
            case AccionDeEnter.Ejecutar:
                Mandar(ejecutar);
                break;

            case AccionDeEnter.ElegirPrimero:
                ElegirFila(0);
                break;
        }
    }

    /// <summary>Atiende Escape, Arriba, Abajo, Enter y Shift+Enter antes de que los tome el control con el foco.</summary>
    private void AlPresionarTecla(object sender, KeyEventArgs e)
    {
        var enFiltroOLista = _filtro.IsKeyboardFocusWithin || _lista.IsKeyboardFocusWithin;

        switch (e.Key)
        {
            case Key.Escape:
                Close();
                e.Handled = true;
                break;

            case Key.Down or Key.Up when _filtro.IsKeyboardFocusWithin:
                ElegirFila(PaletaDeComandos.IndiceTrasMover(
                    _lista.SelectedIndex, _lista.Items.Count, e.Key == Key.Down ? 1 : -1));

                e.Handled = true;
                break;

            case Key.Enter when enFiltroOLista:
                AlApretarEnter(ejecutar: !Keyboard.Modifiers.HasFlag(ModifierKeys.Shift));
                e.Handled = true;
                break;
        }
    }
}
