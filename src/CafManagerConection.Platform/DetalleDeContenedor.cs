namespace CafManagerConection.Platform;

/// <summary>La ficha de un contenedor: estado, salud, consumo, puertos, volúmenes, redes, registro y datos de compose.</summary>
public sealed record DetalleDeContenedor
{
    /// <summary>El nombre del contenedor.</summary>
    public string Nombre { get; init; } = string.Empty;

    /// <summary>La imagen con que se creó.</summary>
    public string Imagen { get; init; } = string.Empty;

    /// <summary>El estado según Docker, como <c>running</c> o <c>exited</c>.</summary>
    public string Estado { get; init; } = string.Empty;

    /// <summary>El estado del chequeo de salud; null si no tiene.</summary>
    public string? Salud { get; init; }

    /// <summary>Cuántas veces Docker reinició el contenedor.</summary>
    public int Reinicios { get; init; }

    /// <summary>Cuándo arrancó la última vez; null si no se leyó.</summary>
    public DateTimeOffset? Desde { get; init; }

    /// <summary>La política de reinicio; null si no tiene ninguna.</summary>
    public string? Politica { get; init; }

    /// <summary>El directorio de trabajo dentro del contenedor; null si no se leyó.</summary>
    public string? Directorio { get; init; }

    /// <summary>El comando con que corre, con sus argumentos; null si no se leyó.</summary>
    public string? Comando { get; init; }

    /// <summary>El consumo de CPU, como lo informa <c>docker stats</c>.</summary>
    public string Cpu { get; init; } = string.Empty;

    /// <summary>El uso de memoria, como lo informa <c>docker stats</c>.</summary>
    public string Memoria { get; init; } = string.Empty;

    /// <summary>El porcentaje de memoria, como lo informa <c>docker stats</c>.</summary>
    public string MemoriaPorcentaje { get; init; } = string.Empty;

    /// <summary>El tráfico de red, como lo informa <c>docker stats</c>.</summary>
    public string Red { get; init; } = string.Empty;

    /// <summary>La lectura y escritura de disco, como las informa <c>docker stats</c>.</summary>
    public string Disco { get; init; } = string.Empty;

    /// <summary>La cantidad de procesos, como la informa <c>docker stats</c>.</summary>
    public string Procesos { get; init; } = string.Empty;

    /// <summary>Los puertos del contenedor, cada uno como texto.</summary>
    public IReadOnlyList<string> Puertos { get; init; } = [];

    /// <summary>Los volúmenes montados en el contenedor.</summary>
    public IReadOnlyList<string> Volumenes { get; init; } = [];

    /// <summary>El identificador corto del contenedor; null si no se leyó.</summary>
    public string? Id { get; init; }

    /// <summary>Digest corto: dos contenedores con <c>nginx:latest</c> pueden correr imágenes distintas.</summary>
    public string? Digest { get; init; }

    /// <summary>Cuándo se creó el contenedor; null si no se leyó.</summary>
    public DateTimeOffset? Creado { get; init; }

    /// <summary>Las redes de Docker a las que está conectado.</summary>
    public IReadOnlyList<string> Redes { get; init; } = [];

    /// <summary>El proyecto compose al que pertenece; null si no es de compose.</summary>
    public string? Proyecto { get; init; }

    /// <summary>El servicio compose que lo define; null si no es de compose.</summary>
    public string? Servicio { get; init; }

    /// <summary>Distingue «el registro vino vacío» de «no se pudo leer».</summary>
    public bool RegistroLeido { get; init; }

    /// <summary>El registro del contenedor, tal como se leyó.</summary>
    public string Registro { get; init; } = string.Empty;

    /// <summary>Si el registro no se pudo leer porque Docker negó el permiso: el texto que trae es el rechazo y no un registro.</summary>
    public bool RegistroSinPermiso { get; init; }

    /// <summary>Las reglas de enrutamiento de Traefik del contenedor, como <c>Host(`app.example.com`) &amp;&amp; PathPrefix(`/api`)</c>; vacío si no declara ninguna.</summary>
    public IReadOnlyList<string> ReglasDeTraefik { get; init; } = [];

