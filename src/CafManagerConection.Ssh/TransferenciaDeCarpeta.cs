namespace CafManagerConection.Ssh;

/// <summary>Recorre los archivos de una carpeta que se sube o se baja, resolviendo los conflictos de nombres y contando lo hecho, lo fallado y lo omitido.</summary>
internal static class TransferenciaDeCarpeta
{
    /// <summary>Lleva la cuenta de una transferencia de carpeta y avisa el progreso a medida que se resuelve cada archivo.</summary>
    /// <param name="total">Cuántos archivos tiene la transferencia.</param>
    /// <param name="progreso">Recibe cuántos archivos se resolvieron de <paramref name="total"/>.</param>
    internal sealed class Avance(int total, IProgress<TransferProgress>? progreso)
    {
        private readonly List<string> _fallos = [];
        private int _hechos;
        private int _omitidos;

        /// <summary>Anota un archivo transferido.</summary>
        public void Hecho()
        {
            _hechos++;
            Informar();
        }

        /// <summary>Anota un archivo que falló.</summary>
        /// <param name="detalle">La línea «archivo: motivo».</param>
        public void Fallo(string detalle)
        {
            _fallos.Add(detalle);
            Informar();
        }

        /// <summary>Anota un archivo que se dejó sin transferir porque ya existía y se eligió omitirlo.</summary>
        public void Omitido()
        {
            _omitidos++;
            Informar();
        }

        /// <summary>Arma el resultado con lo contado hasta ahora.</summary>
        /// <param name="error">El motivo si la transferencia no se completó; <c>null</c> si se recorrió entera.</param>
        /// <returns>El resultado, con la lista de fallos sólo si hubo alguno.</returns>
        public DirectoryTransferOutcome Resultado(string? error = null) =>
            new(_hechos, _fallos.Count, error, 0, _fallos.Count == 0 ? null : _fallos.ToArray());

        private void Informar() =>
            progreso?.Report(new TransferProgress(_hechos + _fallos.Count + _omitidos, total));
    }

    /// <summary>Baja los archivos de un plan, preguntando por los que ya existen en el disco.</summary>
    /// <param name="plan">Las carpetas y archivos ya resueltos dentro de la carpeta local elegida.</param>
    /// <param name="raiz">La carpeta local de la bajada, contra la que se muestran las rutas relativas.</param>
    /// <param name="descargar">Baja un archivo: recibe la ruta remota y la local, y devuelve el resultado sin lanzar.</param>
    /// <param name="resolveConflict">Decide por cada archivo existente; si contesta <c>null</c> se cancela la bajada, y si es <c>null</c> se reemplaza sin preguntar.</param>
    /// <param name="progress">Recibe el avance por archivo.</param>
    /// <param name="ct">Cancela la bajada.</param>
    /// <returns>Lo contado; si se cancela a mitad, lo ya contado y el motivo «Cancelado.».</returns>
    public static async Task<DirectoryTransferOutcome> BajarAsync(
        PlanDeBajada plan,
        string raiz,
        Func<string, string, Task<TransferOutcome>> descargar,
        Func<string, Task<ConflictResolution?>>? resolveConflict,
        IProgress<TransferProgress>? progress,
        CancellationToken ct)
    {
        var avance = new Avance(plan.Archivos.Count, progress);

        try
        {
            foreach (var (remoto, destino) in plan.Archivos)
            {
                ct.ThrowIfCancellationRequested();

                var relativa = Path.GetRelativePath(raiz, destino);

                var resolucion = File.Exists(destino)
                    ? await ElegirAsync(resolveConflict, relativa).ConfigureAwait(false)
                    : ConflictResolution.Overwrite;

                if (resolucion == ConflictResolution.Skip)
                {
                    avance.Omitido();
                    continue;
                }

                var local = resolucion == ConflictResolution.KeepBoth
                    ? Path.Combine(
                        Path.GetDirectoryName(destino)!,
                        NombreSinPisar.Para(Path.GetFileName(destino), DateTimeOffset.Now))
                    : destino;

                var transferido = await descargar(remoto, local).ConfigureAwait(false);

                if (transferido.Success)
                {
                    avance.Hecho();
                }
                else
                {
                    avance.Fallo($"{relativa}: {transferido.Error}");
                }
            }
        }
        catch (OperationCanceledException)
        {
            return avance.Resultado("Cancelado.");
        }

        return avance.Resultado();
    }

