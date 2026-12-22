using CafManagerConection.App.Panels;
using CafManagerConection.Platform;

namespace CafManagerConection.App.Tests.Panels;

public sealed class ConfirmacionDeServicioTests
{
    private static readonly DestinoDeCompose Destino = new(
        "miapp",
        ["/srv/miapp/compose.yaml"],
        "/srv/miapp",
        ["/srv/miapp/.env.prod"]);

    /// <summary>La confirmación nombra el servicio y los comandos que se ejecutan sobre él.</summary>
    [Fact]
    public void La_confirmacion_nombra_el_servicio_y_los_comandos()
    {
        var texto = DockerPanel.DetalleDeActualizarServicio("servidor de prueba", Destino, "web");

        Assert.Contains("«web»", texto, StringComparison.Ordinal);
        Assert.Contains("«miapp»", texto, StringComparison.Ordinal);
        Assert.Contains("servidor de prueba", texto, StringComparison.Ordinal);
        Assert.Contains("docker compose pull web", texto, StringComparison.Ordinal);
        Assert.Contains("docker compose up -d --no-deps web", texto, StringComparison.Ordinal);
    }

    /// <summary>La confirmación aclara que el resto del stack no se toca.</summary>
    [Fact]
    public void La_confirmacion_aclara_que_el_resto_del_stack_no_se_toca()
    {
        var texto = DockerPanel.DetalleDeActualizarServicio("servidor de prueba", Destino, "web");

        Assert.Contains("El resto del stack no se modifica", texto, StringComparison.Ordinal);
    }

    /// <summary>La confirmación no repite el aviso de los detenidos, que es del stack entero.</summary>
    [Fact]
    public void La_confirmacion_no_repite_el_aviso_de_los_detenidos_del_stack_entero()
    {
        var texto = DockerPanel.DetalleDeActualizarServicio("servidor de prueba", Destino, "web");

        Assert.DoesNotContain("También arrancan", texto, StringComparison.Ordinal);
    }

    /// <summary>La confirmación dice con qué archivos, directorio y archivos de entorno se ejecuta.</summary>
    [Fact]
    public void La_confirmacion_dice_con_que_archivos_se_ejecuta()
    {
        var texto = DockerPanel.DetalleDeActualizarServicio("servidor de prueba", Destino, "web");

        Assert.Contains("Archivos: /srv/miapp/compose.yaml", texto, StringComparison.Ordinal);
        Assert.Contains("Directorio: /srv/miapp", texto, StringComparison.Ordinal);
        Assert.Contains("Archivos de entorno: /srv/miapp/.env.prod", texto, StringComparison.Ordinal);
    }

    /// <summary>Sin directorio ni archivos de entorno esas líneas no aparecen.</summary>
    [Fact]
    public void Sin_directorio_ni_archivos_de_entorno_esas_lineas_no_aparecen()
    {
        var destino = new DestinoDeCompose("miapp", ["/srv/miapp/compose.yaml"], null);

        var texto = DockerPanel.DetalleDeActualizarServicio("servidor de prueba", destino, "web");

        Assert.DoesNotContain("Directorio:", texto, StringComparison.Ordinal);
        Assert.DoesNotContain("Archivos de entorno:", texto, StringComparison.Ordinal);
    }
}
