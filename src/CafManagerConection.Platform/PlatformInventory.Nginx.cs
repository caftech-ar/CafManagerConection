using CafManagerConection.UseCases.Abstractions;

namespace CafManagerConection.Platform;

// Sólo lectura: ningún método de este archivo escribe en el servidor.
public sealed partial class PlatformInventory
{
    internal const string RutasDeSistema = "/usr/local/bin:/usr/local/sbin:/usr/sbin:/sbin:/snap/bin";

    private const string CabeceraDeArchivo = "# configuration file ";

    private string _nginx = "nginx";

    private string? _nginxConf;

    /// <summary>Lo que informó la última detección, con el nginx de un contenedor contado como disponible si el host no tiene el binario.</summary>
    public ServerCapabilities CapacidadesDetectadas { get; private set; } = ServerCapabilities.None;

    /// <summary>Los nginx que la última detección encontró: el del host y los que corren dentro de contenedores.</summary>
    public IReadOnlyList<OrigenDeNginx> OrigenesDeNginx { get; private set; } = [];

    /// <summary>Lee de una marca de la detección la ruta absoluta que trae.</summary>
    /// <param name="marcas">Las marcas que imprimió el guion de detección.</param>
    /// <param name="prefijo">El comienzo de la marca, como <c>cmc:nginxbin=</c>.</param>
    /// <returns>La ruta; null si falta la marca o lo que trae no es una ruta absoluta.</returns>
    private static string? RutaDeMarca(IEnumerable<string> marcas, string prefijo) =>
        marcas
            .Where(m => m.StartsWith(prefijo, StringComparison.Ordinal))
            .Select(m => m[prefijo.Length..])
            .FirstOrDefault(r => r.StartsWith('/'));

    /// <summary>Anota qué nginx se pueden leer y completa lo detectado con los que corren en contenedores.</summary>
    /// <param name="detectadas">Las capacidades que salieron del guion de detección.</param>
    /// <param name="ct">Cancela la consulta de contenedores.</param>
    /// <returns>Las mismas capacidades; si el host no tiene nginx pero un contenedor corre una imagen de nginx, nginx figura disponible.</returns>
    private async Task<ServerCapabilities> RegistrarOrigenesDeNginxAsync(
        ServerCapabilities detectadas, CancellationToken ct)
    {
        var origenes = new List<OrigenDeNginx>();

        if (detectadas.HasNginx)
        {
            origenes.Add(OrigenDeNginx.DelHost(detectadas.Nginx));
        }

        if (detectadas.Docker == ServiceState.Available
            && await GetContainersAsync(ct).ConfigureAwait(false) is { Success: true } contenedores)
        {
            origenes.AddRange(ContenedoresDeNginx.Origenes(contenedores.Value!));
        }

        var resultado = detectadas.HasNginx || origenes.Count == 0
            ? detectadas
            : detectadas with { Nginx = ServiceState.Available };

        OrigenesDeNginx = origenes;
        CapacidadesDetectadas = resultado;

        return resultado;
    }

    /// <summary>El binario con que se consulta el nginx del host: el que resolvió la detección o <c>nginx</c> a secas.</summary>
    private string BinarioDeNginx => _nginx == "nginx" ? "nginx" : EntreComillas(_nginx);

    /// <summary>El nginx del host tal como se invoca desde un comando: el binario resuelto y, si se conoce, el archivo de configuración del proceso vivo.</summary>
    public string NginxResuelto =>
        _nginxConf is { } archivo ? $"{BinarioDeNginx} -c {EntreComillas(archivo)}" : BinarioDeNginx;

    /// <summary>El comando que vuelca la configuración efectiva de un nginx.</summary>
    /// <param name="origen">El nginx a consultar; el nombre de un contenedor tiene que ser válido.</param>
    /// <returns>Para el host, <c>nginx -T</c> con el PATH ampliado y el archivo de configuración del proceso vivo si se conoce; para un contenedor, <c>docker exec</c>.</returns>
    private string ComandoDeVolcado(OrigenDeNginx origen)
    {
        if (origen.Contenedor is { } contenedor)
        {
            return $"docker exec {contenedor} nginx -T 2>&1";
        }

        var configuracion = _nginxConf is { } archivo ? $" -c {EntreComillas(archivo)}" : string.Empty;

        return $"PATH=\"$PATH:{RutasDeSistema}\" {BinarioDeNginx}{configuracion} -T 2>&1";
    }

