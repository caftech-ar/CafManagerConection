using CafManagerConection.Platform;

namespace CafManagerConection.Platform.Tests;

public sealed class DetalleDeContenedorTests
{
    private const string Salida = """
        cmc:resumen
        ["/inventario-api","registry.example/inventario-api:2.14","running",3,"2026-08-23T11:04:18.442Z","unless-stopped","/app","dotnet",["Inventario.Api.dll"],"9f2c1d4e8a7b3c5d6e0f1a2b3c4d5e6f7a8b9c0d1e2f3a4b5c6d7e8f9a0b1c2d","sha256:1a2b3c4d5e6f7a8b9c0d1e2f3a4b5c6d7e8f9a0b1c2d3e4f5a6b7c8d9e0f1a2b","2026-08-20T09:15:00.000Z"]
        cmc:salud
        healthy
        cmc:compose
        inventario|api
        cmc:redes
        inventario_default -> 192.0.2.4
        bridge
        cmc:puertos
        8080/tcp -> 0.0.0.0:18080
        8080/tcp -> [::]:18080
        cmc:volumenes
        /srv/inventario/config -> /app/config (rw)
        /var/log/inventario -> /app/logs (rw)
        cmc:registro
        warn: no se pudo resolver el host de correo
        info: escuchando en 0.0.0.0:8080
        cmc:consumo
        2.47%|486.3MiB / 2GiB|23.75%|1.2GB / 340MB|0B / 12.3MB|31
        """;

    private static DetalleDeContenedor Leer(string salida = Salida) =>
        DetalleDeContenedor.Interpretar("inventario-api", salida);

    [Fact]
    public void Se_lee_el_resumen()
    {
        var d = Leer();

        Assert.Equal("inventario-api", d.Nombre);
        Assert.Equal("registry.example/inventario-api:2.14", d.Imagen);
        Assert.Equal("running", d.Estado);
        Assert.Equal("healthy", d.Salud);
        Assert.Equal("unless-stopped", d.Politica);
        Assert.Equal("/app", d.Directorio);
        Assert.Equal("dotnet Inventario.Api.dll", d.Comando);
    }

    [Fact]
    public void Al_nombre_se_le_saca_la_barra_de_docker() =>
        Assert.Equal("inventario-api", Leer().Nombre);

    [Fact]
    public void Se_leen_los_reinicios() => Assert.Equal(3, Leer().Reinicios);

    [Fact]
    public void Se_lee_desde_cuando_corre()
    {
        var d = Leer();

        Assert.NotNull(d.Desde);
        Assert.Equal(2026, d.Desde!.Value.Year);
        Assert.NotNull(d.Uptime);
    }

    [Fact]
    public void Sin_chequeo_de_salud_no_se_muestra_la_cadena_de_docker()
    {
        var d = Leer(Salida.Replace(
            "cmc:salud\nhealthy", "cmc:salud\n<no value>", StringComparison.Ordinal));

        Assert.Null(d.Salud);
        Assert.Equal("running", d.Estado);
    }

    [Fact]
    public void Sin_politica_de_reinicio_queda_nula()
    {
        var d = Leer(Salida.Replace("\"unless-stopped\"", "\"no\"", StringComparison.Ordinal));

        Assert.Null(d.Politica);
    }

    [Fact]
    public void Se_lee_el_consumo()
    {
        var d = Leer();

        Assert.Equal("2.47%", d.Cpu);
        Assert.Equal("486.3MiB / 2GiB", d.Memoria);
        Assert.Equal("23.75%", d.MemoriaPorcentaje);
        Assert.Equal("1.2GB / 340MB", d.Red);
        Assert.Equal("0B / 12.3MB", d.Disco);
        Assert.Equal("31", d.Procesos);
    }

    [Fact]
    public void Se_leen_los_puertos()
    {
        var puertos = Leer().Puertos;

        Assert.Equal(2, puertos.Count);
        Assert.Contains("8080/tcp -> 0.0.0.0:18080", puertos);
    }

    [Fact]
    public void Se_leen_los_volumenes()
    {
        var volumenes = Leer().Volumenes;

        Assert.Equal(2, volumenes.Count);
        Assert.Contains("/srv/inventario/config -> /app/config (rw)", volumenes);
    }

    [Fact]
    public void Se_lee_el_registro()
    {
        var registro = Leer().Registro;

        Assert.Contains("escuchando en 0.0.0.0:8080", registro, StringComparison.Ordinal);
        Assert.Contains("no se pudo resolver", registro, StringComparison.Ordinal);
    }

