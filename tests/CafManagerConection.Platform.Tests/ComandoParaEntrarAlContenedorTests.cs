using CafManagerConection.Platform;

namespace CafManagerConection.Platform.Tests;

public sealed class ComandoParaEntrarAlContenedorTests
{
    private const string Guion = "'command -v bash >/dev/null && exec bash || exec sh'";

    /// <summary>El comando abre bash si el contenedor lo tiene y sh si no, con el nombre entre comillas.</summary>
    [Fact]
    public void El_comando_abre_bash_y_si_no_sh_con_el_nombre_entre_comillas()
    {
        var comando = ControlDeDocker.ComandoParaEntrar("miapp-web-1", conSudo: false);

        Assert.Equal($"docker exec -it 'miapp-web-1' sh -c {Guion}", comando);
    }

    /// <summary>La variante con sudo es el mismo comando con «sudo » delante.</summary>
    [Fact]
    public void La_variante_con_sudo_lleva_sudo_al_principio()
    {
        var comando = ControlDeDocker.ComandoParaEntrar("miapp-web-1", conSudo: true);

        Assert.Equal($"sudo docker exec -it 'miapp-web-1' sh -c {Guion}", comando);
    }

    /// <summary>Un nombre que no parece de contenedor no arma nada: lo que no se puede citar no se escribe en el prompt.</summary>
    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData(null)]
    [InlineData("web; reboot")]
    [InlineData("web && reboot")]
    [InlineData("$(reboot)")]
    [InlineData("`reboot`")]
    [InlineData("web 1")]
    [InlineData("web'1")]
    [InlineData("-it")]
    [InlineData("web\nreboot")]
    [InlineData("web\n")]
    [InlineData("web\r")]
    public void Un_nombre_invalido_no_arma_ningun_comando(string? nombre)
    {
        Assert.Null(ControlDeDocker.ComandoParaEntrar(nombre, conSudo: false));
        Assert.Null(ControlDeDocker.ComandoParaEntrar(nombre, conSudo: true));
    }

    /// <summary>El comando no termina en salto de línea: queda escrito en el prompt y el usuario decide ejecutarlo.</summary>
    [Fact]
    public void El_comando_no_trae_saltos_de_linea()
    {
        var comando = ControlDeDocker.ComandoParaEntrar("miapp-web-1", conSudo: false);

        Assert.NotNull(comando);
        Assert.DoesNotContain('\n', comando);
        Assert.DoesNotContain('\r', comando);
    }
}
