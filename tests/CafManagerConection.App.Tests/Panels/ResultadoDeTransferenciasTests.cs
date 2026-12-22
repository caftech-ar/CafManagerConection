using CafManagerConection.App.Panels;
using CafManagerConection.Ssh;

namespace CafManagerConection.App.Tests.Panels;

public sealed class ResultadoDeTransferenciasTests
{
    private static string[] Fallos(int cuantos) =>
        Enumerable.Range(1, cuantos).Select(i => $"a{i}.txt: Sin permisos sobre /srv/a{i}.txt.").ToArray();

    [Fact]
    public void Una_subida_sin_fallos_dice_solo_cuantos_archivos_se_subieron()
    {
        Assert.Equal(
            "10 archivo(s) subidos a /srv/app",
            ResumenDeListado.DeSubida(10, "/srv/app", []));
    }

    [Fact]
    public void Una_subida_parcial_dice_subidos_con_error_y_el_primer_motivo()
    {
        var texto = ResumenDeListado.DeSubida(7, "/srv/app", Fallos(3));

        Assert.Equal(
            "7 archivo(s) subidos a /srv/app, 3 con error. Primer error: a1.txt: Sin permisos sobre /srv/a1.txt.",
            texto);
    }

    [Fact]
    public void Si_fallan_todos_el_resumen_dice_cero_subidos_y_el_motivo()
    {
        var texto = ResumenDeListado.DeSubida(0, "/srv/app", Fallos(2));

        Assert.StartsWith("0 archivo(s) subidos a /srv/app, 2 con error.", texto, StringComparison.Ordinal);
        Assert.Contains("Sin permisos sobre /srv/a1.txt.", texto, StringComparison.Ordinal);
    }

    [Fact]
    public void El_detalle_de_los_fallos_lista_uno_por_linea()
    {
        var detalle = ResumenDeListado.DetalleDeFallos(Fallos(3));

        Assert.Equal(
            string.Join(
                Environment.NewLine,
                "a1.txt: Sin permisos sobre /srv/a1.txt.",
                "a2.txt: Sin permisos sobre /srv/a2.txt.",
                "a3.txt: Sin permisos sobre /srv/a3.txt."),
            detalle);
    }

    [Fact]
    public void Sin_fallos_no_hay_detalle()
    {
        Assert.Null(ResumenDeListado.DetalleDeFallos([]));
    }

    [Fact]
    public void Un_detalle_demasiado_largo_se_corta_y_dice_cuantos_faltan()
    {
        var total = ResumenDeListado.MaximoDeFallosEnLaAyuda + 7;

        var lineas = ResumenDeListado.DetalleDeFallos(Fallos(total))!
            .Split(Environment.NewLine);

        Assert.Equal(ResumenDeListado.MaximoDeFallosEnLaAyuda + 1, lineas.Length);
        Assert.Equal("… y 7 más", lineas[^1]);
    }

    [Fact]
    public void Una_bajada_con_fallos_dice_cuantos_y_el_primer_motivo()
    {
        var texto = ResumenDeListado.DeBajada(4, "D:\\bajadas", 0, Fallos(2));

        Assert.Equal(
            "4 archivo(s) guardados en D:\\bajadas, 2 con error. Primer error: a1.txt: Sin permisos sobre /srv/a1.txt.",
            texto);
    }

    [Fact]
    public void Una_bajada_con_omitidas_y_fallos_dice_las_dos_cosas()
    {
        var texto = ResumenDeListado.DeBajada(4, "D:\\bajadas", 1, Fallos(1));

        Assert.Contains("1 entrada(s) omitida(s)", texto, StringComparison.Ordinal);
        Assert.Contains("1 con error", texto, StringComparison.Ordinal);
    }

    [Fact]
    public void Una_bajada_cancelada_dice_cuantos_archivos_ya_se_habian_guardado()
    {
        var texto = ResumenDeListado.BajadaCancelada(3, "D:\\bajadas");

        Assert.Contains("cancelada", texto, StringComparison.Ordinal);
        Assert.Contains("3 archivo(s)", texto, StringComparison.Ordinal);
        Assert.Contains("No se bajó nada más", texto, StringComparison.Ordinal);
    }
}

