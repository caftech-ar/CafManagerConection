using CafManagerConection.Domain.Connections;
using CafManagerConection.UseCases.Abstractions;
using CafManagerConection.UseCases.Connections;
using NSubstitute;

namespace CafManagerConection.UseCases.Tests.Connections;

public sealed class FavoritaDeUnaConexionTests
{
    private readonly IConnectionRepository _conexiones = Substitute.For<IConnectionRepository>();
    private readonly IFolderRepository _carpetas = Substitute.For<IFolderRepository>();
    private readonly ICredentialStore _credenciales = Substitute.For<ICredentialStore>();

    private ConnectionService Servicio() => new(_conexiones, _carpetas, _credenciales);

    private ConnectionRecord Registrar(bool favorita)
    {
        var conexion = new Connection(Guid.NewGuid(), "Servidor de prueba", Protocol.Ssh, "192.0.2.10")
        {
            IsFavorite = favorita,
            TagId = Guid.NewGuid(),
        };

        var registro = new ConnectionRecord(conexion, Ssh: new SshSettings());

        _conexiones.GetByIdAsync(conexion.Id, Arg.Any<CancellationToken>()).Returns(registro);

        return registro;
    }

    [Fact]
    public async Task Marcar_una_conexion_la_deja_favorita_y_la_guarda()
    {
        var registro = Registrar(favorita: false);

        var resultado = await Servicio().SetFavoriteAsync(registro.Connection.Id, true);

        Assert.True(resultado.Success);
        Assert.True(registro.Connection.IsFavorite);
        await _conexiones.Received(1).UpdateAsync(registro, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Quitar_una_favorita_la_deja_sin_marcar_y_la_guarda()
    {
        var registro = Registrar(favorita: true);

        var resultado = await Servicio().SetFavoriteAsync(registro.Connection.Id, false);

        Assert.True(resultado.Success);
        Assert.False(registro.Connection.IsFavorite);
        await _conexiones.Received(1).UpdateAsync(registro, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Cambiar_la_favorita_actualiza_la_fecha_de_modificacion()
    {
        var registro = Registrar(favorita: false);
        var antes = registro.Connection.UpdatedAt;

        await Task.Delay(30);
        await Servicio().SetFavoriteAsync(registro.Connection.Id, true);

        Assert.True(registro.Connection.UpdatedAt > antes);
    }

    [Fact]
    public async Task Cambiar_la_favorita_no_toca_los_demas_datos()
    {
        var registro = Registrar(favorita: false);
        var etiqueta = registro.Connection.TagId;

        await Servicio().SetFavoriteAsync(registro.Connection.Id, true);

        Assert.Equal("Servidor de prueba", registro.Connection.Name);
        Assert.Equal("192.0.2.10", registro.Connection.Host);
        Assert.Equal(etiqueta, registro.Connection.TagId);
    }

    [Fact]
    public async Task Una_conexion_que_ya_no_existe_falla_sin_guardar_nada()
    {
        var id = Guid.NewGuid();
        _conexiones.GetByIdAsync(id, Arg.Any<CancellationToken>()).Returns((ConnectionRecord?)null);

        var resultado = await Servicio().SetFavoriteAsync(id, true);

        Assert.False(resultado.Success);
        Assert.Equal("La conexión ya no existe.", resultado.ErrorMessage);
        await _conexiones.DidNotReceive().UpdateAsync(Arg.Any<ConnectionRecord>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Un_fallo_del_repositorio_se_propaga_y_no_oculta_el_error()
    {
        var registro = Registrar(favorita: false);

        _conexiones.UpdateAsync(registro, Arg.Any<CancellationToken>())
            .Returns<Task>(_ => throw new InvalidOperationException("base bloqueada"));

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => Servicio().SetFavoriteAsync(registro.Connection.Id, true));
    }
}
