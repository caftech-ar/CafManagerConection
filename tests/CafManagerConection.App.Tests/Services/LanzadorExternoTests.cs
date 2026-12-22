using CafManagerConection.App.Services;
using CafManagerConection.Infrastructure;

namespace CafManagerConection.App.Tests.Services;

public sealed class LanzadorExternoTests
{
    private const string Ejecutable = @"C:\Archivos\putty.exe";

    [Fact]
    public void Los_argumentos_viajan_como_lista_y_no_como_cadena()
    {
        var destino = new DestinoRemoto("192.0.2.10", 22, "operador");

        var inicio = LanzadorExterno.ArmarInicio(HerramientaExterna.Putty, Ejecutable, destino);

        Assert.Equal(
            ["-ssh", "-P", "22", "-l", "operador", "192.0.2.10"],
            inicio.ArgumentList.ToArray());
    }

    [Fact]
    public void Un_usuario_hostil_queda_como_un_unico_elemento_de_la_lista()
    {
        const string hostil = @"x -m C:\datos\notas.txt -l y";
        var destino = new DestinoRemoto("192.0.2.10", 22, hostil);

        var inicio = LanzadorExterno.ArmarInicio(HerramientaExterna.Putty, Ejecutable, destino);

        Assert.Equal(6, inicio.ArgumentList.Count);
        Assert.Equal(hostil, inicio.ArgumentList[4]);
        Assert.Equal("192.0.2.10", inicio.ArgumentList[^1]);
    }

    [Fact]
    public void El_inicio_no_usa_el_shell_y_apunta_al_ejecutable()
    {
        var destino = new DestinoRemoto("192.0.2.10", 22);

        var inicio = LanzadorExterno.ArmarInicio(HerramientaExterna.Mstsc, Ejecutable, destino);

        Assert.False(inicio.UseShellExecute);
        Assert.Equal(Ejecutable, inicio.FileName);
    }

    [Fact]
    public void Mstsc_con_host_ipv6_recibe_el_destino_entre_corchetes()
    {
        var destino = new DestinoRemoto("2001:db8::1", 3389);

        var inicio = LanzadorExterno.ArmarInicio(HerramientaExterna.Mstsc, Ejecutable, destino);

        Assert.Equal(["/v:[2001:db8::1]:3389"], inicio.ArgumentList.ToArray());
    }

    [Fact]
    public void Sin_destino_se_lanza_una_excepcion()
    {
        Assert.Throws<ArgumentNullException>(
            () => LanzadorExterno.ArmarInicio(HerramientaExterna.Putty, Ejecutable, null!));
    }
}
