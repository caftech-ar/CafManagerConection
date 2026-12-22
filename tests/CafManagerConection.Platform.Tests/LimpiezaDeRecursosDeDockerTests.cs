using CafManagerConection.Platform;
using CafManagerConection.UseCases.Abstractions;

namespace CafManagerConection.Platform.Tests;

public sealed class LimpiezaDeRecursosDeDockerTests
{
    private const string Anonimo = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";

    private const string Detalle = """
        cmc:detalle
        {"Images":[{"Containers":"0","CreatedAt":"2026-10-01 09:00:00 -0300 -03","ID":"aaaaaaaaaaaa","Repository":"registry.example.com:5000/team/api","Size":"120MB","Tag":"2.1"},{"Containers":"0","CreatedAt":"2026-10-01 09:00:00 -0300 -03","ID":"sha256:bbbbbbbbbbbb2222","Repository":"<none>","Size":"120MB","Tag":"<none>"},{"Containers":"0","CreatedAt":"2026-10-01 09:00:00 -0300 -03","ID":"cccccccccccc","Repository":"miapp/web","Size":"120MB","Tag":"<none>"},{"Containers":"2","CreatedAt":"2026-11-02 10:00:00 -0300 -03","ID":"dddddddddddd","Repository":"miapp/web","Size":"360MB","Tag":"v1"}],"Containers":[],"Volumes":[{"Name":"miapp_datos","Links":"0","Size":"1GB","Labels":"com.docker.compose.project=miapp"},{"Name":"0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef","Links":"0","Size":"1.5GB","Labels":""},{"Name":"propio","Links":"1","Size":"1MB","Labels":""}],"BuildCache":[]}
        """;

    private static List<RecursoDeDocker> Leer() =>
        [.. RecursosDeDockerParser.Parse(Detalle, string.Empty).Recursos];

    private static RecursoDeDocker Imagen(string identificador, UsoDeRecurso uso = UsoDeRecurso.SinUso) =>
        new(ClaseDeRecurso.Imagen, "imagen", "0 contenedor(es)", 1, uso, identificador);

    private static RecursoDeDocker Volumen(string identificador, string? proyecto = null) =>
        new(ClaseDeRecurso.Volumen, "volumen", "0 contenedor(es)", 1, UsoDeRecurso.SinUso, identificador, proyecto);

    [Fact]
    public void Una_imagen_con_etiqueta_lleva_su_referencia_completa()
    {
        var imagen = Leer().Single(r => r.Identificador == "registry.example.com:5000/team/api:2.1");

        Assert.Equal(ClaseDeRecurso.Imagen, imagen.Clase);
        Assert.Equal(UsoDeRecurso.SinUso, imagen.Uso);
    }

    [Fact]
    public void Una_imagen_sin_etiqueta_lleva_su_identificador_sin_el_prefijo_del_algoritmo() =>
        Assert.Contains(Leer(), r => r.Clase == ClaseDeRecurso.Imagen && r.Identificador == "bbbbbbbbbbbb2222");

    [Fact]
    public void Una_imagen_con_repositorio_y_sin_etiqueta_lleva_su_identificador()
    {
        var porDigest = Leer().Single(r => r.Identificador == "cccccccccccc");

        Assert.Equal("miapp/web", porDigest.Nombre);
    }

    [Fact]
    public void El_nombre_que_se_muestra_no_cambia()
    {
        var nombres = Leer().Where(r => r.Clase == ClaseDeRecurso.Imagen).Select(r => r.Nombre).ToList();

        Assert.Contains("sin etiqueta bbbbbbbbbbbb", nombres);
        Assert.Contains("miapp/web:v1", nombres);
    }

    [Fact]
    public void Un_volumen_anonimo_lleva_su_nombre_completo_aunque_se_muestre_recortado()
    {
        var anonimo = Leer().Single(r => r.Identificador == Anonimo);

        Assert.Equal($"{Anonimo[..12]}… (anónimo)", anonimo.Nombre);
    }

    [Fact]
    public void Un_volumen_de_compose_lleva_su_proyecto()
    {
        var volumen = Leer().Single(r => r.Identificador == "miapp_datos");

        Assert.Equal("miapp", volumen.ProyectoDeCompose);
        Assert.Null(Leer().Single(r => r.Identificador == "propio").ProyectoDeCompose);
    }