    /// <summary>El código con que terminó el contenedor la última vez; null si no se leyó.</summary>
    public int? CodigoDeSalida { get; init; }

    /// <summary>Si el contenedor fue terminado por falta de memoria.</summary>
    public bool SinMemoria { get; init; }

    /// <summary>Cuándo terminó el contenedor la última vez; null si nunca corrió o no se leyó.</summary>
    public DateTimeOffset? Finalizado { get; init; }

    /// <summary>El error que Docker registró en el estado del contenedor; null si no hay.</summary>
    public string? ErrorDelEstado { get; init; }

    /// <summary>El límite de memoria en bytes; cero si el contenedor no tiene y null si no se leyó.</summary>
    public long? LimiteDeMemoria { get; init; }

    /// <summary>El límite de CPU en núcleos; cero si el contenedor no tiene y null si no se leyó.</summary>
    public double? LimiteDeCpu { get; init; }

    /// <summary>Cuántos chequeos de salud seguidos fallaron.</summary>
    public int RachaDeFallos { get; init; }

    /// <summary>El código con que terminó el último chequeo de salud; null si todavía no hubo ninguno.</summary>
    public int? CodigoDelChequeo { get; init; }

    /// <summary>Lo que imprimió el último chequeo de salud, acotado; null si no imprimió nada o no hubo ninguno.</summary>
    public string? SalidaDelChequeo { get; init; }

    /// <summary>Si se leyó algo del contenedor: imagen, estado o registro.</summary>
    public bool TieneAlgo => Imagen.Length > 0 || Estado.Length > 0 || Registro.Length > 0;

    /// <summary>Si el contenedor está corriendo.</summary>
    public bool EstaCorriendo => Estado.Trim().Equals("running", StringComparison.OrdinalIgnoreCase);

    /// <summary>Cuánto lleva corriendo desde el último arranque; null si el contenedor no está corriendo.</summary>
    public TimeSpan? Uptime => EstaCorriendo && Desde is { } d && d > DateTimeOffset.UnixEpoch
        ? DateTimeOffset.UtcNow - d
        : null;

    /// <summary>Cómo terminó el contenedor, como «terminó con código 137 (sin memoria) hace 2 h».</summary>
    /// <param name="ahora">El momento contra el que se cuenta el «hace».</param>
    /// <returns>La frase; null si el contenedor corre, nunca corrió o no se leyó cómo terminó.</returns>
    public string? FraseDeSalida(DateTimeOffset ahora)
    {
        var estado = Estado.Trim().ToLowerInvariant();

        if (EstaCorriendo || estado is "created" or "paused" || CodigoDeSalida is not { } codigo)
        {
            return null;
        }

        var causa = SinMemoria ? " (sin memoria)" : string.Empty;

        var cuando = Finalizado switch
        {
            { } fin when ahora - fin < TimeSpan.FromHours(24) => $" {SeguimientoDeArchivo.Hace(fin, ahora)}",
            { } fin => $" el {fin.ToLocalTime():dd/MM/yyyy HH:mm}",
            _ => string.Empty,
        };

        return $"terminó con código {codigo}{causa}{cuando}";
    }

    /// <summary>El último chequeo de salud con su código, su salida y la racha de fallos, como «falló 3 veces seguidas · código 1 · connection refused».</summary>
    /// <returns>La frase; null si todavía no hubo ningún chequeo.</returns>
    public string? FraseDelChequeo()
    {
        if (CodigoDelChequeo is not { } codigo)
        {
            return null;
        }

        var racha = RachaDeFallos switch
        {
            0 => string.Empty,
            1 => "falló la última vez · ",
            _ => $"falló {RachaDeFallos} veces seguidas · ",
        };

        var salida = SalidaDelChequeo is { Length: > 0 } texto ? $" · {texto}" : string.Empty;

        return $"{racha}código {codigo}{salida}";
    }

