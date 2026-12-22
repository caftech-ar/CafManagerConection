using System.Diagnostics;
using System.IO;
using System.Runtime.Versioning;
using System.Windows.Controls;
using System.Windows;
using CafManagerConection.App.Bootstrap;
using CafManagerConection.App.Services;
using CafManagerConection.Domain.Credentials;
using CafManagerConection.Domain.Settings;
using CafManagerConection.Infrastructure.Database;

namespace CafManagerConection.App.Views;

/// <summary>Preferencias, en pestañas: dónde vive todo, apariencia, etiquetas, importación, copias y ajustes avanzados.</summary>
[SupportedOSPlatform("windows")]
public partial class PreferenciasWindow : Window
{
    /// <summary>Una copia en la lista, con los textos ya armados y el instante y los bytes crudos por los que se ordenan las columnas de fecha y de tamaño.</summary>
    public sealed record Fila(string Cuando, string Tamano, string Archivo, DateTimeOffset Momento, long Bytes);

    /// <summary>Una credencial guardada. Nunca lleva el secreto: no hay campo donde ponerlo.</summary>
    public sealed record FilaCredencial(string Tipo, string Dueno, string Donde);

    private readonly CompositionRoot _root;
    private readonly ServicioDeCopias _servicio;
    private readonly Services.ActualizacionesService _actualizaciones;

    private AjustesDeCopia _ajustes = AjustesDeCopia.Default;
    private AjustesDeBitacora _bitacora = AjustesDeBitacora.Default;
    private AjustesDeFranja _franja = AjustesDeFranja.Default;
    private Infrastructure.Database.AjustesDeActualizacion _ajustesDeActualizacion = new();

    /// <summary>El usuario buscó actualizaciones a mano y hay una nueva: la ventana principal tiene que volver a mostrar el aviso aunque se hubiera pospuesto.</summary>
    public bool VolverAAvisar { get; private set; }
    private AjustesDelArbol _ajustesDelArbol = new();
    private TerminalPreferences _terminalPrefs = TerminalPreferences.Default;
    private bool _cargando = true;

    public PreferenciasWindow(CompositionRoot root)
    {
        _root = root;
        _servicio = new ServicioDeCopias(root.Paths, root.Logger);
        _actualizaciones = new Services.ActualizacionesService(root.Settings, root.Logger);

        InitializeComponent();

        _rutaBase.Text = root.Paths.DatabasePath;
        _rutaLogs.Text = root.Paths.LogsDirectory;

        _panelEtiquetas.Inicializar(root);
        _panelImportacion.Inicializar(root);

        Loaded += async (_, _) => await CargarAsync().ConfigureAwait(true);
    }

    private async Task CargarAsync()
    {
        _cargando = true;

        _ajustes = await _root.AppSettings.GetBackupSettingsAsync().ConfigureAwait(true);

        _copiasActivas.IsChecked = _ajustes.Activas;
        _franja = await _root.AppSettings.GetMetricsBarSettingsAsync().ConfigureAwait(true);
        _franjaActiva.IsChecked = _franja.Activa;
        _segundosFranja.Text = _franja.Segundos.ToString(
            System.Globalization.CultureInfo.CurrentCulture);

        _bitacora = await _root.AppSettings.GetSessionLogSettingsAsync().ConfigureAwait(true);
        _bitacoraActiva.IsChecked = _bitacora.Activa;
        _carpetaBitacora.Text = CarpetaDeBitacoras();
        _diasBitacora.Text = _bitacora.DiasQueSeGuardan.ToString(
            System.Globalization.CultureInfo.CurrentCulture);

        _cuantas.Text = _ajustes.CuantasGuardar.ToString(
            System.Globalization.CultureInfo.CurrentCulture);

        _carpeta.Text = _servicio.CarpetaDe(_ajustes);

        _ajustesDeActualizacion = await _actualizaciones.ObtenerAjustesAsync().ConfigureAwait(true);
        _origenActualizaciones.Text = AjustesDeActualizacion.Repositorio;
        RefrescarEstadoDelVault();

        var tema = await _root.AppSettings.GetThemeAsync().ConfigureAwait(true);
        MarcarTema(tema);

        MarcarModoDePestana(await _root.AppSettings.GetTabsModeAsync().ConfigureAwait(true));

        _ajustesDelArbol = await _root.AppSettings.GetTreeAppearanceAsync().ConfigureAwait(true);
        _mostrarHost.IsChecked = _ajustesDelArbol.MuestraHost;
        MostrarTamanoDelArbol();

        _terminalPrefs = await _root.AppSettings.GetTerminalPreferencesAsync().ConfigureAwait(true);
        CargarTipografias();
        _terminalTamano.Text = _terminalPrefs.FontSize.ToString(
            System.Globalization.CultureInfo.CurrentCulture);
        _terminalHistorial.Text = _terminalPrefs.ScrollbackLines.ToString(
            System.Globalization.CultureInfo.CurrentCulture);

        CargarAcercaDe();

        _cargando = false;
        Refrescar();

        await RefrescarCredencialesAsync().ConfigureAwait(true);
    }