    /// <summary>Sube los archivos de una carpeta local, asegurando su carpeta remota y preguntando por los que ya existen en el servidor.</summary>
    /// <param name="archivos">Las rutas locales de los archivos a subir.</param>
    /// <param name="carpetaLocal">La carpeta local que se sube, contra la que se calculan las rutas relativas.</param>
    /// <param name="raizRemota">La carpeta remota que recibe el contenido de <paramref name="carpetaLocal"/>.</param>
    /// <param name="asegurarDirectorio">Crea la carpeta remota que falte; devuelve el motivo si no pudo, o <c>null</c>.</param>
    /// <param name="consultarExistencia">Pregunta si una ruta remota existe, sin lanzar.</param>
    /// <param name="subir">Sube un archivo: recibe la ruta local y la remota, y devuelve el resultado sin lanzar.</param>
    /// <param name="resolveConflict">Decide por cada archivo existente; si contesta <c>null</c> se cancela la subida, y si es <c>null</c> se reemplaza sin consultar al servidor.</param>
    /// <param name="progress">Recibe el avance por archivo.</param>
    /// <param name="ct">Cancela la subida.</param>
    /// <returns>Lo contado, con un fallo por cada archivo cuya carpeta remota no se pudo asegurar, cuya existencia no se pudo consultar o que no se subió; si se cancela a mitad, lo ya contado y el motivo «Cancelado.».</returns>
    public static async Task<DirectoryTransferOutcome> SubirAsync(
        IReadOnlyList<string> archivos,
        string carpetaLocal,
        string raizRemota,
        Func<string, CancellationToken, Task<string?>> asegurarDirectorio,
        Func<string, CancellationToken, Task<ExistenciaRemota>> consultarExistencia,
        Func<string, string, Task<TransferOutcome>> subir,
        Func<string, Task<ConflictResolution?>>? resolveConflict,
        IProgress<TransferProgress>? progress,
        CancellationToken ct)
    {
        var avance = new Avance(archivos.Count, progress);

        try
        {
            foreach (var local in archivos)
            {
                ct.ThrowIfCancellationRequested();

                var relativa = RutaRemota.DesdeRutaLocal(Path.GetRelativePath(carpetaLocal, local));
                var remoto = RutaRemota.Combinar(raizRemota, relativa);

                if (await asegurarDirectorio(RutaRemota.Padre(remoto), ct).ConfigureAwait(false)
                    is { } errorDeDirectorio)
                {
                    avance.Fallo($"{relativa}: {errorDeDirectorio}");
                    continue;
                }

                var existencia = resolveConflict is null
                    ? new ExistenciaRemota(false, null)
                    : await consultarExistencia(remoto, ct).ConfigureAwait(false);

                if (existencia.NoSePudoSaber)
                {
                    avance.Fallo($"{relativa}: {existencia.Error}");
                    continue;
                }

                var resolucion = existencia.Existe == true
                    ? await ElegirAsync(resolveConflict, relativa).ConfigureAwait(false)
                    : ConflictResolution.Overwrite;

                if (resolucion == ConflictResolution.Skip)
                {
                    avance.Omitido();
                    continue;
                }

                if (resolucion == ConflictResolution.KeepBoth)
                {
                    remoto = RutaRemota.Combinar(
                        RutaRemota.Padre(remoto),
                        NombreSinPisar.Para(RutaRemota.Nombre(remoto), DateTimeOffset.Now));
                }

                var resultado = await subir(local, remoto).ConfigureAwait(false);

                if (resultado.Success)
                {
                    avance.Hecho();
                }
                else
                {
                    avance.Fallo($"{relativa}: {resultado.Error}");
                }
            }
        }
        catch (OperationCanceledException)
        {
            return avance.Resultado("Cancelado.");
        }

        return avance.Resultado();
    }

    /// <summary>Pregunta qué hacer con un archivo que ya existe en el destino.</summary>
    /// <param name="resolveConflict">Decide por cada conflicto; <c>null</c> reemplaza sin preguntar.</param>
    /// <param name="nombre">La ruta relativa que se le muestra a quien decide.</param>
    /// <returns>Reemplazarlo, omitirlo o conservar los dos; una respuesta sin decidir se toma como omitirlo.</returns>
    /// <exception cref="OperationCanceledException">Si quien decide cancela la transferencia.</exception>
    private static async Task<ConflictResolution> ElegirAsync(
        Func<string, Task<ConflictResolution?>>? resolveConflict, string nombre)
    {
        if (resolveConflict is null)
        {
            return ConflictResolution.Overwrite;
        }

        var respuesta = await resolveConflict(nombre).ConfigureAwait(false)
            ?? throw new OperationCanceledException();

        return respuesta == ConflictResolution.Ask ? ConflictResolution.Skip : respuesta;
    }
}
