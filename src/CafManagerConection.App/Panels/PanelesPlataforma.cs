using System.Runtime.Versioning;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using CafManagerConection.App.Services;
using CafManagerConection.App.Views;
using CafManagerConection.Platform;
using CafManagerConection.UseCases.Abstractions;
using CafManagerConection.App.Themes;
using CafManagerConection.Domain.Settings;
using CafManagerConection.Domain.Monitoring;

namespace CafManagerConection.App.Panels;

/// <summary>Inventario de Docker: proyectos compose con sus contenedores, y los sueltos aparte.</summary>
[SupportedOSPlatform("windows")]
public sealed class DockerPanel : PanelInventario
{
    /// <summary>Una fila de la tabla: cabecera de un stack o contenedor.</summary>
    public sealed record Fila(
        string Nombre,
        string Imagen,
        string Estado,
        string Cpu,
        string Memoria,
        string Puertos,
        bool EsCabecera,
        bool Corriendo,
        string Icono,
        Brush Color,
        string Identidad = "",
        bool IdentidadConocida = false,
        string Real = "",
        string Proyecto = "")
    {
        /// <summary>El triángulo para plegar o desplegar la cabecera; vacío en los contenedores.</summary>
        public string Pliegue { get; init; } = string.Empty;

        /// <summary>Cuánto se corre el nombre a la derecha para colgar de su stack.</summary>
        public double Sangria { get; init; }

        /// <summary>Ayuda emergente del nombre: dónde vive el stack, o el nombre real del contenedor.</summary>
        public string? AyudaDelNombre { get; init; }

        /// <summary>Ayuda emergente del estado: el texto entero que da Docker.</summary>
        public string? AyudaDelEstado { get; init; }

        /// <summary>Ayuda emergente de la imagen: el nombre completo, con registro y digest.</summary>
        public string? AyudaDeLaImagen { get; init; }

        /// <summary>Ayuda emergente de los puertos: cada uno con su dirección y desde dónde se llega.</summary>
        public string? AyudaDePuertos { get; init; }

        /// <summary>Los puertos juntados por alcance, cada grupo con su icono.</summary>
        public IReadOnlyList<TramoDePuertos> TramosDePuertos { get; init; } = [];

        /// <summary>El dominio y la ruta que el proxy publica para el contenedor, como están en sus reglas; null si no publica ninguno.</summary>
        public string? Dominio { get; init; }
    }

    /// <summary>Los puertos de un mismo alcance, con el icono que lo distingue.</summary>
    /// <param name="Icono">La clave del icono.</param>
    /// <param name="Color">El pincel del icono.</param>
    /// <param name="Texto">Los puertos, separados por comas.</param>
    public sealed record TramoDePuertos(string Icono, Brush Color, string Texto);

    /// <summary>Un proyecto compose, con sus contenedores y los servicios que no llegaron a tener uno.</summary>
    public sealed record GrupoProyecto(
        string Nombre,
        IReadOnlyList<ContainerInfo> Contenedores,
        IReadOnlyList<string> ServiciosSinContenedor)
    {
        /// <summary>Los contenedores que son servicios del proyecto: los creados con <c>docker compose run</c> quedan afuera.</summary>
        public IEnumerable<ContainerInfo> Servicios => Contenedores.Where(c => !c.ComposeOneOff);
    }

    /// <summary>Junta los contenedores por proyecto compose y les suma los servicios declarados que no llegaron a tener contenedor.</summary>
    /// <param name="todos">Los contenedores leídos.</param>
    /// <param name="proyectos">Los proyectos de <c>docker compose ls</c>, con sus servicios.</param>
    /// <returns>Un grupo por proyecto, ordenados por nombre; los contenedores sin compose quedan afuera.</returns>
    public static List<GrupoProyecto> Agrupar(
        IReadOnlyList<ContainerInfo> todos, IReadOnlyList<ComposeProject> proyectos)
    {
        var porContenedor = todos
            .Where(c => !c.IsStandalone)
            .GroupBy(c => c.ComposeProject!, StringComparer.Ordinal)
            .ToDictionary(
                g => g.Key,
                IReadOnlyList<ContainerInfo> (g) => g.ToList(),
                StringComparer.Ordinal);

        var nombres = porContenedor.Keys
            .Union(proyectos.Select(p => p.Name), StringComparer.Ordinal)
            .OrderBy(n => n, StringComparer.OrdinalIgnoreCase);

        return nombres.Select(nombre =>
        {
            var proyecto = proyectos.FirstOrDefault(p => p.Name == nombre);

            var sinLevantar = proyecto?.Services
                .Where(s => s.ContainerName is null)
                .Select(s => s.Name)
                .ToList() ?? [];

            return new GrupoProyecto(
                nombre, porContenedor.GetValueOrDefault(nombre, []), sinLevantar);
        }).ToList();
    }

    private readonly PlatformInventory _inventario;
    private readonly ControlDeDocker _control;
    private readonly string _servidor;
    private readonly DataGridColumn _columnaDeDominio;

    /// <summary>Lo último que se leyó, para saber con qué archivos y directorio volver a ejecutar compose.</summary>
    private IReadOnlyList<ContainerInfo> _contenedores = [];

    private IReadOnlyList<ComposeProject> _proyectos = [];

    /// <summary>Lo que dijo la última consulta de <c>docker compose ls</c> si falló; null si salió bien.</summary>
    private string? _errorDeCompose;

    /// <summary>Los stacks plegados, por nombre; los contenedores sin compose, con la clave vacía.</summary>
    private readonly HashSet<string> _plegados = new(StringComparer.Ordinal);

    /// <summary>Lo que se escribió en el buscador.</summary>
    private string _filtro = string.Empty;

    /// <summary>Si sólo se muestran los stacks incompletos o con un contenedor corriendo unhealthy.</summary>
    private bool _soloConProblemas;

    /// <summary>Escribe un texto en el prompt de la sesión, ejecutándolo o no; null si el panel no tiene una sesión a la que escribir.</summary>
    private readonly Action<string, bool>? _escribirEnElPrompt;

    /// <summary>El botón que pliega todos los stacks o los despliega, según cómo estén.</summary>
    private readonly Button _plegarTodo = new();

    /// <summary>Lo último que se pintó, para volver a pintarlo al plegar o al buscar sin preguntarle nada al servidor.</summary>
    private (IReadOnlyList<ContainerInfo> Todos, List<GrupoProyecto> Agrupados,
        IReadOnlyDictionary<string, string> Rutas,
        IReadOnlyDictionary<string, ContainerUsage>? Consumo)? _pintado;

    /// <summary>Crea el panel con sus columnas, el buscador y el menú contextual.</summary>
    /// <param name="inventario">Lee contenedores, proyectos y consumo.</param>
    /// <param name="control">Ejecuta las acciones sobre contenedores y stacks.</param>
    /// <param name="servidor">El nombre del servidor, para los títulos y avisos.</param>
    /// <param name="escribirEnElPrompt">Escribe un texto en el prompt de la sesión, ejecutándolo o no; null no ofrece entrar a un contenedor.</param>
    public DockerPanel(
        PlatformInventory inventario,
        ControlDeDocker control,
        string servidor,
        Action<string, bool>? escribirEnElPrompt = null)
        : base("Docker")
    {
        _inventario = inventario;
        _control = control;
        _servidor = servidor;
        _escribirEnElPrompt = escribirEnElPrompt;

        Tabla.CanUserSortColumns = false;

        ColumnaDeNombre();
        ColumnaDeEstado();
        Columna("CPU", nameof(Fila.Cpu), 0.6);
        Columna("Memoria", nameof(Fila.Memoria), 1.0);
        ColumnaDePuertos();
        _columnaDeDominio = ColumnaDeDominio();
        ColumnaDeImagen();

        ItemContainerStyle();
        PonerBarra(BarraDeBusqueda());

        Tabla.MouseDoubleClick += (_, e) => AlDobleClic(e);
        Tabla.PreviewKeyDown += (_, e) => AlTeclear(e);

        Tabla.ContextMenuOpening += (_, e) =>
        {
            var menu = MenuDeContenedor();

            if (menu is null)
            {
                e.Handled = true;
                return;
            }

            Tabla.ContextMenu = menu;
        };
    }

    /// <summary>El contenedor elegido, o null si lo elegido es la cabecera de un proyecto.</summary>
    private Fila? Elegido =>
        Tabla.SelectedItem is Fila f && !f.EsCabecera && ControlDeDocker.EsNombreValido(f.Real)
            ? f
            : null;

    /// <summary>El proyecto compose de la fila elegida, sea la cabecera o uno de sus contenedores.</summary>
    private string? ProyectoElegido =>
        Tabla.SelectedItem is Fila { Proyecto.Length: > 0 } f ? f.Proyecto : null;

    /// <summary>El menú contextual de la fila elegida: acciones del contenedor y de su proyecto compose.</summary>
    /// <returns>El menú, o null si la fila no ofrece nada.</returns>
    private ContextMenu? MenuDeContenedor()
    {
        var proyecto = ProyectoElegido;

        if (Elegido is not { } elegido)
        {
            return proyecto is null ? null : MenuDeProyecto(new ContextMenu(), proyecto);
        }

        var menu = new ContextMenu();

        void Item(string texto, Action accion, string? icono = null, Brush? color = null) =>
            menu.Items.Add(MenuIconos.Item(texto, accion, icono: icono, color: color));

        Item("Ver detalle…", AbrirFicha);

        if (_escribirEnElPrompt is not null && elegido.Corriendo)
        {
            Item(
                "Entrar al contenedor",
                () => EntrarAlContenedor(elegido.Real, conSudo: false),
                IconosDeLaInterfaz.Ssh, (Brush)FindResource("Texto"));
            Item(
                "Entrar al contenedor (con sudo)",
                () => EntrarAlContenedor(elegido.Real, conSudo: true),
                IconosDeLaInterfaz.Elevar, (Brush)FindResource("Texto"));
        }

        menu.Items.Add(new Separator());
        Item(
            "Reiniciar contenedor…",
            () => _ = EjecutarAsync(AccionDeContenedor.Reiniciar, elegido),
            IconosDeLaInterfaz.Reconectar, (Brush)FindResource("Texto"));

        if (elegido.Corriendo)
        {
            Item(
                "Detener contenedor…",
                () => _ = EjecutarAsync(AccionDeContenedor.Detener, elegido),
                IconosDeLaInterfaz.Detener, (Brush)FindResource("Destructivo"));
        }
        else
        {
            Item(
                "Iniciar contenedor…",
                () => _ = EjecutarAsync(AccionDeContenedor.Iniciar, elegido),
                IconosDeLaInterfaz.Iniciar, (Brush)FindResource("EstadoConectado"));
        }

        if (proyecto is not null)
        {
            menu.Items.Add(new Separator());
            AgregarActualizarServicio(menu, proyecto, elegido);
            MenuDeProyecto(menu, proyecto);
        }

        return menu;
    }

    /// <summary>Agrega «Actualizar este servicio» si el contenedor es de un servicio de compose; deshabilitado, con la razón en la ayuda, si el proyecto no se puede ejecutar.</summary>
    /// <param name="menu">El menú al que se agrega.</param>
    /// <param name="proyecto">El nombre del proyecto compose.</param>
    /// <param name="contenedor">La fila del contenedor elegido.</param>
    private void AgregarActualizarServicio(ContextMenu menu, string proyecto, Fila contenedor)
    {
        if (_contenedores.FirstOrDefault(c => c.Name == contenedor.Real)
            is not { ComposeOneOff: false, ComposeService: { Length: > 0 } servicio })
        {
            return;
        }

        var problema = MotivoSinCompose
            ?? (AccionesDeComposeEnCurso.Que(_servidor, proyecto) is { } enCurso
                ? YaEnCurso(proyecto, enCurso)
                : ComandosDeCompose.Validar(DestinoDeCompose.Resolver(proyecto, _proyectos, _contenedores), servicio));

        var item = MenuIconos.Item(
            "Actualizar este servicio (pull + up -d)…",
            () => _ = EjecutarComposeAsync(AccionDeCompose.PullYUp, proyecto, servicio: servicio),
            icono: IconosDeLaInterfaz.Refrescar,
            color: (Brush)FindResource("Texto"));

        item.IsEnabled = problema is null;
        item.ToolTip = problema ?? $"Baja la imagen de «{servicio}» y recrea sólo su contenedor; el resto del stack no se toca.";
        ToolTipService.SetShowOnDisabled(item, true);
        menu.Items.Add(item);
        menu.Items.Add(new Separator());
    }

    /// <summary>Agrega las acciones de compose sobre el proyecto entero; si no se pueden ejecutar, quedan deshabilitadas y se dice por qué.</summary>
    /// <param name="menu">El menú al que se agregan.</param>
    /// <param name="proyecto">El nombre del proyecto compose.</param>
    /// <returns>El mismo menú.</returns>
    private ContextMenu MenuDeProyecto(ContextMenu menu, string proyecto)
    {
        var texto = (Brush)FindResource("Texto");
        var problema = MotivoSinCompose
            ?? (AccionesDeComposeEnCurso.Que(_servidor, proyecto) is { } enCurso
                ? YaEnCurso(proyecto, enCurso)
                : ComandosDeCompose.Validar(DestinoDeCompose.Resolver(proyecto, _proyectos, _contenedores)));

        void Item(string encabezado, AccionDeCompose accion, string icono, Brush color)
        {
            var item = MenuIconos.Item(
                encabezado, () => _ = EjecutarComposeAsync(accion, proyecto), icono: icono, color: color);

            item.IsEnabled = problema is null;
            menu.Items.Add(item);
        }

        menu.Items.Add(MenuIconos.Item(
            $"Ver el stack «{proyecto}»…", () => AbrirStack(proyecto),
            icono: IconosDeLaInterfaz.Stack, color: texto));
        menu.Items.Add(new Separator());

        Item($"docker compose pull  ·  {proyecto}", AccionDeCompose.Pull,
            IconosDeLaInterfaz.Bajar, texto);
        Item($"docker compose up -d  ·  {proyecto}…", AccionDeCompose.Up,
            IconosDeLaInterfaz.Levantar, (Brush)FindResource("EstadoConectado"));
        Item($"Pull + up -d  ·  {proyecto}…", AccionDeCompose.PullYUp,
            IconosDeLaInterfaz.Refrescar, texto);
        menu.Items.Add(new Separator());
        Item($"docker compose restart  ·  {proyecto}…", AccionDeCompose.Restart,
            IconosDeLaInterfaz.Reconectar, texto);
        Item($"docker compose stop  ·  {proyecto}…", AccionDeCompose.Stop,
            IconosDeLaInterfaz.Detener, (Brush)FindResource("Destructivo"));
        Item($"docker compose start  ·  {proyecto}…", AccionDeCompose.Start,
            IconosDeLaInterfaz.Iniciar, (Brush)FindResource("EstadoConectado"));

        if (problema is not null)
        {
            var aviso = MenuIconos.Item(
                string.Empty,
                () => { },
                icono: IconosDeLaInterfaz.Alerta,
                color: (Brush)FindResource("TextoTenue"));

            aviso.Header = new TextBlock { Text = problema, TextWrapping = TextWrapping.Wrap, MaxWidth = 380 };
            aviso.IsEnabled = false;
            menu.Items.Add(aviso);
        }

        return menu;
    }

    /// <summary>Por qué las acciones de compose no se pueden ejecutar en este servidor.</summary>
    /// <returns>La explicación si la última consulta de compose dijo que falta el plugin; null si no hay un motivo de servidor, como ante un tiempo agotado.</returns>
    private string? MotivoSinCompose =>
        PlatformInventory.FaltaElPluginDeCompose(_errorDeCompose) ? PlatformInventory.SinPluginDeCompose : null;

    /// <summary>Suma al resumen lo que dijo <c>docker compose ls</c> si falló.</summary>
    /// <param name="resumen">El resumen del pie.</param>
    /// <returns>El resumen con el error de compose al final; tal cual si compose contestó.</returns>
    private string ConErrorDeCompose(string resumen) =>
        _errorDeCompose is { Length: > 0 } error ? $"{resumen} · sin datos de compose: {error}" : resumen;

    /// <summary>El aviso de que el proyecto ya tiene una acción de compose en curso.</summary>
    /// <param name="proyecto">El nombre del proyecto compose.</param>
    /// <param name="verbo">Lo que se está ejecutando.</param>
    /// <returns>El texto para el usuario.</returns>
    private string YaEnCurso(string proyecto, string verbo) =>
        $"Ya hay un docker compose {verbo} en curso sobre «{proyecto}» en {_servidor}: "
        + "hay que esperar a que termine.";

    /// <summary>Ejecuta una acción de compose sobre el proyecto, con confirmación si arranca o recrea contenedores, mostrando la salida mientras llega.</summary>
    /// <param name="accion">Qué se ejecuta.</param>
    /// <param name="proyecto">El nombre del proyecto compose.</param>
    /// <param name="sobre">La ventana sobre la que se pregunta y se avisa; null para la del panel.</param>
    /// <param name="servicio">El servicio sobre el que actúa la acción; null si actúa sobre el proyecto entero.</param>
    private async Task EjecutarComposeAsync(
        AccionDeCompose accion, string proyecto, Window? sobre = null, string? servicio = null)
    {
        if (Window.GetWindow(this) is not { } ventana)
        {
            return;
        }

        var avisos = sobre ?? ventana;
        var verbo = ComandosDeCompose.Verbo(accion, servicio);

        if (ComandosDeCompose.ValidarServicio(servicio) is { } servicioInvalido)
        {
            Dialogos.Advertir(avisos, $"No se puede ejecutar {verbo}", servicioInvalido);
            return;
        }

        if (MotivoSinCompose is { } sinCompose)
        {
            Dialogos.Advertir(avisos, $"No se puede ejecutar {verbo}", sinCompose);
            return;
        }

        if (AccionesDeComposeEnCurso.Que(_servidor, proyecto) is { } enCurso)
        {
            Dialogos.Advertir(avisos, $"No se puede ejecutar {verbo}", YaEnCurso(proyecto, enCurso));
            return;
        }

        if (await DestinoAlDiaAsync(avisos, proyecto, verbo).ConfigureAwait(true) is not { } destino)
        {
            return;
        }

        if (accion != AccionDeCompose.Pull && !ConfirmarCompose(avisos, accion, destino, servicio))
        {
            return;
        }

        if (!AccionesDeComposeEnCurso.Tomar(_servidor, proyecto, verbo))
        {
            Dialogos.Advertir(
                avisos,
                $"No se puede ejecutar {verbo}",
                YaEnCurso(proyecto, AccionesDeComposeEnCurso.Que(_servidor, proyecto) ?? verbo));
            return;
        }

        try
        {
            await CorrerComposeAsync(ventana, avisos, accion, destino, servicio).ConfigureAwait(true);
        }
        finally
        {
            AccionesDeComposeEnCurso.Soltar(_servidor, proyecto);
        }
    }

    /// <summary>Vuelve a leer cómo se levantó el proyecto y devuelve el destino si se puede ejecutar; si no, avisa por qué.</summary>
    /// <param name="ventana">Sobre qué ventana avisar.</param>
    /// <param name="proyecto">El nombre del proyecto compose.</param>
    /// <param name="verbo">Lo que se quiere ejecutar, para el aviso.</param>
    /// <returns>El destino, o null si no se puede ejecutar.</returns>
    private async Task<DestinoDeCompose?> DestinoAlDiaAsync(Window ventana, string proyecto, string verbo)
    {
        InventoryResult<DestinoDeCompose> leido;

        using (Trabajando($"Leyendo cómo se levantó «{proyecto}»…"))
        {
            leido = await _control.ResolverDestinoAsync(proyecto, _proyectos).ConfigureAwait(true);
        }

        var problema = leido.Success
            ? ComandosDeCompose.Validar(leido.Value!)
            : leido.Error ?? $"Docker no contestó al leer las etiquetas de «{proyecto}».";

        if (problema is null)
        {
            return leido.Value;
        }

        Dialogos.Advertir(ventana, $"No se puede ejecutar {verbo}", problema);
        return null;
    }

    /// <summary>Pregunta antes de una acción que arranca, detiene o recrea contenedores, diciendo qué hace y con qué archivos.</summary>
    /// <param name="ventana">Sobre qué ventana preguntar.</param>
    /// <param name="accion">Cualquier acción salvo el pull solo.</param>
    /// <param name="destino">El proyecto, ya validado.</param>
    /// <param name="servicio">El servicio sobre el que actúa la acción; null si actúa sobre el proyecto entero.</param>
    /// <returns>Si se confirmó.</returns>
    private bool ConfirmarCompose(
        Window ventana, AccionDeCompose accion, DestinoDeCompose destino, string? servicio = null)
    {
        if (servicio is not null)
        {
            return Dialogos.Confirmar(
                ventana,
                $"¿docker compose {ComandosDeCompose.Verbo(accion, servicio)}?",
                DetalleDeActualizarServicio(_servidor, destino, servicio),
                "Actualizar servicio");
        }

        var verbo = ComandosDeCompose.Verbo(accion);
        var n = Environment.NewLine;
        var levanta = accion is AccionDeCompose.Up or AccionDeCompose.PullYUp;

        var (efecto, boton) = accion switch
        {
            AccionDeCompose.Stop => (
                "Los contenedores del stack se detienen y el servicio queda caído hasta iniciarlos de nuevo. "
                + "No se borran contenedores, redes ni volúmenes.",
                "Detener"),
            AccionDeCompose.Start => (
                "Arrancan los contenedores detenidos del stack. No crea los que falten ni toma cambios "
                + "del compose: para eso está up -d.",
                "Iniciar"),
            AccionDeCompose.Restart => (
                "Los contenedores del stack se reinician sin recrearse: no toman imágenes nuevas ni cambios "
                + "del compose, y quedan unos segundos sin servicio.",
                "Reiniciar"),
            AccionDeCompose.Up => (
                "Los contenedores cuya imagen o definición cambió se recrean y quedan unos segundos sin servicio.",
                "Levantar"),
            _ => (
                "Los contenedores cuya imagen o definición cambió se recrean y quedan unos segundos sin servicio.",
                "Actualizar y levantar"),
        };

        var detalle = new System.Text.StringBuilder()
            .Append($"Se va a ejecutar docker compose {verbo} sobre el proyecto «{destino.Proyecto}» ")
            .Append($"en {_servidor}. {efecto}");

        if (levanta && ServiciosQueArrancan(destino.Proyecto, _contenedores, _proyectos) is { Count: > 0 } arrancan)
        {
            detalle.Append($"{n}{n}También arrancan los que hoy están detenidos o sin levantar: ")
                .Append(string.Join(", ", arrancan)).Append('.');
        }

        detalle.Append($"{n}{n}Archivos: {string.Join(", ", destino.Archivos)}");

        if (destino.Directorio is { } directorio)
        {
            detalle.Append($"{n}Directorio: {directorio}");
        }

        if (destino.ArchivosDeEntorno is { Count: > 0 } entorno)
        {
            detalle.Append($"{n}Archivos de entorno: {string.Join(", ", entorno)}");
        }

        if (levanta)
        {
            detalle.Append($"{n}{n}No se pasa ningún --profile: los servicios que sólo se levantan con uno quedan afuera.");
        }

        return Dialogos.Confirmar(ventana, $"¿docker compose {verbo}?", detalle.ToString(), boton);
    }

