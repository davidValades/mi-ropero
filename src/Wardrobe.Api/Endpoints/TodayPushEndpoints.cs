using Microsoft.EntityFrameworkCore;
using Wardrobe.Api.Application;
using Wardrobe.Contracts;

namespace Wardrobe.Api.Endpoints;

public static class TodayPushEndpoints
{
    public static void MapTodayPushEndpoints(this WebApplication app)
    {
        var group = app.MapGroup("/api/today-reminder");
        group.AddEndpointFilter(async (context, next) =>
        {
            context.HttpContext.Response.Headers.CacheControl = "no-store";
            return await next(context);
        });
        group.MapGet("/", async (HttpContext context, Guid deviceId, TodayPushReminderService service, CancellationToken ct) =>
        {
            var device = context.GetDevicePrincipal();
            return deviceId == device.DeviceId ? Results.Ok(await service.GetAsync(device, ct)) : ApiResults.BadRequest();
        }).RequireDeviceSession();

        group.MapPut("/", async (HttpContext context, TodayReminderRequest request, TodayPushSettings settings,
            TodayPushReminderService service, CancellationToken ct) =>
        {
            if (!settings.IsConfigured) return Unavailable();
            try { return Results.Ok(await service.SaveAsync(context.GetDevicePrincipal(), request, ct)); }
            catch (DbUpdateException) { return Results.Conflict(new ApiError("reminder_changed", "El recordatorio ha cambiado. Vuelve a intentarlo.")); }
        }).RequireDeviceSession();

        group.MapPost("/disable", async (HttpContext context, TodayReminderAction request, TodayPushSettings settings,
            TodayPushReminderService service, CancellationToken ct) =>
        {
            if (!settings.IsConfigured) return Unavailable();
            var device = context.GetDevicePrincipal();
            if (request.DeviceId != device.DeviceId || !ValidId(request.SubscriptionId)) return ApiResults.BadRequest();
            await service.DisableAsync(device, request.SubscriptionId, ct);
            return Results.NoContent();
        }).RequireDeviceSession();

        group.MapPost("/test", async (HttpContext context, TodayReminderAction request, TodayPushSettings settings,
            TodayPushReminderService service, CancellationToken ct) =>
        {
            if (!settings.IsConfigured) return Unavailable();
            var device = context.GetDevicePrincipal();
            if (request.DeviceId != device.DeviceId || !ValidId(request.SubscriptionId)) return ApiResults.BadRequest();
            return await service.SendTestAsync(device, request.SubscriptionId, ct) switch
            {
                TodayPushTestResult.Sent => Results.NoContent(),
                TodayPushTestResult.Inactive or TodayPushTestResult.Expired =>
                    ApiResults.NotFound("reminder_inactive", "Vuelve a activar las notificaciones en este dispositivo."),
                TodayPushTestResult.TooSoon => Results.Json(new ApiError("reminder_test_wait", "Espera un minuto para enviar otra prueba."), statusCode: 429),
                _ => Unavailable()
            };
        }).RequireDeviceSession();

        group.MapPost("/dispatch", async (HttpContext context, TodayPushSettings settings, TodayPushReminderService service, CancellationToken ct) =>
        {
            var authorization = context.Request.Headers.Authorization.ToString();
            if (!authorization.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ||
                !settings.AuthorizesDispatch(authorization[7..])) return ApiResults.NotFound();
            await service.DispatchAsync(ct);
            return Results.NoContent();
        });
    }

    private static bool ValidId(string? value) => value is { Length: 64 } && value.All(char.IsAsciiHexDigit);

    private static IResult Unavailable() => Results.Json(new ApiError("reminder_unavailable",
        "Las notificaciones no están disponibles ahora. Vuelve a intentarlo."), statusCode: StatusCodes.Status503ServiceUnavailable);
}
