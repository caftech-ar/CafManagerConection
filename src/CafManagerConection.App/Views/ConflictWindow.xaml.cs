using System.Runtime.Versioning;
using System.Windows;
using CafManagerConection.Ssh;

namespace CafManagerConection.App.Views;

/// <summary>Pregunta qué hacer con un archivo que ya existe en el destino.</summary>
[SupportedOSPlatform("windows")]
public partial class ConflictWindow : Window
{
    private ConflictResolution _decision = ConflictResolution.Skip;

    private ConflictWindow(string nombre)
    {
        InitializeComponent();
        _nombre.Text = nombre;
    }

    private void AlSobrescribir(object sender, RoutedEventArgs e) =>
        Decidir(ConflictResolution.Overwrite);

    private void AlConservarAmbos(object sender, RoutedEventArgs e) =>
        Decidir(ConflictResolution.KeepBoth);

    private void AlOmitir(object sender, RoutedEventArgs e) =>
        Decidir(ConflictResolution.Skip);

    private void Decidir(ConflictResolution decision)
    {
        _decision = decision;
        DialogResult = true;
    }

    /// <summary>Pregunta qué hacer con el archivo en conflicto.</summary>
    /// <param name="owner">Ventana sobre la que se abre.</param>
    /// <param name="nombre">Nombre del archivo que ya existe en el destino.</param>
    /// <returns>La decisión y si se aplica al resto de la cola, o null si se canceló con Cancelar, Esc o la X.</returns>
    public static (ConflictResolution Resolution, bool ApplyToAll)? Preguntar(
        Window owner, string nombre)
    {
        var ventana = new ConflictWindow(nombre) { Owner = owner };

        if (ventana.ShowDialog() != true)
        {
            return null;
        }

        return (ventana._decision, ventana._paraTodos.IsChecked == true);
    }
}
