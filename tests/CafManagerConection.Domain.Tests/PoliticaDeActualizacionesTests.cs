using System.Globalization;
using CafManagerConection.Domain.Settings;

namespace CafManagerConection.Domain.Tests;

// Interpretación y comparación de números de versión: comparar como texto ordenaría
// 0.0.10 antes que 0.0.9.
public sealed class VersionDeAplicacionTests
{
    [Theory]
    [InlineData("1.2.3", 1, 2, 3)]
    [InlineData("v1.2.3", 1, 2, 3)]
    [InlineData("V1.2.3", 1, 2, 3)]
    [InlineData("0.0.1", 0, 0, 1)]
    public void Interpreta_los_componentes_con_o_sin_v_inicial(string texto, params int[] esperados)
    {
        Assert.True(VersionDeAplicacion.TryParse(texto, out var version));
        Assert.Equal(esperados, version!.Componentes);
    }

    [Theory]
    [InlineData("  1.2.3  ")]
    [InlineData(" v1.2.3")]
    [InlineData("1.2.3 ")]
    public void Los_espacios_de_mas_no_impiden_interpretarla(string texto)
    {
        Assert.True(VersionDeAplicacion.TryParse(texto, out var version));
        Assert.Equal([1, 2, 3], version!.Componentes);
    }

    [Fact]
    public void Distinta_cantidad_de_componentes_se_interpreta_igual()
    {
        Assert.True(VersionDeAplicacion.TryParse("1.0", out var corta));
        Assert.True(VersionDeAplicacion.TryParse("1.0.0", out var larga));

        Assert.Equal([1, 0], corta!.Componentes);
        Assert.Equal([1, 0, 0], larga!.Componentes);
    }

