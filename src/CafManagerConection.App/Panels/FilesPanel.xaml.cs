using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Runtime.Versioning;
using System.Windows;
using System.Windows.Controls;
using CafManagerConection.App.Services;
using CafManagerConection.App.Views;
using CafManagerConection.Ssh;

namespace CafManagerConection.App.Panels;

/// <summary>Explorador de archivos del servidor por SFTP, sobre la misma conexión SSH.</summary>
[SupportedOSPlatform("windows")]
public partial class FilesPanel : UserControl
{
    private readonly RemoteFileSession _sesion;
    private readonly Func<string> _nombreConexion;
    private readonly ObservableCollection<NodoRemoto> _raices = [];

    private NodoRemoto? _raiz;
    private NodoRemoto? _carpetaConFallo;
    private Task _cargaEnCurso = Task.CompletedTask;

    public FilesPanel(RemoteFileSession sesion, Func<string> nombreConexion)
    {
        _sesion = sesion;
        _nombreConexion = nombreConexion;

        InitializeComponent();

        _arbol.ItemsSource = _raices;

        DependencyPropertyDescriptor.FromProperty(TextBlock.TextProperty, typeof(TextBlock))
            .AddValueChanged(_resumen, (_, _) => _resumen.ToolTip = null);
    }

    /// <summary>Abre la conexión SFTP y muestra la carpeta de inicio; si falla, deja a la vista el motivo y el botón para reconectar.</summary>
    public async Task IniciarAsync()
    {
        var error = await _sesion.ConnectAsync().ConfigureAwait(true);

        if (error is not null)
        {
            _resumen.Text = error;
            _botonReconectar.Visibility = Visibility.Visible;
            return;
        }

        _botonReconectar.Visibility = Visibility.Collapsed;

        _raiz = Vigilado(new NodoRemoto(_sesion.HomeDirectory, _sesion.HomeDirectory, true));
        _raices.Clear();
        _raices.Add(_raiz);

        MostrarDestino();
        _raiz.Desplegar();
    }

    private NodoRemoto Vigilado(NodoRemoto nodo)
    {
        nodo.SolicitaCarga += AlSolicitarCarga;
        return nodo;
    }

    /// <summary>Empieza a leer la carpeta que pidió su contenido y guarda esa lectura para poder esperarla.</summary>
    /// <param name="sender">La carpeta que pidió la carga.</param>
    /// <param name="e">Datos del evento, que acá no se usan.</param>
    private void AlSolicitarCarga(object? sender, EventArgs e)
    {
        if (sender is NodoRemoto carpeta)
        {
            _cargaEnCurso = CargarSinFallarAsync(carpeta);
        }
    }

    /// <summary>Lee una carpeta y muestra en el resumen cualquier fallo en lugar de dejarlo escapar a la aplicación.</summary>
    /// <param name="carpeta">La carpeta a leer.</param>
    private async Task CargarSinFallarAsync(NodoRemoto carpeta)
    {
        try
        {
            await CargarAsync(carpeta).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            MostrarFalloDeListado(carpeta, ex);
        }
    }

