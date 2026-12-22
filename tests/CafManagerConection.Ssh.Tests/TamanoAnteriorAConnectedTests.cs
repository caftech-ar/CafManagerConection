using CafManagerConection.Domain.Connections;

namespace CafManagerConection.Ssh.Tests;

/// <summary>El tamaño que cambia antes de conectar se recuerda y se reenvía al abrir el canal solo si difiere del que ya tiene el servidor.</summary>
public sealed class TamanoAnteriorAConnectedTests
{
    private static SshSession Sesion() => new(
        new SshSessionRequest(
            Guid.NewGuid(), "192.0.2.30", 22, "prueba", SshAuthMethod.Password, null, null, 0, 80, 24, 5),
        new ServidorDePrueba.AceptaTodo());

    [Fact]
    public void Sin_ningun_cambio_no_hay_nada_que_reenviar()
    {
        Assert.Null(SshSession.TamañoAReenviar((80, 24), null));
    }

    [Fact]
    public void Con_el_mismo_tamano_del_canal_no_se_reenvia_nada()
    {
        Assert.Null(SshSession.TamañoAReenviar((80, 24), (80, 24)));
    }

    [Fact]
    public void Con_otro_tamano_se_reenvia_el_ultimo_pedido()
    {
        Assert.Equal((230, 55), SshSession.TamañoAReenviar((100, 30), (230, 55)));
    }

    [Fact]
    public void Una_sola_dimension_distinta_alcanza_para_reenviar()
    {
        Assert.Equal((80, 40), SshSession.TamañoAReenviar((80, 24), (80, 40)));
        Assert.Equal((132, 24), SshSession.TamañoAReenviar((80, 24), (132, 24)));
    }

    [Fact]
    public void Una_sesion_nueva_no_recuerda_ningun_tamano()
    {
        Assert.Null(Sesion().UltimoTamañoPedido);
    }

    [Fact]
    public void Redimensionar_antes_de_conectar_recuerda_el_tamano()
    {
        var sesion = Sesion();

        sesion.Resize(230, 55);

        Assert.Equal((230, 55), sesion.UltimoTamañoPedido);
    }

    [Fact]
    public void Redimensionar_varias_veces_antes_de_conectar_recuerda_el_ultimo()
    {
        var sesion = Sesion();

        sesion.Resize(100, 30);
        sesion.Resize(132, 43);
        sesion.Resize(230, 55);

        Assert.Equal((230, 55), sesion.UltimoTamañoPedido);
    }
}