    /// <summary>El texto de la confirmación de actualizar un solo servicio: qué se ejecuta sobre él, con qué archivos, y que el resto del stack no se toca.</summary>
    /// <param name="servidor">El nombre del servidor.</param>
    /// <param name="destino">El proyecto, ya validado.</param>
    /// <param name="servicio">El servicio que se actualiza.</param>
    /// <returns>El texto del diálogo.</returns>
    public static string DetalleDeActualizarServicio(string servidor, DestinoDeCompose destino, string servicio)
    {
        var n = Environment.NewLine;

        var detalle = new System.Text.StringBuilder()
            .Append($"Se va a ejecutar sobre el servicio «{servicio}» del proyecto «{destino.Proyecto}» en {servidor}: ")
            .Append($"docker compose pull {servicio} y, si salió bien, docker compose up -d --no-deps {servicio}.")
            .Append($"{n}{n}Se baja la imagen de «{servicio}» y, si cambió, se recrea sólo su contenedor, que queda unos segundos sin servicio. ")
            .Append("El resto del stack no se modifica: no se bajan sus imágenes ni se recrean o arrancan sus contenedores.")
            .Append($"{n}{n}Archivos: {string.Join(", ", destino.Archivos)}");

        if (destino.Directorio is { } directorio)
        {
            detalle.Append($"{n}Directorio: {directorio}");
        }

        if (destino.ArchivosDeEntorno is { Count: > 0 } entorno)
        {
            detalle.Append($"{n}Archivos de entorno: {string.Join(", ", entorno)}");
        }

        return detalle.ToString();
    }

