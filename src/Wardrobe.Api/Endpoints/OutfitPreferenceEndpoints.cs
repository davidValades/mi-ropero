using Wardrobe.Api.Application;
using Wardrobe.Contracts;

namespace Wardrobe.Api.Endpoints;

public static class OutfitPreferenceEndpoints
{
    public static void MapOutfitPreferenceEndpoints(this WebApplication app)
    {
        app.MapGet("/api/outfit-preferences", async (HttpContext context, IOutfitPreferenceCatalog service, CancellationToken ct) =>
            TypedResults.Ok(await service.GetOutfitPreferencesAsync(context.GetDevicePrincipal().OwnerId, ct)))
            .WithName("GetOutfitPreferences").WithSummary("Preferencias privadas de conjuntos")
            .WithDescription("Incluye reacciones eliminadas para recuperar correctamente un dispositivo sin conexión.")
            .Produces<OutfitPreferenceCatalogSnapshot>().RequireDeviceSession();
    }
}
