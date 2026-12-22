using CafManagerConection.Platform;

namespace CafManagerConection.Platform.Tests;

public sealed class DiagnosticosDeNginxTests
{
    private const string Salida = """
        nginx: the configuration file /etc/nginx/nginx.conf syntax is ok
        nginx: [warn] conflicting server name "app.example.com" on 0.0.0.0:80, ignored
        nginx: [emerg] unexpected ";" in /etc/nginx/sites-enabled/app.conf:12
        nginx: [alert] could not open error log file
        nginx: [emerg] unexpected ";" in /etc/nginx/sites-enabled/app.conf:12
        nginx: configuration file /etc/nginx/nginx.conf test failed
        """;

    private static InventoryResult<LecturaDeNginx> Lectura(
        OrigenDeNginx origen,
        IReadOnlyList<DiagnosticoDeNginx>? diagnosticos = null,
        FuenteDeLecturaDeNginx fuente = FuenteDeLecturaDeNginx.NginxT,
        int archivos = 0) =>
        InventoryResult<LecturaDeNginx>.Ok(
            new LecturaDeNginx(ConfiguracionDeNginx.Vacia, diagnosticos ?? [], fuente, archivos, origen));

    private static string[] Lineas(string? aviso) =>
        Assert.IsType<string>(aviso).Split(Environment.NewLine);

    [Fact]
    public void Se_extraen_las_lineas_de_emergencia_alerta_advertencia_y_prueba_fallida()
    {
        var diagnosticos = DiagnosticosDeNginx.Extraer(Salida);

        Assert.Equal(new[] { "warn", "emerg", "alert", "test failed" }, diagnosticos.Select(d => d.Nivel));
    }

    [Fact]
    public void Una_linea_repetida_se_cuenta_una_vez()
    {
        var emergencias = DiagnosticosDeNginx.Extraer(Salida).Where(d => d.Nivel == "emerg");

        Assert.Single(emergencias);
    }

    [Fact]
    public void El_archivo_y_la_linea_salen_del_final_del_mensaje()
    {
        var emergencia = DiagnosticosDeNginx.Extraer(Salida).Single(d => d.Nivel == "emerg");

        Assert.Equal("unexpected \";\"", emergencia.Mensaje);
        Assert.Equal("/etc/nginx/sites-enabled/app.conf", emergencia.Archivo);
        Assert.Equal(12, emergencia.Linea);
    }

    [Fact]
    public void Un_mensaje_sin_archivo_ni_linea_los_deja_vacios()
    {
        var advertencia = DiagnosticosDeNginx.Extraer(Salida).Single(d => d.Nivel == "warn");

        Assert.Null(advertencia.Archivo);
        Assert.Null(advertencia.Linea);
        Assert.Contains("conflicting server name", advertencia.Mensaje);
    }

    [Fact]
    public void La_prueba_fallida_trae_el_archivo_de_configuracion()
    {
        var fallida = DiagnosticosDeNginx.Extraer(Salida).Single(d => d.Nivel == "test failed");

        Assert.Equal("/etc/nginx/nginx.conf", fallida.Archivo);
        Assert.True(fallida.EsFalla);
    }

    [Fact]
    public void Una_advertencia_no_es_una_falla()
    {
        var advertencia = DiagnosticosDeNginx.Extraer(Salida).Single(d => d.Nivel == "warn");

        Assert.False(advertencia.EsFalla);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("server {\n  listen 80;\n}")]
    [InlineData("nginx: the configuration file /etc/nginx/nginx.conf syntax is ok")]
    public void Una_salida_sin_diagnosticos_no_da_ninguno(string? salida)
    {
        Assert.Empty(DiagnosticosDeNginx.Extraer(salida));
    }

    [Fact]
    public void La_salida_con_saltos_de_linea_de_windows_se_lee_igual()
    {
        var diagnosticos = DiagnosticosDeNginx.Extraer(Salida.ReplaceLineEndings("\r\n"));

        Assert.Equal(4, diagnosticos.Count);
    }

    [Fact]
    public void El_texto_de_un_diagnostico_dice_el_nivel_el_mensaje_y_donde_ocurrio()
    {
        var diagnostico = new DiagnosticoDeNginx("emerg", "unexpected \";\"", "/etc/nginx/sites-enabled/app.conf", 12);

        Assert.Equal("[emerg] unexpected \";\" · /etc/nginx/sites-enabled/app.conf:12", diagnostico.Texto);
    }

