using CafManagerConection.Platform;

namespace CafManagerConection.Platform.Tests;

public sealed class SalidaCompactaDeComposeTests
{
    /// <summary>Compacta las líneas dadas, como las imprime compose sin terminal.</summary>
    /// <param name="lineas">Las líneas, en el orden en que llegan.</param>
    /// <returns>Lo que se muestra.</returns>
    private static IReadOnlyList<LineaDeCompose> Compactar(params string[] lineas)
    {
        var salida = new SalidaCompactaDeCompose();

        foreach (var linea in lineas)
        {
            salida.Agregar(linea);
        }

        return salida.Lineas();
    }

    [Fact]
    public void El_avance_de_una_capa_ocupa_una_sola_linea_con_el_porcentaje()
    {
        var lineas = Compactar(
            " a1b2c3d4e5f6 Pulling fs layer ",
            " a1b2c3d4e5f6 Downloading [>                                                  ]  81.92kB/7.102MB",
            " a1b2c3d4e5f6 Extracting [===============================>                   ]  4.424MB/7.102MB");

        var linea = Assert.Single(lineas);

        Assert.Equal("a1b2c3d4e5f6  Extracting  62 %  4.424MB/7.102MB", linea.Texto);
        Assert.Equal(TonoDeCompose.EnCurso, linea.Tono);
    }

    [Fact]
    public void Las_capas_que_ya_estaban_se_cuentan_una_vez_en_el_lugar_de_la_primera()
    {
        var lineas = Compactar(
            " web Pulling ",
            " 0a0a0a0a0a0a Already exists ",
            " 1b1b1b1b1b1b Already exists ",
            " 0a0a0a0a0a0a Already exists ",
            " 2c2c2c2c2c2c Pull complete ",
            " web Pulled ");

        Assert.Equal(
            ["web           Pulled", "              2 capas ya estaban", "2c2c2c2c2c2c  Pull complete"],
            lineas.Select(l => l.Texto));

        Assert.Equal(TonoDeCompose.Tenue, lineas[1].Tono);
    }

    [Fact]
    public void Cada_servicio_queda_en_el_orden_en_que_aparecio_con_su_ultimo_estado()
    {
        var lineas = Compactar(
            "$ docker compose pull",
            " cache Skipped - Image is already being pulled by api ",
            " api Pulling ",
            " db Pulling ",
            " db Pulled ",
            " api Error pull access denied ");

        Assert.Equal(
            [
                ("$ docker compose pull", TonoDeCompose.Normal),
                ("cache  Skipped - Image is already being pulled by api", TonoDeCompose.Tenue),
                ("api    Error pull access denied", TonoDeCompose.Error),
                ("db     Pulled", TonoDeCompose.Listo),
            ],
            lineas.Select(l => (l.Texto, l.Tono)));
    }

    [Fact]
    public void Los_contenedores_de_up_se_actualizan_en_su_linea()
    {
        var lineas = Compactar(
            " Container miapp-db-1  Recreate",
            " Container miapp-db-1  Recreated",
            " Container miapp-db-1  Starting",
            " Container miapp-db-1  Started");

        var linea = Assert.Single(lineas);

        Assert.Equal("Container miapp-db-1  Started", linea.Texto);
        Assert.Equal(TonoDeCompose.Listo, linea.Tono);
    }

    [Fact]
    public void Lo_que_no_es_una_linea_de_estado_queda_tal_cual_y_toma_el_tono_de_sus_marcas()
    {
        var lineas = Compactar(
            "",
            "Error response from daemon: manifest for example/api:9.9 not found",
            "WARN[0000] the attribute `version` is obsolete");

        Assert.Equal(
            [
                ("", TonoDeCompose.Normal),
                ("Error response from daemon: manifest for example/api:9.9 not found", TonoDeCompose.Error),
                ("WARN[0000] the attribute `version` is obsolete", TonoDeCompose.Advertencia),
            ],
            lineas.Select(l => (l.Texto, l.Tono)));
    }
}