    /// <summary>Lista dónde hay contraseña guardada, resuelto contra el árbol. Nunca trae ningún secreto.</summary>
    private async Task RefrescarCredencialesAsync()
    {
        try
        {
            var referencias = await _root.Credentials.EnumerateAsync().ConfigureAwait(true);

            var conexiones = (await _root.ConnectionService.GetTreeAsync().ConfigureAwait(true))
                .ToDictionary(c => c.Id, c => c.Name);

            var carpetas = (await _root.FolderService.GetAllAsync().ConfigureAwait(true))
                .ToDictionary(f => f.Id, f => f.Name);

            var filas = referencias
                .Select(r => Describir(r, conexiones, carpetas))
                .ToList();

            _credenciales.ItemsSource = filas;

            _resumenCreds.Text = filas.Count == 0
                ? "Todavía no guardaste ninguna."
                : $"{filas.Count} guardada(s).";
        }
        catch (Exception ex)
        {
            _root.Logger.TechnicalError("listar las credenciales guardadas", ex);
            _resumenCreds.Text = "No se pudieron listar las credenciales.";
        }
    }

    /// <summary>Pide con la confirmación destructiva de la aplicación, que deja Cancelar por defecto, si de verdad se quita la clave maestra.</summary>
    /// <returns>Si el usuario confirmó quitarla.</returns>
    private bool ConfirmaQuitarLaClaveMaestra() =>
        Dialogos.Confirmar(
            this,
            "Quitar la clave maestra",
            "Si quitás la clave maestra, tus contraseñas quedan guardadas en claro: cualquiera "
            + "que tenga el archivo de la base puede leerlas.\n\nSe descifran todas ahora mismo, "
            + "en una sola operación.",
            "Quitar la clave maestra",
            destructivo: true);

    // Una referencia siempre resuelve: sale de una fila que existe. La credencial huerfana dejo
    // de poder existir al mudarse el secreto a la fila que lo usa.
    private static FilaCredencial Describir(
        ReferenciaDeSecreto referencia,
        IReadOnlyDictionary<Guid, string> conexiones,
        IReadOnlyDictionary<Guid, string> carpetas)
    {
        var (tipo, nombre) = referencia.EsDeCarpeta
            ? ($"carpeta {referencia.Protocolo.ToString().ToLowerInvariant()}",
               carpetas.GetValueOrDefault(referencia.Id))
            : (referencia.Protocolo.ToString().ToUpperInvariant(),
               conexiones.GetValueOrDefault(referencia.Id));

        return new FilaCredencial(tipo, nombre ?? "—", referencia.ToString());
    }

    private void Refrescar()
    {
        var copias = _servicio.Listar(_ajustes);

        MostrarCopias(copias);

        _estado.Text = copias.Count switch
        {
            0 => "Todavía no hay ninguna copia.",
            1 => "1 copia guardada.",
            _ => $"{copias.Count} copias guardadas.",
        };
    }

    /// <summary>Muestra las copias en la grilla, con el instante y los bytes crudos para ordenar por fecha y por tamaño.</summary>
    /// <param name="copias">Las copias que hay en la carpeta.</param>
    private void MostrarCopias(IReadOnlyList<CopiaDeSeguridad> copias) =>
        _copias.ItemsSource = copias
            .Select(c => new Fila(
                c.Momento.ToLocalTime().ToString("dd/MM/yyyy HH:mm"),
                Tamano(c.Bytes),
                Path.GetFileName(c.Ruta),
                c.Momento,
                c.Bytes))
            .ToList();

