using CafManagerConection.Platform;

namespace CafManagerConection.Platform.Tests;

public sealed class RegistrosDeNginxTests
{
    private const string Cabecera = "# configuration file /etc/nginx/nginx.conf:\n";

    private static IReadOnlyList<NginxSite> Sitios(string principal, string http, params string[] servidores)
    {
        var configuracion =
            Cabecera
            + principal
            + $"\nhttp {{\n{http}\ninclude /etc/nginx/conf.d/*.conf;\n}}\n\n"
            + "# configuration file /etc/nginx/conf.d/sitios.conf:\n"
            + string.Join('\n', servidores.Select(s => $"server {{\n{s}\n}}"));

        return NginxConfigParser.Leer(configuracion).Sitios;
    }

    private static NginxSite UnSitio(string servidor, string http = "", string principal = "") =>
        Assert.Single(Sitios(principal, http, servidor));

    [Fact]
    public void Un_server_lee_su_registro_de_accesos_y_el_de_errores()
    {
        var sitio = UnSitio("""
            server_name a.example.com;
            access_log /var/log/nginx/a.access.log combined;
            error_log /var/log/nginx/a.error.log warn;
            """);

        Assert.Equal(
            [
                new RegistroDeNginx(ClaseDeRegistroDeNginx.Accesos, "/var/log/nginx/a.access.log", false),
                new RegistroDeNginx(ClaseDeRegistroDeNginx.Errores, "/var/log/nginx/a.error.log", false),
            ],
            sitio.Registros);
    }

    [Fact]
    public void Off_syslog_memory_dev_null_y_las_rutas_relativas_no_son_archivos_que_abrir()
    {
        var sitio = UnSitio("""
            server_name a.example.com;
            access_log off;
            error_log syslog:server=192.0.2.9 warn;
            """);

        Assert.Empty(sitio.Registros);

        var otros = UnSitio("""
            server_name a.example.com;
            access_log syslog:server=192.0.2.9,facility=local7 combined;
            error_log memory:32m debug;
            """);

        Assert.Empty(otros.Registros);

        var nulos = UnSitio("""
            server_name a.example.com;
            access_log /dev/null;
            error_log logs/relativo.log;
            """);

        Assert.Empty(nulos.Registros);
    }

    [Fact]
    public void Un_server_sin_registros_propios_hereda_los_de_http_y_el_error_log_del_nivel_principal()
    {
        var sitio = UnSitio(
            "server_name a.example.com;",
            "access_log /var/log/nginx/access.log;",
            "error_log /var/log/nginx/error.log warn;");

        Assert.Equal(
            [
                new RegistroDeNginx(ClaseDeRegistroDeNginx.Accesos, "/var/log/nginx/access.log", false),
                new RegistroDeNginx(ClaseDeRegistroDeNginx.Errores, "/var/log/nginx/error.log", false),
            ],
            sitio.Registros);
    }

    [Fact]
    public void El_registro_propio_pisa_al_heredado_y_access_log_off_no_hereda_el_de_http()
    {
        var propio = UnSitio(
            "server_name a.example.com;\naccess_log /var/log/nginx/a.access.log;",
            "access_log /var/log/nginx/access.log;");

        var apagado = UnSitio(
            "server_name a.example.com;\naccess_log off;",
            "access_log /var/log/nginx/access.log;");

        Assert.Equal("/var/log/nginx/a.access.log", Assert.Single(propio.Registros).Ruta);
        Assert.Empty(apagado.Registros);
    }

    [Fact]
    public void Un_error_log_en_stderr_y_un_access_log_en_stdout_son_salida_estandar()
    {
        var sitio = UnSitio("""
            server_name a.example.com;
            access_log /dev/stdout;
            error_log stderr;
            """);

        Assert.All(sitio.Registros, registro => Assert.True(registro.EsSalidaEstandar));
        Assert.Contains(sitio.Registros, r => r is { Clase: ClaseDeRegistroDeNginx.Errores, Ruta: "/dev/stderr" });
        Assert.Contains(sitio.Registros, r => r is { Clase: ClaseDeRegistroDeNginx.Accesos, Ruta: "/dev/stdout" });
    }