    /// <summary>Los servicios del proyecto que un <c>up -d</c> va a arrancar: los de contenedores detenidos y los que nunca tuvieron uno.</summary>
    /// <param name="proyecto">El nombre del proyecto compose.</param>
    /// <param name="todos">Los contenedores leídos.</param>
    /// <param name="proyectos">Los proyectos de <c>docker compose ls</c>, con sus servicios.</param>
    /// <returns>Los nombres de servicio, ordenados y sin repetir.</returns>
    public static IReadOnlyList<string> ServiciosQueArrancan(
        string proyecto, IReadOnlyList<ContainerInfo> todos, IReadOnlyList<ComposeProject> proyectos)
    {
        if (Agrupar(todos, proyectos).FirstOrDefault(g => g.Nombre == proyecto) is not { } grupo)
        {
            return [];
        }

        return grupo.Servicios
            .Where(c => !c.IsRunning)
            .Select(c => c.ComposeService ?? c.Name)
            .Concat(grupo.ServiciosSinContenedor)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(s => s, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>Corre la acción con la salida a la vista y la opción de cancelar, deja el resultado en el mismo visor y refresca la tabla, salvo que la pestaña se haya cerrado mientras corría.</summary>
    /// <param name="ventana">La ventana dueña del visor: la del panel, que sigue abierta aunque se cierre la que pidió la acción.</param>
    /// <param name="avisos">La ventana sobre la que se avisa si no se ejecutó.</param>
    /// <param name="accion">Qué se ejecuta.</param>
    /// <param name="destino">El proyecto, ya validado y confirmado.</param>
    /// <param name="servicio">El servicio sobre el que actúa la acción; null si actúa sobre el proyecto entero.</param>
    private async Task CorrerComposeAsync(
        Window ventana, Window avisos, AccionDeCompose accion, DestinoDeCompose destino, string? servicio = null)
    {
        var verbo = ComandosDeCompose.Verbo(accion, servicio);
        var titulo = $"docker compose {verbo} · {destino.Proyecto} · {_servidor}";

        using var cancelar = new CancellationTokenSource();
        var visor = TextViewerWindow.AbrirEnVivo(ventana, $"{titulo} · en curso", cancelar.Cancel);

        var queHace = accion switch
        {
            _ when servicio is not null => $"Actualizando el servicio «{servicio}» de",
            AccionDeCompose.Pull => "Bajando imágenes de",
            AccionDeCompose.Up => "Levantando",
            AccionDeCompose.Stop => "Deteniendo",
            AccionDeCompose.Start => "Iniciando",
            AccionDeCompose.Restart => "Reiniciando",
            _ => "Bajando imágenes y levantando",
        };

        var reloj = System.Diagnostics.Stopwatch.StartNew();
        string Contado() => $"{queHace} «{destino.Proyecto}»… {reloj.Elapsed:m\\:ss}";

        ResultadoDeCompose r;

        // Puede tardar minutos: la franja dice cuánto lleva para que no parezca colgado.
        using (Trabajando(Contado()))
        {
            var tic = new System.Windows.Threading.DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(1),
            };

            tic.Tick += (_, _) => ActualizarTrabajando(Contado());
            tic.Start();

            try
            {
                r = await _control
                    .EjecutarComposeAsync(accion, destino, visor.Agregar, cancelar.Token, servicio)
                    .ConfigureAwait(true);
            }
            finally
            {
                tic.Stop();
            }
        }

        if (r.Desenlace == DesenlaceDeCompose.NoSeEjecuto)
        {
            visor.Terminar($"{titulo} · no se ejecutó", r.Texto);
            visor.Close();
            Dialogos.Advertir(
                avisos,
                $"No se ejecutó {verbo}",
                r.Texto + OrigenDeLosArchivos(destino.Proyecto));
            return;
        }

        var pasos = accion == AccionDeCompose.PullYUp && r.Pasos.Length > 0 ? $" · {r.Pasos}" : string.Empty;

        visor.Terminar(
            $"{titulo} · {(r.Exito ? "terminó bien" : "terminó con error")}{pasos}", r.Texto);

        try
        {
            await RefrescarAsync().ConfigureAwait(true);
        }
        catch (ObjectDisposedException)
        {
        }
    }

    /// <summary>Los archivos y el directorio del proyecto tal como los informa el servidor, antes de completar las rutas.</summary>
    /// <param name="proyecto">El nombre del proyecto compose.</param>
    /// <returns>El texto, precedido de una línea en blanco, o vacío si el servidor no informa nada.</returns>
    private string OrigenDeLosArchivos(string proyecto)
    {
        var lineas = new List<string>();

        if (_proyectos.FirstOrDefault(p => p.Name == proyecto) is { FilePath.Length: > 0 } listado)
        {
            lineas.Add($"docker compose ls: {listado.FilePath}");
        }

        if (_contenedores.FirstOrDefault(c => c.ComposeProject == proyecto && !c.ComposeOneOff
                && (c.ComposeConfigFiles ?? c.ComposeWorkingDir) is not null) is { } contenedor)
        {
            lineas.Add($"config_files de {contenedor.Name}: {contenedor.ComposeConfigFiles ?? "—"}");
            lineas.Add($"working_dir de {contenedor.Name}: {contenedor.ComposeWorkingDir ?? "—"}");
        }

        return lineas.Count == 0
            ? string.Empty
            : $"{Environment.NewLine}{Environment.NewLine}Lo que informa el servidor:{Environment.NewLine}"
              + string.Join(Environment.NewLine, lineas);
    }

    /// <summary>Abre la ficha del contenedor elegido; si no hay uno elegido, no hace nada.</summary>
    private void AbrirFicha()
    {
        if (Elegido is not { } elegido || Window.GetWindow(this) is not { } ventana)
        {
            return;
        }

        var ficha = new ContenedorWindow(_control, elegido.Real, _servidor, _escribirEnElPrompt) { Owner = ventana };

        ficha.ShowDialog();

        if (ficha.Cambio)
        {
            _ = RefrescarAsync();
        }
    }

    /// <summary>Escribe en el prompt de la sesión el comando que abre un shell dentro del contenedor, sin ejecutarlo.</summary>
    /// <param name="contenedor">El nombre del contenedor.</param>
    /// <param name="conSudo">Si el comando lleva sudo delante.</param>
    private void EntrarAlContenedor(string contenedor, bool conSudo)
    {
        if (_escribirEnElPrompt is { } escribir && Window.GetWindow(this) is { } ventana)
        {
            EscribirEntrada(ventana, escribir, contenedor, conSudo);
        }
    }

    /// <summary>Escribe en el prompt de la sesión, sin ejecutarlo, el comando que abre un shell dentro del contenedor; si el nombre no es válido no escribe nada y avisa.</summary>
    /// <param name="sobre">La ventana sobre la que se avisa si no se puede.</param>
    /// <param name="escribirEnElPrompt">Escribe un texto en el prompt de la sesión, ejecutándolo o no.</param>
    /// <param name="contenedor">El nombre del contenedor.</param>
    /// <param name="conSudo">Si el comando lleva sudo delante.</param>
    /// <returns>True si el comando quedó escrito.</returns>
    public static bool EscribirEntrada(
        Window sobre, Action<string, bool> escribirEnElPrompt, string contenedor, bool conSudo)
    {
        if (ControlDeDocker.ComandoParaEntrar(contenedor, conSudo) is not { } comando)
        {
            Dialogos.Advertir(
                sobre,
                "No se puede entrar al contenedor",
                $"«{contenedor}» no parece un nombre de contenedor y no se escribió nada en el terminal.");
            return false;
        }

        escribirEnElPrompt(comando, false);

        return true;
    }

    /// <summary>Abre la ficha del stack: cómo se levantó, sus servicios, dependencias, redes y registro.</summary>
    /// <param name="proyecto">El nombre del proyecto compose.</param>
    private void AbrirStack(string proyecto)
    {
        if (Window.GetWindow(this) is not { } ventana)
        {
            return;
        }

        var ficha = new StackWindow(
            _control,
            proyecto,
            _servidor,
            _proyectos,
            (accion, sobre) => EjecutarComposeAsync(accion, proyecto, sobre),
            (servicio, sobre) => EjecutarComposeAsync(AccionDeCompose.PullYUp, proyecto, sobre, servicio),
            _escribirEnElPrompt)
        {
            Owner = ventana,
        };

        ficha.ShowDialog();
    }

    /// <summary>El doble clic abre la ficha del stack sobre una cabecera y la del contenedor sobre uno; sobre el triángulo de plegar no abre nada.</summary>
    /// <param name="e">El clic, para saber sobre qué cayó.</param>
    private void AlDobleClic(System.Windows.Input.MouseButtonEventArgs e)
    {
        if (EsDelPliegue(e.OriginalSource as DependencyObject))
        {
            return;
        }

        if (Tabla.SelectedItem is Fila { EsCabecera: true, Proyecto.Length: > 0 } cabecera)
        {
            AbrirStack(cabecera.Proyecto);
            return;
        }

        AbrirFicha();
    }

    /// <summary>Con una cabecera elegida, la flecha izquierda la pliega y la derecha la despliega.</summary>
    /// <param name="e">La tecla.</param>
    private void AlTeclear(System.Windows.Input.KeyEventArgs e)
    {
        if (Tabla.SelectedItem is not Fila { EsCabecera: true } cabecera)
        {
            return;
        }

        var plegar = e.Key switch
        {
            System.Windows.Input.Key.Left => true,
            System.Windows.Input.Key.Right => false,
            _ => (bool?)null,
        };

        if (plegar is { } si && _plegados.Contains(cabecera.Proyecto) != si)
        {
            Alternar(cabecera.Proyecto);
            e.Handled = true;
        }
    }

    /// <summary>Pliega el grupo si está desplegado y al revés, y vuelve a pintar.</summary>
    /// <param name="grupo">El nombre del stack, o vacío para los contenedores sin compose.</param>
    private void Alternar(string grupo)
    {
        if (!_plegados.Remove(grupo))
        {
            _plegados.Add(grupo);
        }

        Repintar();
    }

    /// <summary>Vuelve a pintar lo último leído, con el plegado y la búsqueda de ahora.</summary>
    private void Repintar()
    {
        if (_pintado is { } p)
        {
            Pintar(p.Todos, p.Agrupados, p.Rutas, p.Consumo);
        }
    }

    /// <summary>El buscador de la barra: filtra stacks, servicios y contenedores mientras se escribe; Escape lo limpia.</summary>
    /// <returns>El campo, listo para la barra del panel.</returns>
    private TextBox Buscador()
    {
        var campo = new TextBox
        {
            Width = 300,
            HorizontalAlignment = HorizontalAlignment.Left,
            Tag = "Buscar stack, servicio o imagen…",
            ToolTip = "Muestra los stacks cuyo nombre coincide, y de los demás sólo los servicios que coinciden.",
        };

        campo.SetResourceReference(StyleProperty, "CampoBusqueda");

        campo.TextChanged += (_, _) =>
        {
            _filtro = campo.Text.Trim();
            Repintar();
        };

        campo.KeyDown += (_, e) =>
        {
            if (e.Key == System.Windows.Input.Key.Escape && campo.Text.Length > 0)
            {
                campo.Clear();
                e.Handled = true;
            }
        };

        return campo;
    }

    /// <summary>La barra del panel: el buscador, «Plegar todo / Desplegar todo» y el conmutador «sólo con problemas».</summary>
    /// <returns>La barra, que pasa los controles a la línea de abajo si el panel es angosto.</returns>
    private WrapPanel BarraDeBusqueda()
    {
        var buscador = Buscador();
        buscador.Margin = new Thickness(0, 0, 8, 4);

        _plegarTodo.Content = TextoDePlegarTodo;
        _plegarTodo.Margin = new Thickness(0, 0, 8, 4);
        _plegarTodo.ToolTip = "Pliega todos los stacks para ver sólo sus cabeceras; si ya están todos plegados, los despliega.";
        _plegarTodo.SetResourceReference(StyleProperty, "BotonSecundario");
        ToolTipService.SetInitialShowDelay(_plegarTodo, DemoraDeLaAyuda);
        _plegarTodo.Click += (_, _) => AlPlegarTodo();

        var problemas = new System.Windows.Controls.Primitives.ToggleButton
        {
            Content = "Sólo con problemas",
            Margin = new Thickness(0, 0, 0, 4),
            VerticalAlignment = VerticalAlignment.Center,
            ToolTip = "Sólo los stacks con servicios sin correr o con un contenedor unhealthy. Apretalo de nuevo para ver todo.",
        };

        problemas.SetResourceReference(StyleProperty, "ChipDeFiltro");
        ToolTipService.SetInitialShowDelay(problemas, DemoraDeLaAyuda);

        problemas.Click += (_, _) =>
        {
            _soloConProblemas = problemas.IsChecked == true;
            Repintar();
        };

        return new WrapPanel { Children = { buscador, _plegarTodo, problemas } };
    }

    /// <summary>Pliega todos los stacks, o los despliega si ya están todos plegados.</summary>
    private void AlPlegarTodo()
    {
        if (_pintado is not { } p)
        {
            return;
        }

        var plegables = NombresPlegables(p.Todos, p.Agrupados);

        if (EstanTodosPlegados(plegables))
        {
            _plegados.Clear();
        }
        else
        {
            _plegados.UnionWith(plegables);
        }

        Repintar();
    }

    /// <summary>Si todo lo que se puede plegar está plegado.</summary>
    /// <param name="plegables">Los nombres que se pueden plegar.</param>
    /// <returns>Verdadero si hay algo que plegar y todo está plegado.</returns>
    private bool EstanTodosPlegados(IReadOnlyList<string> plegables) =>
        plegables.Count > 0 && plegables.All(_plegados.Contains);

    /// <summary>Lo que dice el botón de plegar cuando hay algo desplegado.</summary>
    private const string TextoDePlegarTodo = "Plegar todo";

    /// <summary>Lo que dice el botón de plegar cuando todo está plegado.</summary>
    private const string TextoDeDesplegarTodo = "Desplegar todo";

    /// <summary>Los nombres de lo que tiene cabecera y se puede plegar: cada stack y, si hay stacks y contenedores sueltos, los sueltos con la clave vacía.</summary>
    /// <param name="todos">Los contenedores leídos.</param>
    /// <param name="agrupados">Los stacks.</param>
    /// <returns>Los nombres, en el orden en que se pintan.</returns>
    public static IReadOnlyList<string> NombresPlegables(
        IReadOnlyList<ContainerInfo> todos, IReadOnlyList<GrupoProyecto> agrupados)
    {
        var nombres = agrupados.Select(g => g.Nombre).ToList();

        if (agrupados.Count > 0 && todos.Any(c => c.IsStandalone))
        {
            nombres.Add(string.Empty);
        }

        return nombres;
    }

    /// <summary>Inicia, detiene o reinicia un contenedor después de confirmarlo; si falla avisa con un diálogo sin tocar la tabla, y la refresca igual porque la acción pudo haber cambiado algo.</summary>
    /// <param name="accion">Qué se hace.</param>
    /// <param name="contenedor">La fila del contenedor.</param>
    private async Task EjecutarAsync(AccionDeContenedor accion, Fila contenedor)
    {
        if (Window.GetWindow(this) is not { } ventana)
        {
            return;
        }

        var verbo = accion switch
        {
            AccionDeContenedor.Iniciar => "iniciar",
            AccionDeContenedor.Detener => "detener",
            _ => "reiniciar",
        };

        var Verbo = char.ToUpperInvariant(verbo[0]) + verbo[1..];

        var mostrado = contenedor.Nombre.Trim();

        var cual = mostrado.Equals(contenedor.Real, StringComparison.Ordinal)
            ? $"«{contenedor.Real}»"
            : $"«{mostrado}» (contenedor {contenedor.Real})";

        var confirmado = Dialogos.Confirmar(
            ventana,
            $"¿{Verbo} el contenedor?",
            $"Se va a {verbo} {cual} en {_servidor}.",
            Verbo);

        if (!confirmado)
        {
            return;
        }

        InventoryResult<string> r;

        using (Trabajando($"{Verbo}ando «{contenedor.Real}»…"))
        {
            r = await _control.EjecutarAsync(accion, contenedor.Real).ConfigureAwait(true);
        }

        if (!r.Success)
        {
            Dialogos.Advertir(
                ventana, $"No se pudo {verbo} el contenedor", r.Error ?? "Docker no contestó.");
        }

        await RefrescarAsync().ConfigureAwait(true);
    }

    /// <summary>Agrega una columna de texto simple.</summary>
    /// <param name="cabecera">El título.</param>
    /// <param name="propiedad">La propiedad de la fila que muestra.</param>
    /// <param name="peso">El ancho relativo.</param>
    private void Columna(string cabecera, string propiedad, double peso) =>
        Tabla.Columns.Add(new DataGridTextColumn
        {
            Header = cabecera,
            Binding = new Binding(propiedad),
            Width = new DataGridLength(peso, DataGridLengthUnitType.Star),
        });

    /// <summary>Columna del nombre: triángulo de plegar en las cabeceras, sangría en los servicios, icono de qué es y el nombre, entero en la ayuda emergente si no entra.</summary>
    private void ColumnaDeNombre()
    {
        var pliegue = PliegueDeCelda(nameof(Fila.Pliegue), AlTocarPliegue);

        var sangria = new FrameworkElementFactory(typeof(FrameworkElement));
        sangria.SetBinding(FrameworkElement.WidthProperty, new Binding(nameof(Fila.Sangria)));

        var icono = IconoDeCelda(
            nameof(Fila.Identidad),
            new Binding(nameof(Fila.IdentidadConocida)) { Converter = new PincelDelEnfasis() });

        ColumnaConPlantilla(
            "Nombre",
            CeldaDeNombre([pliegue, sangria, icono], nameof(Fila.Nombre), fila => (fila as Fila)?.AyudaDelNombre),
            1.8);
    }

    /// <summary>Pliega o despliega la cabecera cuyo triángulo se tocó.</summary>
    /// <param name="sender">El triángulo.</param>
    /// <param name="e">El clic; se marca atendido para que no cambie la selección.</param>
    private void AlTocarPliegue(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: Fila { EsCabecera: true } cabecera })
        {
            Tabla.SelectedItem = cabecera;
            Alternar(cabecera.Proyecto);
            e.Handled = true;
        }
    }

    /// <summary>Columna de los puertos: los expuestos a la red, los locales y los internos, cada grupo con su icono.</summary>
    private void ColumnaDePuertos()
    {
        var lista = new FrameworkElementFactory(typeof(ItemsControl));
        lista.SetBinding(ItemsControl.ItemsSourceProperty, new Binding(nameof(Fila.TramosDePuertos)));
        lista.SetBinding(FrameworkElement.ToolTipProperty, new Binding(nameof(Fila.AyudaDePuertos)));
        lista.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);

        var horizontal = new FrameworkElementFactory(typeof(StackPanel));
        horizontal.SetValue(StackPanel.OrientationProperty, Orientation.Horizontal);
        lista.SetValue(ItemsControl.ItemsPanelProperty, new ItemsPanelTemplate(horizontal));

        var tramo = new FrameworkElementFactory(typeof(StackPanel));
        tramo.SetValue(StackPanel.OrientationProperty, Orientation.Horizontal);
        tramo.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 0, 12, 0));
        tramo.AppendChild(IconoDeCelda(nameof(TramoDePuertos.Icono), new Binding(nameof(TramoDePuertos.Color))));
        tramo.AppendChild(TextoDeCelda(nameof(TramoDePuertos.Texto)));

        lista.SetValue(ItemsControl.ItemTemplateProperty, new DataTemplate { VisualTree = tramo });

        ColumnaConPlantilla("Puertos", lista, 1.4);
    }

    /// <summary>Columna del dominio y la ruta que publica el proxy, con la regla entera en la ayuda emergente; arranca oculta.</summary>
    /// <returns>La columna agregada.</returns>
    private DataGridColumn ColumnaDeDominio()
    {
        var texto = TextoDeCelda(nameof(Fila.Dominio));
        texto.SetBinding(FrameworkElement.ToolTipProperty, new Binding(nameof(Fila.Dominio)));
        texto.SetResourceReference(TextBlock.ForegroundProperty, "TextoTenue");

        ColumnaConPlantilla("Dominio / ruta", texto, 1.6);

        var columna = Tabla.Columns[^1];
        columna.Visibility = Visibility.Collapsed;

        return columna;
    }

    /// <summary>Columna de la imagen, al final y abreviada: el nombre completo queda en la ayuda emergente.</summary>
    private void ColumnaDeImagen()
    {
        var texto = TextoDeCelda(nameof(Fila.Imagen));
        texto.SetBinding(FrameworkElement.ToolTipProperty, new Binding(nameof(Fila.AyudaDeLaImagen)));
        texto.SetResourceReference(TextBlock.ForegroundProperty, "TextoTenue");

        ColumnaConPlantilla("Imagen", texto, 1.1);
    }

    /// <summary>Columna de estado, con el glifo de la gravedad al lado del texto; el texto entero de Docker queda en la ayuda emergente.</summary>
    private void ColumnaDeEstado()
    {
        var plantilla = new DataTemplate();
        var fila = new FrameworkElementFactory(typeof(StackPanel));
        fila.SetValue(StackPanel.OrientationProperty, Orientation.Horizontal);
        fila.SetBinding(FrameworkElement.ToolTipProperty, new Binding(nameof(Fila.AyudaDelEstado)));

        var icono = new FrameworkElementFactory(typeof(IconoVectorial));
        icono.SetValue(IconoVectorial.TamanoProperty, 13.0);
        icono.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 0, 6, 0));
        icono.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        icono.SetBinding(IconoVectorial.ClaveProperty, new Binding(nameof(Fila.Icono)));
        icono.SetBinding(IconoVectorial.PincelProperty, new Binding(nameof(Fila.Color)));
        fila.AppendChild(icono);

        var texto = new FrameworkElementFactory(typeof(TextBlock));
        texto.SetBinding(TextBlock.TextProperty, new Binding(nameof(Fila.Estado)));
        texto.SetBinding(TextBlock.ForegroundProperty, new Binding(nameof(Fila.Color)));
        texto.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        texto.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
        fila.AppendChild(texto);

        plantilla.VisualTree = fila;

        Tabla.Columns.Add(new DataGridTemplateColumn
        {
            Header = "Estado",
            CellTemplate = plantilla,
            Width = new DataGridLength(1.3, DataGridLengthUnitType.Star),
        });
    }

    /// <summary>Estilo de filas y celdas: las cabeceras de stack en negrita sobre una franja, y cada fila con el color de su gravedad.</summary>
    private void ItemContainerStyle()
    {
        Tabla.RowStyle = EstiloDeCabeceras(nameof(Fila.EsCabecera));

        var celda = new Style(typeof(DataGridCell), (Style)FindResource(typeof(DataGridCell)));
        celda.Setters.Add(new Setter(Control.ForegroundProperty, new Binding(nameof(Fila.Color))));
        Tabla.CellStyle = celda;
    }

    /// <summary>Glifo y pincel que le corresponden a una gravedad, ya resueltos contra el tema.</summary>
    /// <param name="gravedad">La gravedad.</param>
    /// <returns>La clave del icono y el pincel.</returns>
    private (string Icono, Brush Color) EstiloDeGravedad(GravedadDeContenedor gravedad) =>
        gravedad switch
        {
            GravedadDeContenedor.Corriendo =>
                (IconosDeLaInterfaz.Ok, (Brush)FindResource("EstadoConectado")),

            GravedadDeContenedor.Advertencia =>
                (IconosDeLaInterfaz.Alerta, (Brush)FindResource("IconoAmbar")),

            GravedadDeContenedor.Falla =>
                (IconosDeLaInterfaz.Alerta, (Brush)FindResource("EstadoError")),

            _ => (IconosDeLaInterfaz.Alerta, (Brush)FindResource("TextoTenue")),
        };

    /// <summary>Gravedad de un grupo compose, a partir de la de sus contenedores.</summary>
    /// <param name="contenedores">Los contenedores que cuentan.</param>
    /// <returns>Falla si alguno falla; si no, corriendo si alguno corre; si no, advertencia o detenido.</returns>
    private static GravedadDeContenedor GravedadDeGrupo(IEnumerable<ContainerInfo> contenedores)
    {
        var gravedades = contenedores.Select(c => c.Gravedad).ToHashSet();

        if (gravedades.Contains(GravedadDeContenedor.Falla))
        {
            return GravedadDeContenedor.Falla;
        }

        if (gravedades.Contains(GravedadDeContenedor.Corriendo))
        {
            return GravedadDeContenedor.Corriendo;
        }

        return gravedades.Contains(GravedadDeContenedor.Advertencia)
            ? GravedadDeContenedor.Advertencia
            : GravedadDeContenedor.Detenido;
    }


    /// <summary>Refresco en curso, para descartar la respuesta tardía de uno anterior.</summary>
    private int _generacion;

    // docker ps contesta en unos 100 ms, el paso de compose suma otros 870 ms y stats dos segundos y medio más.
    /// <summary>Vuelve a leer contenedores, proyectos compose y consumo, y repinta la tabla a medida que llega cada parte.</summary>
    /// <returns>La tarea del refresco.</returns>
    public override async Task RefrescarAsync()
    {
        var mia = ++_generacion;

        using var _t = Trabajando("Consultando Docker…");

        var contenedores = await _inventario.GetContainersAsync().ConfigureAwait(true);

        if (mia != _generacion)
        {
            return;
        }

        if (!contenedores.Success)
        {
            _pintado = null;
            MostrarError(contenedores.Error);
            return;
        }

        var todos = contenedores.Value!;
        _contenedores = todos;

        var agrupadosSinCompose = Agrupar(todos, []);

        Pintar(todos, agrupadosSinCompose, rutas: new Dictionary<string, string>(), consumo: null);
        MostrarResumen($"{Detalle(todos, agrupadosSinCompose)} · consultando compose…");

        var compose = await _inventario
            .GetComposeProjectsAsync(todos, incluirServicios: true).ConfigureAwait(true);

        if (mia != _generacion)
        {
            return;
        }

        var proyectos = compose.Success ? compose.Value! : [];
        _proyectos = proyectos;
        _errorDeCompose = compose.Success ? null : compose.Error ?? "compose no contestó.";

        var rutas = proyectos
            .ToDictionary(p => p.Name, p => p.FilePath, StringComparer.Ordinal);

        var agrupados = Agrupar(todos, proyectos);

        Pintar(todos, agrupados, rutas, consumo: null);
        MostrarResumen(ConErrorDeCompose($"{Detalle(todos, agrupados)} · midiendo consumo…"));

        var uso = await _inventario.GetUsageAsync().ConfigureAwait(true);

        if (mia != _generacion)
        {
            return;
        }

        Pintar(todos, agrupados, rutas, uso.Success
            ? uso.Value!
            : new Dictionary<string, ContainerUsage>(StringComparer.Ordinal));

        MostrarResumen(ConErrorDeCompose(uso.Success
            ? Detalle(todos, agrupados)
            : $"{Detalle(todos, agrupados)} · sin datos de consumo: {uso.Error}"));
    }

    /// <summary>Pinta el árbol: cada stack con sus servicios colgando, y los contenedores sin compose al final; respeta lo plegado, lo buscado y «sólo con problemas», y conserva la fila elegida.</summary>
    /// <param name="todos">Los contenedores leídos.</param>
    /// <param name="agrupados">Los stacks, con sus contenedores y servicios sin levantar.</param>
    /// <param name="rutas">Los archivos de cada stack según <c>docker compose ls</c>.</param>
    /// <param name="consumo">El consumo por contenedor; null mientras se mide.</param>
    private void Pintar(
        IReadOnlyList<ContainerInfo> todos,
        List<GrupoProyecto> agrupados,
        IReadOnlyDictionary<string, string> rutas,
        IReadOnlyDictionary<string, ContainerUsage>? consumo)
    {
        _pintado = (todos, agrupados, rutas, consumo);

        var elegida = Tabla.SelectedItem as Fila;
        var filas = new List<Fila>();

        foreach (var grupo in agrupados)
        {
            if (_soloConProblemas && !TieneProblemas(grupo))
            {
                continue;
            }

            var todoElStack = Contiene(grupo.Nombre, _filtro);
            var contenedores = grupo.Contenedores
                .Where(c => todoElStack || Coincide(c, _filtro))
                .OrderBy(c => c.ComposeService, StringComparer.OrdinalIgnoreCase)
                .ToList();
            var sinLevantar = grupo.ServiciosSinContenedor
                .Where(s => todoElStack || Contiene(s, _filtro))
                .OrderBy(s => s, StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (!todoElStack && contenedores.Count == 0 && sinLevantar.Count == 0)
            {
                continue;
            }

            var plegado = _filtro.Length == 0 && _plegados.Contains(grupo.Nombre);

            filas.Add(CabeceraDeStack(grupo, rutas.GetValueOrDefault(grupo.Nombre), consumo, plegado));

            if (plegado)
            {
                continue;
            }

            filas.AddRange(contenedores.Select(c => AFila(c, consumo, sangria: true) with { Proyecto = grupo.Nombre }));
            filas.AddRange(sinLevantar.Select(s => FilaSinContenedor(s) with { Proyecto = grupo.Nombre }));
        }

        var sueltos = todos
            .Where(c => c.IsStandalone && Coincide(c, _filtro))
            .OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (_soloConProblemas)
        {
            sueltos = SueltosConProblemas(sueltos, conCabecera: agrupados.Count > 0);
        }

        if (sueltos.Count > 0)
        {
            var conCabecera = agrupados.Count > 0;
            var plegado = conCabecera && _filtro.Length == 0 && _plegados.Contains(string.Empty);

            if (conCabecera)
            {
                filas.Add(CabeceraDeSueltos(sueltos, consumo, plegado));
            }

            if (!plegado)
            {
                filas.AddRange(sueltos.Select(c => AFila(c, consumo, sangria: conCabecera)));
            }
        }

        _columnaDeDominio.Visibility = todos.Any(c => c.DominioYRuta.Length > 0)
            ? Visibility.Visible
            : Visibility.Collapsed;

        _plegarTodo.Content = EstanTodosPlegados(NombresPlegables(todos, agrupados))
            ? TextoDeDesplegarTodo
            : TextoDePlegarTodo;

        Tabla.ItemsSource = filas;

        if (elegida is not null && filas.FirstOrDefault(f => MismaFila(f, elegida)) is { } otraVez)
        {
            Tabla.SelectedItem = otraVez;
            Tabla.ScrollIntoView(otraVez);
        }
    }

    /// <summary>Si dos filas de pintadas distintas muestran lo mismo: la misma cabecera o el mismo contenedor.</summary>
    /// <param name="a">Una fila.</param>
    /// <param name="b">La otra.</param>
    /// <returns>Verdadero si son la misma cosa.</returns>
    private static bool MismaFila(Fila a, Fila b) =>
        a.EsCabecera == b.EsCabecera
        && a.Proyecto == b.Proyecto
        && a.Real == b.Real
        && (a.EsCabecera || a.Real.Length > 0 || a.Nombre == b.Nombre);

    /// <summary>Si el texto contiene lo buscado, sin distinguir mayúsculas; sin búsqueda, todo coincide.</summary>
    /// <param name="texto">Donde se busca.</param>
    /// <param name="buscado">Lo buscado.</param>
    /// <returns>Verdadero si coincide.</returns>
    public static bool Contiene(string? texto, string buscado) =>
        buscado.Length == 0 || (texto?.Contains(buscado, StringComparison.OrdinalIgnoreCase) ?? false);

    /// <summary>Si el contenedor coincide con lo buscado por servicio, nombre, imagen o dominio.</summary>
    /// <param name="c">El contenedor.</param>
    /// <param name="buscado">Lo buscado.</param>
    /// <returns>Verdadero si coincide.</returns>
    public static bool Coincide(ContainerInfo c, string buscado) =>
        Contiene(c.ComposeService, buscado) || Contiene(c.Name, buscado) || Contiene(c.Image, buscado)
        || Contiene(c.DominioYRuta, buscado);

    /// <summary>Cuántos servicios corren, cuántos tienen que correr y cuántos terminaron bien; los servicios sin levantar cuentan como esperados y los terminados con código 0, no.</summary>
    /// <param name="servicios">Los contenedores que son servicios, sin los one-off.</param>
    /// <param name="sinLevantar">Cuántos servicios declarados nunca llegaron a tener contenedor.</param>
    /// <returns>Los que corren, los esperados y los terminados bien.</returns>
    public static (int EnMarcha, int Esperados, int Terminados) ConteoDelStack(
        IReadOnlyCollection<ContainerInfo> servicios, int sinLevantar)
    {
        var terminados = servicios.Count(c => c.TerminoBien);
        var enMarcha = servicios.Count(c => c.IsRunning);

        return (enMarcha, servicios.Count + sinLevantar - terminados, terminados);
    }

    /// <summary>Si un conjunto de servicios tiene problemas: corren menos de los que tienen que correr, o alguno que corre está unhealthy.</summary>
    /// <param name="servicios">Los contenedores que son servicios, sin los one-off.</param>
    /// <param name="sinLevantar">Cuántos servicios declarados nunca llegaron a tener contenedor.</param>
    /// <returns>Verdadero si está incompleto o tiene un contenedor corriendo con falla.</returns>
    public static bool TieneProblemas(IReadOnlyCollection<ContainerInfo> servicios, int sinLevantar = 0)
    {
        var (enMarcha, esperados, _) = ConteoDelStack(servicios, sinLevantar);

        return enMarcha < esperados
               || servicios.Any(c => c.IsRunning && c.Gravedad == GravedadDeContenedor.Falla);
    }

    /// <summary>Si el stack tiene problemas con el mismo criterio que su cabecera: servicios sin correr o sin levantar, o un contenedor corriendo unhealthy.</summary>
    /// <param name="grupo">El stack.</param>
    /// <returns>Verdadero si está incompleto o tiene un contenedor corriendo con falla.</returns>
    public static bool TieneProblemas(GrupoProyecto grupo) =>
        TieneProblemas(grupo.Servicios.ToList(), grupo.ServiciosSinContenedor.Count);

    /// <summary>Los contenedores sin stack que se muestran con «sólo con problemas»: con cabecera, el grupo entero si tiene problemas; sin cabecera, cada contenedor con problemas por su cuenta.</summary>
    /// <param name="sueltos">Los contenedores sin compose, ya filtrados por la búsqueda.</param>
    /// <param name="conCabecera">Si se pintan bajo su propia cabecera.</param>
    /// <returns>Los que se muestran.</returns>
    public static List<ContainerInfo> SueltosConProblemas(List<ContainerInfo> sueltos, bool conCabecera) =>
        conCabecera
            ? TieneProblemas(sueltos) ? sueltos : []
            : sueltos.Where(c => TieneProblemas([c])).ToList();

    /// <summary>La cabecera de un stack: cuántos corren de los que tienen que correr, los trabajos terminados aparte, y el consumo sumado.</summary>
    /// <param name="grupo">El stack.</param>
    /// <param name="ruta">Los archivos según <c>docker compose ls</c>, si los informó.</param>
    /// <param name="consumo">El consumo por contenedor; null mientras se mide.</param>
    /// <param name="plegado">Si sus servicios están ocultos.</param>
    /// <returns>La fila.</returns>
    private Fila CabeceraDeStack(
        GrupoProyecto grupo,
        string? ruta,
        IReadOnlyDictionary<string, ContainerUsage>? consumo,
        bool plegado)
    {
        var servicios = grupo.Servicios.ToList();
        var (enMarcha, esperados, terminados) = ConteoDelStack(servicios, grupo.ServiciosSinContenedor.Count);
        var (icono, color) = EstiloDeGravedad(GravedadDeGrupo(servicios.Where(c => !c.TerminoBien)));
        var (cpu, memoria) = ConsumoSumado(grupo.Contenedores, consumo);

        var estado = $"{enMarcha} de {esperados} corriendo";

        if (terminados > 0)
        {
            estado += terminados == 1 ? " · 1 terminado" : $" · {terminados} terminados";
        }

        return new Fila(
            grupo.Nombre,
            string.Empty,
            estado,
            cpu,
            memoria,
            string.Empty,
            EsCabecera: true,
            Corriendo: enMarcha > 0,
            icono,
            color,
            Identidad: IconosDeLaInterfaz.Stack,
            IdentidadConocida: true,
            Proyecto: grupo.Nombre)
        {
            Pliegue = plegado ? IconosDeLaInterfaz.GrupoPlegado : IconosDeLaInterfaz.GrupoDesplegado,
            AyudaDelNombre = AyudaDelStack(grupo, ruta),
        };
    }

    /// <summary>La cabecera de los contenedores que no son de ningún stack.</summary>
    /// <param name="sueltos">Los contenedores.</param>
    /// <param name="consumo">El consumo por contenedor; null mientras se mide.</param>
    /// <param name="plegado">Si están ocultos.</param>
    /// <returns>La fila.</returns>
    private Fila CabeceraDeSueltos(
        IReadOnlyList<ContainerInfo> sueltos,
        IReadOnlyDictionary<string, ContainerUsage>? consumo,
        bool plegado)
    {
        var (icono, color) = EstiloDeGravedad(GravedadDeGrupo(sueltos.Where(c => !c.TerminoBien)));
        var (cpu, memoria) = ConsumoSumado(sueltos, consumo);

        return new Fila(
            "Sin compose", string.Empty,
            $"{sueltos.Count(c => c.IsRunning)} de {sueltos.Count} corriendo",
            cpu, memoria, string.Empty,
            EsCabecera: true, Corriendo: true, icono, color,
            Identidad: IconosDeLaInterfaz.PanelDocker,
            IdentidadConocida: false)
        {
            Pliegue = plegado ? IconosDeLaInterfaz.GrupoPlegado : IconosDeLaInterfaz.GrupoDesplegado,
        };
    }

    /// <summary>Dónde vive el stack y con qué archivos se levantó, para la ayuda emergente de su nombre.</summary>
    /// <param name="grupo">El stack.</param>
    /// <param name="ruta">Los archivos según <c>docker compose ls</c>, si los informó.</param>
    /// <returns>El texto, o null si el servidor no informa nada.</returns>
    private static string? AyudaDelStack(GrupoProyecto grupo, string? ruta)
    {
        var lineas = new List<string>();

        if (grupo.Servicios.Select(c => c.ComposeWorkingDir).FirstOrDefault(d => d is not null) is { } directorio)
        {
            lineas.Add($"Directorio: {directorio}");
        }

        var archivos = ruta is { Length: > 0 }
            ? ruta
            : grupo.Servicios.Select(c => c.ComposeConfigFiles).FirstOrDefault(a => a is not null);

        if (archivos is not null)
        {
            lineas.Add($"Archivos: {string.Join(", ", ComposeParser.SepararArchivos(archivos))}");
        }

        lineas.Add("Doble clic: ficha del stack");

        return string.Join(Environment.NewLine, lineas);
    }

    /// <summary>El CPU y la memoria sumados de los contenedores que corren.</summary>
    /// <param name="contenedores">Los contenedores del grupo.</param>
    /// <param name="consumo">El consumo por contenedor; null mientras se mide.</param>
    /// <returns>Los dos textos: «…» mientras se mide y «—» si no corre ninguno.</returns>
    private static (string Cpu, string Memoria) ConsumoSumado(
        IEnumerable<ContainerInfo> contenedores,
        IReadOnlyDictionary<string, ContainerUsage>? consumo)
    {
        var corriendo = contenedores.Where(c => c.IsRunning).ToList();

        if (corriendo.Count == 0)
        {
            return ("—", "—");
        }

        if (consumo is null)
        {
            return ("…", "…");
        }

        var medidas = corriendo.Select(c => Buscar(consumo, c.Id)).OfType<ContainerUsage>().ToList();

        return medidas.Count == 0
            ? ("—", "—")
            : ($"{medidas.Sum(m => m.CpuPercent):0.0}%", Tamano(medidas.Sum(m => m.MemoryBytes)));
    }

    /// <summary>El resumen del pie: cuántos contenedores corren, cuántos stacks hay y cuántos de ellos tienen problemas.</summary>
    /// <param name="todos">Los contenedores leídos.</param>
    /// <param name="proyectos">Los stacks.</param>
    /// <returns>El texto.</returns>
    public static string Detalle(IReadOnlyList<ContainerInfo> todos, IReadOnlyList<GrupoProyecto> proyectos)
    {
        var corriendo = todos.Count(c => c.IsRunning);

        return proyectos.Count > 0
            ? $"{corriendo} de {todos.Count} contenedores corriendo · "
              + $"{proyectos.Count} proyecto(s) compose · "
              + $"{proyectos.Count(p => TieneProblemas(p))} stack(s) con problemas"
            : $"{corriendo} de {todos.Count} contenedores corriendo";
    }

    /// <summary>Cuánto se corre el nombre de un servicio respecto de su stack.</summary>
    private const double SangriaDeServicio = 20;

    /// <summary>Fila de un servicio declarado en el compose que nunca llegó a tener contenedor.</summary>
    /// <param name="servicio">El nombre del servicio.</param>
    /// <returns>La fila, colgando de su stack.</returns>
    private Fila FilaSinContenedor(string servicio)
    {
        var (icono, color) = EstiloDeGravedad(GravedadDeContenedor.Detenido);

        return new Fila(
            servicio,
            string.Empty,
            "sin levantar",
            "—",
            "—",
            string.Empty,
            EsCabecera: false,
            Corriendo: false,
            icono,
            color,
            Identidad: IconosPorOmision.Desconocido)
        {
            Sangria = SangriaDeServicio,
            AyudaDelEstado = "El compose lo declara, pero no hay ningún contenedor de este servicio.",
        };
    }

    /// <summary>La fila de un contenedor: un trabajo que terminó bien va en gris y no como detenido.</summary>
    /// <param name="c">El contenedor.</param>
    /// <param name="consumo">El consumo por contenedor; null mientras se mide.</param>
    /// <param name="sangria">Si cuelga de una cabecera.</param>
    /// <returns>La fila.</returns>
    private Fila AFila(
        ContainerInfo c,
        IReadOnlyDictionary<string, ContainerUsage>? consumo,
        bool sangria)
    {
        var etiqueta = c.ComposeService ?? c.Name;

        var esperando = consumo is null;
        var medida = consumo is not null && c.IsRunning ? Buscar(consumo, c.Id) : null;

        var cpu = esperando && c.IsRunning
            ? "…"
            : medida is null ? "—" : $"{medida.CpuPercent:0.0}%";

        var memoria = esperando && c.IsRunning
            ? "…"
            : medida is null ? "—" : Memoria(medida);

        var (icono, color) = c.TerminoBien
            ? (IconosDeLaInterfaz.Ok, (Brush)FindResource("TextoTenue"))
            : EstiloDeGravedad(c.Gravedad);
        var producto = AplicacionesConocidas.Reconocer(c.Image);
        var puertos = c.Puertos ?? [];

        return new Fila(
            etiqueta,
            ImagenCorta(c.Image),
            c.TerminoBien ? "terminó bien" : c.Status,
            cpu,
            memoria,
            string.Join(", ", c.PublishedPorts),
            EsCabecera: false,
            c.IsRunning,
            icono,
            color,
            Identidad: producto is null
                ? IconosPorOmision.Desconocido
                : IconosDeAplicacion.Glifo(producto),
            IdentidadConocida: producto is not null,
            Real: c.Name)
        {
            Sangria = sangria ? SangriaDeServicio : 0,
            AyudaDelNombre = c.ComposeOneOff
                ? $"Contenedor: {c.Name}{Environment.NewLine}Creado con «docker compose run»: no es un servicio del stack y sus acciones lo ignoran."
                : etiqueta == c.Name ? null : $"Contenedor: {c.Name}",
            Dominio = c.DominioYRuta.Length > 0 ? c.DominioYRuta : null,
            AyudaDelEstado = c.Status.Length > 0 ? c.Status : null,
            AyudaDeLaImagen = c.Image.Length > 0 ? c.Image : null,
            AyudaDePuertos = puertos.Count > 0
                ? string.Join(Environment.NewLine, puertos.Select(DescribirPuerto))
                : null,
            TramosDePuertos = Tramos(puertos),
        };
    }

    /// <summary>El nombre de la imagen sin registro ni organización, con la etiqueta, y el digest recortado.</summary>
    /// <param name="imagen">La imagen como la da Docker, como <c>ghcr.io/org/app:v1</c> o <c>app@sha256:…</c>.</param>
    /// <returns>Lo que va en la columna, como <c>app:v1</c>.</returns>
    public static string ImagenCorta(string imagen)
    {
        var nombre = imagen[(imagen.LastIndexOf('/') + 1)..];
        var digest = nombre.IndexOf("@sha256:", StringComparison.Ordinal);

        if (digest >= 0)
        {
            var hash = nombre[(digest + "@sha256:".Length)..];
            return $"{nombre[..digest]}@{hash[..Math.Min(12, hash.Length)]}";
        }

        return nombre.StartsWith("sha256:", StringComparison.Ordinal)
            ? nombre["sha256:".Length..][..Math.Min(12, nombre.Length - "sha256:".Length)]
            : nombre;
    }

    /// <summary>Un puerto como va en la columna: el del servidor y el del contenedor, y el protocolo si no es tcp.</summary>
    /// <param name="p">El puerto.</param>
    /// <returns>Como <c>8093→8080</c>, <c>80</c> o <c>443/udp</c>.</returns>
    public static string PuertoCorto(PuertoDeContenedor p)
    {
        var barra = p.Interno.IndexOf('/');
        var numero = barra < 0 ? p.Interno : p.Interno[..barra];
        var protocolo = barra < 0 ? "tcp" : p.Interno[(barra + 1)..];

        var texto = p.Publicado is null || p.Publicado == numero ? numero : $"{p.Publicado}→{numero}";

        return protocolo == "tcp" ? texto : $"{texto}/{protocolo}";
    }

    /// <summary>Un puerto con su dirección y desde dónde se llega, para la ayuda emergente.</summary>
    /// <param name="p">El puerto.</param>
    /// <returns>Una línea.</returns>
    public static string DescribirPuerto(PuertoDeContenedor p)
    {
        var direccion = p.Direccion ?? "0.0.0.0";
        var donde = direccion.Contains(':', StringComparison.Ordinal)
            ? $"[{direccion}]:{p.Publicado}"
            : $"{direccion}:{p.Publicado}";

        return p.Alcance switch
        {
            AlcanceDePuerto.Expuesto => $"Expuesto a la red: {donde} → {p.Interno}",
            AlcanceDePuerto.Local => $"Sólo local: {donde} → {p.Interno}",
            _ => $"Interno: {p.Interno}, sólo desde las redes de Docker",
        };
    }

    /// <summary>Los puertos juntados por alcance, en el orden expuestos, locales e internos.</summary>
    /// <param name="puertos">Los puertos del contenedor.</param>
    /// <returns>Un tramo por alcance que tenga puertos.</returns>
    private List<TramoDePuertos> Tramos(IReadOnlyList<PuertoDeContenedor> puertos) =>
        TramosDe(puertos, clave => (Brush)FindResource(clave));

    /// <summary>Los puertos juntados por alcance, en el orden expuestos, locales e internos.</summary>
    /// <param name="puertos">Los puertos del contenedor.</param>
    /// <param name="pincel">Resuelve la clave de un pincel del tema.</param>
    /// <returns>Un tramo por alcance que tenga puertos.</returns>
    internal static List<TramoDePuertos> TramosDe(
        IReadOnlyList<PuertoDeContenedor> puertos, Func<string, Brush> pincel)
    {
        var tramos = new List<TramoDePuertos>();

        void Agregar(AlcanceDePuerto alcance, string icono, string clave)
        {
            var deEste = puertos.Where(p => p.Alcance == alcance).Select(PuertoCorto).ToList();

            if (deEste.Count > 0)
            {
                tramos.Add(new TramoDePuertos(icono, pincel(clave), string.Join(", ", deEste)));
            }
        }

        Agregar(AlcanceDePuerto.Expuesto, IconosDeLaInterfaz.PuertoExpuesto, "IconoAzul");
        Agregar(AlcanceDePuerto.Local, IconosDeLaInterfaz.PuertoLocal, "EstadoConectado");
        Agregar(AlcanceDePuerto.Interno, IconosDeLaInterfaz.PuertoInterno, "TextoTenue");

        return tramos;
    }

    // docker ps --no-trunc da el identificador de 64 caracteres y docker stats el de 12.
    /// <summary>Busca el consumo tolerando que los identificadores tengan largo distinto.</summary>
    /// <param name="consumo">El consumo por identificador.</param>
    /// <param name="id">El identificador del contenedor.</param>
    /// <returns>El consumo, o null si no se midió.</returns>
    private static ContainerUsage? Buscar(
        IReadOnlyDictionary<string, ContainerUsage> consumo, string id)
    {
        if (consumo.TryGetValue(id, out var exacto))
        {
            return exacto;
        }

        foreach (var (clave, valor) in consumo)
        {
            if (clave.Length > 0
                && (id.StartsWith(clave, StringComparison.Ordinal)
                    || clave.StartsWith(id, StringComparison.Ordinal)))
            {
                return valor;
            }
        }

        return null;
    }

    /// <summary>La memoria usada, con el porcentaje del límite si tiene.</summary>
    /// <param name="u">El consumo del contenedor.</param>
    /// <returns>Como «512 MiB · 12.5%».</returns>
    private static string Memoria(ContainerUsage u) =>
        u.MemoryLimitBytes > 0
            ? $"{Tamano(u.MemoryBytes)} · {u.MemoryPercent:0.0}%"
            : Tamano(u.MemoryBytes);

    /// <summary>Una cantidad de bytes en la unidad binaria que la deja más corta.</summary>
    /// <param name="bytes">La cantidad.</param>
    /// <returns>Como «1.5 GiB».</returns>
    internal static string Tamano(long bytes)
    {
        string[] unidades = ["B", "KiB", "MiB", "GiB", "TiB"];
        double valor = bytes;
        var i = 0;

        while (valor >= 1024 && i < unidades.Length - 1)
        {
            valor /= 1024;
            i++;
        }

        return i == 0 ? $"{bytes} B" : $"{valor:0.#} {unidades[i]}";
    }
}