public sealed class RespuestasDeConflictoTests
{
    private static RespuestasDeConflicto Con(
        List<string> preguntados, params (ConflictResolution, bool)?[] respuestas)
    {
        var cola = new Queue<(ConflictResolution, bool)?>(respuestas);

        return new RespuestasDeConflicto(nombre =>
        {
            preguntados.Add(nombre);

            return cola.Dequeue() is { } r ? (r.Item1, r.Item2) : null;
        });
    }

    [Fact]
    public void Sin_aplicar_a_todos_pregunta_por_cada_archivo()
    {
        var preguntados = new List<string>();
        var respuestas = Con(
            preguntados,
            (ConflictResolution.Skip, false),
            (ConflictResolution.Overwrite, false));

        Assert.Equal(ConflictResolution.Skip, respuestas.Resolver("a.txt"));
        Assert.Equal(ConflictResolution.Overwrite, respuestas.Resolver("b.txt"));
        Assert.Equal(["a.txt", "b.txt"], preguntados);
        Assert.False(respuestas.Cancelado);
    }

    [Fact]
    public void Aplicar_a_todos_recuerda_la_eleccion_y_no_vuelve_a_preguntar()
    {
        var preguntados = new List<string>();
        var respuestas = Con(preguntados, (ConflictResolution.KeepBoth, true));

        Assert.Equal(ConflictResolution.KeepBoth, respuestas.Resolver("a.txt"));
        Assert.Equal(ConflictResolution.KeepBoth, respuestas.Resolver("b.txt"));
        Assert.Equal(ConflictResolution.KeepBoth, respuestas.Resolver("c.txt"));
        Assert.Equal(["a.txt"], preguntados);
    }

    [Fact]
    public void Cancelar_devuelve_null_y_queda_marcado()
    {
        var respuestas = Con([], new (ConflictResolution, bool)?[] { null });

        Assert.Null(respuestas.Resolver("a.txt"));
        Assert.True(respuestas.Cancelado);
    }
}

public sealed class NodoRemotoConFalloTests
{
    private static NodoRemoto Carpeta(string ruta = "/root") =>
        new(ruta[(ruta.LastIndexOf('/') + 1)..], ruta, esCarpeta: true);

    [Fact]
    public void Marcar_el_fallo_quita_el_marcador_de_carga_y_deja_la_carga_pendiente()
    {
        var carpeta = Carpeta();

        carpeta.MarcarFallo();

        var aviso = Assert.Single(carpeta.Hijos);

        Assert.True(aviso.EsMarcador);
        Assert.NotEqual("Cargando…", aviso.Nombre);
        Assert.True(carpeta.CargaPendiente);
        Assert.True(carpeta.CargaFallida);
    }

    [Fact]
    public void Una_carpeta_con_fallo_vuelve_a_pedir_su_nivel_al_expandirse_de_nuevo_y_muestra_cargando()
    {
        var carpeta = Carpeta();
        var pedidos = 0;
        carpeta.SolicitaCarga += (_, _) => pedidos++;

        carpeta.Expandido = true;
        carpeta.MarcarFallo();
        carpeta.Expandido = false;
        carpeta.Expandido = true;

        Assert.Equal(2, pedidos);
        Assert.False(carpeta.CargaFallida);
        Assert.Equal("Cargando…", Assert.Single(carpeta.Hijos).Nombre);
    }

    [Fact]
    public void Desplegar_una_carpeta_ya_expandida_con_fallo_reintenta()
    {
        var carpeta = Carpeta();
        var pedidos = 0;
        carpeta.SolicitaCarga += (_, _) => pedidos++;

        carpeta.Expandido = true;
        carpeta.MarcarFallo();
        carpeta.Desplegar();

        Assert.Equal(2, pedidos);
        Assert.Equal("Cargando…", Assert.Single(carpeta.Hijos).Nombre);
    }

    [Fact]
    public void Recargar_una_carpeta_con_fallo_la_vuelve_a_pedir_y_limpia_el_fallo()
    {
        var carpeta = Carpeta();
        var pedidos = 0;
        carpeta.SolicitaCarga += (_, _) => pedidos++;

        carpeta.Expandido = true;
        carpeta.MarcarFallo();
        carpeta.Recargar();

        Assert.Equal(2, pedidos);
        Assert.False(carpeta.CargaFallida);
        Assert.Equal("Cargando…", Assert.Single(carpeta.Hijos).Nombre);
    }