    /// <summary>Lee una carpeta y la completa en el árbol; si el listado falla, muestra el motivo en el resumen.</summary>
    /// <param name="carpeta">La carpeta a leer.</param>
    private async Task CargarAsync(NodoRemoto carpeta)
    {
        RemoteListing listado;

        try
        {
            listado = await _sesion.ListAsync(carpeta.Ruta).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            MostrarFalloDeListado(carpeta, ex);
            return;
        }

        _carpetaConFallo = null;
        _botonReconectar.Visibility = Visibility.Collapsed;

        carpeta.Completar(listado.Entries.Select(entrada => Vigilado(new NodoRemoto(
            entrada.Name,
            entrada.FullPath,
            entrada.IsDirectory,
            entrada.IsDirectory ? string.Empty : Tamano(entrada.SizeBytes),
            entrada.ModifiedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm")))));

        var carpetas = listado.Entries.Count(entrada => entrada.IsDirectory);

        _resumen.Text = ResumenDeListado.Describir(
            carpeta.Ruta,
            carpetas,
            listado.Entries.Count - carpetas,
            listado.SymbolicLinksOmitted);
    }

    /// <summary>Muestra por qué no se pudo leer una carpeta y, si se perdió la conexión, ofrece reconectar.</summary>
    /// <param name="carpeta">La carpeta que se intentó leer.</param>
    /// <param name="ex">El fallo del listado.</param>
    private void MostrarFalloDeListado(NodoRemoto carpeta, Exception ex)
    {
        _carpetaConFallo = carpeta;
        carpeta.MarcarFallo();

        var motivo = RemoteFileSession.Traducir(ex, carpeta.Ruta);

        if (_sesion.IsConnected && motivo != RemoteFileSession.ConexionPerdida)
        {
            _resumen.Text = motivo;
            return;
        }

        _resumen.Text = ResumenDeListado.ConexionPerdida(carpeta.Ruta);
        _botonReconectar.Visibility = Visibility.Visible;
    }

    /// <summary>Abre una conexión SFTP nueva sobre el mismo panel y vuelve a leer la carpeta que había fallado.</summary>
    private async void AlReconectar(object sender, RoutedEventArgs e)
    {
        _botonReconectar.IsEnabled = false;
        _resumen.Text = "Reconectando…";

        try
        {
            if (_raiz is null)
            {
                await IniciarAsync().ConfigureAwait(true);
                return;
            }

            var error = await _sesion.ConnectAsync().ConfigureAwait(true);

            if (error is not null)
            {
                _resumen.Text = error;
                return;
            }

            _botonReconectar.Visibility = Visibility.Collapsed;
            var carpeta = _carpetaConFallo ?? CarpetaDeDestino;

            if (carpeta is not { Expandido: true })
            {
                _resumen.Text = string.Empty;
            }

            carpeta?.Recargar();
        }
        finally
        {
            _botonReconectar.IsEnabled = true;
        }
    }

    private NodoRemoto? Seleccionado =>
        _arbol.SelectedItem is NodoRemoto { EsMarcador: false } nodo ? nodo : null;

    private NodoRemoto? CarpetaDeDestino =>
        Seleccionado is { } nodo
            ? nodo.EsCarpeta ? nodo : nodo.Padre ?? _raiz
            : _raiz;

    private void AlCambiarSeleccion(object sender, RoutedPropertyChangedEventArgs<object> e) =>
        MostrarDestino();

    private void MostrarDestino() =>
        _destino.Text = CarpetaDeDestino is { } carpeta
            ? $"Destino de la subida: {carpeta.Ruta}"
            : string.Empty;

    private void AlSubir(object sender, RoutedEventArgs e)
    {
        if (_botonSubir.ContextMenu is { } menu)
        {
            menu.PlacementTarget = _botonSubir;
            menu.IsOpen = true;
        }
    }

    private async void AlSubirArchivos(object sender, RoutedEventArgs e)
    {
        var dialogo = new Microsoft.Win32.OpenFileDialog
        {
            Title = $"Subir a {_nombreConexion()}",
            Multiselect = true,
        };

        if (dialogo.ShowDialog() == true)
        {
            await SubirAsync(dialogo.FileNames).ConfigureAwait(true);
        }
    }

    private async void AlSubirCarpeta(object sender, RoutedEventArgs e)
    {
        var dialogo = new Microsoft.Win32.OpenFolderDialog
        {
            Title = $"Subir un directorio a {_nombreConexion()}",
        };

        if (dialogo.ShowDialog() == true)
        {
            await SubirAsync([dialogo.FolderName]).ConfigureAwait(true);
        }
    }

    private void AlArrastrarEncima(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop)
            ? DragDropEffects.Copy
            : DragDropEffects.None;

        e.Handled = true;
    }

    private async void AlSoltarArchivos(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] rutas)
        {
            await SubirAsync(rutas).ConfigureAwait(true);
        }
    }

    /// <summary>La carpeta remota se confirma antes de transferir el primer byte.</summary>
    private async Task SubirAsync(IReadOnlyList<string> locales)
    {
        if (CarpetaDeDestino is not { } destino)
        {
            _resumen.Text = "No hay una carpeta del servidor abierta.";
            return;
        }

        var archivos = locales.Where(File.Exists).ToList();
        var carpetas = locales.Where(Directory.Exists).ToList();

        if (archivos.Count + carpetas.Count == 0)
        {
            _resumen.Text = "No hay nada que subir.";
            return;
        }

        if (!Dialogos.Confirmar(
                Window.GetWindow(this)!,
                "Subir al servidor",
                ResumenDeListado.ConfirmacionDeSubida(
                    destino.Ruta, _nombreConexion(), archivos.Count + carpetas.Count),
                "Subir"))
        {
            return;
        }

        _progreso.Visibility = Visibility.Visible;

        var fallos = new List<string>();
        var respuestas = NuevasRespuestasDeConflicto();

        var (enviados, cancelada) = await SubirArchivosAsync(archivos, destino.Ruta, fallos)
            .ConfigureAwait(true);

        var deCarpetas = cancelada
            ? 0
            : await SubirCarpetasAsync(carpetas, destino.Ruta, fallos, respuestas)
                .ConfigureAwait(true);

        enviados += deCarpetas;
        cancelada |= respuestas.Cancelado;

        _progreso.Visibility = Visibility.Collapsed;

        destino.Recargar();
        await _cargaEnCurso.ConfigureAwait(true);

        MostrarResumen(
            cancelada
                ? ResumenDeListado.SubidaCancelada(enviados, destino.Ruta)
                : ResumenDeListado.DeSubida(enviados, destino.Ruta, fallos),
            ResumenDeListado.DetalleDeFallos(fallos));
    }

    /// <summary>Muestra el resumen del panel con, si lo hay, un detalle en su ayuda emergente.</summary>
    /// <param name="texto">La frase que se ve en el panel.</param>
    /// <param name="detalle">El texto de la ayuda emergente; null si no hay detalle.</param>
    private void MostrarResumen(string texto, string? detalle = null)
    {
        _resumen.Text = texto;
        _resumen.ToolTip = detalle;
    }

    /// <summary>Arma las respuestas de una transferencia de carpetas, que preguntan en una ventana sobre este panel.</summary>
    private RespuestasDeConflicto NuevasRespuestasDeConflicto() =>
        new(nombre => ConflictWindow.Preguntar(Window.GetWindow(this)!, nombre));

    /// <summary>Adapta las respuestas para que las transferencias, que corren fuera del hilo de interfaz, pregunten en él.</summary>
    /// <param name="respuestas">Quien contesta y recuerda las elecciones.</param>
    /// <returns>La consulta que se le pasa a la transferencia de carpeta.</returns>
    private Func<string, Task<ConflictResolution?>> ConsultaDeConflictos(
        RespuestasDeConflicto respuestas) =>
        nombre => Dispatcher.InvokeAsync(() => respuestas.Resolver(nombre)).Task;

    /// <summary>Sube cada carpeta local con su contenido a la carpeta remota, preguntando por los archivos que ya existen.</summary>
    /// <param name="carpetas">Las rutas locales de las carpetas.</param>
    /// <param name="destino">La carpeta remota.</param>
    /// <param name="fallos">Recibe una línea «archivo: motivo» por cada archivo o carpeta que falló.</param>
    /// <param name="respuestas">Contesta los conflictos y avisa si el usuario canceló, lo que corta con las carpetas que faltan.</param>
    /// <returns>Cuántos archivos se subieron entre todas.</returns>
    private async Task<int> SubirCarpetasAsync(
        IReadOnlyList<string> carpetas,
        string destino,
        List<string> fallos,
        RespuestasDeConflicto respuestas)
    {
        var subidos = 0;

        foreach (var carpeta in carpetas)
        {
            _resumen.Text = "Subiendo un directorio…";

            var resultado = await _sesion
                .UploadDirectoryAsync(
                    carpeta, destino, Avance(), resolveConflict: ConsultaDeConflictos(respuestas))
                .ConfigureAwait(true);

            subidos += resultado.Transferred;
            fallos.AddRange(resultado.Failures ?? []);

            if (respuestas.Cancelado)
            {
                break;
            }

            if (resultado.Error is not null)
            {
                fallos.Add($"{NombreDeCarpeta(carpeta)}: {resultado.Error}");
            }
        }

        return subidos;
    }

    /// <summary>El último tramo de una ruta local, o la ruta entera si no tiene.</summary>
    /// <param name="ruta">La ruta de la carpeta.</param>
    private static string NombreDeCarpeta(string ruta) =>
        Path.GetFileName(Path.TrimEndingDirectorySeparator(ruta)) is { Length: > 0 } nombre
            ? nombre
            : ruta;

    /// <summary>Sube los archivos uno por uno, preguntando por los que ya existen y sin subir los que no se pudo consultar.</summary>
    /// <param name="archivos">Las rutas locales.</param>
    /// <param name="destino">La carpeta remota.</param>
    /// <param name="fallos">Recibe una línea «archivo: motivo» por cada archivo que no se subió por un error.</param>
    /// <returns>Cuántos archivos se subieron y si el usuario canceló en un conflicto, lo que corta la subida completa.</returns>
    private async Task<(int Enviados, bool Cancelada)> SubirArchivosAsync(
        IReadOnlyList<string> archivos, string destino, List<string> fallos)
    {
        ConflictResolution? paraTodos = null;
        var enviados = 0;

        foreach (var local in archivos)
        {
            var nombre = Path.GetFileName(local);
            var remoto = RutaRemota.Combinar(destino, nombre);

            var existencia = await _sesion.ExistsAsync(remoto).ConfigureAwait(true);

            if (existencia.NoSePudoSaber)
            {
                fallos.Add($"{nombre}: {existencia.Error}");
                _resumen.Text = fallos[^1];
                continue;
            }

            if (existencia.Existe == true)
            {
                if (paraTodos is null)
                {
                    if (ConflictWindow.Preguntar(Window.GetWindow(this)!, nombre) is not { } respuesta)
                    {
                        return (enviados, true);
                    }

                    if (respuesta.ApplyToAll)
                    {
                        paraTodos = respuesta.Resolution;
                    }

                    if (respuesta.Resolution == ConflictResolution.Skip)
                    {
                        continue;
                    }

                    if (respuesta.Resolution == ConflictResolution.KeepBoth)
                    {
                        remoto = RutaRemota.Combinar(destino, SinPisar(nombre));
                    }
                }
                else
                {
                    if (paraTodos == ConflictResolution.Skip)
                    {
                        continue;
                    }

                    if (paraTodos == ConflictResolution.KeepBoth)
                    {
                        remoto = RutaRemota.Combinar(destino, SinPisar(nombre));
                    }
                }
            }

            _resumen.Text = $"Subiendo {nombre}…";

            var resultado = await _sesion
                .UploadAsync(local, remoto, Avance()).ConfigureAwait(true);

            if (resultado.Success)
            {
                enviados++;
            }
            else
            {
                fallos.Add($"{nombre}: {resultado.Error}");
                _resumen.Text = fallos[^1];
            }
        }

        return (enviados, false);
    }

    private async void AlBajar(object sender, RoutedEventArgs e)
    {
        if (Seleccionado is not { } nodo)
        {
            _resumen.Text = "Elegí un archivo o una carpeta del árbol para bajar.";
            return;
        }

        if (nodo.EsCarpeta)
        {
            await BajarCarpetaAsync(nodo).ConfigureAwait(true);
            return;
        }

        var dialogo = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Guardar como",
            FileName = nodo.Nombre,
        };

        if (dialogo.ShowDialog() != true)
        {
            return;
        }

        _progreso.Visibility = Visibility.Visible;
        _resumen.Text = $"Bajando {nodo.Nombre}…";

        var resultado = await _sesion
            .DownloadAsync(nodo.Ruta, dialogo.FileName, Avance()).ConfigureAwait(true);

        _progreso.Visibility = Visibility.Collapsed;

        _resumen.Text = resultado.Success
            ? $"{nodo.Nombre} guardado en {dialogo.FileName}"
            : $"{nodo.Nombre}: {resultado.Error}";
    }

