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
        IReadOnlyList<string> ServiciosSinContenedor);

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

    /// <summary>Lo último que se leyó, para saber con qué archivos y directorio volver a ejecutar compose.</summary>
    private IReadOnlyList<ContainerInfo> _contenedores = [];

    private IReadOnlyList<ComposeProject> _proyectos = [];

    /// <summary>Los stacks plegados, por nombre; los contenedores sin compose, con la clave vacía.</summary>
    private readonly HashSet<string> _plegados = new(StringComparer.Ordinal);

    /// <summary>Lo que se escribió en el buscador.</summary>
    private string _filtro = string.Empty;

    /// <summary>Lo último que se pintó, para volver a pintarlo al plegar o al buscar sin preguntarle nada al servidor.</summary>
    private (IReadOnlyList<ContainerInfo> Todos, List<GrupoProyecto> Agrupados,
        IReadOnlyDictionary<string, string> Rutas,
        IReadOnlyDictionary<string, ContainerUsage>? Consumo)? _pintado;

    /// <summary>Marca el triángulo de plegar, para que el doble clic sobre él no abra la ficha.</summary>
    private static readonly object MarcaDelPliegue = new();

    /// <summary>Crea el panel con sus columnas, el buscador y el menú contextual.</summary>
    /// <param name="inventario">Lee contenedores, proyectos y consumo.</param>
    /// <param name="control">Ejecuta las acciones sobre contenedores y stacks.</param>
    /// <param name="servidor">El nombre del servidor, para los títulos y avisos.</param>
    public DockerPanel(PlatformInventory inventario, ControlDeDocker control, string servidor)
        : base("Docker")
    {
        _inventario = inventario;
        _control = control;
        _servidor = servidor;

        ColumnaDeNombre();
        ColumnaDeEstado();
        Columna("CPU", nameof(Fila.Cpu), 0.6);
        Columna("Memoria", nameof(Fila.Memoria), 1.0);
        ColumnaDePuertos();
        ColumnaDeImagen();

        ItemContainerStyle();
        PonerBarra(Buscador());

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
            MenuDeProyecto(menu, proyecto);
        }

        return menu;
    }

    /// <summary>Agrega las acciones de compose sobre el proyecto entero; si no se pueden ejecutar, quedan deshabilitadas y se dice por qué.</summary>
    /// <param name="menu">El menú al que se agregan.</param>
    /// <param name="proyecto">El nombre del proyecto compose.</param>
    /// <returns>El mismo menú.</returns>
    private ContextMenu MenuDeProyecto(ContextMenu menu, string proyecto)
    {
        var texto = (Brush)FindResource("Texto");
        var problema = AccionesDeComposeEnCurso.Que(_servidor, proyecto) is { } enCurso
            ? YaEnCurso(proyecto, enCurso)
            : ComandosDeCompose.Validar(DestinoDeCompose.Resolver(proyecto, _proyectos, _contenedores));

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
    private async Task EjecutarComposeAsync(AccionDeCompose accion, string proyecto, Window? sobre = null)
    {
        if (Window.GetWindow(this) is not { } ventana)
        {
            return;
        }

        var avisos = sobre ?? ventana;
        var verbo = ComandosDeCompose.Verbo(accion);

        if (AccionesDeComposeEnCurso.Que(_servidor, proyecto) is { } enCurso)
        {
            Dialogos.Advertir(avisos, $"No se puede ejecutar {verbo}", YaEnCurso(proyecto, enCurso));
            return;
        }

        if (await DestinoAlDiaAsync(avisos, proyecto, verbo).ConfigureAwait(true) is not { } destino)
        {
            return;
        }

        if (accion != AccionDeCompose.Pull && !ConfirmarCompose(avisos, accion, destino))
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
            await CorrerComposeAsync(ventana, avisos, accion, destino).ConfigureAwait(true);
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
    /// <returns>Si se confirmó.</returns>
    private bool ConfirmarCompose(Window ventana, AccionDeCompose accion, DestinoDeCompose destino)
    {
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

        return grupo.Contenedores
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
    private async Task CorrerComposeAsync(
        Window ventana, Window avisos, AccionDeCompose accion, DestinoDeCompose destino)
    {
        var titulo = $"docker compose {ComandosDeCompose.Verbo(accion)} · {destino.Proyecto} · {_servidor}";

        using var cancelar = new CancellationTokenSource();
        var visor = TextViewerWindow.AbrirEnVivo(ventana, $"{titulo} · en curso", cancelar.Cancel);

        var queHace = accion switch
        {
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
                    .EjecutarComposeAsync(accion, destino, visor.Agregar, cancelar.Token)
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
                $"No se ejecutó {ComandosDeCompose.Verbo(accion)}",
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

        if (_contenedores.FirstOrDefault(c => c.ComposeProject == proyecto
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

        var ficha = new ContenedorWindow(_control, elegido.Real, _servidor) { Owner = ventana };

        ficha.ShowDialog();

        if (ficha.Cambio)
        {
            _ = RefrescarAsync();
        }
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
            (accion, sobre) => EjecutarComposeAsync(accion, proyecto, sobre))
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

    /// <summary>Si el elemento está dentro del triángulo de plegar de una fila.</summary>
    /// <param name="elemento">Donde cayó el clic.</param>
    /// <returns>Verdadero si alguno de sus contenedores visuales es el triángulo.</returns>
    private static bool EsDelPliegue(DependencyObject? elemento)
    {
        for (var actual = elemento; actual is not null and not DataGridCell;
             actual = VisualTreeHelper.GetParent(actual))
        {
            if (actual is FrameworkElement { Tag: var marca } && ReferenceEquals(marca, MarcaDelPliegue))
            {
                return true;
            }
        }

        return false;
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

    /// <summary>Inicia, detiene o reinicia un contenedor después de confirmarlo, y refresca la tabla.</summary>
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

        using var _t = Trabajando($"{Verbo}ando «{contenedor.Real}»…");

        var r = await _control.EjecutarAsync(accion, contenedor.Real).ConfigureAwait(true);

        if (!r.Success)
        {
            MostrarError(r.Error);
            return;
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
        var pliegue = new FrameworkElementFactory(typeof(Border));
        pliegue.SetValue(Border.BackgroundProperty, Brushes.Transparent);
        pliegue.SetValue(FrameworkElement.WidthProperty, 18.0);
        pliegue.SetValue(FrameworkElement.TagProperty, MarcaDelPliegue);
        pliegue.SetValue(FrameworkElement.CursorProperty, System.Windows.Input.Cursors.Hand);
        pliegue.AddHandler(UIElement.MouseLeftButtonDownEvent,
            new System.Windows.Input.MouseButtonEventHandler(AlTocarPliegue));

        var triangulo = new FrameworkElementFactory(typeof(IconoVectorial));
        triangulo.SetValue(IconoVectorial.TamanoProperty, 12.0);
        triangulo.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        triangulo.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Left);
        triangulo.SetBinding(IconoVectorial.ClaveProperty, new Binding(nameof(Fila.Pliegue)));
        triangulo.SetResourceReference(IconoVectorial.PincelProperty, "TextoTenue");
        pliegue.AppendChild(triangulo);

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
        var estilo = new Style(typeof(DataGridRow), (Style)FindResource(typeof(DataGridRow)));

        var cabecera = new DataTrigger
        {
            Binding = new Binding(nameof(Fila.EsCabecera)),
            Value = true,
        };

        cabecera.Setters.Add(new Setter(TextBlock.FontWeightProperty, FontWeights.SemiBold));

        estilo.Triggers.Add(cabecera);

        var franja = new MultiDataTrigger();
        franja.Conditions.Add(new Condition(new Binding(nameof(Fila.EsCabecera)), true));
        franja.Conditions.Add(new Condition(
            new Binding(nameof(DataGridRow.IsSelected)) { RelativeSource = RelativeSource.Self }, false));
        franja.Setters.Add(new Setter(BackgroundProperty, new DynamicResourceExtension("Apagado")));

        estilo.Triggers.Add(franja);

        Tabla.RowStyle = estilo;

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
        MostrarResumen($"{Detalle(todos, agrupadosSinCompose.Count)} · consultando compose…");

        var compose = await _inventario
            .GetComposeProjectsAsync(todos, incluirServicios: true).ConfigureAwait(true);

        if (mia != _generacion)
        {
            return;
        }

        var proyectos = compose.Success ? compose.Value! : [];
        _proyectos = proyectos;

        var rutas = proyectos
            .ToDictionary(p => p.Name, p => p.FilePath, StringComparer.Ordinal);

        var agrupados = Agrupar(todos, proyectos);

        Pintar(todos, agrupados, rutas, consumo: null);
        MostrarResumen($"{Detalle(todos, agrupados.Count)} · midiendo consumo…");

        var uso = await _inventario.GetUsageAsync().ConfigureAwait(true);

        if (mia != _generacion)
        {
            return;
        }

        Pintar(todos, agrupados, rutas, uso.Success
            ? uso.Value!
            : new Dictionary<string, ContainerUsage>(StringComparer.Ordinal));

        MostrarResumen(uso.Success
            ? Detalle(todos, agrupados.Count)
            : $"{Detalle(todos, agrupados.Count)} · sin datos de consumo: {uso.Error}");
    }

    /// <summary>Pinta el árbol: cada stack con sus servicios colgando, y los contenedores sin compose al final; respeta lo plegado y lo buscado, y conserva la fila elegida.</summary>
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

    /// <summary>Si el contenedor coincide con lo buscado por servicio, nombre o imagen.</summary>
    /// <param name="c">El contenedor.</param>
    /// <param name="buscado">Lo buscado.</param>
    /// <returns>Verdadero si coincide.</returns>
    public static bool Coincide(ContainerInfo c, string buscado) =>
        Contiene(c.ComposeService, buscado) || Contiene(c.Name, buscado) || Contiene(c.Image, buscado);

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
        var terminados = grupo.Contenedores.Count(c => c.TerminoBien);
        var enMarcha = grupo.Contenedores.Count(c => c.IsRunning);
        var esperados = grupo.Contenedores.Count + grupo.ServiciosSinContenedor.Count - terminados;
        var (icono, color) = EstiloDeGravedad(GravedadDeGrupo(grupo.Contenedores.Where(c => !c.TerminoBien)));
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

        if (grupo.Contenedores.Select(c => c.ComposeWorkingDir).FirstOrDefault(d => d is not null) is { } directorio)
        {
            lineas.Add($"Directorio: {directorio}");
        }

        var archivos = ruta is { Length: > 0 }
            ? ruta
            : grupo.Contenedores.Select(c => c.ComposeConfigFiles).FirstOrDefault(a => a is not null);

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

    /// <summary>El resumen del pie: cuántos contenedores corren y cuántos stacks hay.</summary>
    /// <param name="todos">Los contenedores leídos.</param>
    /// <param name="proyectos">Cuántos stacks hay.</param>
    /// <returns>El texto.</returns>
    private static string Detalle(IReadOnlyList<ContainerInfo> todos, int proyectos)
    {
        var corriendo = todos.Count(c => c.IsRunning);

        return proyectos > 0
            ? $"{corriendo} de {todos.Count} contenedores corriendo · "
              + $"{proyectos} proyecto(s) compose"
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
            AyudaDelNombre = etiqueta == c.Name ? null : $"Contenedor: {c.Name}",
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

/// <summary>Sitios publicados por nginx.</summary>
[SupportedOSPlatform("windows")]
public sealed class NginxPanel : PanelInventario
{
    public sealed record Fila(
        string Nombres,
        string Puertos,
        string Raiz,
        string Archivo,
        string Identidad,
        bool IdentidadConocida);

    private readonly PlatformInventory _inventario;

    public NginxPanel(PlatformInventory inventario)
        : base("nginx")
    {
        _inventario = inventario;

        ColumnaConIdentidad("Puertos", nameof(Fila.Puertos), 0.8);
        Agregar("Raíz", nameof(Fila.Raiz), 1.6);
        Agregar("Nombres de servidor", nameof(Fila.Nombres), 2);
        Agregar("Archivo", nameof(Fila.Archivo), 1.6);

        Tabla.MouseDoubleClick += async (_, _) => await VerConfiguracionAsync().ConfigureAwait(true);
    }

    private void Agregar(string cabecera, string propiedad, double peso) =>
        Tabla.Columns.Add(new DataGridTextColumn
        {
            Header = cabecera,
            Binding = new Binding(propiedad),
            Width = new DataGridLength(peso, DataGridLengthUnitType.Star),
        });

    public override async Task RefrescarAsync()
    {
        using var _t = Trabajando("Consultando nginx…");

        var sitios = await _inventario.GetNginxSitesAsync().ConfigureAwait(true);

        if (!sitios.Success)
        {
            MostrarError(sitios.Error);
            return;
        }

        Tabla.ItemsSource = sitios.Value!
            .Select(s => new Fila(
                string.Join(", ", s.ServerNames),
                string.Join(", ", s.ListenPorts),
                s.DocumentRoot ?? "—",
                s.ConfigFile ?? "—",
                TipoDeSitio(s),
                s.DocumentRoot is not null))
            .ToList();

        MostrarResumen(
            $"{sitios.Value!.Count} sitio(s) · doble clic para ver la configuración efectiva "
            + "· sólo lectura");
    }

    // El parser trae los puertos y la raíz, y nada más: un server block sin raíz puede ser un proxy
    // inverso o una redirección, y el icono no lo afirma.
    /// <summary>Qué tipo de sitio es, con lo que el inventario alcanza a saber.</summary>
    /// <param name="sitio">El server block leído del servidor.</param>
    private static string TipoDeSitio(NginxSite sitio) =>
        sitio.DocumentRoot is null ? IconosPorOmision.Desconocido
        : sitio.ListenPorts.Contains(PuertoSeguro) ? IconosDeLaInterfaz.SitioSeguro
        : IconosDeLaInterfaz.SitioWeb;

    private const int PuertoSeguro = 443;

    private async Task VerConfiguracionAsync()
    {
        if (Tabla.SelectedItem is not Fila elegida || elegida.Archivo.Length == 0)
        {
            MostrarResumen("Elegí un sitio para ver su configuración.");
            return;
        }

        using var _t = Trabajando($"Leyendo {elegida.Archivo}…");

        var config = await _inventario
            .GetNginxConfigAsync(elegida.Archivo).ConfigureAwait(true);

        if (!config.Success)
        {
            MostrarError(config.Error);
            return;
        }

        if (Window.GetWindow(this) is { } ventana)
        {
            TextViewerWindow.Mostrar(ventana, "Configuración efectiva de nginx", config.Value!);
        }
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

        using var _t = Trabajando($"{Verbo}ando «{proceso.Proceso}»…");

        var r = await _control.EjecutarAsync(accion, proceso.Proceso).ConfigureAwait(true);

        if (!r.Success)
        {
            MostrarError(r.Error);
            return;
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
    private static DataGridRow? FilaQueContiene(DependencyObject? origen)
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

                var contenedor = contenedores.GetValueOrDefault(p.Port);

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
public sealed class RegistroDelStack(ControlDeDocker control, DestinoDeCompose destino) : IFuenteDeRegistro
{
    /// <summary>Cuántas líneas por servicio se leen al abrir.</summary>
    private const int LineasAlAbrir = 200;

    /// <inheritdoc />
    public string Titulo => $"Registro del stack {destino.Proyecto}";

    /// <inheritdoc />
    public string? PorQueNoSigue { get; private set; }

    /// <inheritdoc />
    public Task<InventoryResult<string>> LeerAsync(CancellationToken ct = default) =>
        control.LeerRegistroDelStackAsync(destino, LineasAlAbrir, ct);

    /// <inheritdoc />
    public Task<IReadOnlyList<ArchivoSeguido>> ArchivosAsync(CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<ArchivoSeguido>>([]);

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
            .SeguirRegistroDelStackAsync(destino, onLinea, onCerrado, ct)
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
    public sealed record Fila(
        string Nombre,
        string Icono,
        string Estado,
        string IconoDelEstado,
        Brush Color,
        string Tamano,
        string Detalle,
        bool EsCabecera,
        double Sangria);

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
    private readonly WrapPanel _tarjetas = new();
    private readonly TextBlock _fallas = new()
    {
        TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(0, 0, 0, 8),
        Visibility = Visibility.Collapsed,
    };

    /// <summary>Crea el panel con sus columnas y el lugar de las tarjetas de resumen.</summary>
    /// <param name="control">Lee los recursos del servidor.</param>
    public RecursosDeDockerPanel(ControlDeDocker control)
        : base("Recursos de Docker")
    {
        _control = control;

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
                Sangria: 0));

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
                    Sangria: SangriaDeRecurso));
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
