using System.Text.RegularExpressions;
using CafManagerConection.UseCases.Abstractions;

namespace CafManagerConection.Platform;

/// <summary>Arma y valida los comandos que borran una imagen o un volumen sin uso o vacían la caché de compilación, y el texto con que se pide confirmarlos.</summary>
public static class ComandosDeLimpieza
{
    /// <summary>El comando que vacía la caché de compilación entera.</summary>
    public const string LimpiarCache = "docker builder prune --all --force";

    /// <summary>Una referencia de imagen, <c>repositorio:etiqueta</c> con o sin registro, o un identificador: nada que el shell o <c>docker</c> lean como opción.</summary>
    private static readonly Regex ReferenciaDeImagen =
        new("^[a-zA-Z0-9][a-zA-Z0-9._/:@-]{0,254}$", RegexOptions.Compiled);

    /// <summary>El nombre de un volumen, o los 64 caracteres de uno anónimo.</summary>
    private static readonly Regex NombreDeVolumen =
        new("^[a-zA-Z0-9][a-zA-Z0-9_.-]{0,254}$", RegexOptions.Compiled);

    /// <summary>Lo que impide borrar un recurso con un comando, o null si se puede.</summary>
    /// <param name="recurso">La imagen o el volumen.</param>
    /// <returns>El motivo, dicho al usuario; null si el recurso se puede borrar.</returns>
    public static string? Validar(RecursoDeDocker recurso)
    {
        if (recurso.Clase is not (ClaseDeRecurso.Imagen or ClaseDeRecurso.Volumen))
        {
            return "Sólo se pueden borrar imágenes y volúmenes.";
        }

        if (recurso.Uso != UsoDeRecurso.SinUso)
        {
            return $"«{recurso.Nombre}» se está usando: Docker no lo borraría.";
        }

        var valido = recurso.Clase == ClaseDeRecurso.Imagen
            ? recurso.Identificador is { } imagen && ReferenciaDeImagen.IsMatch(imagen)
            : recurso.Identificador is { } volumen && NombreDeVolumen.IsMatch(volumen);

        return valido
            ? null
            : $"«{recurso.Nombre}» no tiene un identificador con el que se pueda armar un comando seguro.";
    }

    /// <summary>El comando que borra ese recurso exacto, por su identificador real y entre comillas.</summary>
    /// <param name="recurso">La imagen o el volumen.</param>
    /// <returns>El comando; null si <see cref="Validar"/> lo rechaza.</returns>
    public static string? Armar(RecursoDeDocker recurso)
    {
        if (Validar(recurso) is not null)
        {
            return null;
        }

        var verbo = recurso.Clase == ClaseDeRecurso.Imagen ? "image" : "volume";

        return $"docker {verbo} rm {ShellPosix.EntreComillas(recurso.Identificador!)}";
    }

    /// <summary>El texto de la confirmación de borrar un recurso: qué es, el comando y lo que se pierde.</summary>
    /// <param name="recurso">La imagen o el volumen, ya validado.</param>
    /// <param name="comando">El comando que se va a ejecutar.</param>
    /// <param name="servidor">El nombre del servidor.</param>
    /// <returns>El texto, con el elemento exacto, el comando y el aviso que corresponde a su clase.</returns>
    public static string Confirmacion(RecursoDeDocker recurso, string comando, string servidor)
    {
        if (recurso.Clase == ClaseDeRecurso.Imagen)
        {
            return $"Se va a borrar la imagen «{recurso.Identificador}» de {servidor}."
                   + $"{Environment.NewLine}{Environment.NewLine}Comando: {comando}"
                   + $"{Environment.NewLine}{Environment.NewLine}Ningún contenedor la usa. Si tiene otras etiquetas sólo se quita la indicada; "
                   + "para volver a tenerla hay que bajarla o construirla de nuevo.";
        }

        var stack = recurso.ProyectoDeCompose is { Length: > 0 } proyecto
            ? $"{Environment.NewLine}{Environment.NewLine}Es del stack «{proyecto}» según su etiqueta de compose: «sin uso» "
              + "puede significar sólo que ese stack está apagado, y al levantarlo se crearía un volumen vacío."
            : string.Empty;

        return $"Se va a borrar el volumen «{recurso.Identificador}» de {servidor} y todos los datos que guarda."
               + $"{Environment.NewLine}{Environment.NewLine}Comando: {comando}"
               + $"{Environment.NewLine}{Environment.NewLine}Es irreversible: no hay forma de recuperar lo que tiene adentro."
               + stack;
    }

    /// <summary>El texto de la confirmación de vaciar la caché de compilación.</summary>
    /// <param name="servidor">El nombre del servidor.</param>
    /// <returns>El texto, con el comando.</returns>
    public static string ConfirmacionDeLaCache(string servidor) =>
        $"Se va a vaciar la caché de compilación de {servidor}."
        + $"{Environment.NewLine}{Environment.NewLine}Comando: {LimpiarCache}"
        + $"{Environment.NewLine}{Environment.NewLine}Las próximas construcciones tardarán más porque van a tener que rehacerse.";
}
