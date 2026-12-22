using CafManagerConection.App.Panels;
using CafManagerConection.Platform;

namespace CafManagerConection.App.Tests.Panels;

public sealed class StacksConProblemasTests
{
    /// <summary>Un contenedor de un servicio del stack «miapp», con el estado y el texto de estado que da Docker.</summary>
    private static ContainerInfo Servicio(
        string servicio, string estado, string status, bool oneOff = false) =>
        new(
            $"id-{servicio}", $"miapp-{servicio}-1", "img", estado, status, [],
            "miapp", servicio, ComposeOneOff: oneOff);

    /// <summary>Un contenedor corriendo de un servicio del stack «miapp».</summary>
    private static ContainerInfo Corriendo(string servicio, string status = "Up 3 hours") =>
        Servicio(servicio, "running", status);

    /// <summary>Un contenedor que no es de ningún stack.</summary>
    private static ContainerInfo Suelto(string nombre, string estado, string status) =>
        new($"id-{nombre}", nombre, "img", estado, status, []);

    /// <summary>El stack «miapp» con esos contenedores y esos servicios sin levantar.</summary>
    private static DockerPanel.GrupoProyecto Grupo(
        IReadOnlyList<ContainerInfo> contenedores, params string[] sinLevantar) =>
        new("miapp", contenedores, sinLevantar);

    /// <summary>Un stack con todos sus servicios corriendo no tiene problemas.</summary>
    [Fact]
    public void Un_stack_completo_no_tiene_problemas()
    {
        var grupo = Grupo([Corriendo("web"), Corriendo("db", "Up 3 hours (healthy)")]);

        Assert.False(DockerPanel.TieneProblemas(grupo));
    }

    /// <summary>Un servicio detenido deja al stack incompleto.</summary>
    [Fact]
    public void Un_servicio_detenido_es_un_problema()
    {
        var grupo = Grupo([Corriendo("web"), Servicio("db", "exited", "Exited (1) 2 hours ago")]);

        Assert.True(DockerPanel.TieneProblemas(grupo));
    }

    /// <summary>Un servicio declarado que nunca tuvo contenedor cuenta como esperado y deja al stack incompleto.</summary>
    [Fact]
    public void Un_servicio_sin_levantar_es_un_problema()
    {
        var grupo = Grupo([Corriendo("web")], "cache");

        Assert.True(DockerPanel.TieneProblemas(grupo));
    }

    /// <summary>Un trabajo que terminó con código 0 no se espera corriendo: el stack sigue sano.</summary>
    [Fact]
    public void Un_servicio_terminado_con_codigo_cero_no_es_un_problema()
    {
        var grupo = Grupo([Corriendo("web"), Servicio("migrate", "exited", "Exited (0) 2 hours ago")]);

        Assert.False(DockerPanel.TieneProblemas(grupo));
    }

    /// <summary>Un trabajo que terminó con otro código sí deja al stack incompleto.</summary>
    [Fact]
    public void Un_servicio_terminado_con_error_es_un_problema()
    {
        var grupo = Grupo([Corriendo("web"), Servicio("migrate", "exited", "Exited (2) 2 hours ago")]);

        Assert.True(DockerPanel.TieneProblemas(grupo));
    }

    /// <summary>Un contenedor one-off, detenido o con error, no cuenta como servicio esperado.</summary>
    [Theory]
    [InlineData("exited", "Exited (0) 2 hours ago")]
    [InlineData("exited", "Exited (1) 2 hours ago")]
    [InlineData("running", "Up 3 minutes (unhealthy)")]
    public void Un_one_off_no_cuenta_para_los_problemas(string estado, string status)
    {
        var grupo = Grupo([Corriendo("web"), Servicio("web-run-1", estado, status, oneOff: true)]);

        Assert.False(DockerPanel.TieneProblemas(grupo));
    }

