using System.Runtime.Versioning;
using CafManagerConection.App.Views;
using CafManagerConection.Platform;
using CafManagerConection.UseCases.Abstractions;

namespace CafManagerConection.App.Panels;

/// <summary>El registro de accesos o de errores de un server de nginx: se lee con <c>tail</c> y se sigue con <c>tail -F</c>, averiguando antes con qué permiso se puede leer el archivo.</summary>
/// <param name="canal">El ejecutor de la sesión; sin él no se puede leer ni seguir nada.</param>
/// <param name="dominio">El nombre del server que se muestra en el título.</param>
/// <param name="plan">Qué registro se abre, con el filtro por dominio y el aviso si el archivo es compartido.</param>
/// <param name="contenedor">El contenedor de nginx con el nombre ya validado; null si nginx corre en el host.</param>
[SupportedOSPlatform("windows")]
public sealed class RegistroDeSitioDeNginx(
    IEjecutorConPrivilegios? canal, string dominio, PlanDeRegistroDeNginx plan, string? contenedor)
    : IFuenteDeRegistro
{
    private const int TimeoutSegundos = 20;

    private const string SinCanal = "Esta sesión no tiene abierto el canal de comandos del servidor.";

    /// <inheritdoc />
    public string Titulo =>
        $"Registro de {(plan.Registro.Clase == ClaseDeRegistroDeNginx.Accesos ? "accesos" : "errores")} · {dominio}";

    /// <inheritdoc />
    public string? PorQueNoSigue { get; private set; }

    /// <inheritdoc />
    public bool SeguirIncluyeLoPrevio => canal is ISeguidorDeRegistro;

    /// <inheritdoc />
    public async Task<InventoryResult<string>> LeerAsync(CancellationToken ct = default)
    {
        if (canal is null)
        {
            return InventoryResult<string>.Fail(SinCanal);
        }

        try
        {
            var comando = RegistrosDeNginx.ComandoDeLectura(plan.Registro.Ruta, plan.Dominios, contenedor);

            var (ok, salida, error) = await canal
                .RunWithSudoAsync(comando, TimeoutSegundos, ct).ConfigureAwait(false);

            return ok
                ? InventoryResult<string>.Ok(salida)
                : InventoryResult<string>.Fail($"No se pudo leer {plan.Registro.Ruta}: {PrimeroNoVacio(salida, error)}");
        }
        catch (ArgumentException ex)
        {
            return InventoryResult<string>.Fail(ex.Message);
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<ArchivoSeguido>> ArchivosAsync(CancellationToken ct = default)
    {
        var archivos = new List<ArchivoSeguido> { await ArchivoDelRegistroAsync(ct).ConfigureAwait(false) };

        if (plan.Dominios.Count > 0)
        {
            archivos.Add(new ArchivoSeguido(
                $"filtrado por {string.Join(", ", plan.Dominios)}", null, "el archivo lo comparten otros dominios"));
        }

        if (plan.Aviso is { } aviso)
        {
            archivos.Add(new ArchivoSeguido("aviso", null, aviso));
        }

        return archivos;
    }

    /// <inheritdoc />
    public async Task<IAsyncDisposable?> SeguirAsync(
        Action<string> onLinea, Action<string?> onCerrado, CancellationToken ct = default)
    {
        if (canal is not ISeguidorDeRegistro seguidor)
        {
            PorQueNoSigue = canal is null
                ? SinCanal
                : "Esta sesión no tiene abierto el canal de registro en vivo: volvé a conectar la pestaña.";

            return null;
        }

        try
        {
            var permiso = await SondearAsync(ct).ConfigureAwait(false);

            if (permiso == PermisoDeLectura.Ninguno)
            {
                PorQueNoSigue = RegistrosDeNginx.SinPermisoParaSeguir;
                return null;
            }

            var comando = RegistrosDeNginx.ComandoDeSeguimiento(
                plan.Registro.Ruta, plan.Dominios, contenedor, permiso == PermisoDeLectura.ConSudo);

            return await seguidor.SeguirAsync(comando, onLinea, onCerrado, ct).ConfigureAwait(false);
        }
        catch (ArgumentException ex)
        {
            PorQueNoSigue = ex.Message;
            return null;
        }
    }

    /// <summary>Averigua con qué permiso se puede leer el archivo sin que sudo pida contraseña.</summary>
    /// <param name="ct">Cancela la consulta.</param>
    /// <returns>El permiso que informó el servidor; si la consulta falla, ninguno.</returns>
    private async Task<PermisoDeLectura> SondearAsync(CancellationToken ct)
    {
        var comando = RegistrosDeNginx.ComandoDeSonda(plan.Registro.Ruta, contenedor);
        var (_, salida, _) = await canal!.RunAsync(comando, TimeoutSegundos, ct).ConfigureAwait(false);

        return RegistrosDeNginx.LeerSonda(salida);
    }

    /// <summary>El archivo que se mira, con la fecha de su último cambio cuando está en el host.</summary>
    /// <param name="ct">Cancela la consulta.</param>
    /// <returns>El archivo; dentro de un contenedor o sin canal no hay fecha y se dice por qué.</returns>
    private async Task<ArchivoSeguido> ArchivoDelRegistroAsync(CancellationToken ct)
    {
        var ruta = plan.Registro.Ruta;

        if (canal is null)
        {
            return new ArchivoSeguido(ruta, null, SinCanal);
        }

        if (contenedor is not null)
        {
            return new ArchivoSeguido(ruta, null, $"dentro del contenedor {contenedor}");
        }

        var comando = SeguimientoDeArchivo.ComandoDeFechas([ruta]);

        if (comando.Length == 0)
        {
            return new ArchivoSeguido(ruta, null, "ruta no válida");
        }

        var (_, salida, _) = await canal.RunWithSudoAsync(comando, TimeoutSegundos, ct).ConfigureAwait(false);

        return SeguimientoDeArchivo.LeerFechas([ruta], salida).FirstOrDefault()
               ?? new ArchivoSeguido(ruta, null);
    }

    /// <summary>Lo primero que tiene contenido, recortado para que entre en una línea.</summary>
    /// <param name="textos">Los candidatos, en orden de preferencia.</param>
    /// <returns>El primer texto no vacío sin saltos de línea; vacío si no hay ninguno.</returns>
    private static string PrimeroNoVacio(params string[] textos) =>
        Array.Find(textos, t => !string.IsNullOrWhiteSpace(t))?.Trim().ReplaceLineEndings(" | ") ?? string.Empty;
}