/// <summary>Sitios publicados por nginx, en un árbol de dominio, server y ruta.</summary>
[SupportedOSPlatform("windows")]
public sealed class NginxPanel : PanelInventario
{
    /// <summary>Una fila del árbol: un dominio, uno de sus server rotulado con sus puertos o una de sus rutas.</summary>
    /// <param name="Nombre">Lo que muestra la columna del árbol: los nombres del dominio, los puertos del server o la ruta.</param>
    /// <param name="Destino">A dónde manda la ruta lo que recibe o, en un server que sólo redirige, la redirección.</param>
    /// <param name="Raiz">El <c>root</c> del server; vacío en dominios y rutas.</param>
    /// <param name="Archivo">El archivo donde se declara el server; vacío en dominios y rutas.</param>
    /// <param name="Origen">De qué nginx sale el dominio; vacío en server y rutas.</param>
    /// <param name="Identidad">La clave del icono; vacía en las rutas.</param>
    /// <param name="IdentidadConocida">Si el icono se pinta con énfasis.</param>
    /// <param name="RutaDelArchivo">El archivo que abre el doble clic; null en los dominios.</param>
    /// <param name="LineaDelServer">La línea donde empieza el server; 0 si no se conoce.</param>
    /// <param name="OrigenLeido">El nginx sobre el que actúan los botones.</param>
    /// <param name="Vence">El vencimiento del certificado; vacío salvo en los server.</param>
    /// <param name="GravedadDelVencimiento">Con qué color se pinta el vencimiento.</param>
    /// <param name="Estado">Si el destino de la ruta responde; vacío salvo en las rutas.</param>
    /// <param name="GravedadDelEstado">Con qué color se pinta el estado.</param>
    /// <param name="Sitios">Los server de la fila: todos los del dominio, o el server del que sale.</param>
    /// <param name="Lectura">La lectura de nginx de la que sale.</param>
    public sealed record Fila(
        string Nombre,
        string Destino,
        string Raiz,
        string Archivo,
        string Origen,
        string Identidad,
        bool IdentidadConocida,
        string? RutaDelArchivo,
        int LineaDelServer,
        OrigenDeNginx OrigenLeido,
        string Vence,
        GravedadDeSitio GravedadDelVencimiento,
        string Estado,
        GravedadDeSitio GravedadDelEstado,
        IReadOnlyList<NginxSite> Sitios,
        LecturaDeNginx Lectura)
    {
        /// <summary>Si la fila es la cabecera de un dominio.</summary>
        public bool EsDominio { get; init; }

        /// <summary>Con qué se pliega la fila; null en las rutas y en los server sin rutas.</summary>
        public string? Clave { get; init; }

        /// <summary>Las claves de los nodos de los que cuelga; la fila se oculta si alguno está plegado.</summary>
        public IReadOnlyList<string> Padres { get; init; } = [];

        /// <summary>El triángulo de plegar o desplegar; vacío en las filas sin <see cref="Clave"/>.</summary>
        public string Pliegue { get; init; } = string.Empty;

        /// <summary>Cuánto se corre la fila a la derecha para colgar de su nodo.</summary>
        public double Sangria { get; init; }

        /// <summary>Ayuda emergente del nombre: en los server, sus propios <c>server_name</c>.</summary>
        public string? Ayuda { get; init; }
    }

    /// <summary>Lo que se sabe del servidor al armar las filas: los puertos, los contenedores y los certificados leídos.</summary>
    /// <param name="Puertos">Los puertos en escucha; null si no se pudieron leer y los destinos no se comprueban.</param>
    /// <param name="Contenedores">Los contenedores del servidor; vacía si no hay Docker.</param>
    /// <param name="Certificados">Los certificados del nginx del host por ruta; null si no se consultó ninguno.</param>
    /// <param name="Ahora">El momento contra el que se cuentan los días de cada certificado.</param>
    private sealed record Entorno(
        IReadOnlyList<ListeningPort>? Puertos,
        IReadOnlyList<ContainerInfo> Contenedores,
        IReadOnlyDictionary<string, CertificadoLeido>? Certificados,
        DateTimeOffset Ahora);

    /// <summary>Cuánto se corre cada nivel del árbol: el ancho del triángulo de plegar.</summary>
    private const double SangriaPorNivel = 18;

    private readonly PlatformInventory _inventario;

    private readonly ControlDeNginx? _control;

    private readonly IEjecutorConPrivilegios? _canal;

    private readonly ControlDeDocker? _docker;

    private readonly DataGridColumn _columnaDeOrigen;

    private readonly DataGridColumn _columnaDeEstado;

    private IReadOnlyList<OrigenDeNginx> _origenesConsultados = [];

    /// <summary>Todas las filas de la última lectura, desplegadas, para volver a pintarlas al plegar sin preguntarle nada al servidor.</summary>
    private IReadOnlyList<Fila> _arbol = [];

    /// <summary>Las claves de los dominios y server plegados; se conservan al refrescar.</summary>
    private readonly HashSet<string> _plegados = new(StringComparer.Ordinal);

    /// <summary>El botón que pliega todos los dominios o los despliega, según cómo estén.</summary>
    private readonly Button _plegarTodo = new();

    /// <summary>Arma el panel con el árbol de dominios y las columnas de destino, estado, vencimiento, raíz, archivo y origen.</summary>
    /// <param name="inventario">El inventario del servidor, con los nginx que detectó.</param>
    /// <param name="control">Valida y recarga la configuración; sin él los botones no aparecen.</param>
    /// <param name="canal">El ejecutor de la sesión, con el que se leen y se siguen los registros; sin él el menú no los ofrece.</param>
    /// <param name="docker">Sigue el registro de un contenedor cuando nginx escribe en la salida estándar.</param>
    public NginxPanel(
        PlatformInventory inventario,
        ControlDeNginx? control = null,
        IEjecutorConPrivilegios? canal = null,
        ControlDeDocker? docker = null)
        : base("nginx")
    {
        _inventario = inventario;
        _control = control;
        _canal = canal;
        _docker = docker;

        Tabla.CanUserSortColumns = false;
        Tabla.RowStyle = EstiloDeCabeceras(nameof(Fila.EsDominio));

        var tenue = new Style(typeof(DataGridCell), (Style)FindResource(typeof(DataGridCell)));
        tenue.Setters.Add(new Setter(Control.ForegroundProperty, new DynamicResourceExtension("TextoTenue")));

        ColumnaDelArbol();
        Agregar("Destino", nameof(Fila.Destino), 2.6);

        _columnaDeEstado = Agregar("Estado del destino", nameof(Fila.Estado), 1.6);
        _columnaDeEstado.CellStyle = EstiloDeGravedad(nameof(Fila.GravedadDelEstado));

        Agregar("Vence", nameof(Fila.Vence), 1.2).CellStyle = EstiloDeGravedad(nameof(Fila.GravedadDelVencimiento));
        Agregar("Raíz", nameof(Fila.Raiz), 1.3).CellStyle = tenue;
        Agregar("Archivo", nameof(Fila.Archivo), 1.6).CellStyle = tenue;

        _columnaDeOrigen = Agregar("Origen", nameof(Fila.Origen), 1.0);
        _columnaDeOrigen.CellStyle = tenue;

        Tabla.MouseDoubleClick += (_, e) => AlDobleClic(e);
        Tabla.PreviewKeyDown += (_, e) => AlTeclear(e);

        Tabla.PreviewMouseRightButtonDown += (_, e) =>
        {
            if (e.OriginalSource is DependencyObject origen
                && PuertosPanel.FilaQueContiene(origen) is { } fila)
            {
                fila.IsSelected = true;
            }
        };

        Tabla.ContextMenuOpening += (_, e) =>
        {
            if (MenuDeFila() is not { } menu)
            {
                e.Handled = true;
                return;
            }

            Tabla.ContextMenu = menu;
        };

        PonerBarra(BarraDeAcciones());
    }

    /// <summary>La columna del árbol: sangría según el nivel, triángulo de plegar, icono y el nombre, entero en la ayuda emergente si no entra.</summary>
    private void ColumnaDelArbol()
    {
        var sangria = new FrameworkElementFactory(typeof(FrameworkElement));
        sangria.SetBinding(FrameworkElement.WidthProperty, new Binding(nameof(Fila.Sangria)));

        var icono = IconoDeCelda(
            nameof(Fila.Identidad),
            new Binding(nameof(Fila.IdentidadConocida)) { Converter = new PincelDelEnfasis() });

        ColumnaConPlantilla(
            "Dominio / puerto / ruta",
            CeldaDeNombre(
                [sangria, PliegueDeCelda(nameof(Fila.Pliegue), AlTocarPliegue), icono],
                nameof(Fila.Nombre),
                fila => (fila as Fila)?.Ayuda),
            2.6);
    }