    /// <summary>Un contenedor corriendo con el chequeo de salud en falla es un problema aunque todos corran.</summary>
    [Fact]
    public void Un_contenedor_unhealthy_es_un_problema_aunque_corra()
    {
        var grupo = Grupo([Corriendo("web"), Corriendo("db", "Up 3 minutes (unhealthy)")]);

        Assert.True(DockerPanel.TieneProblemas(grupo));
    }

    /// <summary>Un stack sin ningún contenedor ni servicio declarado no tiene nada que esperar.</summary>
    [Fact]
    public void Un_stack_vacio_no_tiene_problemas()
    {
        Assert.False(DockerPanel.TieneProblemas(Grupo([])));
    }

    /// <summary>La cabecera y el filtro cuentan lo mismo: corriendo, esperados y terminados bien.</summary>
    [Fact]
    public void El_conteo_suma_los_sin_levantar_y_descuenta_los_terminados_bien()
    {
        ContainerInfo[] servicios =
        [
            Corriendo("web"),
            Corriendo("api"),
            Servicio("worker", "exited", "Exited (1) 1 hour ago"),
            Servicio("migrate", "exited", "Exited (0) 2 hours ago"),
        ];

        var (enMarcha, esperados, terminados) = DockerPanel.ConteoDelStack(servicios, sinLevantar: 1);

        Assert.Equal(2, enMarcha);
        Assert.Equal(4, esperados);
        Assert.Equal(1, terminados);
    }

    /// <summary>Plegar todo alcanza a cada stack y, si hay stacks y sueltos, a los sueltos con la clave vacía.</summary>
    [Fact]
    public void Plegar_todo_incluye_a_los_sueltos_cuando_tienen_cabecera()
    {
        var stacks = new List<DockerPanel.GrupoProyecto>
        {
            new("alfa", [Corriendo("web")], []),
            new("beta", [Corriendo("web")], []),
        };

        ContainerInfo[] todos = [Corriendo("web"), Suelto("suelto", "running", "Up 1 hour")];

        Assert.Equal(["alfa", "beta", string.Empty], DockerPanel.NombresPlegables(todos, stacks));
    }

    /// <summary>Sin sueltos o sin stacks no hay cabecera de sueltos que plegar.</summary>
    [Fact]
    public void Plegar_todo_no_agrega_la_clave_de_los_sueltos_si_no_tienen_cabecera()
    {
        var stacks = new List<DockerPanel.GrupoProyecto> { new("alfa", [Corriendo("web")], []) };

        Assert.Equal(["alfa"], DockerPanel.NombresPlegables([Corriendo("web")], stacks));
        Assert.Empty(DockerPanel.NombresPlegables([Suelto("suelto", "running", "Up 1 hour")], []));
    }

    /// <summary>Con cabecera, los sueltos se evalúan juntos con el mismo criterio que un stack.</summary>
    [Fact]
    public void Los_sueltos_con_cabecera_se_evaluan_como_un_grupo()
    {
        List<ContainerInfo> sanos = [Suelto("uno", "running", "Up 1 hour"), Suelto("dos", "running", "Up 1 hour")];
        List<ContainerInfo> incompletos = [Suelto("uno", "running", "Up 1 hour"), Suelto("dos", "exited", "Exited (1) 1 hour ago")];

        Assert.Empty(DockerPanel.SueltosConProblemas(sanos, conCabecera: true));
        Assert.Equal(["uno", "dos"], DockerPanel.SueltosConProblemas(incompletos, conCabecera: true).Select(c => c.Name));
    }

    /// <summary>Sin cabecera, cada suelto se muestra o no por su cuenta.</summary>
    [Fact]
    public void Los_sueltos_sin_cabecera_se_evaluan_uno_por_uno()
    {
        List<ContainerInfo> sueltos =
        [
            Suelto("uno", "running", "Up 1 hour"),
            Suelto("dos", "exited", "Exited (1) 1 hour ago"),
            Suelto("tres", "running", "Up 5 minutes (unhealthy)"),
            Suelto("cuatro", "exited", "Exited (0) 1 hour ago"),
        ];

        Assert.Equal(
            ["dos", "tres"],
            DockerPanel.SueltosConProblemas(sueltos, conCabecera: false).Select(c => c.Name));
    }

