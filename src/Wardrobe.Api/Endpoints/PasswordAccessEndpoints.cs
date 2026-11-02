using Wardrobe.Api.Identity;

namespace Wardrobe.Api.Endpoints;

public static class PasswordAccessEndpoints
{
    public static void MapPasswordAccessEndpoints(this WebApplication app)
    {
        app.MapPost("/api/auth/password", async (PasswordSignInRequest request, HttpContext context,
            IConfiguration configuration, PasswordAccessService passwords, CancellationToken ct) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            var origin = context.Request.Headers.Origin.ToString();
            var allowed = configuration["Passkeys:Origin"];
            if (string.IsNullOrWhiteSpace(allowed) ||
                !string.Equals(origin, allowed, StringComparison.OrdinalIgnoreCase))
                return Results.Json(new ApiError("invalid_origin", "Abre Mi Ropero desde su dirección habitual para entrar."), statusCode: 403);

            var result = await passwords.SignInAsync(request.Password, request.DeviceName, request.ExistingDeviceId, ct);
            if (result.RetryAfterSeconds is { } seconds)
                context.Response.Headers.RetryAfter = seconds.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (result.Session is null)
                return Results.Json(new ApiError(result.Code!, result.Message!), statusCode: result.StatusCode);

            SessionCookie.Append(context.Response, result.Session);
            return Results.Ok(new SessionResponse(result.OwnerId!.Value, result.DeviceId!.Value,
                result.Session.ExpiresAtUtc, null, null));
        }).RequireRateLimiting("password-access");
    }
}

public sealed record PasswordSignInRequest(string? Password, string? DeviceName, Guid? ExistingDeviceId = null);
