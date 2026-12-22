using CafManagerConection.Platform;

namespace CafManagerConection.Platform.Tests;

public sealed class NivelDeLineaTests
{
    [Theory]
    [InlineData("2026-09-01 10:22:31 ERROR no se pudo abrir el socket")]
    [InlineData("[error] 1234#0: *5 connect() failed")]
    [InlineData("FATAL: base de datos inaccesible")]
    [InlineData("app.service: Failed with result 'exit-code'")]
    [InlineData("CRITICAL - disco lleno")]
    [InlineData("Unhandled exception: NullReferenceException")]
    public void Las_lineas_de_error_se_reconocen(string linea) =>
        Assert.Equal(GravedadDeLinea.Error, NivelDeLinea.De(linea));

    [Theory]
    [InlineData("2026-09-01 10:22:31 WARN reintentando en 5s")]
    [InlineData("[warning] certificado vence en 10 días")]
    [InlineData("NOTICE: signal process started")]
    public void Las_advertencias_se_reconocen(string linea) =>
        Assert.Equal(GravedadDeLinea.Advertencia, NivelDeLinea.De(linea));

    [Theory]
    [InlineData("DeprecationWarning: usar la nueva API", GravedadDeLinea.Advertencia)]
    [InlineData("ValueError: invalid literal for int()", GravedadDeLinea.Error)]
    [InlineData("RuntimeError: dictionary changed size", GravedadDeLinea.Error)]
    public void Las_marcas_en_camelCase_se_reconocen(string linea, GravedadDeLinea esperada) =>
        Assert.Equal(esperada, NivelDeLinea.De(linea));

    [Theory]
    [InlineData("abriendo /var/log/nginx/access.log")]
    [InlineData("Listening on 0.0.0.0:8080")]
    [InlineData("terrorismo no es una marca de nivel")]
    [InlineData("GET /errorless/page 200")]
    [InlineData("started successfully")]
    [InlineData("")]
    [InlineData(null)]
    public void Lo_que_no_tiene_marca_queda_normal(string? linea) =>
        Assert.Equal(GravedadDeLinea.Normal, NivelDeLinea.De(linea));

    /// <summary>Las líneas normales de un proxy, con «error» como parte de una ruta, de una directiva o de un valor, quedan normales.</summary>
    [Theory]
    [InlineData("192.0.2.10 - - \"GET /error.html HTTP/1.1\" 200 512")]
    [InlineData("192.0.2.10 - - \"GET /error HTTP/1.1\" 200 512")]
    [InlineData("192.0.2.10 - - \"GET /login?error=invalid HTTP/1.1\" 200 512")]
    [InlineData("192.0.2.10 - - \"GET /login?next=/home&error=invalid HTTP/1.1\" 200 512")]
    [InlineData("error_page 404 /404.html;")]
    [InlineData("error_log /var/log/nginx/error.log;")]
    [InlineData("GET /api/v1/error-handler 200")]
    [InlineData("handler error-handler registrado")]
    [InlineData("error_count=3 total=10")]
    [InlineData("msg=\"retry\" error=nil")]
    [InlineData("level=info err=null")]
    [InlineData("level=info error=none")]
    [InlineData("level=info error=false")]
    [InlineData("level=info error=0")]
    [InlineData("level=info error=\"nil\" duration=3ms")]
    [InlineData("level=info error=NIL")]
    [InlineData("errors: 0")]
    public void Las_lineas_normales_de_un_proxy_no_se_marcan_como_error(string linea) =>
        Assert.Equal(GravedadDeLinea.Normal, NivelDeLinea.De(linea));

    /// <summary>Lo que sí es un error sigue marcándose: logfmt, punto final, corchetes, valores reales y nombres de tipo.</summary>
    [Theory]
    [InlineData("level=error msg=x")]
    [InlineData("connection error.")]
    [InlineData("connection error. reintentando")]
    [InlineData("[error] 1234#0")]
    [InlineData("msg=\"retry\" error=\"connection refused\"")]
    [InlineData("level=info error=timeout")]
    [InlineData("level=info error=0x1f")]
    [InlineData("level=info error=nilpointer")]
    [InlineData("error=nil level=error")]
    [InlineData("err=null msg=x error=boom")]
    [InlineData("System.Exception: boom")]
    [InlineData("ERROR: no se pudo abrir /var/log/nginx/error.log")]
    public void Lo_que_es_un_error_de_verdad_sigue_marcandose(string linea) =>
        Assert.Equal(GravedadDeLinea.Error, NivelDeLinea.De(linea));

    /// <summary>Una directiva de nginx con «warn» sigue siendo advertencia aunque traiga la ruta del error_log.</summary>
    [Fact]
    public void Un_error_log_con_nivel_warn_es_una_advertencia() =>
        Assert.Equal(
            GravedadDeLinea.Advertencia,
            NivelDeLinea.De("error_log /var/log/nginx/error.log warn;"));

    [Fact]
    public void Una_linea_con_marca_y_con_ruta_parecida_sigue_siendo_error() =>
        Assert.Equal(
            GravedadDeLinea.Error,
            NivelDeLinea.De("[error] no se pudo escribir /var/log/error.log"));

    [Fact]
    public void El_error_gana_sobre_la_advertencia() =>
        Assert.Equal(
            GravedadDeLinea.Error,
            NivelDeLinea.De("WARN: reintento agotado, ERROR final"));

    [Fact]
    public void Clasificar_no_toca_el_texto()
    {
        const string original = "  [error]   línea  con    espacios raros \t y tabs  ";
        var copia = new string(original.ToCharArray());

        NivelDeLinea.De(copia);

        Assert.Equal(original, copia);
    }
}