    /// <summary>El resumen suma cuántos stacks tienen problemas.</summary>
    [Fact]
    public void El_resumen_dice_cuantos_stacks_tienen_problemas()
    {
        var sano = new DockerPanel.GrupoProyecto("sano", [Corriendo("web")], []);
        var incompleto = new DockerPanel.GrupoProyecto(
            "incompleto", [Corriendo("web"), Servicio("db", "exited", "Exited (1) 1 hour ago")], []);

        var texto = DockerPanel.Detalle(
            [.. sano.Contenedores, .. incompleto.Contenedores], [sano, incompleto]);

        Assert.Contains("2 proyecto(s) compose", texto, StringComparison.Ordinal);
        Assert.Contains("1 stack(s) con problemas", texto, StringComparison.Ordinal);
        Assert.StartsWith("2 de 3 contenedores corriendo", texto, StringComparison.Ordinal);
    }

    /// <summary>Sin stacks el resumen no habla de problemas de stacks.</summary>
    [Fact]
    public void Sin_stacks_el_resumen_no_habla_de_problemas()
    {
        var texto = DockerPanel.Detalle([Suelto("uno", "running", "Up 1 hour")], []);

        Assert.Equal("1 de 1 contenedores corriendo", texto);
    }

    /// <summary>Entrar al contenedor deja el comando escrito en el prompt sin ejecutarlo.</summary>
    [Theory]
    [InlineData(false, "docker exec -it 'miapp-web-1' sh -c 'command -v bash >/dev/null && exec bash || exec sh'")]
    [InlineData(true, "sudo docker exec -it 'miapp-web-1' sh -c 'command -v bash >/dev/null && exec bash || exec sh'")]
    public void Entrar_escribe_el_comando_sin_ejecutarlo(bool conSudo, string esperado)
    {
        var escritos = new List<(string Texto, bool Ejecutar)>();

        var escrito = DockerPanel.EscribirEntrada(
            null!, (texto, ejecutar) => escritos.Add((texto, ejecutar)), "miapp-web-1", conSudo);

        Assert.True(escrito);
        Assert.Equal((esperado, false), Assert.Single(escritos));
    }

    /// <summary>Las tablas en árbol deshabilitan el ordenamiento por cabecera, y el estilo global de las tablas no lo toca.</summary>
    [Fact]
    public void Las_tablas_en_arbol_no_se_reordenan_por_cabecera()
    {
        var fuente = FuenteDeLaAplicacion.Leer("Panels/PanelesPlataforma.cs");

        Assert.Contains("CanUserSortColumns = false", ClaseDe(fuente, "DockerPanel"), StringComparison.Ordinal);
        Assert.Contains("CanUserSortColumns = false", ClaseDe(fuente, "RecursosDeDockerPanel"), StringComparison.Ordinal);
        Assert.Contains("CanUserSortColumns = false", ClaseDe(fuente, "NginxPanel"), StringComparison.Ordinal);
        Assert.DoesNotContain("CanUserSortColumns", FuenteDeLaAplicacion.Leer("Themes/Estilos.xaml"), StringComparison.Ordinal);
        Assert.DoesNotContain("CanUserSortColumns", FuenteDeLaAplicacion.Leer("Panels/PanelInventario.xaml"), StringComparison.Ordinal);
    }

    /// <summary>El texto de una clase del archivo, desde su declaración hasta la siguiente clase pública.</summary>
    /// <param name="fuente">El texto del archivo.</param>
    /// <param name="clase">El nombre de la clase.</param>
    /// <returns>El texto de la clase.</returns>
    private static string ClaseDe(string fuente, string clase)
    {
        var inicio = fuente.IndexOf($"public sealed class {clase} :", StringComparison.Ordinal);

        Assert.True(inicio >= 0, $"No se encontró la clase {clase}.");

        var fin = fuente.IndexOf("\npublic sealed class ", inicio + 1, StringComparison.Ordinal);

        return fin < 0 ? fuente[inicio..] : fuente[inicio..fin];
    }
}