    [Fact]
    public void Sin_nada_que_avisar_el_aviso_no_existe()
    {
        var aviso = AvisosDeNginx.Armar([(OrigenDeNginx.DelHost(ServiceState.Available), Lectura(OrigenDeNginx.DelHost(ServiceState.Available)))]);

        Assert.Null(aviso);
    }

    [Fact]
    public void Un_nginx_parado_se_explica_sobre_la_tabla()
    {
        var origen = OrigenDeNginx.DelHost(ServiceState.NotRunning);

        var aviso = AvisosDeNginx.Armar([(origen, Lectura(origen))]);

        Assert.Equal(ServerCapabilities.Explicar("nginx", ServiceState.NotRunning), aviso);
    }

    [Fact]
    public void El_estado_parado_y_la_configuracion_que_no_pasa_se_reunen_en_un_solo_aviso()
    {
        var origen = OrigenDeNginx.DelHost(ServiceState.NotRunning);
        var diagnosticos = DiagnosticosDeNginx.Extraer(Salida);

        var lineas = Lineas(AvisosDeNginx.Armar([(origen, Lectura(origen, diagnosticos))]));

        Assert.Equal(ServerCapabilities.Explicar("nginx", ServiceState.NotRunning), lineas[0]);
        Assert.Equal("La configuración no pasa nginx -t.", lineas[1]);
        Assert.Contains("[emerg] unexpected \";\" · /etc/nginx/sites-enabled/app.conf:12", lineas);
    }

    [Fact]
    public void Solo_advertencias_se_muestran_sin_decir_que_la_configuracion_no_pasa()
    {
        var origen = OrigenDeNginx.DelHost(ServiceState.Available);
        var advertencia = new DiagnosticoDeNginx("warn", "conflicting server name", null, null);

        var lineas = Lineas(AvisosDeNginx.Armar([(origen, Lectura(origen, [advertencia]))]));

        Assert.Equal("[warn] conflicting server name", Assert.Single(lineas));
    }

    [Fact]
    public void Los_diagnosticos_pasados_del_tope_se_resumen_en_una_linea()
    {
        var origen = OrigenDeNginx.DelHost(ServiceState.Available);
        var advertencias = Enumerable.Range(1, 7)
            .Select(i => new DiagnosticoDeNginx("warn", $"aviso {i}", null, null))
            .ToList();

        var lineas = Lineas(AvisosDeNginx.Armar([(origen, Lectura(origen, advertencias))]));

        Assert.Equal(6, lineas.Length);
        Assert.Equal("… y 2 diagnóstico(s) más de nginx.", lineas[^1]);
    }

    [Fact]
    public void Una_lectura_de_archivos_se_marca_como_aproximada_con_la_cantidad_de_archivos()
    {
        var origen = OrigenDeNginx.DelHost(ServiceState.Available);

        var aviso = AvisosDeNginx.Armar([(origen, Lectura(origen, fuente: FuenteDeLecturaDeNginx.Archivos, archivos: 3))]);

        Assert.Equal("lectura aproximada: nginx -T no se pudo ejecutar · 3 archivo(s) leído(s)", aviso);
    }

    [Fact]
    public void Con_varios_nginx_cada_linea_dice_de_cual_viene_y_la_que_fallo_se_incluye()
    {
        var host = OrigenDeNginx.DelHost(ServiceState.NotRunning);
        var contenedor = OrigenDeNginx.DeContenedor("proxy-1");

        var lineas = Lineas(AvisosDeNginx.Armar(
        [
            (host, Lectura(host)),
            (contenedor, InventoryResult<LecturaDeNginx>.Fail("No se pudo leer la configuración de nginx en el contenedor proxy-1: sin nginx")),
        ]));

        Assert.Equal("host: nginx está instalado pero no está corriendo.", lineas[0]);
        Assert.Equal("contenedor proxy-1: No se pudo leer la configuración de nginx en el contenedor proxy-1: sin nginx", lineas[1]);
    }

    [Fact]
    public void Las_lecturas_que_fallaron_se_pueden_dejar_fuera_del_aviso()
    {
        var contenedor = OrigenDeNginx.DeContenedor("proxy-1");

        var aviso = AvisosDeNginx.Armar([(contenedor, InventoryResult<LecturaDeNginx>.Fail("falló"))], conErrores: false);

        Assert.Null(aviso);
    }

    [Fact]
    public void El_origen_se_rotula_como_host_o_como_contenedor()
    {
        Assert.Equal("host", OrigenDeNginx.DelHost(ServiceState.Available).Rotulo);
        Assert.Equal("contenedor proxy-1", OrigenDeNginx.DeContenedor("proxy-1").Rotulo);
    }
}
