using CafManagerConection.Platform;
using CafManagerConection.UseCases.Abstractions;

namespace CafManagerConection.Platform.Tests;

public sealed class ComandosDeRegistroTests
{
    private const string Denegacion =
        "permission denied while trying to connect to the Docker daemon socket at unix:///var/run/docker.sock: "
        + "dial unix /var/run/docker.sock: connect: permission denied";

    private static readonly DestinoDeCompose Destino = new(
        "miapp", ["/srv/miapp/compose.yaml"], "/srv/miapp");

    [Fact]
    public void Las_opciones_por_omision_piden_las_ultimas_doscientas_lineas()
    {
        Assert.Equal(" --tail 200", ComandosDeRegistro.Argumentos(new OpcionesDeRegistro(), seguir: false));
        Assert.Equal(" -f --tail 200", ComandosDeRegistro.Argumentos(new OpcionesDeRegistro(), seguir: true));
    }

    [Fact]
    public void La_ventana_de_tiempo_y_las_marcas_de_hora_viajan_como_opciones_de_docker()
    {
        var opciones = new OpcionesDeRegistro(500, "10m", ConHora: true);

        Assert.Equal(
            " -f --tail 500 --since 10m -t", ComandosDeRegistro.Argumentos(opciones, seguir: true));
    }

    [Fact]
    public void Leer_un_contenedor_sin_filtro_es_el_comando_plano_para_que_el_ejecutor_escale()
    {
        var comando = ComandosDeRegistro.DeContenedor("miapp-web-1", new OpcionesDeRegistro(), seguir: false);

        Assert.Equal("docker logs --tail 200 'miapp-web-1' 2>&1", comando);
    }

    [Fact]
    public void Seguir_un_contenedor_sondea_el_permiso_antes_de_ejecutar_docker()
    {
        var comando = ComandosDeRegistro.DeContenedor("miapp-web-1", new OpcionesDeRegistro(), seguir: true);

        Assert.StartsWith("sh -c '", comando, StringComparison.Ordinal);
        Assert.Contains("docker ps -q", comando, StringComparison.Ordinal);
        Assert.Contains("sudo -n true", comando, StringComparison.Ordinal);
        Assert.Contains("exit 77", comando, StringComparison.Ordinal);
        Assert.Contains("exec $s docker logs -f --tail 200", comando, StringComparison.Ordinal);
        Assert.DoesNotContain("grep", comando, StringComparison.Ordinal);
    }

    [Fact]
    public void La_sonda_no_escala_por_cualquier_salida_distinta_de_cero()
    {
        var comando = ComandosDeRegistro.DeContenedor("miapp-web-1", new OpcionesDeRegistro(), seguir: true);

        Assert.DoesNotContain("||", comando, StringComparison.Ordinal);
        Assert.Contains("elif sudo -n true", comando, StringComparison.Ordinal);
    }

    [Fact]
    public void Seguir_con_filtro_lleva_el_vigilante_de_entrada_para_no_dejar_procesos_colgados()
    {
        var opciones = new OpcionesDeRegistro(Texto: "timeout");

        var comando = ComandosDeRegistro.DeContenedor("miapp-web-1", opciones, seguir: true);

        Assert.Contains("kill -s TERM 0", comando, StringComparison.Ordinal);
        Assert.Contains("exec $s sh -c ", comando, StringComparison.Ordinal);
        Assert.Contains("grep -i -F --line-buffered --", comando, StringComparison.Ordinal);
    }

    [Fact]
    public void Leer_con_filtro_termina_bien_aunque_no_haya_coincidencias_y_no_lleva_vigilante()
    {
        var opciones = new OpcionesDeRegistro(Texto: "timeout");

        var comando = ComandosDeRegistro.DeContenedor("miapp-web-1", opciones, seguir: false);

        Assert.Contains("; exit 0", comando, StringComparison.Ordinal);
        Assert.DoesNotContain("kill -s TERM 0", comando, StringComparison.Ordinal);
    }