    /// <summary>Pliega o despliega el nodo cuyo triángulo se tocó.</summary>
    /// <param name="sender">El triángulo.</param>
    /// <param name="e">El clic; se marca atendido para que no cambie la selección.</param>
    private void AlTocarPliegue(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: Fila { Clave: { } clave } nodo })
        {
            Tabla.SelectedItem = nodo;
            Alternar(clave);
            e.Handled = true;
        }
    }

    /// <summary>El doble clic pliega o despliega un dominio y, sobre un server o una ruta, abre la ficha de su dominio; sobre el triángulo no hace nada más.</summary>
    /// <param name="e">El clic, para saber sobre qué cayó.</param>
    private void AlDobleClic(System.Windows.Input.MouseButtonEventArgs e)
    {
        if (EsDelPliegue(e.OriginalSource as DependencyObject))
        {
            return;
        }

        if (Tabla.SelectedItem is Fila { EsDominio: true, Clave: { } clave })
        {
            Alternar(clave);
            return;
        }

        if (Tabla.SelectedItem is Fila elegida)
        {
            AbrirFicha(elegida);
        }
    }

    /// <summary>Abre la ficha del dominio de un server o una ruta, con ese server resaltado.</summary>
    /// <param name="fila">La fila del server o de la ruta.</param>
    private void AbrirFicha(Fila fila)
    {
        if (fila.Padres.Count == 0 || Window.GetWindow(this) is not { } ventana)
        {
            return;
        }

        new DominioDeNginxWindow(this, fila.Padres[0], fila.Sitios[0].Id) { Owner = ventana }.ShowDialog();
    }

    /// <summary>Si el panel puede probar y recargar la configuración de nginx.</summary>
    internal bool PuedeRecargar => _control is not null;

    /// <summary>Las filas de un dominio en la última lectura, todas desplegadas: su cabecera, sus server y sus rutas.</summary>
    /// <param name="claveDelDominio">La clave de la cabecera del dominio.</param>
    /// <returns>Las filas en el orden del árbol; vacía si el dominio ya no está.</returns>
    internal IReadOnlyList<Fila> FilasDe(string claveDelDominio) =>
        _arbol
            .Where(f => f.Clave == claveDelDominio || (f.Padres.Count > 0 && f.Padres[0] == claveDelDominio))
            .ToList();

    /// <summary>Con un dominio o un server elegido, la flecha izquierda lo pliega y la derecha lo despliega.</summary>
    /// <param name="e">La tecla.</param>
    private void AlTeclear(System.Windows.Input.KeyEventArgs e)
    {
        if (Tabla.SelectedItem is not Fila { Clave: { } clave })
        {
            return;
        }

        var plegar = e.Key switch
        {
            System.Windows.Input.Key.Left => true,
            System.Windows.Input.Key.Right => false,
            _ => (bool?)null,
        };

        if (plegar is { } si && _plegados.Contains(clave) != si)
        {
            Alternar(clave);
            e.Handled = true;
        }
    }

    /// <summary>Pliega el nodo si está desplegado y al revés, y vuelve a pintar.</summary>
    /// <param name="clave">La clave del dominio o del server.</param>
    private void Alternar(string clave)
    {
        if (!_plegados.Remove(clave))
        {
            _plegados.Add(clave);
        }

        Pintar();
    }

    /// <summary>Pliega todos los dominios o, si ya están todos plegados, despliega todo.</summary>
    private void AlPlegarTodo()
    {
        if (EstanTodosPlegados())
        {
            _plegados.Clear();
        }
        else
        {
            _plegados.UnionWith(_arbol.Where(f => f.EsDominio).Select(f => f.Clave!));
        }

        Pintar();
    }

    /// <summary>Si hay dominios y están todos plegados.</summary>
    /// <returns>Verdadero si no queda ningún dominio desplegado.</returns>
    private bool EstanTodosPlegados()
    {
        var dominios = _arbol.Where(f => f.EsDominio).Select(f => f.Clave!).ToList();

        return dominios.Count > 0 && dominios.All(_plegados.Contains);
    }

    /// <summary>Muestra las filas del árbol cuyos nodos están desplegados y vuelve a elegir la fila que estaba elegida.</summary>
    private void Pintar()
    {
        var elegida = Tabla.SelectedItem as Fila;

        var filas = _arbol
            .Where(f => !f.Padres.Any(_plegados.Contains))
            .Select(f => f.Clave is null
                ? f
                : f with
                {
                    Pliegue = _plegados.Contains(f.Clave)
                        ? IconosDeLaInterfaz.GrupoPlegado
                        : IconosDeLaInterfaz.GrupoDesplegado,
                })
            .ToList();

        _plegarTodo.Content = EstanTodosPlegados() ? "Desplegar todo" : "Plegar todo";
        Tabla.ItemsSource = filas;

        if (elegida is not null && filas.FirstOrDefault(f => MismaFila(f, elegida)) is { } otraVez)
        {
            Tabla.SelectedItem = otraVez;
            Tabla.ScrollIntoView(otraVez);
        }
    }

    /// <summary>Si dos filas de pintadas distintas muestran lo mismo: el mismo nodo o la misma ruta del mismo server.</summary>
    /// <param name="a">Una fila.</param>
    /// <param name="b">La otra.</param>
    /// <returns>Verdadero si son la misma cosa.</returns>
    private static bool MismaFila(Fila a, Fila b) =>
        a.Clave == b.Clave
        && a.Nombre == b.Nombre
        && a.Padres.SequenceEqual(b.Padres, StringComparer.Ordinal);

    /// <summary>Estilo de celda que pinta el texto de rojo si la fila falla y de ámbar si hay que mirarla.</summary>
    /// <param name="propiedad">La propiedad de la fila con la <see cref="GravedadDeSitio"/>.</param>
    /// <returns>El estilo, basado en el de celda del tema.</returns>
    private Style EstiloDeGravedad(string propiedad)
    {
        var estilo = ColorDeCelda(propiedad, GravedadDeSitio.Falla, (Brush)FindResource("Destructivo"));

        var ambar = new DataTrigger { Binding = new Binding(propiedad), Value = GravedadDeSitio.Advertencia };
        ambar.Setters.Add(new Setter(Control.ForegroundProperty, (Brush)FindResource("IconoAmbar")));
        estilo.Triggers.Add(ambar);

        return estilo;
    }

    /// <summary>Los botones de la barra: probar y recargar la configuración, si hay con qué, y plegar todo.</summary>
    /// <returns>La barra.</returns>
    private StackPanel BarraDeAcciones()
    {
        var barra = new StackPanel { Orientation = Orientation.Horizontal };

        if (_control is not null)
        {
            barra.Children.Add(BotonDeAccion(
                "Validar",
                IconosDeLaInterfaz.Ok,
                "Prueba la configuración con nginx -t; no cambia nada en el servidor",
                () => _ = ValidarAsync()));

            barra.Children.Add(BotonDeAccion(
                "Recargar",
                IconosDeLaInterfaz.Reconectar,
                "Prueba la configuración y, si es válida, la recarga con nginx -s reload; pregunta antes",
                () => _ = RecargarAsync()));
        }

        _plegarTodo.Content = "Plegar todo";
        _plegarTodo.Style = (Style)FindResource("BotonSecundario");
        _plegarTodo.Margin = new Thickness(0, 0, 8, 0);
        _plegarTodo.ToolTip = "Pliega todos los dominios para ver sólo sus nombres; si ya están todos plegados, los despliega.";
        ToolTipService.SetInitialShowDelay(_plegarTodo, DemoraDeLaAyuda);
        _plegarTodo.Click += (_, _) => AlPlegarTodo();
        barra.Children.Add(_plegarTodo);

        return barra;
    }

    /// <summary>Un botón de la barra con su icono y su ayuda.</summary>
    /// <param name="texto">Lo que dice el botón.</param>
    /// <param name="icono">La clave del icono.</param>
    /// <param name="ayuda">Lo que hace, para el globo de ayuda y para los lectores de pantalla.</param>
    /// <param name="accion">Lo que ocurre al pulsarlo.</param>
    /// <returns>El botón.</returns>
    private Button BotonDeAccion(string texto, string icono, string ayuda, Action accion)
    {
        var boton = new Button
        {
            Content = texto,
            Style = (Style)FindResource("BotonSecundario"),
            Margin = new Thickness(0, 0, 8, 0),
            ToolTip = ayuda,
        };

        BotonConIcono.SetClave(boton, icono);
        ToolTipService.SetInitialShowDelay(boton, DemoraDeLaAyuda);
        System.Windows.Automation.AutomationProperties.SetHelpText(boton, ayuda);
        boton.Click += (_, _) => accion();

        return boton;
    }

    /// <summary>Agrega una columna de texto.</summary>
    /// <param name="cabecera">El título.</param>
    /// <param name="propiedad">La propiedad de la fila con el texto.</param>
    /// <param name="peso">El ancho relativo.</param>
    /// <returns>La columna agregada.</returns>
    private DataGridColumn Agregar(string cabecera, string propiedad, double peso)
    {
        var columna = new DataGridTextColumn
        {
            Header = cabecera,
            Binding = new Binding(propiedad),
            Width = new DataGridLength(peso, DataGridLengthUnitType.Star),
        };

        Tabla.Columns.Add(columna);

        return columna;
    }

    /// <summary>Vuelve a leer los nginx del servidor.</summary>
    public override async Task RefrescarAsync() => await LeerAsync().ConfigureAwait(true);

    /// <summary>Lee los nginx del servidor y vuelve a armar el árbol, conservando lo plegado.</summary>
    /// <returns>Verdadero si se leyó al menos un nginx; falso si ninguno respondió y el árbol quedó como estaba.</returns>
    internal async Task<bool> LeerAsync()
    {
        using var _t = Trabajando("Consultando nginx…");

        var origenes = _inventario.OrigenesDeNginx is { Count: > 0 } detectados
            ? detectados
            : [OrigenDeNginx.DelHost(_inventario.CapacidadesDetectadas.Nginx)];

        _origenesConsultados = origenes;

        var lecturas = new List<(OrigenDeNginx Origen, InventoryResult<LecturaDeNginx> Resultado)>();

        foreach (var origen in origenes)
        {
            lecturas.Add((origen, await _inventario.GetNginxLecturaAsync(origen).ConfigureAwait(true)));
        }

        var logradas = lecturas.Where(l => l.Resultado.Success).Select(l => l.Resultado.Value!).ToList();

        if (logradas.Count == 0)
        {
            MostrarAviso(AvisosDeNginx.Armar(lecturas, conErrores: false));
            MostrarError(string.Join(
                Environment.NewLine,
                lecturas.Select(l => lecturas.Count > 1 ? $"{l.Origen.Rotulo}: {l.Resultado.Error}" : l.Resultado.Error)));

            return false;
        }

        _columnaDeOrigen.Visibility = lecturas.Count > 1 || !lecturas[0].Origen.EsHost
            ? Visibility.Visible
            : Visibility.Collapsed;

        var dominios = logradas
            .SelectMany(l => DominiosDeNginx.Agrupar(l.Sitios).Select(d => (Lectura: l, Dominio: d)))
            .ToList();

        var (entorno, avisosDelEntorno) = await LeerEntornoAsync(logradas).ConfigureAwait(true);
        var comprobadas = new List<RutaComprobada>();

        _arbol = dominios
            .SelectMany(d => FilasDelDominio(d.Dominio, d.Lectura, entorno, comprobadas))
            .ToList();

        Pintar();

        _columnaDeEstado.Visibility = entorno.Puertos is null ? Visibility.Collapsed : Visibility.Visible;

        MostrarAviso(string.Join(
            Environment.NewLine,
            new[]
                {
                    AvisosDeNginx.Armar(lecturas),
                    comprobadas.Count > 0
                        ? $"Destinos de proxy: {ResolutorDeDestinosDeNginx.Resumen(comprobadas)}"
                        : null,
                }
                .Concat(avisosDelEntorno)
                .Where(texto => !string.IsNullOrWhiteSpace(texto))));

        MostrarResumen(
            $"{dominios.Count} dominio(s) · {dominios.Sum(d => d.Dominio.Sitios.Count)} server · "
            + $"origen: {string.Join(", ", logradas.Select(l => l.Origen.Rotulo))} "
            + "· doble clic en un server o una ruta para ver su ficha · botón derecho para el archivo y los registros");

        return true;
    }

    /// <summary>Lee lo que hace falta para comprobar los destinos y los certificados de los sitios: los puertos en escucha, los contenedores y los vencimientos.</summary>
    /// <param name="logradas">Las lecturas de nginx que salieron bien.</param>
    /// <returns>El entorno y una línea de aviso por cada lectura que falló; los destinos no se comprueban sin los puertos y los certificados no se consultan si ningún nginx corre en el host.</returns>
    private async Task<(Entorno Entorno, IReadOnlyList<string> Avisos)> LeerEntornoAsync(
        IReadOnlyList<LecturaDeNginx> logradas)
    {
        var avisos = new List<string>();

        var puertos = await _inventario.GetListeningPortsAsync().ConfigureAwait(true);

        if (!puertos.Success)
        {
            avisos.Add($"No se pudieron leer los puertos del servidor, así que no se comprueba si los destinos responden: {puertos.Error}");
        }

        IReadOnlyList<ContainerInfo> contenedores = [];

        if (_inventario.CapacidadesDetectadas.Docker == ServiceState.Available
            && await _inventario.GetContainersAsync().ConfigureAwait(true) is { Success: true } leidos)
        {
            contenedores = leidos.Value!;
        }

        IReadOnlyDictionary<string, CertificadoLeido>? certificados = null;

        if (logradas.Any(l => l.Origen.EsHost))
        {
            var rutas = logradas
                .Where(l => l.Origen.EsHost)
                .SelectMany(l => l.Sitios)
                .Where(s => s.EsSeguro)
                .SelectMany(s => s.Certificados)
                .ToList();

            var consulta = await _inventario.GetCertificadosAsync(rutas).ConfigureAwait(true);

            certificados = consulta.Success ? consulta.Value : new Dictionary<string, CertificadoLeido>();

            if (!consulta.Success)
            {
                avisos.Add(consulta.Error ?? "No se pudieron leer los certificados.");
            }
        }

        return (new Entorno(puertos.Success ? puertos.Value : null, contenedores, certificados, DateTimeOffset.UtcNow), avisos);
    }

    /// <summary>Las filas de un dominio: su cabecera y, por cada server, la fila de sus puertos con sus rutas debajo.</summary>
    /// <param name="dominio">Los server que comparten nombre.</param>
    /// <param name="lectura">La lectura de la que sale, con los <c>upstream</c> contra los que se resuelven los destinos.</param>
    /// <param name="entorno">Los puertos, los contenedores y los certificados con que se comprueba cada fila.</param>
    /// <param name="comprobadas">Recibe cada ruta cuyo destino se comprobó, para contar cuántas están rotas.</param>
    /// <returns>Las filas en el orden en que se pintan, todas desplegadas.</returns>
    private static List<Fila> FilasDelDominio(
        DominioDeNginx dominio, LecturaDeNginx lectura, Entorno entorno, List<RutaComprobada> comprobadas)
    {
        var claveDelDominio = $"{lectura.Origen.Rotulo}\n{string.Join(' ', dominio.Nombres)}";

        var filas = new List<Fila>
        {
            new(
                dominio.Nombres.Count == 0 ? "—" : string.Join(", ", dominio.Nombres),
                string.Empty,
                string.Empty,
                string.Empty,
                lectura.Origen.Rotulo,
                dominio.Sitios.Any(s => s.EsSeguro) ? IconosDeLaInterfaz.SitioSeguro
                : dominio.Sitios.Any(EsConocido) ? IconosDeLaInterfaz.SitioWeb
                : IconosPorOmision.Desconocido,
                dominio.Sitios.Any(EsConocido),
                null,
                0,
                lectura.Origen,
                string.Empty,
                GravedadDeSitio.Normal,
                string.Empty,
                GravedadDeSitio.Normal,
                dominio.Sitios,
                lectura)
            {
                EsDominio = true,
                Clave = claveDelDominio,
            },
        };

        foreach (var sitio in dominio.Sitios)
        {
            filas.AddRange(FilasDelServer(sitio, claveDelDominio, lectura, entorno, comprobadas));
        }

        return filas;
    }

    /// <summary>La fila de un server, rotulada con sus puertos, y debajo una por ruta; el que sólo redirige a HTTPS va sin rutas y con la redirección como destino.</summary>
    /// <param name="sitio">El server.</param>
    /// <param name="claveDelDominio">La clave del dominio del que cuelga.</param>
    /// <param name="lectura">La lectura de la que sale.</param>
    /// <param name="entorno">Los puertos, los contenedores y los certificados con que se comprueba cada fila.</param>
    /// <param name="comprobadas">Recibe cada ruta cuyo destino se comprobó.</param>
    /// <returns>La fila del server seguida de las de sus rutas.</returns>
    private static List<Fila> FilasDelServer(
        NginxSite sitio,
        string claveDelDominio,
        LecturaDeNginx lectura,
        Entorno entorno,
        List<RutaComprobada> comprobadas)
    {
        var redirige = DominiosDeNginx.RedirigeAHttps(sitio);
        var rutas = redirige ? [] : RutasDelServer(sitio, lectura, entorno);

        comprobadas.AddRange(rutas.Select(r => r.Comprobada).OfType<RutaComprobada>());

        var vencimiento = CertificadosDeNginx.Evaluar(
            sitio, lectura.Origen.EsHost ? entorno.Certificados : null, entorno.Ahora);

        var claveDelServer = $"{claveDelDominio}\n{sitio.Id}";

        var filas = new List<Fila>
        {
            new(
                redirige ? $"{TextoDePuertos(sitio)} → https" : TextoDePuertos(sitio),
                redirige ? DominiosDeNginx.TextoDeRedireccion(sitio) : string.Empty,
                sitio.DocumentRoot ?? "—",
                sitio.ConfigFile ?? "—",
                string.Empty,
                TipoDeSitio(sitio),
                EsConocido(sitio),
                sitio.ConfigFile,
                sitio.LineaDeInicio,
                lectura.Origen,
                vencimiento.Texto,
                vencimiento.Gravedad,
                string.Empty,
                GravedadDeSitio.Normal,
                [sitio],
                lectura)
            {
                Clave = rutas.Count > 0 ? claveDelServer : null,
                Padres = [claveDelDominio],
                Sangria = SangriaPorNivel,
                Ayuda = sitio.ServerNames.Count == 0 ? null : $"server_name {string.Join(' ', sitio.ServerNames)}",
            },
        };

        filas.AddRange(rutas.Select(ruta => new Fila(
            ruta.Ruta,
            ruta.Destino,
            string.Empty,
            string.Empty,
            string.Empty,
            string.Empty,
            false,
            sitio.ConfigFile,
            sitio.LineaDeInicio,
            lectura.Origen,
            string.Empty,
            GravedadDeSitio.Normal,
            ruta.Comprobada?.Texto ?? "—",
            ruta.Comprobada?.Gravedad ?? GravedadDeSitio.Normal,
            [sitio],
            lectura)
        {
            Padres = [claveDelDominio, claveDelServer],
            Sangria = 2 * SangriaPorNivel,
        }));

        return filas;
    }

    /// <summary>Las rutas de un server: el <c>return</c> que declara fuera de sus locations y cada location, con su destino comprobado.</summary>
    /// <param name="sitio">El server.</param>
    /// <param name="lectura">La lectura de la que sale, con los <c>upstream</c>.</param>
    /// <param name="entorno">Los puertos y los contenedores contra los que se comprueban los destinos.</param>
    /// <returns>Las rutas en el orden de la configuración; vacía si el server no declara ninguna.</returns>
    private static List<(string Ruta, string Destino, RutaComprobada? Comprobada)> RutasDelServer(
        NginxSite sitio, LecturaDeNginx lectura, Entorno entorno)
    {
        var rutas = new List<(string Ruta, string Destino, RutaComprobada? Comprobada)>();

        if (sitio.Retorno is not null)
        {
            rutas.Add(("(todas)", DominiosDeNginx.TextoDeRetorno(sitio.Retorno), null));
        }

        rutas.AddRange(sitio.Locations.Select(l => (
            DominiosDeNginx.TextoDeRuta(l),
            DominiosDeNginx.TextoDeDestino(l, lectura.Configuracion.Upstreams),
            ComprobarLocation(l, lectura, entorno))));

        return rutas;
    }

    /// <summary>Comprueba a dónde manda un location lo que recibe, si lo manda a un servidor.</summary>
    /// <param name="location">El location.</param>
    /// <param name="lectura">La lectura de la que sale, con los <c>upstream</c> y el origen de nginx.</param>
    /// <param name="entorno">Los puertos y los contenedores contra los que se comprueba.</param>
    /// <returns>La comprobación; null si el location no hace <c>proxy_pass</c>, <c>fastcgi_pass</c> o <c>grpc_pass</c> o si no se pudieron leer los puertos.</returns>
    private static RutaComprobada? ComprobarLocation(LocationDeNginx location, LecturaDeNginx lectura, Entorno entorno) =>
        entorno.Puertos is { } puertos && location.Directiva is "proxy_pass" or "fastcgi_pass" or "grpc_pass"
            ? ResolutorDeDestinosDeNginx.Comprobar(
                DestinoDeNginx.Resolver(location.Destino, lectura.Configuracion.Upstreams),
                puertos,
                entorno.Contenedores,
                !lectura.Origen.EsHost)
            : null;

    /// <summary>El nginx sobre el que actúan los botones: el de la fila elegida o, si hay uno solo, ese.</summary>
    /// <returns>El origen; null si hay varios y ninguna fila está elegida.</returns>
    private OrigenDeNginx? OrigenParaActuar() =>
        Tabla.SelectedItem is Fila elegida ? elegida.OrigenLeido
        : _origenesConsultados.Count == 1 ? _origenesConsultados[0]
        : null;

    /// <summary>Prueba la configuración del nginx elegido y muestra lo que respondió.</summary>
    private async Task ValidarAsync()
    {
        if (Window.GetWindow(this) is not { } ventana)
        {
            return;
        }

        if (OrigenParaActuar() is not { } origen)
        {
            MostrarResumen("Hay varios nginx: elegí una fila para saber en cuál probar la configuración.");
            return;
        }

        await ValidarAsync(origen, ventana).ConfigureAwait(true);
    }

    /// <summary>Prueba la configuración de un nginx y muestra lo que respondió.</summary>
    /// <param name="origen">El nginx que se prueba.</param>
    /// <param name="dueno">La ventana sobre la que se muestra la salida.</param>
    internal async Task ValidarAsync(OrigenDeNginx origen, Window dueno)
    {
        if (_control is null)
        {
            return;
        }

        ResultadoDeNginx resultado;

        using (Trabajando($"Probando la configuración de nginx ({origen.Rotulo})…"))
        {
            resultado = await _control.ValidarAsync(origen).ConfigureAwait(true);
        }

        TextViewerWindow.MostrarSalida(dueno, $"nginx -t · {origen.Rotulo}", resultado.Salida);
    }

    /// <summary>Recarga la configuración del nginx elegido.</summary>
    private async Task RecargarAsync()
    {
        if (Window.GetWindow(this) is not { } ventana)
        {
            return;
        }

        if (OrigenParaActuar() is not { } origen)
        {
            MostrarResumen("Hay varios nginx: elegí una fila para saber en cuál recargar la configuración.");
            return;
        }

        await RecargarAsync(origen, ventana).ConfigureAwait(true);
    }

    /// <summary>Recarga la configuración de un nginx después de mostrar el comando y confirmarlo; si la recarga sale bien vuelve a leer el panel.</summary>
    /// <param name="origen">El nginx que se recarga.</param>
    /// <param name="dueno">La ventana sobre la que se pregunta y se muestra la salida.</param>
    /// <returns>Verdadero si se recargó.</returns>
    internal async Task<bool> RecargarAsync(OrigenDeNginx origen, Window dueno)
    {
        if (_control is null)
        {
            return false;
        }

        var confirmado = Dialogos.Confirmar(
            dueno,
            "¿Recargar nginx?",
            $"Se va a probar la configuración y, sólo si es válida, recargarla en {origen.Rotulo}. Comando:"
            + $"{Environment.NewLine}{ControlDeNginx.ComandoDeRecarga(origen, _inventario.NginxResuelto)}",
            "Recargar",
            destructivo: true);

        if (!confirmado)
        {
            return false;
        }

        ResultadoDeNginx resultado;

        using (Trabajando($"Recargando nginx ({origen.Rotulo})…"))
        {
            resultado = await _control.RecargarAsync(origen).ConfigureAwait(true);
        }

        TextViewerWindow.MostrarSalida(
            dueno,
            resultado.Correcto ? $"nginx recargado · {origen.Rotulo}" : $"nginx no se recargó · {origen.Rotulo}",
            resultado.Salida);

        if (resultado.Correcto)
        {
            await RefrescarAsync().ConfigureAwait(true);
        }

        return resultado.Correcto;
    }

    /// <summary>El menú de la fila elegida: la ficha del dominio y el archivo del server, y los registros de sus server.</summary>
    /// <returns>El menú; null si no hay fila elegida o no hay nada que ofrecer.</returns>
    private ContextMenu? MenuDeFila()
    {
        if (Tabla.SelectedItem is not Fila elegida || Window.GetWindow(this) is not { } ventana)
        {
            return null;
        }

        var menu = new ContextMenu();
        var texto = (Brush)FindResource("Texto");

        if (!elegida.EsDominio)
        {
            menu.Items.Add(MenuIconos.Item("Ver la ficha del dominio…", () => AbrirFicha(elegida), destacado: true));

            if (elegida.RutaDelArchivo is not null)
            {
                menu.Items.Add(MenuIconos.Item(
                    "Ver el archivo",
                    () => _ = VerArchivoAsync(elegida, ventana, MostrarResumen),
                    icono: IconosDeLaInterfaz.ArchivoTexto,
                    color: texto));
            }
        }

        var registros = ItemsDeRegistros(elegida, ventana, MostrarResumen);

        if (registros.Count > 0 && menu.Items.Count > 0)
        {
            menu.Items.Add(new Separator());
        }

        foreach (var item in registros)
        {
            menu.Items.Add(item);
        }

        return menu.Items.Count == 0 ? null : menu;
    }

    /// <summary>Un acceso por cada registro que declaran los server de la fila, sin repetir la ruta.</summary>
    /// <param name="fila">La fila: un dominio ofrece los registros de todos sus server.</param>
    /// <param name="dueno">La ventana sobre la que se abre el visor.</param>
    /// <param name="avisar">Muestra por qué no se pudo abrir un registro.</param>
    /// <returns>Los accesos; vacía si no hay canal con el servidor o los server no declaran registros.</returns>
    internal List<MenuItem> ItemsDeRegistros(Fila fila, Window dueno, Action<string> avisar)
    {
        if (_canal is null)
        {
            return [];
        }

        var registros = fila.Sitios
            .SelectMany(s => s.Registros.Select(r => (Sitio: s, Registro: r)))
            .DistinctBy(p => (p.Registro.Clase, p.Registro.Ruta))
            .OrderBy(p => p.Registro.Clase)
            .ToList();

        return registros
            .Select(p =>
            {
                var igualesDeLaClase = registros.Count(otro => otro.Registro.Clase == p.Registro.Clase);
                var nombre = p.Registro.Clase == ClaseDeRegistroDeNginx.Accesos ? "Registro de accesos" : "Registro de errores";

                return MenuIconos.Item(
                    igualesDeLaClase > 1 ? $"{nombre}: {p.Registro.Ruta}" : nombre,
                    () => AbrirRegistro(fila, p.Sitio, p.Registro, dueno, avisar),
                    icono: IconosDeLaInterfaz.ArchivoRegistro,
                    color: (Brush)FindResource("Texto"));
            })
            .ToList();
    }

    /// <summary>Abre el visor de un registro del server: el archivo, o el registro del contenedor si nginx escribe en la salida estándar.</summary>
    /// <param name="fila">La fila elegida, con el nginx del que sale.</param>
    /// <param name="sitio">El server que declara el registro.</param>
    /// <param name="registro">El registro elegido.</param>
    /// <param name="dueno">La ventana sobre la que se abre el visor.</param>
    /// <param name="avisar">Muestra por qué no se pudo abrir.</param>
    private async void AbrirRegistro(
        Fila fila, NginxSite sitio, RegistroDeNginx registro, Window dueno, Action<string> avisar)
    {
        var contenedor = fila.OrigenLeido.Contenedor;

        if (contenedor is not null && !ControlDeDocker.EsNombreValido(contenedor))
        {
            avisar($"«{contenedor}» no parece un nombre de contenedor y no se envió nada.");
            return;
        }

        if (registro.EsSalidaEstandar || await ResuelveASalidaEstandarAsync(contenedor, registro.Ruta).ConfigureAwait(true))
        {
            if (contenedor is null || _docker is null)
            {
                avisar("Este registro va a la salida estándar de nginx y en el host no hay un archivo que abrir.");
                return;
            }

            VisorDeRegistroWindow.Mostrar(dueno, new RegistroDeContenedor(_docker, contenedor));
            return;
        }

        var plan = RegistrosDeNginx.Planificar(sitio, registro, fila.Lectura.Sitios);
        var dominio = sitio.NombresDeHost.FirstOrDefault()
                      ?? (sitio.ServerNames.Count == 0 ? "—" : string.Join(", ", sitio.ServerNames));

        VisorDeRegistroWindow.Mostrar(dueno, new RegistroDeSitioDeNginx(_canal, dominio, plan, contenedor));
    }

    /// <summary>Averigua, con un solo viaje al servidor, si la ruta del registro dentro del contenedor termina en la salida estándar de nginx.</summary>
    /// <param name="contenedor">El contenedor de nginx con el nombre ya validado; null si nginx corre en el host.</param>
    /// <param name="ruta">La ruta del registro dentro del contenedor.</param>
    /// <returns>Verdadero si el enlace apunta a la salida estándar; falso si es un archivo, no hay canal o no se pudo resolver.</returns>
    private async Task<bool> ResuelveASalidaEstandarAsync(string? contenedor, string ruta)
    {
        if (contenedor is null || _canal is null)
        {
            return false;
        }

        try
        {
            var comando = RegistrosDeNginx.ComandoDeResolucion(ruta, contenedor);
            var (ok, salida, _) = await _canal.RunWithSudoAsync(comando, 20).ConfigureAwait(false);

            return ok && RegistrosDeNginx.ResuelveASalidaEstandar(salida);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.IO.IOException)
        {
            return false;
        }
    }

    /// <summary>La clave del icono del sitio: candado si declara TLS, sitio web si tiene raíz o locations con acción y desconocido si no.</summary>
    /// <param name="sitio">El server block leído del servidor.</param>
    /// <returns>La clave del icono.</returns>
    private static string TipoDeSitio(NginxSite sitio) =>
        sitio.EsSeguro ? IconosDeLaInterfaz.SitioSeguro
        : EsConocido(sitio) ? IconosDeLaInterfaz.SitioWeb
        : IconosPorOmision.Desconocido;

    /// <summary>Si se sabe qué sirve el server: atiende TLS, tiene raíz o algún location con acción.</summary>
    /// <param name="sitio">El server block leído del servidor.</param>
    /// <returns>Verdadero si su icono se pinta con énfasis.</returns>
    private static bool EsConocido(NginxSite sitio) =>
        sitio.EsSeguro
        || sitio.DocumentRoot is not null
        || sitio.Locations.Any(l => l.Directiva is not null);

    /// <summary>El texto de la columna Puertos: cada puerto o socket una vez, marcando el server por omisión.</summary>
    /// <param name="sitio">El server block leído del servidor.</param>
    /// <returns>Los puertos separados por comas; «—» si el sitio no tiene escuchas legibles.</returns>
    private static string TextoDePuertos(NginxSite sitio)
    {
        var textos = sitio.Escuchas
            .GroupBy(e => e.Puerto == 0 ? e.Direccion ?? "—" : $"{e.Puerto}")
            .Select(g => g.Any(e => e.PorOmision) ? $"{g.Key} (por omisión)" : g.Key)
            .ToList();

        return textos.Count == 0 ? "—" : string.Join(", ", textos);
    }

    /// <summary>Abre el archivo del server de la fila, posicionado en la línea donde empieza el server.</summary>
    /// <param name="fila">La fila del server o de una de sus rutas.</param>
    /// <param name="dueno">La ventana sobre la que se abre el visor.</param>
    /// <param name="avisar">Muestra por qué no se pudo abrir.</param>
    internal async Task VerArchivoAsync(Fila fila, Window dueno, Action<string> avisar)
    {
        if (fila.RutaDelArchivo is not { Length: > 0 } ruta)
        {
            avisar("nginx no informa en qué archivo está este server.");
            return;
        }

        InventoryResult<string> config;

        using (Trabajando($"Leyendo {ruta}…"))
        {
            config = await _inventario.GetNginxConfigAsync(ruta, fila.OrigenLeido).ConfigureAwait(true);
        }

        if (!config.Success)
        {
            avisar(config.Error ?? $"No se pudo leer {ruta}.");
            return;
        }

        TextViewerWindow.Mostrar(dueno, $"Archivo: {ruta}", config.Value!, fila.LineaDelServer);
    }
}

