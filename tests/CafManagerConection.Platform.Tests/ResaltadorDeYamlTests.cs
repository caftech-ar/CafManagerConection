using CafManagerConection.Platform;

namespace CafManagerConection.Platform.Tests;

public sealed class ResaltadorDeYamlTests
{
    private const string Compose = """
        # stack de ejemplo
        x-base: &base
          restart: unless-stopped

        services:
          web:
            <<: *base
            image: nginx:1.27
            ports:
              - "8080:80"
              - 9090:90   # métricas
            environment:
              DB_PASSWORD: "${DB_PASSWORD:-secreto}"
              URL: http://example.com/a#b
              - PATH=$PATH
              - PRECIO=$$5
            replicas: 3
            read_only: true
            command: ["npm", "run", "start"]
            healthcheck:
              test: |
                curl -f http://example.com # no es comentario
                exit 0
            labels:
              "com.example.tipo": web
        """;

    private static TipoDeTramo TipoDe(string texto, string fragmento, int desde = 0)
    {
        var i = texto.IndexOf(fragmento, desde, StringComparison.Ordinal);
        Assert.True(i >= 0, $"«{fragmento}» no está en el texto de prueba.");

        return ResaltadorDeYaml.Analizar(texto).First(t => t.Desde == i && t.Largo == fragmento.Length).Tipo;
    }

    [Theory]
    [InlineData(Compose)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("clave:")]
    [InlineData("# sólo un comentario sin salto")]
    [InlineData("a: \"cadena sin cerrar\nb: 1")]
    [InlineData("a: 'con ''comillas'' simples'\r\nb: \"con \\\" escape\"\r\n")]
    [InlineData("t: |-\n  uno\n\n  dos\nfin: ${SIN_CERRAR")]
    [InlineData("- - a\n-\n- b: c\n--- \n...")]
    [InlineData("\tclave: valor\t# tab")]
    public void Reconstruir_los_tramos_devuelve_el_texto_exacto(string texto)
    {
        var tramos = ResaltadorDeYaml.Analizar(texto);

        Assert.Equal(texto, ResaltadorDeNginx.Reconstruir(texto, tramos));
    }

    [Fact]
    public void Los_tramos_van_en_orden_sin_superponerse_ni_quedar_vacios()
    {
        var esperado = 0;

        foreach (var t in ResaltadorDeYaml.Analizar(Compose))
        {
            Assert.Equal(esperado, t.Desde);
            Assert.True(t.Largo > 0, "un tramo de largo cero no pinta nada y rompe el recorrido.");
            esperado = t.Desde + t.Largo;
        }

        Assert.Equal(Compose.Length, esperado);
    }

    [Theory]
    [InlineData("services")]
    [InlineData("web")]
    [InlineData("image")]
    [InlineData("DB_PASSWORD")]
    [InlineData("<<")]
    [InlineData("\"com.example.tipo\"")]
    public void Las_claves_se_reconocen(string clave) =>
        Assert.Equal(TipoDeTramo.Directiva, TipoDe(Compose, clave));

    [Theory]
    [InlineData("# stack de ejemplo")]
    [InlineData("# métricas")]
    public void Los_comentarios_se_reconocen(string comentario) =>
        Assert.Equal(TipoDeTramo.Comentario, TipoDe(Compose, comentario));

    [Fact]
    public void Un_numeral_pegado_a_una_palabra_no_es_comentario() =>
        Assert.Equal(TipoDeTramo.Normal, TipoDe(Compose, "http://example.com/a#b"));

    [Fact]
    public void Una_direccion_con_dos_puntos_no_es_una_clave() =>
        Assert.NotEqual(TipoDeTramo.Directiva, TipoDe(Compose, "http://example.com/a#b"));

    [Fact]
    public void Las_variables_se_reconocen_dentro_y_fuera_de_las_comillas()
    {
        Assert.Equal(TipoDeTramo.Variable, TipoDe(Compose, "${DB_PASSWORD:-secreto}"));
        Assert.Equal(TipoDeTramo.Cadena, TipoDe(Compose, "\"", Compose.IndexOf("\"${DB", StringComparison.Ordinal)));
        Assert.Equal(TipoDeTramo.Variable, TipoDe(Compose, "$PATH"));
    }

    [Fact]
    public void El_doble_pesos_escapa_y_no_es_variable() =>
        Assert.Equal(TipoDeTramo.Normal, TipoDe(Compose, "$$"));

    [Theory]
    [InlineData("3")]
    [InlineData("true")]
    public void Los_numeros_y_las_constantes_se_reconocen(string valor) =>
        Assert.Equal(TipoDeTramo.Numero, TipoDe(Compose, valor, Compose.IndexOf("replicas", StringComparison.Ordinal)));

    [Theory]
    [InlineData("nginx:1.27")]
    [InlineData("9090:90")]
    public void Una_imagen_o_un_puerto_no_son_numeros(string valor) =>
        Assert.Equal(TipoDeTramo.Normal, TipoDe(Compose, valor));

    [Fact]
    public void Un_puerto_entre_comillas_es_cadena_y_no_clave() =>
        Assert.Equal(TipoDeTramo.Cadena, TipoDe(Compose, "\"8080:80\""));

    [Theory]
    [InlineData("&base")]
    [InlineData("*base")]
    public void Las_anclas_y_los_alias_se_reconocen(string marca) =>
        Assert.Equal(TipoDeTramo.Bloque, TipoDe(Compose, marca));

    [Fact]
    public void El_texto_en_bloque_es_cadena_hasta_que_baja_la_sangria()
    {
        Assert.Equal(TipoDeTramo.Puntuacion, TipoDe(Compose, "|"));
        Assert.Equal(TipoDeTramo.Cadena, TipoDe(Compose, "curl -f http://example.com # no es comentario"));
        Assert.Equal(TipoDeTramo.Cadena, TipoDe(Compose, "exit 0"));
        Assert.Equal(TipoDeTramo.Directiva, TipoDe(Compose, "labels"));
    }

    [Fact]
    public void Los_guiones_de_una_lista_son_puntuacion() =>
        Assert.Equal(TipoDeTramo.Puntuacion, TipoDe(Compose, "-", Compose.IndexOf("- \"8080", StringComparison.Ordinal)));

    [Fact]
    public void Un_texto_vacio_no_da_tramos() =>
        Assert.Empty(ResaltadorDeYaml.Analizar(""));
}