    [Fact]
    public void Seguir_sin_filtro_no_lleva_vigilante()
    {
        var comando = ComandosDeRegistro.DeStack(
            ComandosDeCompose.Prefijo(Destino), new OpcionesDeRegistro(), seguir: true);

        Assert.DoesNotContain("kill -s TERM 0", comando, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("502")]
    [InlineData("it's a trap")]
    [InlineData("$(reboot); `id` && rm -rf /")]
    [InlineData("a\\b\"c")]
    public void El_texto_del_filtro_viaja_entrecomillado_como_texto_literal(string texto)
    {
        var comando = ComandosDeRegistro.DeContenedor(
            "miapp-web-1", new OpcionesDeRegistro(Texto: texto), seguir: false);

        var carga = "docker logs --tail 200 'miapp-web-1' 2>&1 | "
                    + ComandosDeRegistro.Filtro(texto) + "; exit 0\n";

        var paso = "exec $s sh -c " + ShellPosix.EntreComillas(carga) + "\n";

        Assert.Contains(ShellPosix.EntreComillas(paso)[1..^1], comando, StringComparison.Ordinal);

        Assert.Equal(
            "grep -i -F --line-buffered -- " + ShellPosix.EntreComillas(texto),
            ComandosDeRegistro.Filtro(texto));
    }

    [Fact]
    public void El_registro_del_stack_empieza_con_el_prefijo_de_compose_y_termina_en_logs()
    {
        var comando = ComandosDeRegistro.DeStack(
            ComandosDeCompose.Prefijo(Destino), new OpcionesDeRegistro(), seguir: false);

        Assert.StartsWith(ComandosDeCompose.Prefijo(Destino), comando, StringComparison.Ordinal);
        Assert.EndsWith(" logs --tail 200 2>&1", comando, StringComparison.Ordinal);
    }

    [Fact]
    public void Un_servicio_del_stack_va_entrecomillado_al_final_del_comando()
    {
        var comando = ComandosDeRegistro.DeStack(
            ComandosDeCompose.Prefijo(Destino), new OpcionesDeRegistro(Servicio: "api"), seguir: false);

        Assert.EndsWith(" logs --tail 200 'api' 2>&1", comando, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    [InlineData(ComandosDeRegistro.LineasMaximas + 1)]
    public void Una_cantidad_de_lineas_fuera_de_rango_no_valida(int lineas) =>
        Assert.NotNull(ComandosDeRegistro.Validar(new OpcionesDeRegistro(lineas)));

    [Theory]
    [InlineData("10m", true)]
    [InlineData("90s", true)]
    [InlineData("168h", true)]
    [InlineData("7d", false)]
    [InlineData("0m", false)]
    [InlineData("10", false)]
    [InlineData("m", false)]
    [InlineData("10m; reboot", false)]
    [InlineData("-10m", false)]
    public void La_ventana_de_tiempo_admite_segundos_minutos_y_horas(string desde, bool valida) =>
        Assert.Equal(valida, ComandosDeRegistro.Validar(new OpcionesDeRegistro(Desde: desde)) is null);

    [Theory]
    [InlineData("api", true)]
    [InlineData("worker-2", true)]
    [InlineData("api; reboot", false)]
    [InlineData("$(id)", false)]
    [InlineData("", false)]
    public void El_servicio_se_valida_como_nombre(string servicio, bool valido) =>
        Assert.Equal(valido, ComandosDeRegistro.Validar(new OpcionesDeRegistro(Servicio: servicio)) is null);

    [Fact]
    public void Un_texto_con_salto_de_linea_no_valida() =>
        Assert.NotNull(ComandosDeRegistro.Validar(new OpcionesDeRegistro(Texto: "a\nb")));

    [Fact]
    public void Opciones_invalidas_no_arman_ningun_comando()
    {
        Assert.Throws<ArgumentException>(() => ComandosDeRegistro.DeContenedor(
            "miapp-web-1", new OpcionesDeRegistro(Desde: "7d"), seguir: true));

        Assert.Throws<ArgumentException>(() => ComandosDeRegistro.DeStack(
            ComandosDeCompose.Prefijo(Destino), new OpcionesDeRegistro(Servicio: "api; reboot"), seguir: true));
    }

    [Fact]
    public void Un_nombre_de_contenedor_que_no_lo_parece_no_arma_ningun_comando() =>
        Assert.Throws<ArgumentException>(() => ComandosDeRegistro.DeContenedor(
            "web; reboot", new OpcionesDeRegistro(), seguir: false));

    [Fact]
    public void Solo_el_rechazo_de_permiso_se_reconoce_como_tal()
    {
        Assert.True(ComandosDeRegistro.EsSoloElRechazo(Denegacion));
        Assert.True(ComandosDeRegistro.EsSoloElRechazo(Denegacion + "\n" + Denegacion));
        Assert.True(ComandosDeRegistro.EsRechazo(Denegacion));
    }

    [Fact]
    public void El_rechazo_mezclado_con_registro_no_es_solo_el_rechazo()
    {
        Assert.False(ComandosDeRegistro.EsSoloElRechazo(Denegacion + "\ninfo: escuchando en 192.0.2.4:8080"));
        Assert.False(ComandosDeRegistro.EsSoloElRechazo(string.Empty));
        Assert.False(ComandosDeRegistro.EsSoloElRechazo("info: escuchando en 192.0.2.4:8080"));
        Assert.False(ComandosDeRegistro.EsRechazo("info: escuchando en 192.0.2.4:8080"));
    }

    [Fact]
    public void El_rechazo_que_abre_el_seguimiento_se_oculta_y_cambia_el_motivo_del_cierre()
    {
        var recibidas = new List<string>();
        string? motivo = "x";
        var permiso = new ControlDeDocker.RechazoDelSeguimiento();
        var linea = permiso.Filtrar(recibidas.Add);

        linea(Denegacion);
        linea("info: escuchando en 192.0.2.4:8080");
        permiso.Cerrar(m => motivo = m)("cortado");

        Assert.Equal(["info: escuchando en 192.0.2.4:8080"], recibidas);
        Assert.Contains(ComandosDeRegistro.DockerNecesitaSudo, motivo);
    }

    [Fact]
    public void Una_denegacion_que_llega_despues_del_contenido_es_registro_del_contenedor()
    {
        var recibidas = new List<string>();
        string? motivo = null;
        var permiso = new ControlDeDocker.RechazoDelSeguimiento();
        var linea = permiso.Filtrar(recibidas.Add);

        linea("info: arrancando");
        linea(Denegacion);
        permiso.Cerrar(m => motivo = m)("el contenedor se detuvo");

        Assert.Equal(["info: arrancando", Denegacion], recibidas);
        Assert.Equal("el contenedor se detuvo", motivo);
    }
}