    /// <summary>Baja una carpeta del servidor a la que elija el usuario e informa cuántos archivos guardó y cuántas entradas omitió.</summary>
    /// <param name="carpeta">La carpeta remota.</param>
    private async Task BajarCarpetaAsync(NodoRemoto carpeta)
    {
        var dialogo = new Microsoft.Win32.OpenFolderDialog
        {
            Title = $"Guardar «{carpeta.Nombre}» en",
        };

        if (dialogo.ShowDialog() != true)
        {
            return;
        }

        _progreso.Visibility = Visibility.Visible;
        _resumen.Text = $"Bajando {carpeta.Nombre}…";

        var respuestas = NuevasRespuestasDeConflicto();

        var resultado = await _sesion
            .DownloadDirectoryAsync(
                carpeta.Ruta,
                dialogo.FolderName,
                Avance(),
                resolveConflict: ConsultaDeConflictos(respuestas))
            .ConfigureAwait(true);

        _progreso.Visibility = Visibility.Collapsed;

        var fallos = resultado.Failures ?? [];

        if (respuestas.Cancelado)
        {
            MostrarResumen(
                ResumenDeListado.BajadaCancelada(resultado.Transferred, dialogo.FolderName),
                ResumenDeListado.DetalleDeFallos(fallos));
            return;
        }

        MostrarResumen(
            resultado.Error is not null
                ? $"{carpeta.Nombre}: {resultado.Error}"
                : ResumenDeListado.DeBajada(
                    resultado.Transferred, dialogo.FolderName, resultado.Omitted, fallos),
            ResumenDeListado.DetalleDeFallos(fallos));
    }