    [Theory]
    [InlineData("miapp/web:v1", "docker image rm 'miapp/web:v1'")]
    [InlineData("registry.example.com:5000/team/api:2.1", "docker image rm 'registry.example.com:5000/team/api:2.1'")]
    [InlineData("0123456789ab", "docker image rm '0123456789ab'")]
    public void El_comando_de_una_imagen_la_nombra_por_su_identificador_real(string identificador, string esperado) =>
        Assert.Equal(esperado, ComandosDeLimpieza.Armar(Imagen(identificador)));

    [Fact]
    public void El_comando_de_un_volumen_lo_nombra_por_su_nombre_completo() =>
        Assert.Equal($"docker volume rm '{Anonimo}'", ComandosDeLimpieza.Armar(Volumen(Anonimo)));

    [Theory]
    [InlineData("api; rm -rf /")]
    [InlineData("api && whoami")]
    [InlineData("$(whoami)")]
    [InlineData("api`id`")]
    [InlineData("-f")]
    [InlineData("--force")]
    [InlineData("api web")]
    [InlineData("")]
    [InlineData(null)]
    public void Un_identificador_invalido_no_arma_ningun_comando(string? identificador)
    {
        Assert.Null(ComandosDeLimpieza.Armar(Imagen(identificador!)));
        Assert.Null(ComandosDeLimpieza.Armar(Volumen(identificador!)));
        Assert.NotNull(ComandosDeLimpieza.Validar(Imagen(identificador!)));
    }

    [Fact]
    public void Un_volumen_no_acepta_la_barra_ni_los_dos_puntos_de_una_imagen()
    {
        Assert.Null(ComandosDeLimpieza.Armar(Volumen("miapp/datos")));
        Assert.Null(ComandosDeLimpieza.Armar(Volumen("miapp:datos")));
    }