/// <summary>Procesos que gestiona supervisord.</summary>
[SupportedOSPlatform("windows")]
public sealed class SupervisorPanel : PanelInventario
{
    public sealed record Fila(
        string Proceso,
        string Estado,
        string Detalle,
        bool Fallido,
        string Icono,
        Brush Color,
        string Identidad,
        bool IdentidadConocida);

    private readonly PlatformInventory _inventario;
    private readonly ControlDeSupervisor _control;
    private readonly IEjecutorConPrivilegios? _canal;

    /// <param name="canal">El mismo ejecutor de la sesión; sin él el visor no puede seguir el registro en vivo.</param>
    public SupervisorPanel(
        PlatformInventory inventario,
        ControlDeSupervisor control,
        IEjecutorConPrivilegios? canal = null)
        : base("supervisord")
    {
        _inventario = inventario;
        _control = control;
        _canal = canal;

        ColumnaDeEstado();
        ColumnaConIdentidad("Proceso", nameof(Fila.Proceso), 1.6);
        Agregar("Detalle", nameof(Fila.Detalle), 2.2);

        var estilo = new Style(typeof(DataGridRow), (Style)FindResource(typeof(DataGridRow)));

        var fallido = new DataTrigger
        {
            Binding = new Binding(nameof(Fila.Fallido)),
            Value = true,
        };

        fallido.Setters.Add(new Setter(TextBlock.FontWeightProperty, FontWeights.SemiBold));

        estilo.Triggers.Add(fallido);
        Tabla.RowStyle = estilo;

        Tabla.CellStyle = ColorDeCelda(
            nameof(Fila.Fallido), true, (Brush)FindResource("Destructivo"));

        Tabla.MouseDoubleClick += async (_, _) => await VerRegistroAsync().ConfigureAwait(true);

        Tabla.ContextMenuOpening += (_, e) =>
        {
            var menu = MenuDeProceso();

            if (menu is null)
            {
                e.Handled = true;
                return;
            }

            Tabla.ContextMenu = menu;
        };
    }

    /// <summary>Columna de estado, con el icono al lado del texto.</summary>
    private void ColumnaDeEstado()
    {
        var plantilla = new DataTemplate();
        var fila = new FrameworkElementFactory(typeof(StackPanel));
        fila.SetValue(StackPanel.OrientationProperty, Orientation.Horizontal);

        var icono = new FrameworkElementFactory(typeof(IconoVectorial));
        icono.SetValue(IconoVectorial.TamanoProperty, 14.0);
        icono.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 0, 7, 0));
        icono.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        icono.SetBinding(IconoVectorial.ClaveProperty, new Binding(nameof(Fila.Icono)));
        icono.SetBinding(IconoVectorial.PincelProperty, new Binding(nameof(Fila.Color)));
        fila.AppendChild(icono);

        var texto = new FrameworkElementFactory(typeof(TextBlock));
        texto.SetBinding(TextBlock.TextProperty, new Binding(nameof(Fila.Estado)));
        texto.SetBinding(TextBlock.ForegroundProperty, new Binding(nameof(Fila.Color)));
        texto.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        fila.AppendChild(texto);

        plantilla.VisualTree = fila;

        Tabla.Columns.Add(new DataGridTemplateColumn
        {
            Header = "Estado",
            CellTemplate = plantilla,
            Width = new DataGridLength(1.0, DataGridLengthUnitType.Star),
        });
    }

    private void Agregar(string cabecera, string propiedad, double peso) =>
        Tabla.Columns.Add(new DataGridTextColumn
        {
            Header = cabecera,
            Binding = new Binding(propiedad),
            Width = new DataGridLength(peso, DataGridLengthUnitType.Star),
        });

    /// <summary>Menú del proceso elegido: ver su registro y las acciones que lo modifican.</summary>
    private ContextMenu? MenuDeProceso()
    {
        if (Tabla.SelectedItem is not Fila elegida)
        {
            return null;
        }

        var menu = new ContextMenu();

        void Item(string texto, Action accion, string? icono = null, Brush? color = null) =>
            menu.Items.Add(MenuIconos.Item(texto, accion, icono: icono, color: color));

        Item("Ver registro…", () => _ = VerRegistroAsync());
        menu.Items.Add(new Separator());
        Item(
            "Reiniciar proceso…", () => _ = EjecutarAsync(AccionDeProceso.Reiniciar, elegida),
            IconosDeLaInterfaz.Reconectar, (Brush)FindResource("Texto"));

        if (elegida.Estado.Equals("RUNNING", StringComparison.OrdinalIgnoreCase))
        {
            Item(
                "Detener proceso…", () => _ = EjecutarAsync(AccionDeProceso.Detener, elegida),
                IconosDeLaInterfaz.Detener, (Brush)FindResource("Destructivo"));
        }
        else
        {
            Item(
                "Iniciar proceso…", () => _ = EjecutarAsync(AccionDeProceso.Iniciar, elegida),
                IconosDeLaInterfaz.Iniciar, (Brush)FindResource("EstadoConectado"));
        }

        return menu;
    }

    /// <summary>Inicia, detiene o reinicia un proceso de supervisord después de confirmarlo; si falla avisa con un diálogo sin tocar la tabla, y la refresca igual porque la acción pudo haber cambiado algo.</summary>
    /// <param name="accion">Qué se hace.</param>
    /// <param name="proceso">La fila del proceso.</param>
    private async Task EjecutarAsync(AccionDeProceso accion, Fila proceso)
    {
        if (Window.GetWindow(this) is not { } ventana)
        {
            return;
        }

        var verbo = accion switch
        {
            AccionDeProceso.Iniciar => "iniciar",
            AccionDeProceso.Detener => "detener",
            _ => "reiniciar",
        };

        var Verbo = char.ToUpperInvariant(verbo[0]) + verbo[1..];

        var confirmado = Dialogos.Confirmar(
            ventana,
            $"¿{Verbo} el proceso?",
            $"Se va a {verbo} «{proceso.Proceso}» en el servidor de esta sesión.",
            Verbo);

        if (!confirmado)
        {
            return;
        }

        InventoryResult<string> r;

        using (Trabajando($"{Verbo}ando «{proceso.Proceso}»…"))
        {
            r = await _control.EjecutarAsync(accion, proceso.Proceso).ConfigureAwait(true);
        }

        if (!r.Success)
        {
            Dialogos.Advertir(
                ventana, $"No se pudo {verbo} el proceso", r.Error ?? "supervisord no contestó.");
        }

        await RefrescarAsync().ConfigureAwait(true);
    }

    /// <summary>Abre el registro del proceso en un visor que lo sigue en vivo.</summary>
    private Task VerRegistroAsync()
    {
        if (Tabla.SelectedItem is not Fila elegida)
        {
            MostrarResumen("Elegí un proceso para ver su registro.");
            return Task.CompletedTask;
        }

        if (Window.GetWindow(this) is { } ventana)
        {
            VisorDeRegistroWindow.Mostrar(
                ventana, new RegistroDeProcesoSupervisado(_inventario, _canal, elegida.Proceso));
        }

        return Task.CompletedTask;
    }

    public override async Task RefrescarAsync()
    {
        using var _t = Trabajando("Consultando supervisord…");

        var procesos = await _inventario.GetSupervisorAsync().ConfigureAwait(true);

        if (!procesos.Success)
        {
            MostrarError(procesos.Error);
            return;
        }

        Tabla.ItemsSource = procesos.Value!
            .OrderByDescending(p => !p.IsRunning)
            .ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            .Select(p => new Fila(
                p.Name,
                p.State,
                Detalle(p),
                !p.IsRunning,
                IconoDeGravedad(p.Gravedad),
                (Brush)FindResource(ColorDeGravedad(p.Gravedad)),
                IconoDeProceso.ClaveDeIcono(p.Name),
                IconoDeProceso.EsConocido(p.Name)))
            .ToList();

        var caidos = procesos.Value!.Count(p => p.Gravedad == GravedadDeProceso.Falla);
        var total = procesos.Value!.Count;

        MostrarResumen(caidos == 0
            ? $"{total} proceso(s), ninguno caído · botón derecho para actuar"
            : $"{caidos} de {total} proceso(s) caído(s) · botón derecho para actuar");
    }

    private static string Detalle(SupervisorProcess proceso) =>
        proceso.Uptime is { } arriba ? TiempoArriba(arriba) : proceso.Detail ?? string.Empty;

    private static string TiempoArriba(TimeSpan arriba) => arriba switch
    {
        { TotalSeconds: < 60 } => $"{(int)arriba.TotalSeconds} s arriba",
        { TotalMinutes: < 60 } => $"{(int)arriba.TotalMinutes} min arriba",
        { TotalHours: < 24 } => $"{arriba.Hours} h {arriba.Minutes} min arriba",
        _ => $"{arriba.Days} d {arriba.Hours} h arriba",
    };

    private static string ColorDeGravedad(GravedadDeProceso gravedad) => gravedad switch
    {
        GravedadDeProceso.Corriendo => "EstadoConectado",
        GravedadDeProceso.Falla => "EstadoError",
        _ => "IconoAmbar",
    };

    private static string IconoDeGravedad(GravedadDeProceso gravedad) => gravedad switch
    {
        GravedadDeProceso.Corriendo => IconosDeLaInterfaz.Ok,
        GravedadDeProceso.Falla => IconosDeLaInterfaz.Falla,
        _ => IconosDeLaInterfaz.Alerta,
    };
}

/// <summary>Puertos en los que el servidor está escuchando.</summary>
[SupportedOSPlatform("windows")]
public sealed class PuertosPanel : PanelInventario
{
    public sealed record Fila(
        string Puerto,
        string Protocolo,
        string Escucha,
        string Proceso,
        string? Icono,
        Brush? Color,
        string? Aplicacion,
        int? Pid,
        string Tunel = "",
        string Usuario = "",
        string Directorio = "");

    /// <summary>Túnel definido para un puerto del servidor.</summary>
    public sealed record TunelDePuerto(int PuertoLocal, bool Activo);

    private readonly PlatformInventory _inventario;
    private readonly ConsultorDeProcesos? _consultor;
    private readonly string _servidor;
    private readonly string _host;

    /// <summary>Qué hacer cuando piden un túnel a un puerto: recibe el puerto del servidor y un nombre sugerido. null cuando la sesión no puede armar túneles, y entonces la opción no aparece en vez de aparecer y fallar.</summary>
    private readonly Func<int, string, Task>? _crearTunel;

    /// <summary>Qué túnel hay definido para un puerto del servidor, si hay alguno.</summary>
    private readonly Func<int, TunelDePuerto?>? _tunelDe;

    /// <summary>La línea de ssh -L equivalente, que este panel sólo copia.</summary>
    private readonly Func<int, string>? _lineaSsh;

    public PuertosPanel(
        PlatformInventory inventario,
        ConsultorDeProcesos? consultor = null,
        string servidor = "",
        string host = "",
        Func<int, string, Task>? crearTunel = null,
        Func<int, TunelDePuerto?>? tunelDe = null,
        Func<int, string>? lineaSsh = null)
        : base("Puertos a la escucha")
    {
        _inventario = inventario;
        _consultor = consultor;
        _servidor = servidor;
        _host = host;
        _crearTunel = crearTunel;
        _tunelDe = tunelDe;
        _lineaSsh = lineaSsh;

        Columna("Puerto", nameof(Fila.Puerto), 0.7);
        Columna("Proto", nameof(Fila.Protocolo), 0.6);
        Columna("Escucha en", nameof(Fila.Escucha), 1.2);
        Columna("Túnel", nameof(Fila.Tunel), 0.8);
        ColumnaDeProceso();
        Columna("Usuario", nameof(Fila.Usuario), 0.9);
        Columna("Directorio", nameof(Fila.Directorio), 2.0);

        Tabla.MouseDoubleClick += async (_, _) =>
        {
            try
            {
                await AbrirFichaAsync().ConfigureAwait(true);
            }
            catch (Exception ex)
            {
                MostrarResumen($"No se pudo abrir la ficha del proceso: {ex.Message}");
            }
        };

        Tabla.PreviewMouseRightButtonDown += (_, e) =>
        {
            if (e.OriginalSource is DependencyObject origen
                && FilaQueContiene(origen) is { } fila)
            {
                fila.IsSelected = true;
            }
        };

        Tabla.ContextMenuOpening += (_, e) =>
        {
            var menu = MenuDePuerto();

            if (menu is null)
            {
                e.Handled = true;
                return;
            }

            Tabla.ContextMenu = menu;
        };
    }