    private void AlActualizar(object sender, RoutedEventArgs e) => CarpetaDeDestino?.Recargar();

    /// <summary>Pide un nombre y, mientras no sirva para una entrada del servidor, muestra el motivo y lo vuelve a pedir con lo escrito.</summary>
    /// <param name="titulo">Título del cuadro.</param>
    /// <param name="etiqueta">Rótulo del campo.</param>
    /// <param name="valorInicial">Texto con el que abre el campo.</param>
    /// <returns>El nombre válido, o null si el usuario canceló.</returns>
    private string? PedirNombreValido(string titulo, string etiqueta, string valorInicial = "")
    {
        var ventana = Window.GetWindow(this)!;
        var propuesto = valorInicial;

        while (true)
        {
            var escrito = TextPromptWindow.Pedir(ventana, titulo, etiqueta, propuesto);

            if (escrito is null)
            {
                return null;
            }

            if (NombreDeEntradaRemota.MotivoDeRechazo(escrito) is not { } motivo)
            {
                return escrito;
            }

            Dialogos.Advertir(ventana, titulo, motivo);
            propuesto = escrito;
        }
    }

    private async void AlCrearCarpeta(object sender, RoutedEventArgs e)
    {
        if (CarpetaDeDestino is not { } destino)
        {
            return;
        }

        var nombre = PedirNombreValido("Nueva carpeta", "Nombre de la carpeta");

        if (nombre is null)
        {
            return;
        }

        var error = await _sesion
            .CreateDirectoryAsync(RutaRemota.Combinar(destino.Ruta, nombre)).ConfigureAwait(true);

        if (error is not null)
        {
            _resumen.Text = error;
            return;
        }

        destino.Recargar();
    }