    /// <summary>Mismo criterio que <see cref="ContainerInfo.Gravedad"/>, pero acá la salud viene en su propio campo.</summary>
    public GravedadDeContenedor Gravedad
    {
        get
        {
            var estado = Estado.Trim().ToLowerInvariant();

            if (estado == "running")
            {
                return Salud is { } salud && salud.Equals("unhealthy", StringComparison.OrdinalIgnoreCase)
                    ? GravedadDeContenedor.Falla
                    : GravedadDeContenedor.Corriendo;
            }

            return estado switch
            {
                "restarting" or "paused" or "created" => GravedadDeContenedor.Advertencia,
                "dead" => GravedadDeContenedor.Falla,
                _ => GravedadDeContenedor.Detenido,
            };
        }
    }

    /// <summary>Interpreta la salida del guion de detalle de un contenedor, partida en tramos por las marcas <c>cmc:…</c>.</summary>
    /// <param name="nombre">El nombre con que se pidió el contenedor, que se usa si la salida no lo trae.</param>
    /// <param name="salida">La salida del guion.</param>
    /// <returns>El detalle; lo que falta en la salida queda en su valor vacío.</returns>
    public static DetalleDeContenedor Interpretar(string nombre, string salida)
    {
        var tramos = Cortar(salida ?? string.Empty);

        var detalle = new DetalleDeContenedor { Nombre = nombre };

        detalle = ConResumen(detalle, Primera(tramos, ControlDeDocker.Marca.Resumen));
        detalle = ConConsumo(detalle, Primera(tramos, ControlDeDocker.Marca.Consumo));
        detalle = ConSalud(detalle, Primera(tramos, ControlDeDocker.Marca.Salud));
        detalle = ConChequeo(detalle, Lineas(tramos, ControlDeDocker.Marca.Chequeo).LastOrDefault() ?? string.Empty);
        detalle = ConTerminacion(detalle, Primera(tramos, ControlDeDocker.Marca.Terminacion));
        detalle = ConLimites(detalle, Primera(tramos, ControlDeDocker.Marca.Limites));
        detalle = ConCompose(detalle, Primera(tramos, ControlDeDocker.Marca.Compose));

        var registro = Tramo(tramos, ControlDeDocker.Marca.Registro).Trim();

        return detalle with
        {
            Puertos = Lineas(tramos, ControlDeDocker.Marca.Puertos),
            Volumenes = Lineas(tramos, ControlDeDocker.Marca.Volumenes),
            Redes = Lineas(tramos, ControlDeDocker.Marca.Redes),
            Registro = registro,
            RegistroSinPermiso = ComandosDeRegistro.EsSoloElRechazo(registro),
            ReglasDeTraefik = DockerPsParser.ParseReglasDeTraefikDeJson(
                Primera(tramos, ControlDeDocker.Marca.Etiquetas)),

            // La marca del registro en la salida dice que el comando corrió: sin ella, no llegó a ejecutarse.
            RegistroLeido = tramos.ContainsKey(ControlDeDocker.Marca.Registro),
        };
    }

    private static Dictionary<string, string> Cortar(string salida)
    {
        var tramos = new Dictionary<string, string>(StringComparer.Ordinal);
        var actual = string.Empty;
        var texto = new System.Text.StringBuilder();

        foreach (var linea in salida.ReplaceLineEndings("\n").Split('\n'))
        {
            var limpia = linea.Trim();

            if (limpia.StartsWith("cmc:", StringComparison.Ordinal))
            {
                if (actual.Length > 0)
                {
                    tramos[actual] = texto.ToString();
                }

                actual = limpia;
                texto.Clear();
                continue;
            }

            if (actual.Length > 0)
            {
                texto.Append(linea).Append('\n');
            }
        }

        if (actual.Length > 0)
        {
            tramos[actual] = texto.ToString();
        }

        return tramos;
    }

    private static string Tramo(Dictionary<string, string> tramos, string marca) =>
        tramos.TryGetValue(marca, out var texto) ? texto : string.Empty;

    private static string Primera(Dictionary<string, string> tramos, string marca) =>
        Tramo(tramos, marca)
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .FirstOrDefault(l => l.Trim().Length > 0)
            ?.Trim()
        ?? string.Empty;

    private static IReadOnlyList<string> Lineas(
        Dictionary<string, string> tramos, string marca) =>
        [
            .. Tramo(tramos, marca)
                .Split('\n', StringSplitOptions.RemoveEmptyEntries)
                .Select(l => l.Trim())
                .Where(l => l.Length > 0),
        ];

