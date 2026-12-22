using System.Runtime.Versioning;
using System.Windows;

namespace CafManagerConection.App.Views;

/// <summary>Pide un texto: un nombre de carpeta, un renombre.</summary>
[SupportedOSPlatform("windows")]
public partial class TextPromptWindow : Window
{
    private TextPromptWindow(string titulo, string etiqueta, string valorInicial)
    {
        InitializeComponent();

        Title = titulo;
        _etiqueta.Text = etiqueta;
        _valor.Text = valorInicial;
        ActualizarAceptar();

        Loaded += (_, _) =>
        {
            _valor.Focus();
            _valor.SelectAll();
        };
    }

    /// <summary>Mantiene deshabilitado Aceptar mientras el campo esté vacío.</summary>
    /// <param name="sender">El campo de texto.</param>
    /// <param name="e">Datos del cambio, que acá no se usan.</param>
    private void AlCambiarElTexto(object sender, System.Windows.Controls.TextChangedEventArgs e) =>
        ActualizarAceptar();

    /// <summary>Habilita Aceptar sólo si el campo tiene algo además de espacios.</summary>
    private void ActualizarAceptar() => _aceptar.IsEnabled = _valor.Text.Trim().Length > 0;

    /// <summary>Acepta el texto escrito; el botón sólo está habilitado con el campo lleno.</summary>
    /// <param name="sender">El botón Aceptar.</param>
    /// <param name="e">Datos del clic, que acá no se usan.</param>
    private void AlAceptar(object sender, RoutedEventArgs e) => DialogResult = true;

    /// <summary>Devuelve el texto, o null si se canceló o quedó vacío.</summary>
    public static string? Pedir(
        Window owner, string titulo, string etiqueta, string valorInicial = "")
    {
        var ventana = new TextPromptWindow(titulo, etiqueta, valorInicial) { Owner = owner };

        return ventana.ShowDialog() == true && ventana._valor.Text.Trim().Length > 0
            ? ventana._valor.Text.Trim()
            : null;
    }
}