    [Fact]
    public void Completar_despues_de_un_fallo_deja_los_hijos_y_borra_el_fallo()
    {
        var carpeta = Carpeta();

        carpeta.MarcarFallo();
        carpeta.Completar([new NodoRemoto("a.txt", "/root/a.txt", esCarpeta: false)]);

        Assert.False(carpeta.CargaFallida);
        Assert.False(carpeta.CargaPendiente);
        Assert.Equal("a.txt", Assert.Single(carpeta.Hijos).Nombre);
    }
}

public sealed class CodigoDelPanelDeArchivosTests
{
    private static string Cuerpo(string fuente, string firma)
    {
        var desde = fuente.IndexOf(firma, StringComparison.Ordinal);

        Assert.True(desde >= 0, $"No se encontró «{firma}».");

        var fin = new[] { "\n    private ", "\n    public ", "\n    protected ", "\n    ///" }
            .Select(marca => fuente.IndexOf(marca, desde + firma.Length, StringComparison.Ordinal))
            .Where(indice => indice >= 0)
            .DefaultIfEmpty(fuente.Length)
            .Min();

        return fuente[desde..fin];
    }

    private static string Panel => FuenteDeLaAplicacion.Leer("Panels/FilesPanel.xaml.cs");

    [Fact]
    public void El_pedido_de_carga_no_es_un_async_void_que_deje_escapar_los_fallos()
    {
        var cuerpo = Cuerpo(Panel, "private void AlSolicitarCarga(");

        Assert.DoesNotContain("async void", cuerpo, StringComparison.Ordinal);

        var lectura = Cuerpo(Panel, "private async Task CargarSinFallarAsync(");

        Assert.Contains("catch (Exception ex)", lectura, StringComparison.Ordinal);
        Assert.Contains("MostrarFalloDeListado(carpeta, ex);", lectura, StringComparison.Ordinal);
    }

    [Fact]
    public void Un_fallo_de_listado_deja_la_carpeta_marcada_para_reintentar()
    {
        var cuerpo = Cuerpo(Panel, "private void MostrarFalloDeListado(");

        Assert.Contains("carpeta.MarcarFallo();", cuerpo, StringComparison.Ordinal);
    }

    [Fact]
    public void El_resumen_de_la_subida_se_escribe_despues_de_esperar_la_recarga()
    {
        var cuerpo = Cuerpo(Panel, "private async Task SubirAsync(");

        var recarga = cuerpo.IndexOf("destino.Recargar();", StringComparison.Ordinal);
        var espera = cuerpo.IndexOf("await _cargaEnCurso", StringComparison.Ordinal);
        var resumen = cuerpo.IndexOf("MostrarResumen(", StringComparison.Ordinal);

        Assert.True(recarga >= 0 && espera > recarga && resumen > espera,
            "El resumen se escribe antes de que termine la recarga y la recarga lo pisa.");
        Assert.Contains("ResumenDeListado.DeSubida(enviados, destino.Ruta, fallos)", cuerpo, StringComparison.Ordinal);
        Assert.Contains("ResumenDeListado.DetalleDeFallos(fallos)", cuerpo, StringComparison.Ordinal);
    }

    [Fact]
    public void Las_carpetas_se_suben_y_se_bajan_preguntando_por_los_conflictos()
    {
        var subida = Cuerpo(Panel, "private async Task<int> SubirCarpetasAsync(");
        var bajada = Cuerpo(Panel, "private async Task BajarCarpetaAsync(");

        Assert.Contains("resolveConflict: ConsultaDeConflictos(respuestas)", subida, StringComparison.Ordinal);
        Assert.Contains("resolveConflict: ConsultaDeConflictos(respuestas)", bajada, StringComparison.Ordinal);
        Assert.Contains("resultado.Failures", bajada, StringComparison.Ordinal);
    }

    [Fact]
    public void Los_fallos_de_cada_archivo_suelto_se_acumulan_para_el_resumen_final()
    {
        var cuerpo = Cuerpo(
            Panel, "private async Task<(int Enviados, bool Cancelada)> SubirArchivosAsync(");

        Assert.Equal(2, cuerpo.Split("fallos.Add(", StringSplitOptions.None).Length - 1);
    }
}