    /// <summary>Los valores de un arreglo JSON de una línea como texto, sin entrecomillar; un valor ausente, null o con la cadena <c>&lt;no value&gt;</c> queda en null y una lista se junta con espacios.</summary>
    /// <param name="linea">La línea con el arreglo.</param>
    /// <returns>Un texto por valor; ninguno si la línea no es un arreglo JSON.</returns>
    private static string?[] ValoresDe(string linea)
    {
        try
        {
            using var documento = System.Text.Json.JsonDocument.Parse(linea);

            return documento.RootElement.ValueKind == System.Text.Json.JsonValueKind.Array
                ? [.. documento.RootElement.EnumerateArray().Select(TextoDe)]
                : [];
        }
        catch (System.Text.Json.JsonException)
        {
            return [];
        }
    }

    /// <summary>El texto de un valor JSON.</summary>
    /// <param name="valor">El valor.</param>
    /// <returns>El texto sin vacíos; null si es null, está vacío o es la cadena <c>&lt;no value&gt;</c>.</returns>
    private static string? TextoDe(System.Text.Json.JsonElement valor)
    {
        var texto = valor.ValueKind switch
        {
            System.Text.Json.JsonValueKind.String => valor.GetString(),
            System.Text.Json.JsonValueKind.Number
                or System.Text.Json.JsonValueKind.True
                or System.Text.Json.JsonValueKind.False => valor.GetRawText(),
            System.Text.Json.JsonValueKind.Array => string.Join(
                ' ',
                valor.EnumerateArray()
                    .Where(e => e.ValueKind == System.Text.Json.JsonValueKind.String)
                    .Select(e => e.GetString())),
            _ => null,
        };

        return texto?.Trim() is { Length: > 0 } limpio && limpio != "<no value>"
            ? limpio
            : null;
    }

    /// <summary>El valor que ocupa un lugar de la lista.</summary>
    /// <param name="valores">Los valores.</param>
    /// <param name="indice">El lugar.</param>
    /// <returns>El texto; null si el lugar no existe o el valor está vacío.</returns>
    private static string? En(string?[] valores, int indice) =>
        indice < valores.Length ? valores[indice] : null;

    /// <summary>La fecha de un texto de Docker.</summary>
    /// <param name="texto">La fecha en ISO 8601.</param>
    /// <returns>La fecha en UTC; null si no es una fecha o es la fecha cero que Docker pone a lo que nunca pasó.</returns>
    private static DateTimeOffset? Fecha(string? texto) =>
        DateTimeOffset.TryParse(
            texto,
            System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.AdjustToUniversal
            | System.Globalization.DateTimeStyles.AssumeUniversal,
            out var fecha) && fecha > DateTimeOffset.UnixEpoch
            ? fecha
            : null;

    /// <summary>Lee el resumen, que llega como un arreglo JSON de una línea con un valor por campo para que un comando con <c>|</c> o con saltos de línea no corra los demás.</summary>
    /// <param name="d">El detalle al que se suma.</param>
    /// <param name="linea">La línea con el arreglo que arma <see cref="ControlDeDocker.FormatoDelResumen"/>.</param>
    /// <returns>El detalle con el resumen.</returns>
    private static DetalleDeContenedor ConResumen(DetalleDeContenedor d, string linea)
    {
        var v = ValoresDe(linea);

        return d with
        {
            Nombre = En(v, 0)?.Trim().TrimStart('/') ?? d.Nombre,
            Imagen = En(v, 1) ?? string.Empty,
            Estado = En(v, 2) ?? string.Empty,
            Reinicios = int.TryParse(En(v, 3), out var r) ? r : 0,
            Desde = Fecha(En(v, 4)),
            Politica = En(v, 5) is { } pol && pol != "no" ? pol : null,
            Directorio = En(v, 6),
            Comando = $"{En(v, 7)} {En(v, 8)}".Trim() is { Length: > 0 } comando ? comando : null,
            Id = Corto(En(v, 9), 12),
            Digest = Corto(En(v, 10)?.Replace("sha256:", string.Empty, StringComparison.Ordinal), 12),
            Creado = Fecha(En(v, 11)),
        };
    }