    [Theory]
    [InlineData("no-es-una-version")]
    [InlineData("uno.dos.tres")]
    [InlineData("1.2.3.")]
    [InlineData("1..3")]
    [InlineData("1.2.-3")]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("v")]
    [InlineData("1.2.3-")]
    public void Un_texto_que_no_es_version_no_se_interpreta(string? texto) =>
        Assert.False(VersionDeAplicacion.TryParse(texto, out _));

    [Fact]
    public void Parse_lanza_si_el_texto_no_es_una_version()
    {
        Assert.Throws<FormatException>(() => VersionDeAplicacion.Parse("no-es-una-version"));
    }

    [Fact]
    public void Parse_devuelve_la_version_si_el_texto_es_valido()
    {
        Assert.Equal([1, 2, 3], VersionDeAplicacion.Parse("1.2.3").Componentes);
    }

    [Fact]
    public void El_sufijo_de_prerelease_se_separa_del_nucleo()
    {
        Assert.True(VersionDeAplicacion.TryParse("1.2.0-beta", out var version));

        Assert.Equal([1, 2, 0], version!.Componentes);
        Assert.Equal("beta", version.Prerelease);
    }

    [Fact]
    public void El_sufijo_puede_traer_guiones_propios()
    {
        Assert.True(VersionDeAplicacion.TryParse("1.2.0-rc-1", out var version));

        Assert.Equal("rc-1", version!.Prerelease);
    }

    [Fact]
    public void _0_0_10_es_posterior_a_0_0_9()
    {
        var v10 = VersionDeAplicacion.Parse("0.0.10");
        var v9 = VersionDeAplicacion.Parse("0.0.9");

        Assert.True(v10 > v9);
        Assert.True(v9 < v10);
        Assert.Equal(1, v10.CompareTo(v9));
    }

    [Theory]
    [InlineData("1.0.0", "2.0.0")]
    [InlineData("1.0.0", "1.1.0")]
    [InlineData("1.0.0", "1.0.1")]
    [InlineData("1.9.0", "1.10.0")]
    [InlineData("1.0.9", "1.0.10")]
    public void La_primera_es_anterior_a_la_segunda(string anterior, string posterior)
    {
        var v1 = VersionDeAplicacion.Parse(anterior);
        var v2 = VersionDeAplicacion.Parse(posterior);

        Assert.True(v1 < v2);
        Assert.True(v2 > v1);
    }

    [Fact]
    public void Componentes_de_mas_ceros_no_cambian_la_version()
    {
        var corta = VersionDeAplicacion.Parse("1.0");
        var larga = VersionDeAplicacion.Parse("1.0.0");

        Assert.Equal(corta, larga);
        Assert.True(corta == larga);
        Assert.Equal(0, corta.CompareTo(larga));
        Assert.Equal(corta.GetHashCode(), larga.GetHashCode());
    }

    [Fact]
    public void Componentes_de_mas_que_no_son_cero_si_la_hacen_posterior()
    {
        var v100 = VersionDeAplicacion.Parse("1.0.0");
        var v1001 = VersionDeAplicacion.Parse("1.0.0.1");

        Assert.True(v1001 > v100);
    }

    [Fact]
    public void Las_iguales_comparan_cero_y_son_iguales()
    {
        var a = VersionDeAplicacion.Parse("1.2.3");
        var b = VersionDeAplicacion.Parse("1.2.3");

        Assert.Equal(0, a.CompareTo(b));
        Assert.Equal(a, b);
        Assert.True(a == b);
        Assert.False(a != b);
    }

    [Fact]
    public void Una_prerelease_es_anterior_a_la_version_final_del_mismo_nucleo()
    {
        var beta = VersionDeAplicacion.Parse("1.2.0-beta");
        var final = VersionDeAplicacion.Parse("1.2.0");

        Assert.True(beta < final);
        Assert.True(final > beta);
    }

    [Fact]
    public void Entre_dos_prerelease_del_mismo_nucleo_decide_el_sufijo()
    {
        var beta = VersionDeAplicacion.Parse("1.2.0-beta");
        var rc = VersionDeAplicacion.Parse("1.2.0-rc");

        Assert.True(beta < rc);
    }

    [Theory]
    [InlineData("0.4.0-rc9", "0.4.0-rc10")]
    [InlineData("0.4.0-rc.2", "0.4.0-rc.10")]
    [InlineData("0.4.0-beta.2", "0.4.0-beta.11")]
    [InlineData("0.4.0-1", "0.4.0-alpha")]
    [InlineData("0.4.0-alpha", "0.4.0-alpha.1")]
    [InlineData("0.4.0-alpha.1", "0.4.0-beta")]
    [InlineData("0.4.0-rc.1", "0.4.0")]
    public void El_prerelease_se_ordena_por_identificadores_con_los_numeros_como_numeros(
        string anterior, string posterior)
    {
        var menor = VersionDeAplicacion.Parse(anterior);
        var mayor = VersionDeAplicacion.Parse(posterior);

        Assert.True(menor < mayor);
        Assert.True(mayor > menor);
        Assert.NotEqual(menor, mayor);
    }

    [Fact]
    public void Dos_prerelease_con_distintos_ceros_a_la_izquierda_no_son_iguales()
    {
        var con = VersionDeAplicacion.Parse("0.4.0-rc01");
        var sin = VersionDeAplicacion.Parse("0.4.0-rc1");

        Assert.NotEqual(0, con.CompareTo(sin));
        Assert.False(con == sin);
    }

    [Theory]
    [InlineData("0.4.0+20260101", "0.4.0")]
    [InlineData("v1.2.3+abc.5", "1.2.3")]
    [InlineData("1.2.0-rc.1+build.7", "1.2.0-rc.1")]
    [InlineData("1.2.3+", "1.2.3")]
    public void El_sufijo_de_compilacion_se_descarta_antes_de_interpretar(string texto, string esperado)
    {
        Assert.True(VersionDeAplicacion.TryParse(texto, out var version));
        Assert.Equal(esperado, version!.ToString());
    }

    [Fact]
    public void Una_version_con_sufijo_de_compilacion_es_igual_a_la_misma_sin_el()
    {
        Assert.Equal(VersionDeAplicacion.Parse("0.4.0"), VersionDeAplicacion.Parse("0.4.0+20260101"));
    }

    [Fact]
    public void El_nucleo_numerico_manda_sobre_el_sufijo()
    {
        var v121Beta = VersionDeAplicacion.Parse("1.2.1-beta");
        var v120 = VersionDeAplicacion.Parse("1.2.0");

        Assert.True(v121Beta > v120);
    }

    [Fact]
    public void ToString_reconstruye_el_texto_normalizado()
    {
        Assert.Equal("1.2.3", VersionDeAplicacion.Parse("v1.2.3").ToString());
        Assert.Equal("1.2.0-beta", VersionDeAplicacion.Parse("v1.2.0-beta").ToString());
    }

    [Fact]
    public void Comparada_contra_null_cualquier_version_es_posterior()
    {
        var v = VersionDeAplicacion.Parse("0.0.1");

        Assert.True(v.CompareTo(null) > 0);
    }

    [Fact]
    public void Igualdad_contra_null_es_falsa_y_no_lanza()
    {
        var v = VersionDeAplicacion.Parse("0.0.1");

        Assert.False(v.Equals(null));
        Assert.False(v == null);
        Assert.False(null == v);
        Assert.True(v != null);
    }
}