    [Theory]
    [InlineData("log_format vhost '$host $remote_addr \"$request\"';", "vhost", true)]
    [InlineData("log_format vhost '$server_name $remote_addr';", "vhost", true)]
    [InlineData("log_format vhost '${host} $remote_addr';", "vhost", true)]
    [InlineData("log_format vhost '$hostname $remote_addr';", "vhost", false)]
    [InlineData("log_format vhost '$remote_addr $request';", "vhost", false)]
    [InlineData("", "combined", false)]
    public void El_formato_nombra_al_dominio_sólo_si_incluye_host_o_server_name(
        string formato, string nombre, bool nombraAlDominio)
    {
        var sitio = UnSitio(
            $"server_name a.example.com;\naccess_log /var/log/nginx/access.log {nombre};", formato);

        Assert.Equal(nombraAlDominio, Assert.Single(sitio.Registros).NombraAlDominio);
    }

    [Fact]
    public void Una_opcion_de_formato_no_se_toma_por_el_nombre_del_formato()
    {
        const string registro = "server_name a.example.com;\naccess_log /var/log/nginx/access.log buffer=32k flush=5s;";

        var conOtroFormato = UnSitio(registro, "log_format vhost '$host $remote_addr';");
        var conCombinadoQueNombraAlDominio = UnSitio(registro, "log_format combined '$host $remote_addr';");

        Assert.False(Assert.Single(conOtroFormato.Registros).NombraAlDominio);
        Assert.True(Assert.Single(conCombinadoQueNombraAlDominio.Registros).NombraAlDominio);
    }

    [Fact]
    public void Los_server_name_literales_son_los_nombres_de_host_y_los_comodines_no()
    {
        var sitio = UnSitio("server_name A.Example.com *.example.org ~^api\\d+\\.example\\.com$ _ $variable;");

        Assert.Equal(["a.example.com"], sitio.NombresDeHost);
    }

    [Fact]
    public void Dos_server_de_dominios_distintos_en_el_mismo_archivo_lo_comparten()
    {
        var sitios = Sitios(
            string.Empty,
            "log_format vhost '$host $remote_addr';",
            "server_name a.example.com;\naccess_log /var/log/nginx/access.log vhost;",
            "server_name b.example.com;\naccess_log /var/log/nginx/access.log vhost;");

        var registro = sitios[0].Registros.Single();

        Assert.True(RegistrosDeNginx.EsCompartido(sitios[0], registro, sitios));
    }

    [Fact]
    public void Dos_server_del_mismo_dominio_no_comparten_el_archivo()
    {
        var sitios = Sitios(
            string.Empty,
            string.Empty,
            "listen 80;\nserver_name a.example.com;\naccess_log /var/log/nginx/access.log;",
            "listen 443 ssl;\nserver_name a.example.com;\naccess_log /var/log/nginx/access.log;");

        var registro = sitios[0].Registros.Single();

        Assert.False(RegistrosDeNginx.EsCompartido(sitios[0], registro, sitios));
        Assert.Empty(RegistrosDeNginx.Planificar(sitios[0], registro, sitios).Dominios);
        Assert.Null(RegistrosDeNginx.Planificar(sitios[0], registro, sitios).Aviso);
    }

    [Fact]
    public void Un_archivo_compartido_con_formato_que_nombra_al_dominio_se_filtra_por_ese_dominio()
    {
        var sitios = Sitios(
            string.Empty,
            "log_format vhost '$host $remote_addr';",
            "server_name a.example.com www.example.com;\naccess_log /var/log/nginx/access.log vhost;",
            "server_name b.example.com;\naccess_log /var/log/nginx/access.log vhost;");

        var plan = RegistrosDeNginx.Planificar(sitios[0], sitios[0].Registros.Single(), sitios);

        Assert.Equal(["a.example.com", "www.example.com"], plan.Dominios);
        Assert.Null(plan.Aviso);
    }

    [Fact]
    public void Un_archivo_compartido_sin_forma_de_filtrar_se_muestra_entero_con_aviso()
    {
        var sitios = Sitios(
            string.Empty,
            string.Empty,
            "server_name a.example.com;\naccess_log /var/log/nginx/access.log combined;",
            "server_name b.example.com;\naccess_log /var/log/nginx/access.log combined;");

        var plan = RegistrosDeNginx.Planificar(sitios[0], sitios[0].Registros.Single(), sitios);

        Assert.Empty(plan.Dominios);
        Assert.Contains("se muestra sin filtrar por dominio", plan.Aviso, StringComparison.Ordinal);
        Assert.Contains("log_format", plan.Aviso, StringComparison.Ordinal);
    }

