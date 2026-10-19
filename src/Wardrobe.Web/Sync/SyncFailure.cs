namespace Wardrobe.Web.Sync;

public enum SyncStage { Capabilities, BrandCatalog, OutfitPreferences, Push, Pull, ApplyLocal }

// Only local, predefined messages are rendered. Never expose a server exception body.
public sealed record SyncFailure(string Code, SyncStage Stage)
{
    public string SafeCode => Code switch
    {
        "sync_write_contention" or "sync_payload_too_large" or "device_session_required" or
        "security_request_rejected" or "local_snapshot_conflict" or "local_storage_unavailable" or
        "invalid_sync_data" or "connection_unavailable" => Code,
        _ => "sync_request_failed"
    };

    public string Message => SafeCode switch
    {
        "sync_write_contention" => "El servidor está ocupado. Reintenta en unos segundos.",
        "sync_payload_too_large" => "Hay demasiados cambios para enviarlos de una vez.",
        "device_session_required" or "security_request_rejected" => "Vuelve a iniciar sesión para sincronizar; no borres los datos del sitio.",
        "local_snapshot_conflict" => "No se pudo actualizar la copia local. Reintenta sin borrar los datos del sitio.",
        "local_storage_unavailable" => "No se pudo acceder al almacenamiento de este dispositivo.",
        "invalid_sync_data" => "La respuesta no pudo aplicarse de forma segura. Conservamos tus cambios para revisarlos.",
        "connection_unavailable" => "No se pudo contactar con el servidor. Comprueba tu conexión y reintenta.",
        _ => "El servidor no pudo completar la sincronización."
    };

    public string StageLabel => Stage switch
    {
        SyncStage.Capabilities => "Comprobar conexión",
        SyncStage.BrandCatalog => "Descargar marcas",
        SyncStage.OutfitPreferences => "Descargar preferencias",
        SyncStage.Push => "Enviar cambios",
        SyncStage.Pull => "Descargar cambios",
        _ => "Actualizar copia local"
    };
}
