using System.Runtime.Versioning;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using CafManagerConection.App.Themes;

namespace CafManagerConection.App.Panels;

/// <summary>Base de los paneles de inventario: encabezado con botón de refresco, tabla y resumen.</summary>
[SupportedOSPlatform("windows")]
public partial class PanelInventario : UserControl
{
    protected PanelInventario(string titulo)
    {
        InitializeComponent();
        _titulo.Text = titulo;
    }

    public virtual Task RefrescarAsync() => Task.CompletedTask;

    /// <summary>Qué hacer si el usuario pide reintentar con privilegios; null si no hay por dónde.</summary>
    private Func<Task>? _reintentarConPrivilegios;

    /// <summary>Ofrece reintentar con privilegios lo que este panel no alcanza a ver.</summary>
    public void MostrarEscalada(
        Domain.Settings.ResultadoDeSondeo? sondeo, string queNoSeVe, Func<Task>? reintentar)
    {
        _reintentarConPrivilegios = reintentar;

        _escaladaTexto.Text = Monitoring.MensajeDeEscalada.Texto(sondeo, queNoSeVe);
        _escalada.Visibility = Visibility.Visible;

        _botonEscalar.Visibility =
            reintentar is not null && Monitoring.MensajeDeEscalada.MuestraElBoton(sondeo)
                ? Visibility.Visible
                : Visibility.Collapsed;
    }

    /// <summary>Lo que pasó con la escalada: queda el aviso y no el botón.</summary>
    public void AvisoDeEscalada(string texto)
    {
        _reintentarConPrivilegios = null;

        _escaladaTexto.Text = texto;
        _escalada.Visibility = Visibility.Visible;
        _botonEscalar.Visibility = Visibility.Collapsed;
    }

    private async void AlEscalarPrivilegios(object sender, RoutedEventArgs e)
    {
        if (_reintentarConPrivilegios is not { } reintentar)
        {
            return;
        }

        _botonEscalar.IsEnabled = false;

        try
        {
            await reintentar().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            MostrarError($"La escalada de privilegios falló: {ex.Message}");
        }
        finally
        {
            _botonEscalar.IsEnabled = true;
        }
    }

    /// <summary>Pone una barra propia del panel entre el encabezado y la tabla, como un buscador.</summary>
    /// <param name="contenido">Lo que va en la barra.</param>
    protected void PonerBarra(UIElement contenido)
    {
        _barra.Content = contenido;
        _barra.Visibility = Visibility.Visible;
    }

    /// <summary>Muestra sobre la tabla un aviso que el usuario tiene que ver antes de fiarse de lo que hay en ella.</summary>
    /// <param name="texto">El aviso, con una línea por asunto; null o vacío lo oculta.</param>
    protected void MostrarAviso(string? texto)
    {
        _avisoTexto.Text = texto ?? string.Empty;
        _aviso.Visibility = string.IsNullOrWhiteSpace(texto) ? Visibility.Collapsed : Visibility.Visible;
    }

    protected void MostrarResumen(string texto)
    {
        _resumen.Text = texto;
        _resumen.Foreground = (System.Windows.Media.Brush)FindResource("TextoTenue");
    }

    /// <summary>Enciende la franja de «trabajando» mientras dure lo que se devuelve.</summary>
    protected IDisposable Trabajando(string texto)
    {
        _ocupaciones++;

        _trabajandoTexto.Text = texto;
        _trabajando.Visibility = Visibility.Visible;
        Tabla.Opacity = 0.45;

        Tabla.IsHitTestVisible = false;
        _actualizar.IsEnabled = false;

        return new Fin(this);
    }

    /// <summary>Cambia el texto de la franja de «trabajando» sin abrir otra ocupación: para lo que tarda minutos y conviene decir cuánto lleva.</summary>
    protected void ActualizarTrabajando(string texto)
    {
        if (_ocupaciones > 0)
        {
            _trabajandoTexto.Text = texto;
        }
    }

    private int _ocupaciones;

    private DateTimeOffset? _ultimaConsulta;

    private void MarcarConsulta()
    {
        _ultimaConsulta = DateTimeOffset.Now;
        MostrarUltima();
    }