    private static string Tamano(long bytes) => bytes switch
    {
        < 1024 => $"{bytes} B",
        < 1024 * 1024 => $"{bytes / 1024.0:0} KB",
        _ => $"{bytes / (1024.0 * 1024):0.0} MB",
    };

    private async void AlCambiarAjuste(object sender, RoutedEventArgs e)
    {
        if (_cargando)
        {
            return;
        }

        await GuardarAsync().ConfigureAwait(true);
    }

    private async Task GuardarAsync()
    {
        var cuantas = int.TryParse(_cuantas.Text, out var n)
            ? n
            : AjustesDeCopia.Default.CuantasGuardar;

        _ajustes = new AjustesDeCopia(
            _copiasActivas.IsChecked == true,
            _ajustes.Carpeta,
            cuantas).Normalizados();

        await _root.AppSettings.SaveBackupSettingsAsync(_ajustes).ConfigureAwait(true);
        Refrescar();
    }

    private void AlEscribirNumero(object sender, System.Windows.Input.TextCompositionEventArgs e) =>
        e.Handled = !e.Text.All(char.IsAsciiDigit);

    private async void AlCambiarFranja(object sender, RoutedEventArgs e)
    {
        if (_cargando)
        {
            return;
        }

        var segundos = int.TryParse(_segundosFranja.Text, out var n)
            ? n
            : AjustesDeFranja.Default.Segundos;

        _franja = new AjustesDeFranja(_franjaActiva.IsChecked == true, segundos).Normalizados();

        await _root.AppSettings.SaveMetricsBarSettingsAsync(_franja).ConfigureAwait(true);
    }

    private async void AlCambiarBitacora(object sender, RoutedEventArgs e)
    {
        if (_cargando)
        {
            return;
        }

        await GuardarBitacoraAsync().ConfigureAwait(true);
    }

    private async Task GuardarBitacoraAsync()
    {
        var dias = int.TryParse(_diasBitacora.Text, out var n)
            ? n
            : AjustesDeBitacora.Default.DiasQueSeGuardan;

        _bitacora = new AjustesDeBitacora(
            _bitacoraActiva.IsChecked == true,
            _bitacora.Carpeta,
            dias).Normalizados();

        await _root.AppSettings.SaveSessionLogSettingsAsync(_bitacora).ConfigureAwait(true);
    }

    private async void AlElegirCarpetaDeBitacora(object sender, RoutedEventArgs e)
    {
        var dialogo = new Microsoft.Win32.OpenFolderDialog
        {
            Title = "Dónde guardar las bitácoras de sesión",
            InitialDirectory = Directory.Exists(_carpetaBitacora.Text)
                ? _carpetaBitacora.Text
                : null,
        };

        if (dialogo.ShowDialog(this) != true)
        {
            return;
        }

        _bitacora = _bitacora with { Carpeta = dialogo.FolderName };
        _carpetaBitacora.Text = CarpetaDeBitacoras();

        await GuardarBitacoraAsync().ConfigureAwait(true);
    }

    private void AlAbrirCarpetaDeBitacora(object sender, RoutedEventArgs e) =>
        Mostrar(_carpetaBitacora.Text);

    /// <summary>La carpeta configurada, o la que se usa cuando no se eligió ninguna.</summary>
    private string CarpetaDeBitacoras() =>
        string.IsNullOrWhiteSpace(_bitacora.Carpeta)
            ? Path.Combine(_root.Paths.Root, "bitacoras")
            : _bitacora.Carpeta;

    private async void AlElegirCarpeta(object sender, RoutedEventArgs e)
    {
        var dialogo = new Microsoft.Win32.OpenFolderDialog
        {
            Title = "Dónde guardar las copias",
            InitialDirectory = Directory.Exists(_carpeta.Text) ? _carpeta.Text : null,
        };

        if (dialogo.ShowDialog(this) != true)
        {
            return;
        }

        _ajustes = _ajustes with { Carpeta = dialogo.FolderName };
        _carpeta.Text = _servicio.CarpetaDe(_ajustes);

        await GuardarAsync().ConfigureAwait(true);
    }