    /// <summary>El guion que arma la misma salida que <c>nginx -T</c> leyendo los archivos, a partir del archivo de configuración de nginx y siguiendo cada <c>include</c>.</summary>
    /// <returns>El guion con sus saltos de línea normalizados.</returns>
    private string GuionDeLecturaDeNginx() => $$"""
        PATH="$PATH:{{RutasDeSistema}}"
        nl='
        '
        principal={{EntreComillas(_nginxConf ?? string.Empty)}}

        if [ -z "$principal" ]; then
            principal=$({{BinarioDeNginx}} -V 2>&1 | grep -o -e '--conf-path=[^ ]*' | head -1 | cut -d= -f2)
        fi

        [ -n "$principal" ] || principal=/etc/nginx/nginx.conf

        incluidos() {
            sed -e 's/^[[:space:]]*#.*$//' -e 's/[[:space:]]#.*$//' "$1" |
                grep -oE '(^|[;{}[:space:]])include[[:space:]]+[^;]+;' |
                sed -e 's/^[^i]*include[[:space:]]*//' -e 's/[[:space:]]*;$//' -e "s/^[\"']//" -e "s/[\"']\$//"
        }

        vistos="$nl"
        cola="0 $principal"

        while [ -n "$cola" ]; do
            actual=${cola%%"$nl"*}

            case "$cola" in
                *"$nl"*) cola=${cola#*"$nl"} ;;
                *) cola="" ;;
            esac

            nivel=${actual%% *}
            patron=${actual#* }

            case "$patron" in
                /*) ;;
                *) patron="${principal%/*}/$patron" ;;
            esac

            for archivo in $patron; do
                [ -f "$archivo" ] && [ -r "$archivo" ] || continue

                case "$vistos" in
                    *"$nl$archivo$nl"*) continue ;;
                esac

                vistos="$vistos$archivo$nl"
                echo "{{CabeceraDeArchivo}}$archivo:"
                cat "$archivo"
                echo

                [ "$nivel" -lt {{VolcadoDeNginx.ProfundidadDeInclude}} ] || continue

                while IFS= read -r incluido; do
                    [ -n "$incluido" ] && cola="$cola${cola:+$nl}$((nivel + 1)) $incluido"
                done <<FIN
        $(incluidos "$archivo")
        FIN
            done
        done
        """.ReplaceLineEndings("\n");

    /// <summary>Los sitios y las tablas de http que declara la configuración de un nginx, con lo que nginx dijo al probarla.</summary>
    /// <param name="origen">El nginx a leer; null es el del host.</param>
    /// <param name="ct">Cancela la lectura.</param>
    /// <returns>La lectura, con la fuente de los datos. Si <c>nginx -T</c> no rinde sitios y el origen es el host, se leen los archivos siguiendo los <c>include</c> y la lectura queda marcada como aproximada; si nada se pudo leer, el error con la salida recortada.</returns>
    public async Task<InventoryResult<LecturaDeNginx>> GetNginxLecturaAsync(
        OrigenDeNginx? origen = null, CancellationToken ct = default)
    {
        origen ??= OrigenDeNginx.DelHost(CapacidadesDetectadas.Nginx);

        if (origen.Contenedor is not null && !ControlDeDocker.EsNombreValido(origen.Contenedor))
        {
            return InventoryResult<LecturaDeNginx>.Fail(
                $"«{origen.Contenedor}» no parece un nombre de contenedor y no se envió nada.");
        }

        var (ok, salida, error) = await Medir(RemoteWork.Nginx, () => _runner.RunWithSudoAsync(
            ComandoDeVolcado(origen), _timeout, ct)).ConfigureAwait(false);

        var diagnosticos = DiagnosticosDeNginx.Extraer($"{salida}\n{error}");

        var configuracion = ok || salida.Contains("server", StringComparison.Ordinal)
            ? NginxConfigParser.Leer(salida)
            : ConfiguracionDeNginx.Vacia;

        var volcadoCompleto = ok && salida.Contains(CabeceraDeArchivo, StringComparison.Ordinal);

        if (configuracion.Sitios.Count > 0 || volcadoCompleto)
        {
            return InventoryResult<LecturaDeNginx>.Ok(
                new LecturaDeNginx(configuracion, diagnosticos, FuenteDeLecturaDeNginx.NginxT, 0, origen));
        }

        if (!origen.EsHost)
        {
            return InventoryResult<LecturaDeNginx>.Fail(MensajeDeLecturaFallida(origen, salida, error));
        }

        var (leyo, texto, errorLectura) = await Medir(RemoteWork.Nginx, () => _runner.RunAsync(
            GuionDeLecturaDeNginx(), _timeout, ct)).ConfigureAwait(false);

        if (leyo && NginxConfigParser.Leer(texto) is { Sitios.Count: > 0 } aproximada)
        {
            return InventoryResult<LecturaDeNginx>.Ok(new LecturaDeNginx(
                aproximada, diagnosticos, FuenteDeLecturaDeNginx.Archivos, ContarArchivos(texto), origen));
        }

        return InventoryResult<LecturaDeNginx>.Fail(
            MensajeDeLecturaFallida(origen, salida, error, errorLectura));
    }