    private async void AlRenombrar(object sender, RoutedEventArgs e)
    {
        if (Seleccionado is not { } nodo || nodo.Padre is not { } padre)
        {
            return;
        }

        var nombre = PedirNombreValido("Renombrar", "Nuevo nombre", nodo.Nombre);

        if (nombre is null || nombre == nodo.Nombre)
        {
            return;
        }

        var error = await _sesion
            .RenameAsync(nodo.Ruta, RutaRemota.Combinar(padre.Ruta, nombre)).ConfigureAwait(true);

        if (error is not null)
        {
            _resumen.Text = error;
            return;
        }

        padre.Recargar();
    }

    private async void AlEliminar(object sender, RoutedEventArgs e)
    {
        if (Seleccionado is not { } nodo || nodo.Padre is not { } padre)
        {
            return;
        }

        var detalle = nodo.EsCarpeta
            ? $"Se va a eliminar la carpeta «{nodo.Nombre}» del servidor, con su contenido."
            : $"Se va a eliminar «{nodo.Nombre}» del servidor.";

        if (!Dialogos.Confirmar(
                Window.GetWindow(this)!, "Eliminar del servidor", detalle, "Eliminar",
                destructivo: true))
        {
            return;
        }

        var error = await _sesion.DeleteAsync(nodo.Ruta, nodo.EsCarpeta).ConfigureAwait(true);

        if (error is not null)
        {
            _resumen.Text = error;
            return;
        }

        padre.Recargar();
    }

    private Progress<TransferProgress> Avance() =>
        new(avance => _progreso.Value = avance.Percent);

    /// <summary>Agrega un sufijo al nombre para no pisar lo que ya está.</summary>
    private static string SinPisar(string nombre) => NombreSinPisar.Para(nombre, DateTimeOffset.Now);

    private static string Tamano(long bytes)
    {
        string[] unidades = ["B", "KiB", "MiB", "GiB", "TiB"];
        double valor = bytes;
        var i = 0;

        while (valor >= 1024 && i < unidades.Length - 1)
        {
            valor /= 1024;
            i++;
        }

        return i == 0 ? $"{bytes} B" : $"{valor:0.#} {unidades[i]}";
    }
}
