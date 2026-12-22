using CafManagerConection.Platform;

namespace CafManagerConection.Platform.Tests;

public sealed class LectorDeNginxTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   \n\t")]
    [InlineData("# solo un comentario")]
    public void Un_texto_sin_sentencias_no_da_nada(string? texto) =>
        Assert.Empty(LectorDeNginx.Leer(texto));

    [Fact]
    public void Una_sentencia_se_parte_en_palabras_hasta_el_punto_y_coma()
    {
        var sentencia = Assert.Single(LectorDeNginx.Leer("listen   80  default_server ;"));

        Assert.Equal(new[] { "listen", "80", "default_server" }, sentencia.Palabras);
        Assert.Equal("listen", sentencia.Nombre);
        Assert.Equal(new[] { "80", "default_server" }, sentencia.Argumentos);
        Assert.Null(sentencia.Bloque);
    }

    [Fact]
    public void Un_comentario_al_final_de_la_sentencia_no_entra_en_sus_palabras()
    {
        var sentencias = LectorDeNginx.Leer("listen 80; # http\nroot /var/www/app; # web");

        Assert.Equal(2, sentencias.Count);
        Assert.Equal(new[] { "listen", "80" }, sentencias[0].Palabras);
        Assert.Equal(new[] { "root", "/var/www/app" }, sentencias[1].Palabras);
    }

    [Fact]
    public void Un_numeral_pegado_al_punto_y_coma_abre_comentario()
    {
        var sentencia = Assert.Single(LectorDeNginx.Leer("listen 80;# http"));

        Assert.Equal(new[] { "listen", "80" }, sentencia.Palabras);
    }

    [Fact]
    public void Un_numeral_dentro_de_una_palabra_no_abre_comentario()
    {
        var sentencia = Assert.Single(
            LectorDeNginx.Leer("proxy_pass http://192.0.2.10:3000/a#b;"));

        Assert.Equal(new[] { "proxy_pass", "http://192.0.2.10:3000/a#b" }, sentencia.Palabras);
    }

    [Fact]
    public void Las_llaves_el_numeral_y_el_punto_y_coma_dentro_de_comillas_no_cuentan()
    {
        var sentencia = Assert.Single(LectorDeNginx.Leer("add_header X \"a; # b { c }\";"));

        Assert.Equal(new[] { "add_header", "X", "a; # b { c }" }, sentencia.Palabras);
        Assert.Null(sentencia.Bloque);
    }

    [Fact]
    public void Las_comillas_simples_tambien_agrupan()
    {
        var sentencia = Assert.Single(LectorDeNginx.Leer("root '/var/www/mi sitio';"));

        Assert.Equal(new[] { "root", "/var/www/mi sitio" }, sentencia.Palabras);
    }

    [Fact]
    public void La_barra_invertida_escapa_la_comilla_y_deja_el_resto_como_esta()
    {
        var sentencias = LectorDeNginx.Leer("set $a \"dice \\\"hola\\\"\"; set $b \"^/img/\\d+$\";");

        Assert.Equal("dice \"hola\"", sentencias[0].Palabras[2]);
        Assert.Equal("^/img/\\d+$", sentencias[1].Palabras[2]);
    }

    [Fact]
    public void Una_variable_con_llaves_no_abre_un_bloque()
    {
        var sentencias = LectorDeNginx.Leer("return 301 https://${host}/x;");

        var sentencia = Assert.Single(sentencias);

        Assert.Equal("https://${host}/x", sentencia.Palabras[2]);
        Assert.Null(sentencia.Bloque);
    }

    [Fact]
    public void Un_bloque_en_una_sola_linea_trae_sus_sentencias()
    {
        var servidor = Assert.Single(
            LectorDeNginx.Leer("server { listen 80; server_name a.example.com; }"));

        Assert.NotNull(servidor.Bloque);
        Assert.Equal(2, servidor.Bloque!.Count);
        Assert.Equal("server_name", servidor.Bloque[1].Nombre);
    }

    [Fact]
    public void Los_bloques_anidados_quedan_en_su_lugar()
    {
        const string texto = """
            http {
                server {
                    location / { return 200; }
                }
                server { }
            }
            """;

        var http = Assert.Single(LectorDeNginx.Leer(texto));

        Assert.Equal(2, http.Bloque!.Count);
        Assert.Single(http.Bloque[0].Bloque!);
        Assert.Empty(http.Bloque[1].Bloque!);
    }

    [Fact]
    public void Una_sentencia_en_varias_lineas_es_una_sola()
    {
        const string texto = """
            server_name example.com
                        www.example.com
                        api.example.com;
            """;

        var sentencia = Assert.Single(LectorDeNginx.Leer(texto));

        Assert.Equal(4, sentencia.Palabras.Count);
    }

    [Fact]
    public void Una_sentencia_sin_punto_y_coma_antes_de_la_llave_de_cierre_se_conserva()
    {
        var servidor = Assert.Single(LectorDeNginx.Leer("server { listen 80 }"));

        var sentencia = Assert.Single(servidor.Bloque!);

        Assert.Equal(new[] { "listen", "80" }, sentencia.Palabras);
    }

    [Fact]
    public void Un_bloque_sin_cerrar_se_cierra_al_final_del_texto()
    {
        var servidor = Assert.Single(LectorDeNginx.Leer("server { listen 80;"));

        Assert.Single(servidor.Bloque!);
    }

    [Fact]
    public void Una_llave_de_cierre_sobrante_se_ignora()
    {
        var sentencias = LectorDeNginx.Leer("} listen 80;");

        Assert.Equal("listen", Assert.Single(sentencias).Nombre);
    }

    [Fact]
    public void Un_anidamiento_extremo_no_desborda_la_pila()
    {
        var texto = new string('{', 20000) + " listen 80; " + new string('}', 20000);

        var sentencias = LectorDeNginx.Leer(texto);

        Assert.NotEmpty(sentencias);
    }
}