    /// <summary>Menú del puerto elegido: ver el proceso, abrirlo en el navegador y copiar la dirección.</summary>
    private ContextMenu? MenuDePuerto()
    {
        if (Tabla.SelectedItem is not Fila elegida)
        {
            return null;
        }

        var menu = new ContextMenu();

        void Item(string texto, Action accion, string? icono = null, Brush? color = null) =>
            menu.Items.Add(MenuIconos.Item(texto, accion, icono: icono, color: color));

        if (elegida.Pid is not null && _consultor is not null)
        {
            Item(
                "Ver el proceso…",
                () => _ = AbrirFichaAsync(),
                IconosDeLaInterfaz.Aplicacion,
                (Brush)FindResource("IconoCyan"));

            menu.Items.Add(new Separator());
        }

        var web = elegida.Protocolo.StartsWith("tcp", StringComparison.OrdinalIgnoreCase);
        var alcanzable = elegida.Escucha is not "local" && _host.Length > 0;

        int.TryParse(elegida.Puerto, out var numero);
        var tunel = web && numero > 0 ? _tunelDe?.Invoke(numero) : null;

        if (tunel is { Activo: true } vivo)
        {
            Item(
                $"Abrir https://localhost:{vivo.PuertoLocal}  (por el túnel)",
                () => Abrir($"https://localhost:{vivo.PuertoLocal}"),
                IconosDeLaInterfaz.Web,
                (Brush)FindResource("ProtocoloWeb"));

            Item(
                $"Abrir http://localhost:{vivo.PuertoLocal}  (por el túnel)",
                () => Abrir($"http://localhost:{vivo.PuertoLocal}"),
                IconosDeLaInterfaz.Web,
                (Brush)FindResource("IconoGris"));
        }
        else if (web && alcanzable)
        {
            Item(
                $"Abrir {Url(elegida, seguro: true)}",
                () => Abrir(Url(elegida, seguro: true)),
                IconosDeLaInterfaz.Web,
                (Brush)FindResource("ProtocoloWeb"));

            Item(
                $"Abrir {Url(elegida, seguro: false)}",
                () => Abrir(Url(elegida, seguro: false)),
                IconosDeLaInterfaz.Web,
                (Brush)FindResource("IconoGris"));
        }
        else if (web)
        {
            var aviso = MenuIconos.Item(
                tunel is null
                    ? "Escucha sólo en el servidor: no hay ruta desde este equipo"
                    : "Hay un túnel definido pero está parado: levantalo en el panel de túneles",
                () => { },
                icono: IconosDeLaInterfaz.Alerta,
                color: (Brush)FindResource("TextoTenue"));

            aviso.IsEnabled = false;
            menu.Items.Add(aviso);
        }

        if (web && tunel is null && _crearTunel is { } crear && numero > 0)
        {
            Item(
                "Crear un túnel a este puerto…",
                () => _ = crear(numero, elegida.Aplicacion ?? elegida.Proceso),
                IconosDeLaInterfaz.PanelTuneles,
                (Brush)FindResource("IconoVioleta"));
        }

        menu.Items.Add(new Separator());

        if (web && numero > 0 && _lineaSsh is { } linea)
        {
            Item(
                "Copiar la línea ssh -L",
                () => Copiar(linea(numero)),
                IconosDeLaInterfaz.TerminalExterna,
                (Brush)FindResource("Texto"));
        }

        Item(
            $"Copiar {Destino(elegida)}",
            () => Copiar(Destino(elegida)),
            IconosDeLaInterfaz.CopiarTodo,
            (Brush)FindResource("Texto"));

        return menu;
    }

    /// <summary>Qué poner en la columna del túnel para este puerto.</summary>
    private string EstadoDeTunel(ListeningPort puerto)
    {
        if (_tunelDe?.Invoke(puerto.Port) is not { } tunel)
        {
            return string.Empty;
        }

        return tunel.Activo
            ? $"→ {tunel.PuertoLocal}"
            : $"→ {tunel.PuertoLocal} (parado)";
    }

    /// <summary>Qué contenedor publica cada puerto, para los que abrió el reenviador de Docker.</summary>
    private async Task<IReadOnlyDictionary<int, string>> ContenedoresPorPuertoAsync(
        IReadOnlyList<ListeningPort> puertos)
    {
        if (!puertos.Any(p => PuertosDeContenedores.EsReenviadorDeDocker(p.Process)))
        {
            return new Dictionary<int, string>();
        }

        try
        {
            var contenedores = await _inventario.GetContainersAsync().ConfigureAwait(true);

            return contenedores.Success
                ? PuertosDeContenedores.PorPuertoDelServidor(contenedores.Value!)
                : new Dictionary<int, string>();
        }
        catch (Exception)
        {
            return new Dictionary<int, string>();
        }
    }

    /// <summary>La fila del DataGrid que contiene este elemento, si hay alguna.</summary>
    /// <param name="origen">El elemento visual desde el que se sube.</param>
    /// <returns>La fila; null si el elemento no está dentro de ninguna.</returns>
    internal static DataGridRow? FilaQueContiene(DependencyObject? origen)
    {
        while (origen is not null and not DataGridRow)
        {
            origen = origen is System.Windows.Media.Visual or System.Windows.Media.Media3D.Visual3D
                ? System.Windows.Media.VisualTreeHelper.GetParent(origen)
                : System.Windows.LogicalTreeHelper.GetParent(origen);
        }

        return origen as DataGridRow;
    }

    private string Destino(Fila fila) => $"{_host}:{fila.Puerto}";

    private string Url(Fila fila, bool seguro) =>
        $"{(seguro ? "https" : "http")}://{_host}:{fila.Puerto}";

    private void Abrir(string url)
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = url,
                UseShellExecute = true,
            });

            MostrarResumen($"Abriendo {url} en el navegador…");
        }
        catch (Exception ex)
            when (ex is System.ComponentModel.Win32Exception or System.IO.IOException)
        {
            MostrarError($"No se pudo abrir el navegador: {ex.Message}");
        }
    }

    private void Copiar(string texto)
    {
        try
        {
            System.Windows.Clipboard.SetText(texto);
            MostrarResumen($"Copiado: {texto}");
        }
        catch (System.Runtime.InteropServices.COMException)
        {
        }
    }

    /// <summary>Abre la ficha del proceso que tiene el puerto elegido.</summary>
    private async Task AbrirFichaAsync()
    {
        if (Tabla.SelectedItem is not Fila elegida)
        {
            return;
        }

        if (elegida.Pid is not { } pid)
        {
            MostrarResumen(
                "No se puede ver el proceso de ese puerto: hace falta más permiso en el servidor.");
            return;
        }

        if (_consultor is null || Window.GetWindow(this) is not { } ventana)
        {
            return;
        }

        using var _t = Trabajando($"Consultando el proceso {pid}…");

        var detalle = await _consultor
            .LeerAsync(pid, elegida.Proceso, CancellationToken.None)
            .ConfigureAwait(true);

        if (!detalle.Success)
        {
            MessageWindow.Avisar(
                ventana,
                "No se pudo leer el proceso",
                detalle.Error is { Length: > 0 } motivo
                    ? motivo
                    : $"El proceso {pid} ya no existe en el servidor.");

            return;
        }

        ProcesoWindow.Mostrar(ventana, detalle.Value!, _servidor, elegida.Puerto);
    }

    /// <summary>Columna del proceso, con el icono de la aplicación cuando se la reconoce.</summary>
    private void ColumnaDeProceso()
    {
        var plantilla = new DataTemplate();
        var fila = new FrameworkElementFactory(typeof(StackPanel));
        fila.SetValue(StackPanel.OrientationProperty, Orientation.Horizontal);

        var icono = new FrameworkElementFactory(typeof(IconoVectorial));
        icono.SetValue(IconoVectorial.TamanoProperty, 14.0);
        icono.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 0, 7, 0));
        icono.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        icono.SetBinding(IconoVectorial.ClaveProperty, new Binding(nameof(Fila.Icono)));
        icono.SetBinding(IconoVectorial.PincelProperty, new Binding(nameof(Fila.Color)));
        fila.AppendChild(icono);

        var texto = new FrameworkElementFactory(typeof(TextBlock));
        texto.SetBinding(TextBlock.TextProperty, new Binding(nameof(Fila.Proceso)));
        texto.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        texto.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
        fila.AppendChild(texto);

        var nombre = new FrameworkElementFactory(typeof(TextBlock));
        nombre.SetBinding(TextBlock.TextProperty, new Binding(nameof(Fila.Aplicacion)));
        nombre.SetValue(FrameworkElement.MarginProperty, new Thickness(8, 0, 0, 0));
        nombre.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        nombre.SetValue(TextBlock.FontSizeProperty, 12.0);
        nombre.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
        nombre.SetResourceReference(TextBlock.ForegroundProperty, "TextoTenue");
        fila.AppendChild(nombre);

        plantilla.VisualTree = fila;

        Tabla.Columns.Add(new DataGridTemplateColumn
        {
            Header = "Proceso",
            CellTemplate = plantilla,
            Width = new DataGridLength(1.5, DataGridLengthUnitType.Star),
        });
    }

    private void Columna(string cabecera, string propiedad, double peso) =>
        Tabla.Columns.Add(new DataGridTextColumn
        {
            Header = cabecera,
            Binding = new Binding(propiedad),
            Width = new DataGridLength(peso, DataGridLengthUnitType.Star),
        });

    public override async Task RefrescarAsync()
    {
        using var _t = Trabajando("Consultando los puertos…");

        var puertos = await _inventario.GetListeningPortsAsync().ConfigureAwait(true);

        if (!puertos.Success)
        {
            MostrarError(puertos.Error);
            return;
        }

        var lista = puertos.Value!;
        var contenedores = await ContenedoresPorPuertoAsync(lista).ConfigureAwait(true);

        Tabla.ItemsSource = lista
            .Select(p =>
            {
                var app = AplicacionesConocidas.Reconocer(p.Process);

                var contenedor = PuertosDeContenedores.ContenedorDeLaFila(p.Process, p.Port, contenedores);

                return new Fila(
                    p.Port.ToString(),
                    p.Protocol,
                    Escucha(p.Address),

                    p.Process ?? "(sin permiso para verlo)",
                    contenedor is not null
                        ? IconosDeLaInterfaz.PanelDocker
                        : app is null ? null : IconosDeAplicacion.Glifo(app),
                    contenedor is not null
                        ? (Brush)FindResource("IconoAzul")
                        : app is null ? null : (Brush)FindResource(IconosDeAplicacion.Color(app)),
                    contenedor ?? app?.Nombre,
                    p.Pid,
                    EstadoDeTunel(p),
                    p.Usuario.Length > 0 ? p.Usuario : "—",
                    p.DirectorioDeTrabajo.Length > 0 ? p.DirectorioDeTrabajo : "—");
            })
            .ToList();

        var expuestos = lista.Count(p => EsExpuesto(p.Address));

        MostrarResumen(expuestos > 0
            ? $"{lista.Count} puerto(s) a la escucha · {expuestos} accesible(s) desde la red"
            : $"{lista.Count} puerto(s) a la escucha, todos locales");
    }

    /// <summary>Traduce la dirección de escucha a algo que se entienda de un vistazo.</summary>
    private static string Escucha(string direccion) => direccion switch
    {
        "0.0.0.0" or "*" or "[::]" or "::" => "todo",
        "127.0.0.1" or "[::1]" or "::1" => "local",
        _ => direccion,
    };

    private static bool EsExpuesto(string direccion) =>
        direccion is "0.0.0.0" or "*" or "[::]" or "::";
}

/// <summary>El registro de un proceso de supervisord: se lee con <c>supervisorctl tail</c> y se sigue con <c>tail -F</c> sobre los archivos que el proceso tiene abiertos.</summary>
[SupportedOSPlatform("windows")]
public sealed class RegistroDeProcesoSupervisado(
    PlatformInventory inventario, IEjecutorConPrivilegios? canal, string proceso)
    : IFuenteDeRegistro
{
    private const int TimeoutSegundos = 20;

    private IReadOnlyList<string> _rutas = [];

    public string Titulo => $"Registro de {proceso}";

    public string? PorQueNoSigue { get; private set; }

    public Task<InventoryResult<string>> LeerAsync(CancellationToken ct = default) =>
        inventario.GetSupervisorLogAsync(proceso, ct: ct);

    public async Task<IReadOnlyList<ArchivoSeguido>> ArchivosAsync(CancellationToken ct = default)
    {
        if (canal is null)
        {
            return [];
        }

        var rutas = await ResolverAsync(reusar: true, ct).ConfigureAwait(false);
        var comando = SeguimientoDeArchivo.ComandoDeFechas(rutas);

        if (comando.Length == 0)
        {
            return [];
        }

        var (_, salida, _) = await canal
            .RunWithSudoAsync(comando, TimeoutSegundos, ct).ConfigureAwait(false);

        return SeguimientoDeArchivo.LeerFechas(rutas, salida);
    }

    public async Task<IAsyncDisposable?> SeguirAsync(
        Action<string> onLinea, Action<string?> onCerrado, CancellationToken ct = default)
    {
        if (canal is not ISeguidorDeRegistro seguidor)
        {
            PorQueNoSigue =
                "Esta sesión no tiene abierto el canal de registro en vivo: volvé a conectar la "
                + "pestaña.";

            return null;
        }

        var rutas = await ResolverAsync(reusar: false, ct).ConfigureAwait(false);

        if (rutas.Count == 0)
        {
            return null;
        }

        return await seguidor
            .SeguirAsync(SeguimientoDeArchivo.Comando(rutas), onLinea, onCerrado, ct)
            .ConfigureAwait(false);
    }

    /// <summary>supervisord no dice dónde escribe cada proceso: las rutas salen de las salidas que el proceso tiene abiertas.</summary>
    private async Task<IReadOnlyList<string>> ResolverAsync(bool reusar, CancellationToken ct)
    {
        if (canal is null)
        {
            PorQueNoSigue = "Esta sesión no tiene abierto el canal de comandos del servidor.";
            return [];
        }

        if (reusar && _rutas.Count > 0)
        {
            return _rutas;
        }

        var procesos = await inventario.GetSupervisorAsync(ct).ConfigureAwait(false);

        var detalle = procesos.Value?
            .FirstOrDefault(p => p.Name.Equals(proceso, StringComparison.Ordinal))?.Detail;

        if (SeguimientoDeArchivo.PidDeSupervisor(detalle) is not { } pid)
        {
            PorQueNoSigue =
                "supervisord no informa un pid para este proceso: está detenido y no hay archivo "
                + "abierto que seguir.";

            _rutas = [];
            return _rutas;
        }

        var (_, salida, _) = await canal.RunWithSudoAsync(
                SeguimientoDeArchivo.ComandoDeRegistrosAbiertos(pid), TimeoutSegundos, ct)
            .ConfigureAwait(false);

        _rutas = SeguimientoDeArchivo.LeerRegistrosAbiertos(salida);

        if (_rutas.Count == 0)
        {
            PorQueNoSigue =
                "No se pudo resolver a qué archivo escribe el proceso: puede que supervisord no le "
                + "haya configurado ninguno, o que el permiso no alcance para verlo.";
        }

        return _rutas;
    }
}

/// <summary>El registro de todos los servicios de un stack: se lee con <c>docker compose logs</c> y se sigue con <c>logs -f</c>.</summary>
/// <param name="control">Lee y sigue el registro.</param>
/// <param name="destino">El stack, con los archivos con que se levantó.</param>
[SupportedOSPlatform("windows")]
public sealed class RegistroDelStack(ControlDeDocker control, DestinoDeCompose destino) : IFuenteAcotable
{
    /// <inheritdoc />
    public string Titulo => $"Registro del stack {destino.Proyecto}";

    /// <inheritdoc />
    public string? PorQueNoSigue { get; private set; }

    /// <inheritdoc />
    public OpcionesDeRegistro Opciones { get; set; } = new();

    /// <inheritdoc />
    public bool SeguirIncluyeLoPrevio => control.PuedeSeguirRegistro;

    /// <inheritdoc />
    public Task<InventoryResult<string>> LeerAsync(CancellationToken ct = default) =>
        control.LeerRegistroDelStackAsync(destino, Opciones, ct);

    /// <inheritdoc />
    public Task<IReadOnlyList<ArchivoSeguido>> ArchivosAsync(CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<ArchivoSeguido>>(
        [
            new ArchivoSeguido(
                $"docker compose logs · {destino.Proyecto}", null, "stdout y stderr de los servicios"),
        ]);

    /// <inheritdoc />
    public async Task<IReadOnlyList<string>> ServiciosAsync(CancellationToken ct = default)
    {
        var leido = await control.LeerStackAsync(destino.Proyecto, ct).ConfigureAwait(false);

        return leido.Value?
                   .Select(s => s.Servicio)
                   .Where(ControlDeDocker.EsNombreValido)
                   .Distinct(StringComparer.Ordinal)
                   .Order(StringComparer.Ordinal)
                   .ToList()
               ?? [];
    }

    /// <inheritdoc />
    public async Task<IAsyncDisposable?> SeguirAsync(
        Action<string> onLinea, Action<string?> onCerrado, CancellationToken ct = default)
    {
        if (!control.PuedeSeguirRegistro)
        {
            PorQueNoSigue =
                "Esta sesión no tiene abierto el canal de registro en vivo: volvé a conectar la "
                + "pestaña.";

            return null;
        }

        return await control
            .SeguirRegistroDelStackAsync(destino, onLinea, onCerrado, ct, Opciones)
            .ConfigureAwait(false);
    }
}

/// <summary>El registro de un contenedor: se lee con <c>docker logs</c> y se sigue con <c>logs -f</c>, acotado por cantidad, ventana de tiempo, marcas de hora y texto.</summary>
/// <param name="control">Lee y sigue el registro.</param>
/// <param name="contenedor">El nombre del contenedor.</param>
[SupportedOSPlatform("windows")]
public sealed class RegistroDeContenedor(ControlDeDocker control, string contenedor) : IFuenteAcotable
{
    /// <inheritdoc />
    public string Titulo => $"Registro de {contenedor}";

    /// <inheritdoc />
    public string? PorQueNoSigue { get; private set; }

    /// <inheritdoc />
    public OpcionesDeRegistro Opciones { get; set; } = new();

    /// <inheritdoc />
    public bool SeguirIncluyeLoPrevio => control.PuedeSeguirRegistro;

    /// <inheritdoc />
    public Task<InventoryResult<string>> LeerAsync(CancellationToken ct = default) =>
        control.LeerRegistroDeContenedorAsync(contenedor, Opciones, ct);