    [Fact]
    public void El_registro_de_errores_compartido_no_se_filtra_y_avisa()
    {
        var sitios = Sitios(
            string.Empty,
            string.Empty,
            "server_name a.example.com;\nerror_log /var/log/nginx/error.log;",
            "server_name b.example.com;\nerror_log /var/log/nginx/error.log;");

        var plan = RegistrosDeNginx.Planificar(sitios[0], sitios[0].Registros.Single(), sitios);

        Assert.Empty(plan.Dominios);
        Assert.Contains("registro de errores", plan.Aviso, StringComparison.Ordinal);
    }

    [Fact]
    public void El_filtro_no_pasa_de_diez_dominios()
    {
        var nombres = string.Join(' ', Enumerable.Range(1, 12).Select(n => $"h{n}.example.com"));

        var sitios = Sitios(
            string.Empty,
            "log_format vhost '$host';",
            $"server_name {nombres};\naccess_log /var/log/nginx/access.log vhost;",
            "server_name b.example.com;\naccess_log /var/log/nginx/access.log vhost;");

        var plan = RegistrosDeNginx.Planificar(sitios[0], sitios[0].Registros.Single(), sitios);

        Assert.Equal(10, plan.Dominios.Count);
    }

    [Fact]
    public void La_lectura_trae_las_ultimas_2000_lineas_y_cita_la_ruta()
    {
        var comando = RegistrosDeNginx.ComandoDeLectura("/var/log/nginx/access.log", [], null);

        Assert.Equal("LC_ALL=C tail -n 2000 -- '/var/log/nginx/access.log' 2>&1", comando);
    }

    [Fact]
    public void La_lectura_en_un_contenedor_pasa_por_docker_exec()
    {
        var comando = RegistrosDeNginx.ComandoDeLectura("/var/log/nginx/error.log", [], "web-1");

        Assert.Equal("docker exec web-1 tail -n 2000 -- '/var/log/nginx/error.log' 2>&1", comando);
    }

    [Fact]
    public void La_lectura_filtrada_falla_si_tail_falla_para_que_el_ejecutor_escale_por_permiso()
    {
        var comando = RegistrosDeNginx.ComandoDeLectura(
            "/var/log/nginx/access.log", ["a.example.com", "www.example.com"], null);

        Assert.StartsWith("s=$(LC_ALL=C tail -n 2000 -- '/var/log/nginx/access.log' 2>&1) || ", comando, StringComparison.Ordinal);
        Assert.Contains("exit 1", comando, StringComparison.Ordinal);
        Assert.Contains("grep -F -e 'a.example.com' -e 'www.example.com' -e 'tail: '", comando, StringComparison.Ordinal);
        Assert.EndsWith("exit 0", comando, StringComparison.Ordinal);
    }