    [Fact]
    public void Sin_puertos_el_resto_de_la_ficha_sigue()
    {
        var sinPuertos = Salida.Replace(
            "8080/tcp -> 0.0.0.0:18080\n8080/tcp -> [::]:18080\n",
            string.Empty,
            StringComparison.Ordinal);

        var d = DetalleDeContenedor.Interpretar("inventario-api", sinPuertos);

        Assert.Empty(d.Puertos);
        Assert.Equal("running", d.Estado);
        Assert.Equal("2.47%", d.Cpu);
    }

    [Fact]
    public void Una_salida_vacia_no_rompe()
    {
        var d = DetalleDeContenedor.Interpretar("x", string.Empty);

        Assert.False(d.TieneAlgo);
        Assert.Empty(d.Puertos);
        Assert.Empty(d.Volumenes);
        Assert.Null(d.Desde);
    }

    [Fact]
    public void Una_salida_sin_marcas_no_rompe()
    {
        var d = DetalleDeContenedor.Interpretar("x", "bash: docker: command not found");

        Assert.False(d.TieneAlgo);
    }

    [Fact]
    public void Tolera_CRLF_igual_que_LF()
    {
        var crlf = Salida.ReplaceLineEndings("\n").Replace("\n", "\r\n");

        var d = DetalleDeContenedor.Interpretar("inventario-api", crlf);
        var esperado = Leer();

        Assert.Equal(esperado.Nombre, d.Nombre);
        Assert.Equal(esperado.Imagen, d.Imagen);
        Assert.Equal(esperado.Estado, d.Estado);
        Assert.Equal(esperado.Politica, d.Politica);
        Assert.Equal(esperado.Comando, d.Comando);
        Assert.Equal(esperado.Puertos, d.Puertos);
        Assert.Equal(esperado.Volumenes, d.Volumenes);
        Assert.Equal(esperado.Cpu, d.Cpu);
        Assert.Equal(esperado.Memoria, d.Memoria);
    }

    [Fact]
    public void Con_datos_dice_que_tiene_algo() => Assert.True(Leer().TieneAlgo);