    /// <summary>Lee cómo terminó el contenedor: código, falta de memoria, hora y error.</summary>
    /// <param name="d">El detalle al que se suma.</param>
    /// <param name="linea">La línea con el arreglo de <see cref="ControlDeDocker.FormatoDeLaTerminacion"/>.</param>
    /// <returns>El detalle con la terminación.</returns>
    private static DetalleDeContenedor ConTerminacion(DetalleDeContenedor d, string linea)
    {
        var v = ValoresDe(linea);

        return d with
        {
            CodigoDeSalida = int.TryParse(En(v, 0), out var codigo) ? codigo : null,
            SinMemoria = En(v, 1) == "true",
            Finalizado = Fecha(En(v, 2)),
            ErrorDelEstado = En(v, 3)?.Trim(),
        };
    }

    /// <summary>Lee los límites de memoria y de CPU del contenedor.</summary>
    /// <param name="d">El detalle al que se suma.</param>
    /// <param name="linea">La línea con el arreglo de <see cref="ControlDeDocker.FormatoDeLosLimites"/>.</param>
    /// <returns>El detalle con los límites; un límite en cero es «sin límite» y uno que no se leyó queda en null.</returns>
    private static DetalleDeContenedor ConLimites(DetalleDeContenedor d, string linea)
    {
        var v = ValoresDe(linea);

        return d with
        {
            LimiteDeMemoria = long.TryParse(En(v, 0), out var memoria) ? memoria : null,
            LimiteDeCpu = long.TryParse(En(v, 1), out var nano) ? nano / 1_000_000_000.0 : null,
        };
    }

    /// <summary>Lee el último chequeo de salud: racha de fallos, código y salida.</summary>
    /// <param name="d">El detalle al que se suma.</param>
    /// <param name="linea">La línea con el arreglo de <see cref="ControlDeDocker.FormatoDelChequeo"/>.</param>
    /// <returns>El detalle con el chequeo; sin cambios si no hubo ninguno.</returns>
    private static DetalleDeContenedor ConChequeo(DetalleDeContenedor d, string linea)
    {
        var v = ValoresDe(linea);

        if (!int.TryParse(En(v, 1), out var codigo))
        {
            return d;
        }

        return d with
        {
            RachaDeFallos = int.TryParse(En(v, 0), out var racha) ? racha : 0,
            CodigoDelChequeo = codigo,
            SalidaDelChequeo = En(v, 2)?.Trim() is { Length: > 0 } salida
                ? salida[..Math.Min(salida.Length, LargoMaximoDeLaSalidaDelChequeo)]
                : null,
        };
    }

    /// <summary>Cuántos caracteres de la salida del último chequeo de salud se conservan.</summary>
    private const int LargoMaximoDeLaSalidaDelChequeo = 300;

    /// <summary>La salud llega en su propio tramo: sin healthcheck no existe el campo y la plantilla de Go abortaría entera.</summary>
    private static DetalleDeContenedor ConSalud(DetalleDeContenedor d, string linea)
    {
        var texto = linea.Trim();

        return texto is { Length: > 0 } && texto != "<no value>"
            ? d with { Salud = texto }
            : d;
    }

    private static DetalleDeContenedor ConCompose(DetalleDeContenedor d, string linea)
    {
        var p = linea.Split('|');

        string? Campo(int i) =>
            i < p.Length && p[i].Trim() is { Length: > 0 } v && v != "<no value>" ? v : null;

        return d with { Proyecto = Campo(0), Servicio = Campo(1) };
    }

    private static string? Corto(string? valor, int largo) => valor is null
        ? null
        : valor.Length <= largo ? valor : valor[..largo];

    private static DetalleDeContenedor ConConsumo(DetalleDeContenedor d, string linea)
    {
        var p = linea.Split('|');

        string Campo(int i) => i < p.Length ? p[i].Trim() : string.Empty;

        return d with
        {
            Cpu = Campo(0),
            Memoria = Campo(1),
            MemoriaPorcentaje = Campo(2),
            Red = Campo(3),
            Disco = Campo(4),
            Procesos = Campo(5),
        };
    }
}
