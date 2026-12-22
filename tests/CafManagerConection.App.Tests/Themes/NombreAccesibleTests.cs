using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using CafManagerConection.App.Themes;

namespace CafManagerConection.App.Tests.Themes;

// Un botón con sólo un icono se anuncia sin nombre en un lector de pantalla: el nombre tiene que
// salir de su ayuda, sin pisar el que alguien le haya puesto y sin tocar los botones con texto.
public sealed class NombreAccesibleTests
{
    [Fact]
    public void Un_boton_de_icono_con_ayuda_toma_la_ayuda_como_nombre() => EnSta(() =>
    {
        var boton = new Button { Content = new IconoVectorial { Clave = "settings" }, ToolTip = "Configuración" };

        NombreAccesible.SetDesdeLaAyuda(boton, true);

        Assert.Equal("Configuración", AutomationProperties.GetName(boton));
    });

    [Fact]
    public void Un_nombre_explicito_se_conserva() => EnSta(() =>
    {
        var boton = new Button { Content = new IconoVectorial { Clave = "settings" }, ToolTip = "Configuración" };
        AutomationProperties.SetName(boton, "Ajustes");

        NombreAccesible.SetDesdeLaAyuda(boton, true);

        Assert.Equal("Ajustes", AutomationProperties.GetName(boton));
    });

    [Fact]
    public void Un_boton_con_texto_no_toma_la_ayuda_como_nombre() => EnSta(() =>
    {
        var boton = new Button { Content = "Guardar", ToolTip = "Guarda los cambios en el servidor" };

        NombreAccesible.SetDesdeLaAyuda(boton, true);

        Assert.Equal(string.Empty, AutomationProperties.GetName(boton));
    });

    [Fact]
    public void Un_boton_con_icono_y_texto_no_toma_la_ayuda_como_nombre() => EnSta(() =>
    {
        var fila = new StackPanel();
        fila.Children.Add(new IconoVectorial { Clave = "trash" });
        fila.Children.Add(new TextBlock { Text = "Borrar" });

        var boton = new Button { Content = fila, ToolTip = "Borra el comando" };

        NombreAccesible.SetDesdeLaAyuda(boton, true);

        Assert.Equal(string.Empty, AutomationProperties.GetName(boton));
    });

    [Fact]
    public void Un_boton_con_una_fila_de_solo_iconos_toma_la_ayuda_como_nombre() => EnSta(() =>
    {
        var fila = new StackPanel();
        fila.Children.Add(new IconoVectorial { Clave = "trash" });

        var boton = new Button { Content = fila, ToolTip = "Borra el comando" };

        NombreAccesible.SetDesdeLaAyuda(boton, true);

        Assert.Equal("Borra el comando", AutomationProperties.GetName(boton));
    });

    [Fact]
    public void Un_boton_con_un_simbolo_toma_la_ayuda_como_nombre_y_no_el_simbolo() => EnSta(() =>
    {
        var boton = new Button { Content = "✕", ToolTip = "Cerrar sesión (Ctrl+W)" };

        NombreAccesible.SetDesdeLaAyuda(boton, true);

        Assert.Equal("Cerrar sesión (Ctrl+W)", AutomationProperties.GetName(boton));
    });

    [Fact]
    public void Un_boton_sin_ayuda_queda_sin_nombre() => EnSta(() =>
    {
        var boton = new Button { Content = new IconoVectorial { Clave = "settings" } };

        NombreAccesible.SetDesdeLaAyuda(boton, true);

        Assert.Equal(string.Empty, AutomationProperties.GetName(boton));
    });

    [Fact]
    public void Una_ayuda_armada_como_ToolTip_con_texto_tambien_sirve() => EnSta(() =>
    {
        var boton = new ToggleButton
        {
            Content = new IconoVectorial { Clave = "activity" },
            ToolTip = new ToolTip { Content = "Estado del servidor" },
        };

        NombreAccesible.SetDesdeLaAyuda(boton, true);

        Assert.Equal("Estado del servidor", AutomationProperties.GetName(boton));
    });

    [Fact]
    public void Un_boton_sin_el_comportamiento_activado_no_toma_nada() => EnSta(() =>
    {
        var boton = new Button { Content = new IconoVectorial { Clave = "settings" }, ToolTip = "Configuración" };

        Assert.False(NombreAccesible.GetDesdeLaAyuda(boton));
        Assert.Equal(string.Empty, AutomationProperties.GetName(boton));
    });

    [Fact]
    public void Los_estilos_de_boton_sin_texto_activan_el_nombre_desde_la_ayuda()
    {
        var estilos = System.Xml.Linq.XDocument.Parse(FuenteDeLaAplicacion.Leer("Themes/Estilos.xaml"));

        foreach (var clave in new[] { "BotonSecundario", "BotonTenue", "AccionDeSesion", "AccesoPanel" })
        {
            var estilo = estilos.Descendants()
                .Single(e => e.Name.LocalName == "Style"
                             && (string?)e.Attribute(System.Xml.Linq.XName.Get("Key", "http://schemas.microsoft.com/winfx/2006/xaml")) == clave);

            Assert.Contains(
                estilo.Elements(),
                e => (string?)e.Attribute("Property") == "temas:NombreAccesible.DesdeLaAyuda"
                     && (string?)e.Attribute("Value") == "True");
        }
    }

    // WPF exige STA, y el repositorio ya lo resuelve así en las otras pruebas de interfaz.
    private static void EnSta(Action prueba)
    {
        Exception? falla = null;

        var hilo = new Thread(() =>
        {
            try
            {
                prueba();
            }
            catch (Exception ex)
            {
                falla = ex;
            }
        });

        hilo.SetApartmentState(ApartmentState.STA);
        hilo.Start();
        hilo.Join();

        if (falla is not null)
        {
            throw new Xunit.Sdk.XunitException(falla.ToString());
        }
    }
}