    private async void AlCopiarAhora(object sender, RoutedEventArgs e)
    {
        _estado.Text = "Copiando…";

        var r = await Task.Run(
            () => _servicio.CopiarAhora(_ajustes, DateTimeOffset.Now)).ConfigureAwait(true);

        Refrescar();

        _estado.Text = r.Hecha
            ? $"Copia hecha: {Path.GetFileName(r.Ruta)}"
            : r.Motivo ?? "No se pudo copiar.";
    }

    private async void AlExportar(object sender, RoutedEventArgs e)
    {
        var dialogo = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Exportar la base",
            Filter = "Base de CMC (*.db)|*.db|Todos los archivos (*.*)|*.*",
            DefaultExt = ".db",
            AddExtension = true,
            FileName = $"cmc-{DateTimeOffset.Now:yyyyMMdd-HHmm}.db",
        };

        if (dialogo.ShowDialog(this) != true)
        {
            return;
        }

        try
        {
            var destino = dialogo.FileName;

            await Task.Run(() => _servicio.Exportar(destino)).ConfigureAwait(true);

            _estado.Text = $"Exportada a {Path.GetFileName(destino)}";
        }
        catch (Exception ex)
        {
            _root.Logger.TechnicalError("exportar la base", ex);
            _estado.Text = "No se pudo exportar. El motivo quedó en el registro.";
        }
    }

    private void AlAbrirCarpetaBase(object sender, RoutedEventArgs e) =>
        Mostrar(_root.Paths.DatabasePath);

    private void AlAbrirCarpetaLogs(object sender, RoutedEventArgs e) =>
        Mostrar(_root.Paths.LogsDirectory);

    private void AlAbrirCarpetaCopias(object sender, RoutedEventArgs e) =>
        Mostrar(_carpeta.Text);

    private void Mostrar(string ruta)
    {
        try
        {
            if (File.Exists(ruta))
            {
                Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{ruta}\""));
                return;
            }

            if (!Directory.Exists(ruta))
            {
                _estado.Text = "Esa carpeta todavía no existe.";
                return;
            }

            Process.Start(new ProcessStartInfo(ruta) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException)
        {
            _estado.Text = "No se pudo abrir el Explorador.";
        }
    }

    /// <summary>Abre la ventana ya parada en Importar. La usa el primer arranque, cuando todavía no hay ninguna conexión.</summary>
    public void MostrarImportacion() => _pestanaImportar.IsSelected = true;

    private void AlCerrar(object sender, RoutedEventArgs e) => Close();

    /// <summary>Muestra en qué estado de protección está este vault, y qué botones tienen sentido.</summary>
    private void RefrescarEstadoDelVault()
    {
        var conClave = _root.Vault.PideClaveMaestra;

        _estadoDelVault.Text = conClave
            ? "Tenés clave maestra: las contraseñas están cifradas y el archivo no se abre sin "
              + "ella en ningún equipo."
            : "No tenés clave maestra: las contraseñas se guardan en claro, así que cualquiera "
              + "que tenga el archivo puede leerlas. Poné una si el archivo va a salir de acá.";

        _botonClaveMaestra.Content = conClave ? "Cambiar la clave maestra" : "Poner una clave maestra";
        _botonBloquear.IsEnabled = conClave && _root.Vault.EstaAbierto;
    }

    /// <summary>Abre la ventana de clave maestra para ponerla, cambiarla o quitarla.</summary>
    /// <param name="sender">El botón de la clave maestra.</param>
    /// <param name="e">Datos del clic, que acá no se usan.</param>
    private async void AlCambiarClaveMaestra(object sender, RoutedEventArgs e) =>
        await CambiarClaveMaestraAsync(rechazo: null).ConfigureAwait(true);

    /// <summary>Pide la clave maestra y la aplica; si la actual no es correcta, vuelve a pedirla diciéndolo en la ventana.</summary>
    /// <param name="rechazo">Por qué se vuelve a pedir, o null la primera vez.</param>
    private async Task CambiarClaveMaestraAsync(string? rechazo)
    {
        try
        {
            var conClave = _root.Vault.PideClaveMaestra;

            var ventana = new ClaveMaestraWindow(
                conClave ? ModoDeClaveMaestra.Cambiar : ModoDeClaveMaestra.Crear, rechazo)
            {
                Owner = this,
            };

            var acepto = ventana.ShowDialog() == true;

            // Con clave puesta, cerrar con «Quitar la clave maestra» es una decisión y no un
            // cancelar: sin esta rama, la advertencia no tiene ningún camino en la interfaz.
            if (!acepto && !(conClave && ventana.SinClaveMaestra))
            {
                return;
            }

            if (!acepto && !ConfirmaQuitarLaClaveMaestra())
            {
                Array.Clear(ventana.ClaveActual ?? []);
                return;
            }

            var actual = ventana.ClaveActual ?? [];
            var nueva = acepto ? ventana.Clave ?? [] : [];
            var incorrecta = false;

            try
            {
                var hecho = await _root.Vault.DefinirClaveMaestraAsync(actual, nueva)
                    .ConfigureAwait(true);

                incorrecta = !hecho;

                _estado.Text = hecho
                    ? nueva.Length == 0
                        ? "Se quitó la clave maestra. Las contraseñas quedaron en claro."
                        : "Clave maestra actualizada. Se recifraron todas las contraseñas."
                    : "La clave maestra actual no es correcta.";
            }
            finally
            {
                Array.Clear(actual);
                Array.Clear(nueva);
            }

            RefrescarEstadoDelVault();

            if (incorrecta)
            {
                await CambiarClaveMaestraAsync(
                    ClaveMaestraWindow.MotivoDeClaveIncorrecta(ModoDeClaveMaestra.Cambiar))
                    .ConfigureAwait(true);
            }
        }
        catch (Exception ex)
        {
            _root.Logger.TechnicalError("cambiar la clave maestra", ex);
            _estado.Text = ex.Message;
        }
    }

    private void AlBloquearVault(object sender, RoutedEventArgs e)
    {
        _root.Vault.Bloquear();

        _estado.Text = "Vault bloqueado. La próxima contraseña que haga falta va a pedir la clave maestra.";
        RefrescarEstadoDelVault();
    }

    private async void AlBuscarActualizaciones(object sender, RoutedEventArgs e)
    {
        _estadoActualizaciones.Text = "Buscando…";

        var resultado = await _actualizaciones.ComprobarAsync().ConfigureAwait(true);

        _ajustesDeActualizacion = await _actualizaciones.ObtenerAjustesAsync().ConfigureAwait(true);

        if (resultado is { HayVersionNueva: true, VersionDisponible: not null })
        {
            await _actualizaciones.OlvidarPosposicionAsync(_ajustesDeActualizacion)
                .ConfigureAwait(true);

            _ajustesDeActualizacion = await _actualizaciones.ObtenerAjustesAsync()
                .ConfigureAwait(true);

            VolverAAvisar = true;
        }

        _estadoActualizaciones.Text = resultado switch
        {
            { Consultada: false } => resultado.Motivo ?? "No se pudo consultar.",
            { Release: null } => resultado.Motivo ?? "No se pudo consultar GitHub.",
            { HayVersionNueva: true, VersionDisponible: { } version } =>
                $"Hay una versión nueva: {version}. El aviso vuelve a aparecer al cerrar esta ventana.",
            _ => $"Ya estás en la última versión ({Services.ActualizacionesService.VersionActual()}).",
        };
    }

    private void MarcarTema(AppTheme tema)
    {
        _temaClaro.IsChecked = tema == AppTheme.Light;
        _temaOscuro.IsChecked = tema == AppTheme.Dark;
        _temaSistema.IsChecked = tema == AppTheme.System;
    }

    private async void AlCambiarTema(object sender, RoutedEventArgs e)
    {
        if (_cargando)
        {
            return;
        }

        var tema = _temaOscuro.IsChecked == true ? AppTheme.Dark
            : _temaSistema.IsChecked == true ? AppTheme.System
            : AppTheme.Light;

        Temas.Aplicar(tema);
        AjustarLogoDeAcercaDe();
        await _root.AppSettings.SetThemeAsync(tema).ConfigureAwait(true);
    }

    private async void AlElegirModoDePestana(object sender, SelectionChangedEventArgs e)
    {
        if (_cargando)
        {
            return;
        }

        await _root.AppSettings.SetTabsModeAsync(ModoElegido()).ConfigureAwait(true);
    }

    /// <summary>El modo que el usuario eligió, leído del <c>Tag</c> del elemento y no de su posición en la lista.</summary>
    private ModoDePestana ModoElegido() =>
        _modoPestana.SelectedItem is ComboBoxItem { Tag: string clave }
        && Enum.TryParse<ModoDePestana>(clave, out var modo)
            ? modo
            : ModoDePestana.LinealConDesplazamiento;

    private void MarcarModoDePestana(ModoDePestana modo)
    {
        _modoPestana.SelectedItem = _modoPestana.Items
            .OfType<ComboBoxItem>()
            .FirstOrDefault(i => Equals(i.Tag, modo.ToString()))
            ?? _modoPestana.Items[0];
    }

    private async void AlPersonalizarColores(object sender, RoutedEventArgs e)
    {
        var actuales = await _root.AppSettings.GetIconColorsAsync().ConfigureAwait(true);
        var ventana = new IconColorsWindow(_root, actuales) { Owner = Owner ?? this };

        if (ventana.ShowDialog() == true)
        {
            _estado.Text = "Color de los iconos actualizado";
        }
    }

    private void AlVerElCatalogoDeIconos(object sender, RoutedEventArgs e) =>
        new MuestraDeIconosWindow { Owner = this }.ShowDialog();

    private void MostrarTamanoDelArbol()
    {
        if (_tamanoArbol.Items.Count == 0)
        {
            foreach (var escalon in AjustesDelArbol.Escalones)
            {
                _tamanoArbol.Items.Add(escalon.Nombre);
            }
        }

        _tamanoArbol.SelectedIndex = _ajustesDelArbol.IndiceDeEscalon();
    }

    private async void AlElegirTamanoDelArbol(object sender, SelectionChangedEventArgs e)
    {
        if (_cargando || _tamanoArbol.SelectedIndex < 0)
        {
            return;
        }

        _ajustesDelArbol = _ajustesDelArbol.ConEscalon(_tamanoArbol.SelectedIndex);

        await GuardarAparienciaDelArbolAsync().ConfigureAwait(true);
    }

    private async void AlCambiarAparienciaDelArbol(object sender, RoutedEventArgs e)
    {
        if (_cargando)
        {
            return;
        }

        _ajustesDelArbol = _ajustesDelArbol with { MuestraHost = _mostrarHost.IsChecked == true };
        await GuardarAparienciaDelArbolAsync().ConfigureAwait(true);
    }

    /// <summary>Guarda la apariencia del árbol y la aplica en el acto en la ventana de atrás.</summary>
    private async Task GuardarAparienciaDelArbolAsync()
    {
        await _root.AppSettings.SaveTreeAppearanceAsync(_ajustesDelArbol).ConfigureAwait(true);

        if (Owner is MainWindow principal)
        {
            principal.AplicarAjustesDelArbol(_ajustesDelArbol);
        }
    }

    /// <summary>Guarda las preferencias del terminal y acota a su máximo el historial escrito.</summary>
    /// <param name="sender">La caja de texto o el control que cambió.</param>
    /// <param name="e">Los datos del cambio de texto.</param>
    private async void AlCambiarTerminal(object sender, TextChangedEventArgs e)
    {
        if (_cargando)
        {
            return;
        }

        var tamano = int.TryParse(_terminalTamano.Text, out var t) && t > 0
            ? t
            : _terminalPrefs.FontSize;

        var historial = _terminalPrefs.ScrollbackLines;

        if (System.Numerics.BigInteger.TryParse(_terminalHistorial.Text, out var pedido) && pedido > 0)
        {
            historial = (int)System.Numerics.BigInteger.Min(pedido, TerminalPreferences.MaximoDeHistorial);

            if (pedido > historial)
            {
                MostrarHistorialAcotado(historial);
            }
        }

        _terminalPrefs = _terminalPrefs with { FontSize = tamano, ScrollbackLines = historial };
        await _root.AppSettings.SaveTerminalPreferencesAsync(_terminalPrefs).ConfigureAwait(true);
    }

    /// <summary>Deja en la caja del historial el valor acotado, sin que el cambio de texto vuelva a guardarse.</summary>
    /// <param name="historial">Las líneas que quedaron.</param>
    private void MostrarHistorialAcotado(int historial)
    {
        var cargando = _cargando;

        _cargando = true;
        _terminalHistorial.Text = historial.ToString(System.Globalization.CultureInfo.CurrentCulture);
        _terminalHistorial.CaretIndex = _terminalHistorial.Text.Length;
        _cargando = cargando;
    }

    /// <summary>Las tipografías instaladas, con las que sirven para un terminal arriba.</summary>
    private IReadOnlyList<string> _tipografias = [];

    private void CargarTipografias()
    {
        _tipografias = TipografiasDisponibles.Ordenar(
            System.Windows.Media.Fonts.SystemFontFamilies.Select(f => f.Source),
            TipografiasDisponibles.PreferidasParaTerminal);

        MostrarTipografias();
    }

    private void AlBuscarFuente(object sender, TextChangedEventArgs e)
    {
        if (!_cargando)
        {
            MostrarTipografias();
        }
    }

    private void MostrarTipografias()
    {
        var visibles = TipografiasDisponibles.Buscar(_tipografias, _buscarFuente.Text);

        _fuentes.ItemsSource = visibles;
        _fuentes.SelectedItem = visibles.FirstOrDefault(
            f => string.Equals(f, _terminalPrefs.FontFamily, StringComparison.OrdinalIgnoreCase));

        MostrarLaElegida();
    }

    private void MostrarLaElegida()
    {
        var instalada = _tipografias.Any(
            f => string.Equals(f, _terminalPrefs.FontFamily, StringComparison.OrdinalIgnoreCase));

        // Decir que la guardada no esta instalada importa: si no, se ve una lista sin nada
        // marcado y parece que la preferencia se perdio.
        _fuenteElegida.Text = instalada
            ? $"Elegida: {_terminalPrefs.FontFamily}"
            : $"Elegida: {_terminalPrefs.FontFamily} — no está instalada en este equipo, "
              + "así que Windows va a usar un reemplazo.";
    }

    private async void AlElegirFuente(object sender, SelectionChangedEventArgs e)
    {
        if (_cargando || _fuentes.SelectedItem is not string elegida)
        {
            return;
        }

        _terminalPrefs = _terminalPrefs with { FontFamily = elegida };
        MostrarLaElegida();

        await _root.AppSettings.SaveTerminalPreferencesAsync(_terminalPrefs).ConfigureAwait(true);
    }

    private void CargarAcercaDe()
    {
        _acercaNombre.Text = "CafManagerConection";
        _acercaVersion.Text = $"Versión {VersionDeLaAplicacion.Corta}";

        AjustarLogoDeAcercaDe();
    }

    /// <summary>Elige cuál de las dos versiones del logo se muestra en Acerca de, según el tema vigente.</summary>
    private void AjustarLogoDeAcercaDe()
    {
        // El logo azul marino sobre fondo oscuro da 1,09 a 1 de contraste; el mínimo legible es 3 a 1.
        var oscuro = Temas.EsOscuro;

        _logoAcercaColor.Visibility = oscuro ? Visibility.Collapsed : Visibility.Visible;
        _logoAcercaClaro.Visibility = oscuro ? Visibility.Visible : Visibility.Collapsed;
    }

    private void AlAbrirRepositorio(object sender, RoutedEventArgs e) =>
        Abrir("https://github.com/caftech-ar/CafManagerConection");

    private void AlAbrirWeb(object sender, RoutedEventArgs e) => Abrir("https://caftech.com.ar");

    /// <summary>Muestra las novedades de esta versión, con el historial entero a un botón.</summary>
    /// <param name="sender">El botón.</param>
    /// <param name="e">El clic.</param>
    private void AlVerNovedades(object sender, RoutedEventArgs e) => NovedadesWindow.MostrarLaActual(this);

    private void AlCopiarVersion(object sender, RoutedEventArgs e)
    {
        var texto = $"CafManagerConection {VersionDeLaAplicacion.Corta}";

        try
        {
            System.Windows.Clipboard.SetText(texto);
        }
        catch (System.Runtime.InteropServices.ExternalException)
        {
            // El portapapeles lo puede tener tomado otro proceso; no vale tirar la ventana.
        }
    }

    private void Abrir(string url)
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = url,
                UseShellExecute = true,
            });
        }
        catch (Exception ex)
            when (ex is System.ComponentModel.Win32Exception or System.IO.IOException)
        {
            _root.Logger.TechnicalError($"abrir {url}", ex);
        }
    }
}
