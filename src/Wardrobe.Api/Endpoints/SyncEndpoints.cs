using Wardrobe.Api.Application;
using Wardrobe.Contracts;

namespace Wardrobe.Api.Endpoints;

public static class SyncEndpoints
{
    private const int MaximumOperationsPerPush = 100;
    private const long MaximumPushBytes = 2 * 1024 * 1024;

    public static void MapSyncEndpoints(this WebApplication app)
    {
        var group = app.MapGroup("/api/sync");
        group.MapPost("/push", async (SyncPushRequest request, HttpContext context, SyncApplicationService sync, CancellationToken cancellationToken) =>
        {
            if (context.Request.ContentLength is > MaximumPushBytes || request.Operations.Count > MaximumOperationsPerPush)
                return ApiResults.BadRequest("sync_payload_too_large", "La cola de sincronización supera el límite permitido.");

            var principal = context.GetDevicePrincipal();
            return Results.Ok(await sync.PushAsync(principal.OwnerId, principal.DeviceId, request, cancellationToken));
        }).RequireDeviceSession();

        group.MapGet("/pull", async (long after, int? brandCatalogProtocol, int? recommendationProtocol, HttpContext context, SyncApplicationService sync, CancellationToken cancellationToken) =>
        {
            if (after < 0)
                return ApiResults.BadRequest("invalid_cursor", "El cursor de sincronización no es válido.");

            var principal = context.GetDevicePrincipal();
            return Results.Ok(await sync.PullAsync(principal.OwnerId, after, cancellationToken, brandCatalogProtocol ?? 0, recommendationProtocol ?? 0));
        }).RequireDeviceSession();
    }
}