    [Theory]
    [InlineData("inventario-api", true)]
    [InlineData("redis", true)]
    [InlineData("proyecto_web.1", true)]
    [InlineData("a1b2c3d4e5f6", true)]
    [InlineData("api; rm -rf /", false)]
    [InlineData("api && whoami", false)]
    [InlineData("$(whoami)", false)]
    [InlineData("api`id`", false)]
    [InlineData("-flag", false)]
    [InlineData(".oculto", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Solo_se_aceptan_nombres_de_contenedor(string? nombre, bool esperado) =>
        Assert.Equal(esperado, ControlDeDocker.EsNombreValido(nombre));

    [Theory]
    [InlineData("    api")]
    [InlineData("  inventario-web")]
    [InlineData("api ")]
    public void Un_nombre_con_sangria_no_es_un_contenedor(string mostrado) =>
        Assert.False(ControlDeDocker.EsNombreValido(mostrado));

    [Theory]
    [InlineData("inventario_inventario-api_1")]
    [InlineData("inventario-inventario-api-1")]
    [InlineData("proyecto_db_1")]
    public void El_nombre_real_de_compose_es_valido(string real) =>
        Assert.True(ControlDeDocker.EsNombreValido(real));


    [Fact]
    public void El_identificador_se_corta_a_doce() =>
        Assert.Equal("9f2c1d4e8a7b", Leer().Id);

    [Fact]
    public void El_digest_va_sin_el_prefijo_del_algoritmo() =>
        Assert.Equal("1a2b3c4d5e6f", Leer().Digest);

    [Fact]
    public void La_fecha_de_creacion_se_interpreta() =>
        Assert.Equal(
            new DateTimeOffset(2026, 8, 20, 9, 15, 0, TimeSpan.Zero),
            Leer().Creado);

    [Fact]
    public void El_proyecto_y_el_servicio_de_compose_se_leen()
    {
        var d = Leer();

        Assert.Equal("inventario", d.Proyecto);
        Assert.Equal("api", d.Servicio);
    }

    [Fact]
    public void Las_redes_se_listan_con_su_direccion_cuando_la_hay()
    {
        var redes = Leer().Redes;

        Assert.Equal(2, redes.Count);
        Assert.Contains("inventario_default -> 192.0.2.4", redes);
        Assert.Contains("bridge", redes);
    }

    [Fact]
    public void Sin_etiquetas_de_compose_los_campos_quedan_vacios()
    {
        const string suelto = """
            cmc:resumen
            ["/redis","redis:7","running",0,"2026-08-23T11:04:18.442Z","no","/data","redis-server",[],"abc123def456789","sha256:ffee","2026-08-01T00:00:00.000Z"]
            cmc:salud
            cmc:compose
            |
            cmc:registro
            """;

        var d = DetalleDeContenedor.Interpretar("redis", suelto);

        Assert.Null(d.Proyecto);
        Assert.Null(d.Servicio);
        Assert.Null(d.Salud);
        Assert.Equal("abc123def456", d.Id);
    }

    /// <remarks>
    /// docker inspect aborta la plantilla entera si un campo no existe, en vez de dejarlo vacío:
    /// <c>template parsing error: ... at &lt;.State.Health.Status&gt;: map has no entry for key "Health"</c>.
    /// </remarks>
    [Fact]
    public void Un_contenedor_sin_healthcheck_no_pierde_el_resto_de_la_ficha()
    {
        const string sinSalud = """
            cmc:resumen
            ["/catalogo-frontend-1","catalogo-frontend:latest","running",0,"2026-08-31T20:11:05.120Z","unless-stopped","","nginx",["-g","daemon off;"],"7c1d2e3f4a5b6c7d8e9f0a1b2c3d4e5f6a7b8c9d0e1f2a3b4c5d6e7f8a9b0c1d","sha256:9f8e7d6c5b4a39281706f5e4d3c2b1a09f8e7d6c5b4a39281706f5e4d3c2b1a0","2026-08-30T18:00:00.000Z"]
            cmc:salud
            cmc:compose
            catalogo|frontend
            cmc:redes
            catalogo_default -> 192.0.2.3
            cmc:puertos
            80/tcp -> 0.0.0.0:8089
            cmc:volumenes
            cmc:registro
            192.0.2.1 - - [31/Aug/2026:23:11:52 +0000] "POST /api/v1/firmantes/consulta HTTP/1.1" 200 15046
            cmc:consumo
            0.03%|12.4MiB / 1.94GiB|0.62%|1.5MB / 8.2MB|0B / 4.1kB|3
            """;

        var d = DetalleDeContenedor.Interpretar("catalogo-frontend-1", sinSalud);

        Assert.Equal("catalogo-frontend:latest", d.Imagen);
        Assert.Equal("running", d.Estado);
        Assert.Equal("7c1d2e3f4a5b", d.Id);
        Assert.Equal("9f8e7d6c5b4a", d.Digest);
        Assert.Equal("unless-stopped", d.Politica);
        Assert.Equal("nginx -g daemon off;", d.Comando);
        Assert.Equal("catalogo", d.Proyecto);
        Assert.Equal("frontend", d.Servicio);
        Assert.Contains("catalogo_default -> 192.0.2.3", d.Redes);
        Assert.Contains("80/tcp -> 0.0.0.0:8089", d.Puertos);
        Assert.NotEmpty(d.Registro);
        Assert.Equal("0.03%", d.Cpu);

        Assert.Null(d.Salud);
    }

    [Fact]
    public void Un_tramo_vacio_no_arrastra_a_los_demas()
    {
        const string sinVolumenes = """
            cmc:resumen
            ["/web","nginx:latest","running",0,"2026-08-31T20:11:05.120Z","no","","nginx",null,"aabbccddeeff0011","sha256:112233445566","2026-08-30T18:00:00.000Z"]
            cmc:volumenes
            cmc:puertos
            80/tcp -> 0.0.0.0:8089
            """;

        var d = DetalleDeContenedor.Interpretar("web", sinVolumenes);

        Assert.Empty(d.Volumenes);
        Assert.Equal("nginx:latest", d.Imagen);
        Assert.Single(d.Puertos);
    }


    [Fact]
    public void Un_registro_vacio_pero_leido_se_distingue_de_uno_que_no_se_pudo_leer()
    {
        const string conMarcaVacia = """
            cmc:resumen
            ["/redis","redis:7","running",0,"2026-08-23T11:04:18.442Z","no","/data","redis-server",null,"aabbccddeeff0011","sha256:112233445566","2026-08-01T00:00:00.000Z"]
            cmc:registro
            cmc:consumo
            0.00%|1MiB / 2GiB|0.05%|0B / 0B|0B / 0B|1
            """;

        const string sinMarca = """
            cmc:resumen
            ["/redis","redis:7","running",0,"2026-08-23T11:04:18.442Z","no","/data","redis-server",null,"aabbccddeeff0011","sha256:112233445566","2026-08-01T00:00:00.000Z"]
            """;

        var leido = DetalleDeContenedor.Interpretar("redis", conMarcaVacia);
        var noLeido = DetalleDeContenedor.Interpretar("redis", sinMarca);

        Assert.True(leido.RegistroLeido);
        Assert.Empty(leido.Registro);

        Assert.False(noLeido.RegistroLeido);
    }

    [Fact]
    public void Un_registro_con_lineas_queda_marcado_como_leido() =>
        Assert.True(Leer().RegistroLeido);

    private const string Terminado = """
        cmc:resumen
        ["/inventario-db","registry.example/inventario-db:3.2","exited",0,"2026-08-23T11:04:18.442Z","no","/data","postgres",["-c","shared_buffers=256MB"],"aaaa1111bbbb2222cccc3333dddd4444eeee5555ffff6666aaaa1111bbbb2222","sha256:1a2b3c4d5e6f7a8b9c0d1e2f3a4b5c6d7e8f9a0b1c2d3e4f5a6b7c8d9e0f1a2b","2026-08-20T09:15:00.000Z"]
        cmc:salud
        cmc:chequeo

        [3,1,"curl: (7) Failed to connect to 192.0.2.7 port 8080"]
        cmc:terminacion
        [137,true,"2026-08-23T14:00:00.000Z",""]
        cmc:limites
        [2147483648,1500000000]
        cmc:registro
        cmc:consumo
        """;

    private static DetalleDeContenedor LeerTerminado(string salida = Terminado) =>
        DetalleDeContenedor.Interpretar("inventario-db", salida);

    private static readonly DateTimeOffset DosHorasDespues = new(2026, 8, 23, 16, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Un_comando_con_tuberia_no_corre_el_identificador_ni_el_digest_ni_la_fecha()
    {
        var d = Leer(Salida.Replace(
            "\"dotnet\",[\"Inventario.Api.dll\"]",
            "\"sh\",[\"-c\",\"nginx -g 'daemon off;' | tee /var/log/n.log\"]",
            StringComparison.Ordinal));

        Assert.Equal("sh -c nginx -g 'daemon off;' | tee /var/log/n.log", d.Comando);
        Assert.Equal("9f2c1d4e8a7b", d.Id);
        Assert.Equal("1a2b3c4d5e6f", d.Digest);
        Assert.Equal(new DateTimeOffset(2026, 8, 20, 9, 15, 0, TimeSpan.Zero), d.Creado);
    }

    [Fact]
    public void Un_comando_con_saltos_de_linea_no_pierde_el_identificador_ni_el_digest_ni_la_fecha()
    {
        var d = Leer(Salida.Replace(
            "\"Inventario.Api.dll\"",
            "\"echo a\\necho b\"",
            StringComparison.Ordinal));

        Assert.Equal("dotnet echo a\necho b", d.Comando);
        Assert.Equal("9f2c1d4e8a7b", d.Id);
        Assert.Equal("1a2b3c4d5e6f", d.Digest);
        Assert.NotNull(d.Creado);
    }

    [Fact]
    public void Un_valor_con_la_cadena_de_docker_se_omite()
    {
        var d = Leer(Salida.Replace("\"/app\"", "\"<no value>\"", StringComparison.Ordinal));

        Assert.Null(d.Directorio);
        Assert.Equal("running", d.Estado);
    }

    [Fact]
    public void Un_contenedor_terminado_por_falta_de_memoria_dice_codigo_causa_y_hace_cuanto()
    {
        var d = LeerTerminado();

        Assert.Equal(137, d.CodigoDeSalida);
        Assert.True(d.SinMemoria);
        Assert.Equal(
            "terminó con código 137 (sin memoria) hace 2 h", d.FraseDeSalida(DosHorasDespues));
    }

    [Fact]
    public void Un_contenedor_terminado_sin_falta_de_memoria_no_lo_dice()
    {
        var d = LeerTerminado(Terminado.Replace("[137,true,", "[1,false,", StringComparison.Ordinal));

        Assert.Equal("terminó con código 1 hace 2 h", d.FraseDeSalida(DosHorasDespues));
    }

    [Fact]
    public void Con_mas_de_un_dia_la_frase_dice_la_fecha_en_lugar_del_hace()
    {
        var d = LeerTerminado();

        var frase = d.FraseDeSalida(DosHorasDespues.AddDays(3));

        Assert.Equal(
            $"terminó con código 137 (sin memoria) el {d.Finalizado!.Value.ToLocalTime():dd/MM/yyyy HH:mm}",
            frase);
    }

    [Fact]
    public void Un_contenedor_detenido_no_tiene_tiempo_de_actividad()
    {
        var d = LeerTerminado();

        Assert.False(d.EstaCorriendo);
        Assert.NotNull(d.Desde);
        Assert.Null(d.Uptime);
    }

    [Fact]
    public void Un_contenedor_corriendo_no_dice_como_termino()
    {
        var d = Leer();

        Assert.True(d.EstaCorriendo);
        Assert.Null(d.FraseDeSalida(DateTimeOffset.UtcNow));
    }

    [Fact]
    public void Un_contenedor_que_nunca_corrio_no_dice_como_termino()
    {
        var d = LeerTerminado(Terminado
            .Replace("\"exited\"", "\"created\"", StringComparison.Ordinal)
            .Replace(
                "[137,true,\"2026-08-23T14:00:00.000Z\"",
                "[0,false,\"0001-01-01T00:00:00Z\"",
                StringComparison.Ordinal));

        Assert.Null(d.Finalizado);
        Assert.Null(d.FraseDeSalida(DosHorasDespues));
    }

    [Fact]
    public void El_error_del_estado_se_lee()
    {
        var d = LeerTerminado(Terminado.Replace(
            "[137,true,\"2026-08-23T14:00:00.000Z\",\"\"]",
            "[128,false,\"2026-08-23T14:00:00.000Z\",\"OCI runtime create failed\"]",
            StringComparison.Ordinal));

        Assert.Equal("OCI runtime create failed", d.ErrorDelEstado);
    }

    [Fact]
    public void Los_limites_de_memoria_y_de_cpu_se_leen()
    {
        var d = LeerTerminado();

        Assert.Equal(2_147_483_648L, d.LimiteDeMemoria);
        Assert.Equal(1.5, d.LimiteDeCpu);
    }

    [Fact]
    public void Un_limite_en_cero_es_sin_limite()
    {
        var d = LeerTerminado(Terminado.Replace("[2147483648,1500000000]", "[0,0]", StringComparison.Ordinal));

        Assert.Equal(0L, d.LimiteDeMemoria);
        Assert.Equal(0.0, d.LimiteDeCpu);
    }

    [Fact]
    public void Si_los_limites_no_se_leyeron_quedan_sin_leer()
    {
        var d = Leer();

        Assert.Null(d.LimiteDeMemoria);
        Assert.Null(d.LimiteDeCpu);
    }

    [Fact]
    public void El_ultimo_chequeo_de_salud_se_lee_con_su_racha()
    {
        var d = LeerTerminado();

        Assert.Equal(3, d.RachaDeFallos);
        Assert.Equal(1, d.CodigoDelChequeo);
        Assert.Equal("curl: (7) Failed to connect to 192.0.2.7 port 8080", d.SalidaDelChequeo);
        Assert.Equal(
            "falló 3 veces seguidas · código 1 · curl: (7) Failed to connect to 192.0.2.7 port 8080",
            d.FraseDelChequeo());
    }

    [Fact]
    public void Con_varios_chequeos_se_toma_el_ultimo()
    {
        var d = LeerTerminado(Terminado.Replace(
            "[3,1,\"curl: (7) Failed to connect to 192.0.2.7 port 8080\"]",
            "[2,1,\"primero\"]\n[3,1,\"ultimo\"]",
            StringComparison.Ordinal));

        Assert.Equal("ultimo", d.SalidaDelChequeo);
    }

    [Fact]
    public void Sin_chequeo_de_salud_no_hay_frase_de_chequeo()
    {
        var d = Leer();

        Assert.Null(d.CodigoDelChequeo);
        Assert.Null(d.FraseDelChequeo());
        Assert.Equal("healthy", d.Salud);
    }

    [Fact]
    public void La_salida_del_chequeo_se_acota_a_trescientos_caracteres()
    {
        var larga = new string('x', 500);

        var d = LeerTerminado(Terminado.Replace(
            "curl: (7) Failed to connect to 192.0.2.7 port 8080", larga, StringComparison.Ordinal));

        Assert.Equal(300, d.SalidaDelChequeo!.Length);
    }

    [Fact]
    public void Un_chequeo_sin_salida_dice_solo_el_codigo()
    {
        var d = LeerTerminado(Terminado.Replace(
            "[3,1,\"curl: (7) Failed to connect to 192.0.2.7 port 8080\"]",
            "[1,0,\"\"]",
            StringComparison.Ordinal));

        Assert.Equal("falló la última vez · código 0", d.FraseDelChequeo());
    }
}
