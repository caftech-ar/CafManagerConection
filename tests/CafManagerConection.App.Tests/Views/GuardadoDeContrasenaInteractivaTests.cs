namespace CafManagerConection.App.Tests.Views;

public sealed class GuardadoDeContrasenaInteractivaTests
{
    private const string Firma = "private async Task OfrecerGuardarCredencialAsync()";

    /// <summary>Devuelve el texto del método que ofrece guardar la contraseña, desde su firma hasta el método siguiente.</summary>
    /// <returns>El texto del método.</returns>
    private static string CuerpoDeLaOferta()
    {
        var fuente = FuenteDeLaAplicacion.Leer("Views/SessionView.xaml.cs");
        var desde = fuente.IndexOf(Firma, StringComparison.Ordinal);

        Assert.True(desde >= 0, $"No se encontró «{Firma}».");

        var hasta = fuente.IndexOf("\n    private ", desde + Firma.Length, StringComparison.Ordinal);

        return hasta < 0 ? fuente[desde..] : fuente[desde..hasta];
    }

    [Fact]
    public void Guardar_la_contrasena_escribe_el_secreto_en_el_vault()
    {
        var cuerpo = CuerpoDeLaOferta();

        Assert.Contains("_root.Credentials.WriteAsync(", cuerpo, StringComparison.Ordinal);
        Assert.Contains("_registro.Connection.TieneSecreto = true;", cuerpo, StringComparison.Ordinal);
    }

    [Fact]
    public void Guardar_la_contrasena_no_reescribe_la_conexion_en_la_base()
    {
        var cuerpo = CuerpoDeLaOferta();

        Assert.DoesNotContain("Connections.UpdateAsync", cuerpo, StringComparison.Ordinal);
        Assert.DoesNotContain(".Touch()", cuerpo, StringComparison.Ordinal);
    }
}
