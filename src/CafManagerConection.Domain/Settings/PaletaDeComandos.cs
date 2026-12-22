namespace CafManagerConection.Domain.Settings;

public sealed record ComandoGuardado(Guid Id, string Nombre, string Comando, Guid? Conexion = null)
{
    public bool EsGlobal => Conexion is null;

    public bool EsValido =>
        !string.IsNullOrWhiteSpace(Nombre) && !string.IsNullOrWhiteSpace(Comando);

    public bool AplicaA(Guid conexion) => Conexion is null || Conexion == conexion;

    public ComandoGuardado Normalizado() => this with
    {
        Nombre = (Nombre ?? string.Empty).Trim(),
        Comando = (Comando ?? string.Empty).Trim(),
    };
}

/// <summary>Lo que hace Enter en la paleta de comandos según haya o no un comando elegido.</summary>
public enum AccionDeEnter
{
    /// <summary>No hay resultados: Enter no tiene nada que elegir ni que enviar.</summary>
    Nada,

    /// <summary>No hay comando elegido: Enter sólo elige el primer resultado y lo muestra.</summary>
    ElegirPrimero,

    /// <summary>Hay un comando elegido y a la vista: Enter lo envía.</summary>
    Ejecutar,
}

public sealed class PaletaDeComandos
{
    private readonly List<ComandoGuardado> _comandos;

    public PaletaDeComandos(IEnumerable<ComandoGuardado>? comandos = null) =>
        _comandos = [.. (comandos ?? []).Where(c => c.EsValido)];

    public IReadOnlyList<ComandoGuardado> Todos => _comandos;

    public int Cantidad => _comandos.Count;

    /// <summary>Los aplicables a la conexión, filtrados por texto; los propios antes que los globales.</summary>
    public IReadOnlyList<ComandoGuardado> Visibles(Guid? conexion, string? filtro = null)
    {
        var aguja = (filtro ?? string.Empty).Trim();

        var aplicables = conexion is { } id
            ? _comandos.Where(c => c.AplicaA(id))
            : _comandos.Where(c => c.EsGlobal);

        if (aguja.Length > 0)
        {
            aplicables = aplicables.Where(c => Coincide(c, aguja));
        }

        return
        [
            .. aplicables
                .OrderBy(c => c.EsGlobal)
                .ThenBy(c => c.Nombre, StringComparer.CurrentCultureIgnoreCase),
        ];
    }

    private static bool Coincide(ComandoGuardado c, string aguja) =>
        c.Nombre.Contains(aguja, StringComparison.CurrentCultureIgnoreCase)
        || c.Comando.Contains(aguja, StringComparison.CurrentCultureIgnoreCase);

    /// <summary>Agrega uno y lo devuelve con su identidad; <c>null</c> si no es válido.</summary>
    public ComandoGuardado? Agregar(string nombre, string comando, Guid? conexion = null)
    {
        var nuevo = new ComandoGuardado(Guid.NewGuid(), nombre, comando, conexion).Normalizado();

        if (!nuevo.EsValido)
        {
            return null;
        }

        _comandos.Add(nuevo);
        return nuevo;
    }

    /// <summary>Reemplaza uno existente. <c>false</c> si no está o si quedaría inválido.</summary>
    public bool Actualizar(ComandoGuardado comando)
    {
        ArgumentNullException.ThrowIfNull(comando);

        var normalizado = comando.Normalizado();
        var indice = _comandos.FindIndex(c => c.Id == normalizado.Id);

        if (indice < 0 || !normalizado.EsValido)
        {
            return false;
        }

        _comandos[indice] = normalizado;
        return true;
    }

    public bool Quitar(Guid id) => _comandos.RemoveAll(c => c.Id == id) > 0;

    /// <summary>Decide qué hace Enter: enviar lo elegido, elegir el primer resultado o nada si no hay resultados.</summary>
    /// <param name="indiceElegido">Posición de la fila elegida en la lista visible, o -1 si no hay ninguna.</param>
    /// <param name="cantidadVisibles">Cuántas filas tiene la lista visible.</param>
    /// <returns>La acción que corresponde a la pulsación.</returns>
    public static AccionDeEnter AccionParaEnter(int indiceElegido, int cantidadVisibles)
    {
        if (cantidadVisibles <= 0)
        {
            return AccionDeEnter.Nada;
        }

        return indiceElegido >= 0 && indiceElegido < cantidadVisibles
            ? AccionDeEnter.Ejecutar
            : AccionDeEnter.ElegirPrimero;
    }

    /// <summary>Calcula la fila a la que lleva una flecha, sin dar la vuelta: se queda en la primera o en la última.</summary>
    /// <param name="indiceElegido">Posición de la fila elegida en la lista visible, o -1 si no hay ninguna.</param>
    /// <param name="cantidadVisibles">Cuántas filas tiene la lista visible.</param>
    /// <param name="paso">Cuántas filas se mueve: 1 hacia abajo, -1 hacia arriba.</param>
    /// <returns>La posición nueva, o -1 si la lista está vacía.</returns>
    public static int IndiceTrasMover(int indiceElegido, int cantidadVisibles, int paso)
    {
        if (cantidadVisibles <= 0)
        {
            return -1;
        }

        if (indiceElegido < 0 || indiceElegido >= cantidadVisibles)
        {
            return paso < 0 ? cantidadVisibles - 1 : 0;
        }

        return Math.Clamp(indiceElegido + paso, 0, cantidadVisibles - 1);
    }

    /// <summary>Dice si lo escrito en el editor difiere de lo guardado, o si es un comando nuevo con contenido.</summary>
    /// <param name="elegido">El comando guardado que se edita, o <c>null</c> si se escribe uno nuevo.</param>
    /// <param name="nombre">Nombre escrito en el editor.</param>
    /// <param name="comando">Comando escrito en el editor.</param>
    /// <param name="soloEstaConexion">Si la opción de valer sólo para este servidor está marcada.</param>
    /// <returns><c>true</c> si cerrar o cambiar de fila perdería algo.</returns>
    public static bool HayCambiosSinGuardar(
        ComandoGuardado? elegido, string? nombre, string? comando, bool soloEstaConexion)
    {
        var nombreEscrito = Recortado(nombre);
        var comandoEscrito = Recortado(comando);

        if (elegido is null)
        {
            return nombreEscrito.Length > 0 || comandoEscrito.Length > 0;
        }

        return !string.Equals(nombreEscrito, Recortado(elegido.Nombre), StringComparison.Ordinal)
               || !string.Equals(comandoEscrito, Recortado(elegido.Comando), StringComparison.Ordinal)
               || soloEstaConexion == elegido.EsGlobal;
    }

    /// <summary>Deja el texto sin espacios en los bordes y con saltos de línea uniformes, para compararlo.</summary>
    /// <param name="texto">Texto a comparar; <c>null</c> equivale a vacío.</param>
    private static string Recortado(string? texto) =>
        (texto ?? string.Empty).Replace("\r\n", "\n").Trim();
}