    /// <inheritdoc />
    public Task<IReadOnlyList<ArchivoSeguido>> ArchivosAsync(CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<ArchivoSeguido>>(
        [
            new ArchivoSeguido($"docker logs · {contenedor}", null, "stdout y stderr del contenedor"),
        ]);

    /// <inheritdoc />
    public Task<IReadOnlyList<string>> ServiciosAsync(CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<string>>([]);

    /// <inheritdoc />
    public async Task<IAsyncDisposable?> SeguirAsync(
        Action<string> onLinea, Action<string?> onCerrado, CancellationToken ct = default)
    {
        if (!control.PuedeSeguirRegistro)
        {
            PorQueNoSigue =
                "Esta sesión no tiene abierto el canal de registro en vivo: volvé a conectar la "
                + "pestaña.";

            return null;
        }

        return await control
            .SeguirRegistroAsync(contenedor, onLinea, onCerrado, ct, Opciones)
            .ConfigureAwait(false);
    }
}

/// <summary>Lo que Docker ocupa en el servidor: el disco de su raíz, imágenes, contenedores, volúmenes, redes y caché; en verde lo que se usa y en rojo lo que se podría liberar.</summary>
[SupportedOSPlatform("windows")]
public sealed class RecursosDeDockerPanel : PanelInventario
{
    /// <summary>Una fila de la tabla: la cabecera de una clase de recurso o un recurso.</summary>
    /// <param name="Nombre">El nombre del recurso, o el de la clase con cuántos hay.</param>
    /// <param name="Icono">La clave del icono de la clase.</param>
    /// <param name="Estado">Si se usa, en palabras.</param>
    /// <param name="IconoDelEstado">El glifo del estado; vacío para lo del sistema.</param>
    /// <param name="Color">El pincel del estado.</param>
    /// <param name="Tamano">Lo que ocupa, o una raya si Docker no lo informa.</param>
    /// <param name="Detalle">Quién lo usa, desde cuándo o cuánto se puede liberar.</param>
    /// <param name="EsCabecera">Si es la cabecera de una clase.</param>
    /// <param name="Sangria">Cuánto se corre el nombre para colgar de su cabecera.</param>
    /// <param name="Recurso">El recurso de la fila; null en las cabeceras.</param>
    /// <param name="Clase">La clase de la cabecera; null en las filas de recurso.</param>
    public sealed record Fila(
        string Nombre,
        string Icono,
        string Estado,
        string IconoDelEstado,
        Brush Color,
        string Tamano,
        string Detalle,
        bool EsCabecera,
        double Sangria,
        RecursoDeDocker? Recurso = null,
        ClaseDeRecurso? Clase = null);

    /// <summary>Lo que se muestra de una clase: cuántos hay, cuántos sin uso, cuánto ocupan y cuánto se podría liberar.</summary>
    /// <param name="Clase">La clase.</param>
    /// <param name="Cantidad">Cuántos hay.</param>
    /// <param name="SinUso">Cuántos no se usan; en los contenedores, los detenidos.</param>
    /// <param name="Bytes">Lo que ocupan entre todos.</param>
    /// <param name="Recuperable">Lo que se liberaría borrando lo que no se usa.</param>
    public sealed record ResumenDeClase(ClaseDeRecurso Clase, int Cantidad, int SinUso, long Bytes, long Recuperable)
    {
        /// <summary>Si no hay nada sin usar ni nada que liberar.</summary>
        public bool EstaBien => SinUso == 0 && Recuperable == 0;
    }

    /// <summary>Las clases en el orden en que se muestran.</summary>
    private static readonly ClaseDeRecurso[] Clases =
    [
        ClaseDeRecurso.Imagen,
        ClaseDeRecurso.Contenedor,
        ClaseDeRecurso.Volumen,
        ClaseDeRecurso.Red,
        ClaseDeRecurso.Cache,
    ];

    private const double SangriaDeRecurso = 20;

    private readonly ControlDeDocker _control;
    private readonly string _servidor;
    private readonly WrapPanel _tarjetas = new();
    private readonly TextBlock _fallas = new()
    {
        TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(0, 0, 0, 8),
        Visibility = Visibility.Collapsed,
    };

    /// <summary>Crea el panel con sus columnas y el lugar de las tarjetas de resumen.</summary>
    /// <param name="control">Lee los recursos del servidor y ejecuta las limpiezas.</param>
    /// <param name="servidor">El nombre del servidor, para los avisos de confirmación.</param>
    public RecursosDeDockerPanel(ControlDeDocker control, string servidor = "el servidor")
        : base("Recursos de Docker")
    {
        _control = control;
        _servidor = servidor;

        Tabla.CanUserSortColumns = false;

        ColumnaDeNombre();
        ColumnaDeEstado();
        Tabla.Columns.Add(new DataGridTextColumn
        {
            Header = "Tamaño",
            Binding = new Binding(nameof(Fila.Tamano)),
            Width = new DataGridLength(0.6, DataGridLengthUnitType.Star),
        });
        ColumnaDeDetalle();
        EstiloDeFilas();

        _fallas.SetResourceReference(TextBlock.ForegroundProperty, "Destructivo");
        PonerBarra(new StackPanel { Children = { _tarjetas, _fallas } });

        Tabla.PreviewMouseRightButtonDown += (_, e) =>
        {
            if (e.OriginalSource is DependencyObject origen
                && PuertosPanel.FilaQueContiene(origen) is { } fila)
            {
                fila.IsSelected = true;
            }
        };

        Tabla.ContextMenuOpening += (_, e) =>
        {
            var menu = MenuDeLaFila();

            if (menu is null)
            {
                e.Handled = true;
                return;
            }

            Tabla.ContextMenu = menu;
        };
    }

    /// <summary>El menú de la fila elegida: copiar el comando y borrar una imagen o un volumen sin uso, o vaciar la caché desde su cabecera.</summary>
    /// <returns>El menú; null si la fila no ofrece nada.</returns>
    private ContextMenu? MenuDeLaFila()
    {
        if (Tabla.SelectedItem is not Fila fila)
        {
            return null;
        }

        var texto = (Brush)FindResource("Texto");

        if (fila is { EsCabecera: true, Clase: ClaseDeRecurso.Cache })
        {
            return new ContextMenu
            {
                Items =
                {
                    MenuIconos.Item(
                        "Copiar comando", () => Copiar(ComandosDeLimpieza.LimpiarCache),
                        icono: IconosDeLaInterfaz.CopiarTodo, color: texto),
                    new Separator(),
                    MenuIconos.Item(
                        "Limpiar la caché de compilación…", () => _ = LimpiarCacheAsync(),
                        icono: IconosDeLaInterfaz.Eliminar, color: (Brush)FindResource("Destructivo")),
                },
            };
        }

        if (fila.Recurso is not { } recurso || ComandosDeLimpieza.Armar(recurso) is not { } comando)
        {
            return null;
        }

        var etiqueta = recurso.Clase == ClaseDeRecurso.Imagen ? "imagen" : "volumen";

        return new ContextMenu
        {
            Items =
            {
                MenuIconos.Item(
                    "Copiar comando", () => Copiar(comando),
                    icono: IconosDeLaInterfaz.CopiarTodo, color: texto),
                new Separator(),
                MenuIconos.Item(
                    $"Borrar {etiqueta}…", () => _ = BorrarAsync(recurso, comando, etiqueta),
                    icono: IconosDeLaInterfaz.Eliminar, color: (Brush)FindResource("Destructivo")),
            },
        };
    }

    /// <summary>Copia un comando al portapapeles y lo dice en el resumen.</summary>
    /// <param name="comando">El comando.</param>
    private void Copiar(string comando)
    {
        try
        {
            System.Windows.Clipboard.SetText(comando);
            MostrarResumen($"Copiado: {comando}");
        }
        catch (System.Runtime.InteropServices.COMException)
        {
        }
    }

    /// <summary>Pide confirmar el borrado de una imagen o un volumen, lo ejecuta y vuelve a medir.</summary>
    /// <param name="recurso">La imagen o el volumen.</param>
    /// <param name="comando">El comando que se va a ejecutar, que la confirmación muestra.</param>
    /// <param name="etiqueta">«imagen» o «volumen».</param>
    private async Task BorrarAsync(RecursoDeDocker recurso, string comando, string etiqueta)
    {
        if (Window.GetWindow(this) is not { } ventana)
        {
            return;
        }

        var confirmado = Dialogos.Confirmar(
            ventana,
            $"Borrar {etiqueta}",
            ComandosDeLimpieza.Confirmacion(recurso, comando, _servidor),
            "Borrar",
            destructivo: true);

        if (!confirmado)
        {
            return;
        }

        await LimpiarYRefrescarAsync(
            ventana, $"Borrando {etiqueta}…", () => _control.BorrarRecursoAsync(recurso)).ConfigureAwait(true);
    }

    /// <summary>Pide confirmar el vaciado de la caché de compilación, lo ejecuta y vuelve a medir.</summary>
    private async Task LimpiarCacheAsync()
    {
        if (Window.GetWindow(this) is not { } ventana)
        {
            return;
        }

        var confirmado = Dialogos.Confirmar(
            ventana,
            "Limpiar la caché de compilación",
            ComandosDeLimpieza.ConfirmacionDeLaCache(_servidor),
            "Limpiar",
            destructivo: true);

        if (!confirmado)
        {
            return;
        }

        await LimpiarYRefrescarAsync(
            ventana, "Vaciando la caché de compilación…", () => _control.LimpiarCacheAsync()).ConfigureAwait(true);
    }

    /// <summary>Ejecuta una limpieza con la tabla ocupada, avisa si falló y vuelve a medir los recursos, porque la acción pudo haber cambiado algo aunque haya fallado.</summary>
    /// <param name="ventana">La ventana sobre la que se avisa.</param>
    /// <param name="mensaje">Lo que se dice mientras corre.</param>
    /// <param name="limpieza">La limpieza que se ejecuta.</param>
    private async Task LimpiarYRefrescarAsync(
        Window ventana, string mensaje, Func<Task<InventoryResult<string>>> limpieza)
    {
        InventoryResult<string> resultado;

        using (Trabajando(mensaje))
        {
            resultado = await limpieza().ConfigureAwait(true);
        }

        if (!resultado.Success)
        {
            Dialogos.Advertir(
                ventana, "No se pudo completar la limpieza", resultado.Error ?? "Docker no contestó.");
        }

        await RefrescarAsync().ConfigureAwait(true);
    }

    /// <summary>Vuelve a medir los recursos en el servidor.</summary>
    /// <returns>Termina cuando las tarjetas y la tabla quedaron al día.</returns>
    public override async Task RefrescarAsync()
    {
        InventoryResult<RecursosDeDocker> leido;

        using (Trabajando("Midiendo imágenes, contenedores, volúmenes y redes…"))
        {
            leido = await _control.LeerRecursosAsync().ConfigureAwait(true);
        }

        if (!leido.Success || leido.Value is not { } recursos)
        {
            _tarjetas.Children.Clear();
            _fallas.Visibility = Visibility.Collapsed;
            MostrarError(leido.Error);
            return;
        }

        Mostrar(recursos);
    }

    /// <summary>Junta lo que se muestra de una clase: los totales de Docker si los dio, y si no, la suma de lo leído.</summary>
    /// <param name="clase">La clase.</param>
    /// <param name="recursos">Lo leído.</param>
    /// <returns>El resumen de la clase.</returns>
    public static ResumenDeClase Resumir(ClaseDeRecurso clase, RecursosDeDocker recursos)
    {
        var deLaClase = recursos.Recursos.Where(r => r.Clase == clase).ToList();
        var total = recursos.Totales.FirstOrDefault(t => t.Clase == clase);

        return new ResumenDeClase(
            clase,
            total?.Cantidad ?? deLaClase.Count,
            deLaClase.Count(r => r.Uso == UsoDeRecurso.SinUso),
            total?.Bytes ?? deLaClase.Sum(r => r.Bytes ?? 0),
            total?.Recuperable ?? 0);
    }

    /// <summary>Los recursos de una clase en el orden en que se muestran: lo que no se usa, después lo que se usa de mayor a menor, y al final lo del sistema.</summary>
    /// <param name="recursos">Todos los recursos.</param>
    /// <param name="clase">La clase.</param>
    /// <returns>Los de la clase, ordenados.</returns>
    public static IEnumerable<RecursoDeDocker> EnOrden(IEnumerable<RecursoDeDocker> recursos, ClaseDeRecurso clase) =>
        recursos
            .Where(r => r.Clase == clase)
            .OrderBy(r => r.Uso switch
            {
                UsoDeRecurso.SinUso => 0,
                UsoDeRecurso.EnUso => 1,
                _ => 2,
            })
            .ThenByDescending(r => r.Bytes ?? -1)
            .ThenBy(r => r.Nombre, StringComparer.OrdinalIgnoreCase);

    /// <summary>Cómo se dice el uso de un recurso según su clase.</summary>
    /// <param name="clase">La clase.</param>
    /// <param name="uso">El uso.</param>
    /// <returns>Como «corriendo», «detenido», «en uso», «sin uso» o «del sistema».</returns>
    public static string EstadoDe(ClaseDeRecurso clase, UsoDeRecurso uso) => (clase, uso) switch
    {
        (_, UsoDeRecurso.Sistema) => "del sistema",
        (ClaseDeRecurso.Contenedor, UsoDeRecurso.EnUso) => "corriendo",
        (ClaseDeRecurso.Contenedor, _) => "detenido",
        (_, UsoDeRecurso.EnUso) => "en uso",
        _ => "sin uso",
    };

    /// <summary>El estado de una clase entera en pocas palabras.</summary>
    /// <param name="resumen">El resumen de la clase.</param>
    /// <returns>Como «todo en uso», «3 sin uso» o «2 detenidos».</returns>
    public static string EstadoDeClase(ResumenDeClase resumen) => resumen switch
    {
        { SinUso: > 0, Clase: ClaseDeRecurso.Contenedor } => $"{resumen.SinUso} detenido(s)",
        { SinUso: > 0 } => $"{resumen.SinUso} sin uso",
        { Recuperable: > 0 } => "se puede liberar",
        _ => "todo en uso",
    };

    /// <summary>El nombre de una clase en plural.</summary>
    /// <param name="clase">La clase.</param>
    /// <returns>Como «Imágenes».</returns>
    private static string TituloDe(ClaseDeRecurso clase) => clase switch
    {
        ClaseDeRecurso.Imagen => "Imágenes",
        ClaseDeRecurso.Contenedor => "Contenedores",
        ClaseDeRecurso.Volumen => "Volúmenes",
        ClaseDeRecurso.Red => "Redes",
        _ => "Caché de compilación",
    };

    /// <summary>El icono de una clase.</summary>
    /// <param name="clase">La clase.</param>
    /// <returns>La clave del icono.</returns>
    private static string IconoDe(ClaseDeRecurso clase) => clase switch
    {
        ClaseDeRecurso.Imagen => IconosDeLaInterfaz.ImagenDeDocker,
        ClaseDeRecurso.Contenedor => IconosDeLaInterfaz.ContenedorDeDocker,
        ClaseDeRecurso.Volumen => IconosDeLaInterfaz.VolumenDeDocker,
        ClaseDeRecurso.Red => IconosDeLaInterfaz.RedDeDocker,
        _ => IconosDeLaInterfaz.CacheDeDocker,
    };

    /// <summary>El glifo y el pincel de un uso, ya resueltos contra el tema.</summary>
    /// <param name="uso">El uso.</param>
    /// <returns>Verde si se usa, rojo si no, tenue si es del sistema.</returns>
    private (string Icono, Brush Color) EstiloDe(UsoDeRecurso uso) => uso switch
    {
        UsoDeRecurso.EnUso => (IconosDeLaInterfaz.Ok, (Brush)FindResource("EstadoConectado")),
        UsoDeRecurso.SinUso => (IconosDeLaInterfaz.Alerta, (Brush)FindResource("EstadoError")),
        _ => (string.Empty, (Brush)FindResource("TextoTenue")),
    };

    /// <summary>Pinta las tarjetas, las fallas, la tabla y el resumen.</summary>
    /// <param name="recursos">Lo leído.</param>
    private void Mostrar(RecursosDeDocker recursos)
    {
        var resumenes = Clases.Select(c => Resumir(c, recursos)).ToList();

        _tarjetas.Children.Clear();

        if (recursos.Disco is { } disco)
        {
            _tarjetas.Children.Add(TarjetaDelDisco(disco));
        }

        foreach (var resumen in resumenes.Where(r => r.Clase != ClaseDeRecurso.Cache || r.Cantidad > 0))
        {
            _tarjetas.Children.Add(TarjetaDeClase(resumen));
        }

        _fallas.Text = string.Join(Environment.NewLine, recursos.Fallas);
        _fallas.Visibility = recursos.Fallas.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        Tabla.ItemsSource = Filas(recursos, resumenes);

        var liberable = resumenes.Sum(r => r.Recuperable);

        MostrarResumen(string.Join("  ·  ", resumenes
                .Where(r => r.Cantidad > 0)
                .Select(r => $"{r.Cantidad} {TituloDe(r.Clase).ToLowerInvariant()}"))
            + (liberable > 0 ? $"  ·  se podrían liberar {DockerPanel.Tamano(liberable)}" : string.Empty));
    }

    /// <summary>Las filas de la tabla: por clase, una cabecera con el total y sus recursos debajo; la caché va sólo con la cabecera.</summary>
    /// <param name="recursos">Lo leído.</param>
    /// <param name="resumenes">El resumen de cada clase, en el orden en que se muestran.</param>
    /// <returns>Las filas.</returns>
    private List<Fila> Filas(RecursosDeDocker recursos, IReadOnlyList<ResumenDeClase> resumenes)
    {
        var filas = new List<Fila>();

        foreach (var resumen in resumenes.Where(r => r.Cantidad > 0))
        {
            var (iconoDeClase, colorDeClase) = EstiloDe(resumen.EstaBien ? UsoDeRecurso.EnUso : UsoDeRecurso.SinUso);

            filas.Add(new Fila(
                $"{TituloDe(resumen.Clase)} ({resumen.Cantidad})",
                IconoDe(resumen.Clase),
                EstadoDeClase(resumen),
                iconoDeClase,
                colorDeClase,
                resumen.Clase == ClaseDeRecurso.Red ? string.Empty : DockerPanel.Tamano(resumen.Bytes),
                resumen.Recuperable > 0 ? $"se pueden liberar {DockerPanel.Tamano(resumen.Recuperable)}" : string.Empty,
                EsCabecera: true,
                Sangria: 0,
                Clase: resumen.Clase));

            foreach (var recurso in EnOrden(recursos.Recursos, resumen.Clase))
            {
                var (icono, color) = EstiloDe(recurso.Uso);

                filas.Add(new Fila(
                    recurso.Nombre,
                    IconoDe(recurso.Clase),
                    EstadoDe(recurso.Clase, recurso.Uso),
                    icono,
                    color,
                    recurso.Bytes is { } bytes ? DockerPanel.Tamano(bytes) : "—",
                    recurso.Detalle,
                    EsCabecera: false,
                    Sangria: SangriaDeRecurso,
                    Recurso: recurso));
            }
        }

        return filas;
    }

    /// <summary>La tarjeta del disco de Docker, con el color del nivel de uso.</summary>
    /// <param name="disco">El disco.</param>
    /// <returns>La tarjeta.</returns>
    private Border TarjetaDelDisco(EspacioDeDocker disco)
    {
        var color = (Brush)FindResource(CafManagerConection.Monitoring.NivelDeUso.DePorcentaje(disco.Porcentaje) switch
        {
            CafManagerConection.Monitoring.NivelDeMedida.Critico => "MedidaCritica",
            CafManagerConection.Monitoring.NivelDeMedida.Advertencia => "MedidaAdvertencia",
            _ => "EstadoConectado",
        });

        return Tarjeta(
            IconosDeLaInterfaz.DiscoDeDocker,
            "Disco de Docker",
            $"{disco.Porcentaje:0} %",
            $"{DockerPanel.Tamano(disco.Usado)} de {DockerPanel.Tamano(disco.Total)} · libres {DockerPanel.Tamano(disco.Libre)}",
            color,
            $"Sistema de archivos de {disco.Raiz}");
    }

    /// <summary>La tarjeta de una clase: verde si todo se usa, roja si hay algo sin usar o para liberar.</summary>
    /// <param name="resumen">El resumen de la clase.</param>
    /// <returns>La tarjeta.</returns>
    private Border TarjetaDeClase(ResumenDeClase resumen)
    {
        var (_, color) = EstiloDe(resumen.EstaBien ? UsoDeRecurso.EnUso : UsoDeRecurso.SinUso);

        var detalle = $"{resumen.Cantidad} · {EstadoDeClase(resumen)}"
                      + (resumen.Recuperable > 0 ? $" · se liberan {DockerPanel.Tamano(resumen.Recuperable)}" : string.Empty);

        return Tarjeta(
            IconoDe(resumen.Clase),
            TituloDe(resumen.Clase),
            resumen.Clase == ClaseDeRecurso.Red ? $"{resumen.Cantidad}" : DockerPanel.Tamano(resumen.Bytes),
            detalle,
            color,
            null);
    }

    /// <summary>Una tarjeta de resumen con el borde izquierdo del color de su estado.</summary>
    /// <param name="icono">La clave del icono.</param>
    /// <param name="titulo">De qué es.</param>
    /// <param name="valor">La cifra principal.</param>
    /// <param name="detalle">La línea de abajo.</param>
    /// <param name="color">El color del estado.</param>
    /// <param name="ayuda">La ayuda emergente, o null.</param>
    /// <returns>La tarjeta.</returns>
    private Border Tarjeta(string icono, string titulo, string valor, string detalle, Brush color, string? ayuda)
    {
        var tenue = (Style)FindResource("Tenue");

        var encabezado = new StackPanel { Orientation = Orientation.Horizontal };
        encabezado.Children.Add(new IconoVectorial
        {
            Clave = icono,
            Tamano = 14,
            Pincel = color,
            Margin = new Thickness(0, 0, 6, 0),
            VerticalAlignment = VerticalAlignment.Center,
        });
        encabezado.Children.Add(new TextBlock { Text = titulo, Style = tenue, VerticalAlignment = VerticalAlignment.Center });

        var cifra = new TextBlock
        {
            Text = valor,
            FontSize = 18,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 4, 0, 2),
        };
        cifra.SetResourceReference(TextBlock.ForegroundProperty, "Texto");

        var tarjeta = new Border
        {
            Child = new StackPanel
            {
                Children =
                {
                    encabezado,
                    cifra,
                    new TextBlock { Text = detalle, Style = tenue, TextWrapping = TextWrapping.Wrap },
                },
            },
            BorderBrush = color,
            BorderThickness = new Thickness(4, 0, 0, 0),
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(10, 8, 10, 8),
            Margin = new Thickness(0, 0, 8, 8),
            Width = 210,
            ToolTip = ayuda,
        };

        tarjeta.SetResourceReference(Border.BackgroundProperty, "Apagado");
        return tarjeta;
    }

    /// <summary>Columna del nombre: sangría en los recursos, icono de la clase y el nombre entero en la ayuda emergente si no entra.</summary>
    private void ColumnaDeNombre()
    {
        var sangria = new FrameworkElementFactory(typeof(FrameworkElement));
        sangria.SetBinding(FrameworkElement.WidthProperty, new Binding(nameof(Fila.Sangria)));

        var icono = IconoDeCelda(
            nameof(Fila.Icono),
            new Binding(nameof(Fila.EsCabecera)) { Converter = new PincelDelEnfasis() });

        ColumnaConPlantilla("Nombre", CeldaDeNombre([sangria, icono], nameof(Fila.Nombre)), 1.6);
    }

    /// <summary>Columna del estado: el glifo y el texto con el color del uso.</summary>
    private void ColumnaDeEstado()
    {
        var fila = new FrameworkElementFactory(typeof(StackPanel));
        fila.SetValue(StackPanel.OrientationProperty, Orientation.Horizontal);
        fila.AppendChild(IconoDeCelda(nameof(Fila.IconoDelEstado), new Binding(nameof(Fila.Color))));

        var texto = TextoDeCelda(nameof(Fila.Estado));
        texto.SetBinding(TextBlock.ForegroundProperty, new Binding(nameof(Fila.Color)));
        fila.AppendChild(texto);

        ColumnaConPlantilla("Estado", fila, 0.8);
    }

    /// <summary>Columna del detalle, en texto tenue y con la línea entera en la ayuda emergente.</summary>
    private void ColumnaDeDetalle()
    {
        var texto = TextoDeCelda(nameof(Fila.Detalle));
        texto.SetBinding(FrameworkElement.ToolTipProperty, new Binding(nameof(Fila.Detalle)));
        texto.SetResourceReference(TextBlock.ForegroundProperty, "TextoTenue");

        ColumnaConPlantilla("Detalle", texto, 2.0);
    }

    /// <summary>Las cabeceras de clase en negrita sobre una franja, como las de stack del panel de contenedores.</summary>
    private void EstiloDeFilas()
    {
        var estilo = new Style(typeof(DataGridRow), (Style)FindResource(typeof(DataGridRow)));

        var cabecera = new DataTrigger { Binding = new Binding(nameof(Fila.EsCabecera)), Value = true };
        cabecera.Setters.Add(new Setter(TextBlock.FontWeightProperty, FontWeights.SemiBold));
        estilo.Triggers.Add(cabecera);

        var franja = new MultiDataTrigger();
        franja.Conditions.Add(new Condition(new Binding(nameof(Fila.EsCabecera)), true));
        franja.Conditions.Add(new Condition(
            new Binding(nameof(DataGridRow.IsSelected)) { RelativeSource = RelativeSource.Self }, false));
        franja.Setters.Add(new Setter(BackgroundProperty, new DynamicResourceExtension("Apagado")));
        estilo.Triggers.Add(franja);

        Tabla.RowStyle = estilo;
    }
}