    [Fact]
    public void Lo_que_se_usa_no_se_borra()
    {
        var enUso = Imagen("miapp/web:v1", UsoDeRecurso.EnUso);

        Assert.Null(ComandosDeLimpieza.Armar(enUso));
        Assert.Contains("se está usando", ComandosDeLimpieza.Validar(enUso), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(ClaseDeRecurso.Contenedor)]
    [InlineData(ClaseDeRecurso.Red)]
    [InlineData(ClaseDeRecurso.Cache)]
    public void Solo_se_borran_imagenes_y_volumenes(ClaseDeRecurso clase)
    {
        var recurso = new RecursoDeDocker(clase, "x", string.Empty, null, UsoDeRecurso.SinUso, "x");

        Assert.Null(ComandosDeLimpieza.Armar(recurso));
    }

    [Fact]
    public void La_confirmacion_de_un_volumen_lista_el_volumen_el_comando_y_avisa_que_es_irreversible()
    {
        var recurso = Volumen("miapp_datos");
        var comando = ComandosDeLimpieza.Armar(recurso)!;

        var texto = ComandosDeLimpieza.Confirmacion(recurso, comando, "192.0.2.10");

        Assert.Contains("«miapp_datos»", texto, StringComparison.Ordinal);
        Assert.Contains(comando, texto, StringComparison.Ordinal);
        Assert.Contains("irreversible", texto, StringComparison.Ordinal);
        Assert.Contains("192.0.2.10", texto, StringComparison.Ordinal);
        Assert.DoesNotContain("stack", texto, StringComparison.Ordinal);
    }

    [Fact]
    public void La_confirmacion_de_un_volumen_de_compose_avisa_que_sin_uso_puede_ser_un_stack_apagado()
    {
        var recurso = Volumen("miapp_datos", proyecto: "miapp");

        var texto = ComandosDeLimpieza.Confirmacion(recurso, ComandosDeLimpieza.Armar(recurso)!, "192.0.2.10");

        Assert.Contains("«miapp»", texto, StringComparison.Ordinal);
        Assert.Contains("stack está apagado", texto, StringComparison.Ordinal);
    }

    [Fact]
    public void La_confirmacion_de_una_imagen_muestra_el_comando_y_el_elemento_exacto()
    {
        var recurso = Imagen("miapp/web:v0");
        var comando = ComandosDeLimpieza.Armar(recurso)!;

        var texto = ComandosDeLimpieza.Confirmacion(recurso, comando, "192.0.2.10");

        Assert.Contains("«miapp/web:v0»", texto, StringComparison.Ordinal);
        Assert.Contains(comando, texto, StringComparison.Ordinal);
    }

    [Fact]
    public void La_confirmacion_de_la_cache_muestra_el_comando()
    {
        var texto = ComandosDeLimpieza.ConfirmacionDeLaCache("192.0.2.10");

        Assert.Contains(ComandosDeLimpieza.LimpiarCache, texto, StringComparison.Ordinal);
        Assert.Equal("docker builder prune --all --force", ComandosDeLimpieza.LimpiarCache);
    }

    [Fact]
    public async Task Borrar_una_imagen_corre_el_comando_con_sudo_y_el_tiempo_propio()
    {
        var ejecutor = new Ejecutor(salida: "Untagged: miapp/web:v0");
        var control = new ControlDeDocker(ejecutor, timeoutSeconds: 10);

        var r = await control.BorrarRecursoAsync(Imagen("miapp/web:v0"));

        var llamada = Assert.Single(ejecutor.Llamadas);
        Assert.Equal("docker image rm 'miapp/web:v0'", llamada.Comando);
        Assert.True(llamada.ConSudo);
        Assert.True(llamada.Tiempo >= 60);
        Assert.True(r.Success);
        Assert.Equal("Untagged: miapp/web:v0", r.Value);
    }

    [Fact]
    public async Task Un_recurso_invalido_se_rechaza_sin_ejecutar_nada()
    {
        var ejecutor = new Ejecutor();
        var control = new ControlDeDocker(ejecutor);

        var r = await control.BorrarRecursoAsync(Volumen("x; reboot"));

        Assert.False(r.Success);
        Assert.Contains("No se envió nada", r.Error, StringComparison.Ordinal);
        Assert.Empty(ejecutor.Llamadas);
    }

    [Fact]
    public async Task Limpiar_la_cache_corre_el_comando_de_la_cache()
    {
        var ejecutor = new Ejecutor(salida: "Total:\t1.2GB");
        var control = new ControlDeDocker(ejecutor);

        var r = await control.LimpiarCacheAsync();

        var llamada = Assert.Single(ejecutor.Llamadas);
        Assert.Equal(ComandosDeLimpieza.LimpiarCache, llamada.Comando);
        Assert.True(llamada.ConSudo);
        Assert.True(r.Success);
    }

    [Fact]
    public async Task Si_docker_falla_el_error_llega_tal_como_salio()
    {
        var ejecutor = new Ejecutor(exito: false, error: "Error response from daemon: volume is in use");
        var control = new ControlDeDocker(ejecutor);

        var r = await control.BorrarRecursoAsync(Volumen("miapp_datos"));

        Assert.False(r.Success);
        Assert.Equal("Error response from daemon: volume is in use", r.Error);
    }

    [Fact]
    public async Task Un_tiempo_agotado_aclara_que_la_limpieza_pudo_terminar_igual()
    {
        var ejecutor = new Ejecutor(exito: false, error: "El comando excedió los 300 s.");
        var control = new ControlDeDocker(ejecutor);

        var r = await control.LimpiarCacheAsync();

        Assert.Contains("pudo haber terminado igual", r.Error, StringComparison.Ordinal);
    }

    /// <summary>Un ejecutor que anota cada llamada y contesta lo que se le indicó.</summary>
    private sealed class Ejecutor(bool exito = true, string salida = "", string error = "")
        : IEjecutorConPrivilegios
    {
        public List<(string Comando, int Tiempo, bool ConSudo)> Llamadas { get; } = [];

        /// <inheritdoc />
        public Task<(bool Success, string Output, string Error)> RunAsync(
            string command, int timeoutSeconds, CancellationToken ct = default)
        {
            Llamadas.Add((command, timeoutSeconds, false));
            return Task.FromResult((exito, salida, error));
        }

        /// <inheritdoc />
        public Task<(bool Success, string Output, string Error)> RunWithSudoAsync(
            string command, int timeoutSeconds, CancellationToken ct = default)
        {
            Llamadas.Add((command, timeoutSeconds, true));
            return Task.FromResult((exito, salida, error));
        }
    }
}