    private void MostrarUltima()
    {
        if (_ultimaConsulta is not { } cuando)
        {
            _ultima.Text = string.Empty;
            return;
        }

        var hace = DateTimeOffset.Now - cuando;

        _ultima.Text = hace switch
        {
            { TotalSeconds: < 10 } => $"Actualizado {cuando:HH:mm:ss}",
            { TotalMinutes: < 1 } => $"hace {(int)hace.TotalSeconds} s · {cuando:HH:mm:ss}",
            { TotalMinutes: < 60 } => $"hace {(int)hace.TotalMinutes} min · {cuando:HH:mm}",
            _ => $"hace {(int)hace.TotalHours} h · {cuando:HH:mm}",
        };
    }

    private sealed class Fin(PanelInventario panel) : IDisposable
    {
        public void Dispose()
        {
            if (--panel._ocupaciones > 0)
            {
                return;
            }

            panel.MarcarConsulta();

            panel._trabajando.Visibility = Visibility.Collapsed;
            panel.Tabla.Opacity = 1;
            panel.Tabla.IsHitTestVisible = true;
            panel._actualizar.IsEnabled = true;
        }
    }

    /// <summary>Una columna de texto con el icono de qué es cada fila delante.</summary>
    /// <param name="cabecera">Título de la columna.</param>
    /// <param name="propiedad">Propiedad de la fila con el texto.</param>
    /// <param name="peso">Ancho relativo de la columna.</param>
    /// <remarks>La fila tiene que exponer <c>Identidad</c> con la clave y <c>IdentidadConocida</c>
    /// con si se reconoció: el genérico se pinta apagado para no competir con los reconocidos.</remarks>
    protected void ColumnaConIdentidad(string cabecera, string propiedad, double peso)
    {
        var plantilla = new DataTemplate();
        var fila = new FrameworkElementFactory(typeof(StackPanel));
        fila.SetValue(StackPanel.OrientationProperty, Orientation.Horizontal);

        var icono = new FrameworkElementFactory(typeof(Themes.IconoVectorial));
        icono.SetValue(Themes.IconoVectorial.TamanoProperty, 13.0);
        icono.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 0, 6, 0));
        icono.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        icono.SetBinding(Themes.IconoVectorial.ClaveProperty, new Binding("Identidad"));
        icono.SetBinding(
            Themes.IconoVectorial.PincelProperty,
            new Binding("IdentidadConocida") { Converter = new Themes.PincelDelEnfasis() });
        fila.AppendChild(icono);

        var texto = new FrameworkElementFactory(typeof(TextBlock));
        texto.SetBinding(TextBlock.TextProperty, new Binding(propiedad));
        texto.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        texto.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
        fila.AppendChild(texto);

        plantilla.VisualTree = fila;

        Tabla.Columns.Add(new DataGridTemplateColumn
        {
            Header = cabecera,
            CellTemplate = plantilla,
            Width = new DataGridLength(peso, DataGridLengthUnitType.Star),
        });
    }

    /// <summary>Agrega una columna dibujada con una plantilla.</summary>
    /// <param name="cabecera">El título.</param>
    /// <param name="raiz">El elemento raíz de la celda.</param>
    /// <param name="peso">El ancho relativo.</param>
    protected void ColumnaConPlantilla(string cabecera, FrameworkElementFactory raiz, double peso) =>
        Tabla.Columns.Add(new DataGridTemplateColumn
        {
            Header = cabecera,
            CellTemplate = new DataTemplate { VisualTree = raiz },
            Width = new DataGridLength(peso, DataGridLengthUnitType.Star),
        });

    /// <summary>Un icono de 13 puntos para una plantilla de celda.</summary>
    /// <param name="clave">La propiedad de la fila con la clave del icono.</param>
    /// <param name="pincel">El enlace al pincel del icono.</param>
    /// <returns>La fábrica del icono, centrada y con margen a la derecha.</returns>
    protected static FrameworkElementFactory IconoDeCelda(string clave, Binding pincel)
    {
        var icono = new FrameworkElementFactory(typeof(Themes.IconoVectorial));
        icono.SetValue(Themes.IconoVectorial.TamanoProperty, 13.0);
        icono.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 0, 6, 0));
        icono.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        icono.SetBinding(Themes.IconoVectorial.ClaveProperty, new Binding(clave));
        icono.SetBinding(Themes.IconoVectorial.PincelProperty, pincel);

        return icono;
    }

    /// <summary>Un texto de una línea que se recorta con puntos suspensivos, para una plantilla de celda.</summary>
    /// <param name="propiedad">La propiedad de la fila con el texto.</param>
    /// <returns>La fábrica del texto.</returns>
    protected static FrameworkElementFactory TextoDeCelda(string propiedad)
    {
        var texto = new FrameworkElementFactory(typeof(TextBlock));
        texto.SetBinding(TextBlock.TextProperty, new Binding(propiedad));
        texto.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        texto.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);

        return texto;
    }

    /// <summary>Marca el triángulo de plegar, para que el doble clic sobre él no haga lo de la fila.</summary>
    private static readonly object MarcaDelPliegue = new();

    /// <summary>El triángulo de plegar o desplegar de una plantilla de celda; vacío en las filas que no pliegan.</summary>
    /// <param name="propiedad">La propiedad de la fila con la clave del icono del triángulo.</param>
    /// <param name="alTocar">Lo que ocurre al tocarlo.</param>
    /// <returns>La fábrica del triángulo, de 18 puntos de ancho.</returns>
    protected static FrameworkElementFactory PliegueDeCelda(
        string propiedad, System.Windows.Input.MouseButtonEventHandler alTocar)
    {
        var pliegue = new FrameworkElementFactory(typeof(Border));
        pliegue.SetValue(Border.BackgroundProperty, System.Windows.Media.Brushes.Transparent);
        pliegue.SetValue(FrameworkElement.WidthProperty, 18.0);
        pliegue.SetValue(FrameworkElement.TagProperty, MarcaDelPliegue);
        pliegue.SetValue(FrameworkElement.CursorProperty, System.Windows.Input.Cursors.Hand);
        pliegue.AddHandler(UIElement.MouseLeftButtonDownEvent, alTocar);

        var triangulo = new FrameworkElementFactory(typeof(IconoVectorial));
        triangulo.SetValue(IconoVectorial.TamanoProperty, 12.0);
        triangulo.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        triangulo.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Left);
        triangulo.SetBinding(IconoVectorial.ClaveProperty, new Binding(propiedad));
        triangulo.SetResourceReference(IconoVectorial.PincelProperty, "TextoTenue");
        pliegue.AppendChild(triangulo);

        return pliegue;
    }

    /// <summary>Si el elemento está dentro del triángulo de plegar de una fila.</summary>
    /// <param name="elemento">Donde cayó el clic.</param>
    /// <returns>Verdadero si alguno de sus contenedores visuales, hasta la celda, es el triángulo.</returns>
    protected static bool EsDelPliegue(DependencyObject? elemento)
    {
        for (var actual = elemento; actual is not null and not DataGridCell;
             actual = System.Windows.Media.VisualTreeHelper.GetParent(actual))
        {
            if (actual is FrameworkElement { Tag: var marca } && ReferenceEquals(marca, MarcaDelPliegue))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Estilo de fila que pone las cabeceras en negrita sobre una franja, salvo cuando están elegidas.</summary>
    /// <param name="propiedad">La propiedad booleana de la fila que dice si es cabecera.</param>
    /// <returns>El estilo, basado en el de fila del tema.</returns>
    protected Style EstiloDeCabeceras(string propiedad)
    {
        var estilo = new Style(typeof(DataGridRow), (Style)FindResource(typeof(DataGridRow)));

        var cabecera = new DataTrigger { Binding = new Binding(propiedad), Value = true };
        cabecera.Setters.Add(new Setter(TextBlock.FontWeightProperty, FontWeights.SemiBold));
        estilo.Triggers.Add(cabecera);

        var franja = new MultiDataTrigger();
        franja.Conditions.Add(new Condition(new Binding(propiedad), true));
        franja.Conditions.Add(new Condition(
            new Binding(nameof(DataGridRow.IsSelected)) { RelativeSource = RelativeSource.Self }, false));
        franja.Setters.Add(new Setter(BackgroundProperty, new DynamicResourceExtension("Apagado")));
        estilo.Triggers.Add(franja);

        return estilo;
    }

    /// <summary>Cuánto tarda en aparecer la ayuda emergente de un nombre o un botón, en milisegundos.</summary>
    public const int DemoraDeLaAyuda = AyudaDeTextoRecortado.DemoraDeLaAyuda;

    /// <summary>Marca el texto de una celda de nombre, para medir si entra.</summary>
    private static readonly object MarcaDelNombre = new();

    /// <summary>Una celda de nombre que se recorta con puntos suspensivos y, al pasar por arriba, muestra el nombre entero si no entra, junto con la ayuda propia de la fila.</summary>
    /// <param name="partes">Lo que va delante del nombre, como la sangría o el icono.</param>
    /// <param name="nombre">La propiedad de la fila con el nombre.</param>
    /// <param name="ayuda">La ayuda propia de la fila a partir de la fila, o null si no tiene.</param>
    /// <returns>La fábrica de la celda.</returns>
    protected static FrameworkElementFactory CeldaDeNombre(
        IEnumerable<FrameworkElementFactory> partes, string nombre, Func<object?, string?>? ayuda = null)
    {
        var celda = new FrameworkElementFactory(typeof(DockPanel));

        foreach (var parte in partes)
        {
            celda.AppendChild(parte);
        }

        var texto = TextoDeCelda(nombre);
        texto.SetValue(FrameworkElement.TagProperty, MarcaDelNombre);
        celda.AppendChild(texto);

        celda.SetValue(FrameworkElement.ToolTipProperty, string.Empty);
        celda.SetValue(ToolTipService.InitialShowDelayProperty, DemoraDeLaAyuda);
        celda.AddHandler(
            FrameworkElement.ToolTipOpeningEvent,
            new ToolTipEventHandler((origen, e) => AlAbrirLaAyudaDelNombre(origen, e, ayuda)));

        return celda;
    }

    /// <summary>Arma la ayuda de una celda de nombre al abrirse: el nombre entero si no entra y la ayuda de la fila; sin nada de eso, no se abre.</summary>
    /// <param name="origen">La celda.</param>
    /// <param name="e">La apertura, que se cancela si no hay nada que mostrar.</param>
    /// <param name="ayuda">La ayuda propia de la fila, o null.</param>
    private static void AlAbrirLaAyudaDelNombre(object origen, ToolTipEventArgs e, Func<object?, string?>? ayuda)
    {
        if (origen is not Panel celda)
        {
            return;
        }

        var lineas = new List<string>();

        if (celda.Children.OfType<TextBlock>().FirstOrDefault(t => ReferenceEquals(t.Tag, MarcaDelNombre)) is { } texto
            && AyudaDeTextoRecortado.NoEntra(texto))
        {
            lineas.Add(texto.Text);
        }

        if (ayuda?.Invoke(celda.DataContext) is { Length: > 0 } propia)
        {
            lineas.Add(propia);
        }

        if (lineas.Count == 0)
        {
            e.Handled = true;
            return;
        }

        celda.ToolTip = string.Join(Environment.NewLine, lineas);
    }

    /// <summary>Estilo de celda que cambia el color del texto cuando se cumple una condición de la fila.</summary>
    /// <param name="propiedad">Propiedad de la fila que se compara.</param>
    /// <param name="valor">Valor con el que se cumple la condición.</param>
    /// <param name="pincel">Color del texto cuando se cumple.</param>
    /// <returns>El estilo, basado en el de celda del tema.</returns>
    protected Style ColorDeCelda(string propiedad, object valor, System.Windows.Media.Brush pincel)
    {
        var estilo = new Style(typeof(DataGridCell), (Style)FindResource(typeof(DataGridCell)));

        var disparador = new DataTrigger
        {
            Binding = new System.Windows.Data.Binding(propiedad),
            Value = valor,
        };

        disparador.Setters.Add(new Setter(Control.ForegroundProperty, pincel));
        estilo.Triggers.Add(disparador);

        return estilo;
    }

    protected void MostrarError(string? error)
    {
        Tabla.ItemsSource = null;
        _resumen.Text = error ?? "No se pudo consultar el servidor.";
        _resumen.Foreground = (System.Windows.Media.Brush)FindResource("Destructivo");
    }

    protected override void OnVisualParentChanged(System.Windows.DependencyObject oldParent)
    {
        base.OnVisualParentChanged(oldParent);
        MostrarUltima();
    }

    private async void AlActualizar(object sender, RoutedEventArgs e) =>
        await RefrescarAsync().ConfigureAwait(true);
}