/// <summary>
/// Cuándo corresponde consultar si hay una versión nueva y cuándo corresponde avisarla
/// </summary>
public sealed class PoliticaDeActualizacionesTests
{
    private static readonly DateTimeOffset Hoy =
        new(2026, 8, 28, 10, 0, 0, TimeSpan.FromHours(-3));

    [Fact]
    public void Sin_posposicion_previa_corresponde_avisar()
    {
        var version = VersionDeAplicacion.Parse("1.0.0");

        Assert.True(PoliticaDeActualizaciones.CorrespondeAvisar(version, null, null, Hoy));
    }

    [Fact]
    public void Pospuesta_hoy_no_se_vuelve_a_avisar_hoy()
    {
        var version = VersionDeAplicacion.Parse("1.0.0");

        Assert.False(PoliticaDeActualizaciones.CorrespondeAvisar(
            version, version, Hoy.AddHours(-1), Hoy));
    }

    [Fact]
    public void Pospuesta_ayer_se_vuelve_a_avisar_hoy()
    {
        var version = VersionDeAplicacion.Parse("1.0.0");

        Assert.True(PoliticaDeActualizaciones.CorrespondeAvisar(
            version, version, Hoy.AddDays(-1), Hoy));
    }

    // Lo que se pospone es una versión concreta, no "cualquier aviso".
    [Fact]
    public void Pospuesta_una_version_no_silencia_el_aviso_de_otra_distinta()
    {
        var pospuesta = VersionDeAplicacion.Parse("1.0.0");
        var nueva = VersionDeAplicacion.Parse("1.0.1");

        Assert.True(PoliticaDeActualizaciones.CorrespondeAvisar(
            nueva, pospuesta, Hoy.AddHours(-1), Hoy));
    }

    [Fact]
    public void CorrespondeAvisar_lanza_si_la_version_disponible_es_null()
    {
        Assert.Throws<ArgumentNullException>(() =>
            PoliticaDeActualizaciones.CorrespondeAvisar(null!, null, null, Hoy));
    }
}

/// <summary>Buscar actualizaciones a mano manda sobre el «ver después» de antes. El defecto: posponer dejaba el aviso apagado y ningún camino lo volvía a encender.</summary>
public sealed class PosposicionLevantadaAManoTests
{
    private static readonly VersionDeAplicacion Disponible = VersionDeAplicacion.Parse("0.2.0");

    [Fact]
    public void Pospuesta_hoy_no_avisa()
    {
        var ahora = DateTimeOffset.Parse("2026-09-04T10:00:00-03:00", CultureInfo.InvariantCulture);

        Assert.False(PoliticaDeActualizaciones.CorrespondeAvisar(
            Disponible, Disponible, ahora.AddHours(-2), ahora));
    }

    [Fact]
    public void Sin_posposicion_guardada_vuelve_a_avisar()
    {
        var ahora = DateTimeOffset.Parse("2026-09-04T10:00:00-03:00", CultureInfo.InvariantCulture);

        // Es el estado en el que queda tras buscar actualizaciones a mano: se borran las dos marcas.
        Assert.True(PoliticaDeActualizaciones.CorrespondeAvisar(Disponible, null, null, ahora));
    }

    [Fact]
    public void Reiniciar_la_aplicacion_el_mismo_dia_no_alcanza_para_que_vuelva()
    {
        // Construido en la zona local: CorrespondeAvisar compara LocalDateTime.Date, y las 23:00 con un desfase fijo caían al día siguiente en un runner UTC.
        var dia = new DateTime(2026, 9, 4, 23, 0, 0);
        var ahora = new DateTimeOffset(dia, TimeZoneInfo.Local.GetUtcOffset(dia));

        Assert.False(PoliticaDeActualizaciones.CorrespondeAvisar(
            Disponible, Disponible, ahora.AddHours(-13), ahora));
    }
}