    [Fact]
    public void Una_ruta_con_comilla_simple_se_cita_y_el_filtro_tambien()
    {
        var comando = RegistrosDeNginx.ComandoDeLectura("/var/log/ex'ample.log", ["a'b"], null);

        Assert.Contains("'/var/log/ex'\\''ample.log'", comando, StringComparison.Ordinal);
        Assert.Contains("-e 'a'\\''b'", comando, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("relativa.log")]
    [InlineData("/var/log/con\nsalto.log")]
    [InlineData("")]
    public void Una_ruta_que_no_se_puede_enviar_lanza_una_excepcion_en_cada_comando(string ruta)
    {
        Assert.Throws<ArgumentException>(() => RegistrosDeNginx.ComandoDeLectura(ruta, [], null));
        Assert.Throws<ArgumentException>(() => RegistrosDeNginx.ComandoDeSeguimiento(ruta, [], null, false));
        Assert.Throws<ArgumentException>(() => RegistrosDeNginx.ComandoDeSonda(ruta, null));
    }

    [Fact]
    public void El_seguimiento_usa_tail_con_F_y_las_ultimas_200_lineas()
    {
        var comando = RegistrosDeNginx.ComandoDeSeguimiento("/var/log/nginx/access.log", [], null, conSudo: false);

        Assert.Equal("LC_ALL=C tail -n 200 -F -- '/var/log/nginx/access.log' 2>&1", comando);
    }

    [Fact]
    public void El_seguimiento_con_sudo_escala_de_forma_explicita_y_sin_pedir_contrasena()
    {
        var host = RegistrosDeNginx.ComandoDeSeguimiento("/var/log/nginx/access.log", [], null, conSudo: true);
        var contenedor = RegistrosDeNginx.ComandoDeSeguimiento("/var/log/nginx/access.log", [], "web-1", conSudo: true);

        Assert.Equal("sudo -n env LC_ALL=C tail -n 200 -F -- '/var/log/nginx/access.log' 2>&1", host);
        Assert.Equal("sudo -n docker exec web-1 tail -n 200 -F -- '/var/log/nginx/access.log' 2>&1", contenedor);
    }

    [Fact]
    public void El_seguimiento_filtrado_entrega_cada_linea_apenas_llega_y_deja_pasar_los_avisos_de_tail()
    {
        var comando = RegistrosDeNginx.ComandoDeSeguimiento(
            "/var/log/nginx/access.log", ["a.example.com"], null, conSudo: false);

        Assert.EndsWith("| grep -F --line-buffered -e 'a.example.com' -e 'tail: '", comando, StringComparison.Ordinal);
    }

    [Fact]
    public void La_sonda_prueba_el_acceso_directo_y_despues_sudo_sin_contrasena()
    {
        var comando = RegistrosDeNginx.ComandoDeSonda("/var/log/nginx/access.log", null);

        Assert.Contains("test -r '/var/log/nginx/access.log'", comando, StringComparison.Ordinal);
        Assert.Contains("sudo -n test -r '/var/log/nginx/access.log'", comando, StringComparison.Ordinal);
        Assert.Contains("echo directo", comando, StringComparison.Ordinal);
        Assert.Contains("echo sudo", comando, StringComparison.Ordinal);
        Assert.Contains("echo ninguno", comando, StringComparison.Ordinal);
    }

    [Fact]
    public void La_sonda_de_un_contenedor_prueba_dentro_del_contenedor()
    {
        var comando = RegistrosDeNginx.ComandoDeSonda("/var/log/nginx/access.log", "web-1");

        Assert.Contains("docker exec web-1 test -r '/var/log/nginx/access.log'", comando, StringComparison.Ordinal);
        Assert.Contains("sudo -n docker exec web-1 test -r", comando, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("directo\n", PermisoDeLectura.Directo)]
    [InlineData("sudo", PermisoDeLectura.ConSudo)]
    [InlineData("ninguno", PermisoDeLectura.Ninguno)]
    [InlineData("", PermisoDeLectura.Ninguno)]
    [InlineData(null, PermisoDeLectura.Ninguno)]
    [InlineData("algo que no se entiende", PermisoDeLectura.Ninguno)]
    public void La_respuesta_de_la_sonda_se_traduce_al_permiso(string? salida, PermisoDeLectura esperado)
    {
        Assert.Equal(esperado, RegistrosDeNginx.LeerSonda(salida));
    }

    [Fact]
    public void Sin_permiso_para_seguir_el_motivo_dice_que_sudo_pide_contrasena()
    {
        Assert.Contains("sudo pide contraseña", RegistrosDeNginx.SinPermisoParaSeguir, StringComparison.Ordinal);
    }

    [Fact]
    public void La_resolucion_usa_readlink_dentro_del_contenedor_con_la_ruta_entrecomillada()
    {
        var comando = RegistrosDeNginx.ComandoDeResolucion("/var/log/nginx/access.log", "web-1");

        Assert.Equal("docker exec web-1 readlink -- '/var/log/nginx/access.log'", comando);
    }

    [Theory]
    [InlineData("web; reboot")]
    [InlineData("")]
    public void La_resolucion_no_arma_nada_con_un_contenedor_que_no_lo_parece(string contenedor) =>
        Assert.Throws<ArgumentException>(
            () => RegistrosDeNginx.ComandoDeResolucion("/var/log/nginx/access.log", contenedor));

    [Fact]
    public void La_resolucion_no_arma_nada_con_una_ruta_relativa() =>
        Assert.Throws<ArgumentException>(() => RegistrosDeNginx.ComandoDeResolucion("access.log", "web-1"));

    [Theory]
    [InlineData("/dev/stdout\n", true)]
    [InlineData("/dev/stderr", true)]
    [InlineData("/proc/self/fd/1", true)]
    [InlineData("/proc/self/fd/2", true)]
    [InlineData("/proc/42/fd/1", true)]
    [InlineData("/var/log/nginx/access.log", false)]
    [InlineData("/proc/self/fd/3", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Una_ruta_resuelta_es_salida_estandar_solo_si_es_uno_de_los_descriptores_conocidos(
        string? resuelta, bool esperado) =>
        Assert.Equal(esperado, RegistrosDeNginx.ResuelveASalidaEstandar(resuelta));
}