    /// <summary>Los sitios del nginx del host.</summary>
    /// <param name="ct">Cancela la lectura.</param>
    /// <returns>Los sitios de <see cref="GetNginxLecturaAsync"/>, o su error.</returns>
    public async Task<InventoryResult<IReadOnlyList<NginxSite>>> GetNginxSitesAsync(
        CancellationToken ct = default)
    {
        var lectura = await GetNginxLecturaAsync(null, ct).ConfigureAwait(false);

        return lectura.Success
            ? InventoryResult<IReadOnlyList<NginxSite>>.Ok(lectura.Value!.Sitios)
            : InventoryResult<IReadOnlyList<NginxSite>>.Fail(lectura.Error ?? string.Empty);
    }

    /// <summary>Cuántos archivos trae una salida con una cabecera <c># configuration file</c> por archivo.</summary>
    /// <param name="salida">La salida del guion de lectura.</param>
    /// <returns>La cantidad de cabeceras.</returns>
    private static int ContarArchivos(string salida) =>
        salida
            .ReplaceLineEndings("\n")
            .Split('\n')
            .Count(l => l.StartsWith(CabeceraDeArchivo, StringComparison.Ordinal));

    /// <summary>El mensaje cuando no se pudo leer la configuración de un nginx.</summary>
    /// <param name="origen">El nginx consultado.</param>
    /// <param name="salidas">La salida de <c>nginx -T</c>, su error y el error de la lectura de archivos, en ese orden.</param>
    /// <returns>El texto de permisos si alguna salida dice <c>permission denied</c>; si no, la primera salida con contenido, recortada.</returns>
    private static string MensajeDeLecturaFallida(OrigenDeNginx origen, params string[] salidas)
    {
        var donde = origen.EsHost ? string.Empty : $" en el contenedor {origen.Contenedor}";
        var prefijo = $"No se pudo leer la configuración de nginx{donde}:";

        if (salidas.Any(s => s?.Contains("permission denied", StringComparison.OrdinalIgnoreCase) == true))
        {
            return $"{prefijo} hacen falta permisos, la salida dice «permission denied».";
        }

        var crudo = PrimeroNoVacio(salidas);

        return string.IsNullOrWhiteSpace(crudo)
            ? $"{prefijo} `nginx -T` no devolvió ningún server y no se pudo leer ningún archivo de configuración."
            : $"{prefijo} {Recortar(crudo)}";
    }

    /// <summary>Lee el vencimiento y los nombres de los certificados que declaran los sitios del nginx del host.</summary>
    /// <param name="rutas">Las rutas de los certificados; las dinámicas y las relativas no se consultan.</param>
    /// <param name="ct">Cancela la lectura.</param>
    /// <returns>Un certificado por ruta consultada; vacío si no había nada que consultar; el error con la salida recortada si el comando no rindió nada.</returns>
    public async Task<InventoryResult<IReadOnlyDictionary<string, CertificadoLeido>>> GetCertificadosAsync(
        IEnumerable<string> rutas, CancellationToken ct = default)
    {
        var comando = CertificadosDeNginx.ComandoDeLectura(rutas);

        if (comando is null)
        {
            return InventoryResult<IReadOnlyDictionary<string, CertificadoLeido>>.Ok(
                new Dictionary<string, CertificadoLeido>());
        }

        var (ok, salida, error) = await Medir(RemoteWork.Nginx, () => _runner.RunWithSudoAsync(
            comando, _timeout, ct)).ConfigureAwait(false);

        var leidos = CertificadosDeNginx.LeerSalida(salida);

        if (leidos.Count == 0 && !ok)
        {
            return InventoryResult<IReadOnlyDictionary<string, CertificadoLeido>>.Fail(
                $"No se pudieron leer los certificados: {Recortar(PrimeroNoVacio(error, salida))}");
        }

        return InventoryResult<IReadOnlyDictionary<string, CertificadoLeido>>.Ok(leidos);
    }

    /// <summary>Lee un archivo de configuración de un nginx.</summary>
    /// <param name="archivo">La ruta del archivo en el servidor o dentro del contenedor.</param>
    /// <param name="origen">El nginx dueño del archivo; null es el del host.</param>
    /// <param name="ct">Cancela la lectura.</param>
    /// <returns>El texto del archivo, o el error de <c>cat</c>.</returns>
    public async Task<InventoryResult<string>> GetNginxConfigAsync(
        string archivo, OrigenDeNginx? origen = null, CancellationToken ct = default)
    {
        if (origen?.Contenedor is { } contenedor && !ControlDeDocker.EsNombreValido(contenedor))
        {
            return InventoryResult<string>.Fail(
                $"«{contenedor}» no parece un nombre de contenedor y no se envió nada.");
        }

        var comando = origen?.Contenedor is { } nombre
            ? $"docker exec {nombre} cat {EntreComillas(archivo)}"
            : $"cat {EntreComillas(archivo)}";

        var (ok, salida, error) = await Medir(RemoteWork.Nginx, () => _runner.RunWithSudoAsync(
            comando, _timeout, ct)).ConfigureAwait(false);

        return ok
            ? InventoryResult<string>.Ok(salida)
            : InventoryResult<string>.Fail($"No se pudo leer {archivo}: {error.Trim()}");
    }
}
