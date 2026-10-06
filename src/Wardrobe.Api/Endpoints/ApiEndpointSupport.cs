using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Wardrobe.Api.Application;
using Wardrobe.Api.Identity;
using Wardrobe.Api.Storage;

namespace Wardrobe.Api.Endpoints;

public sealed record ApiError(string Code, string Message);

public static class ApiResults
{
    public static IResult BadRequest(string code = "invalid_request", string message = "La solicitud no es válida.") =>
        Results.Json(new ApiError(code, message), statusCode: StatusCodes.Status400BadRequest);

    public static IResult Unauthorized(string code = "device_session_required", string message = "Debes iniciar sesión en un dispositivo autorizado.") =>
        Results.Json(new ApiError(code, message), statusCode: StatusCodes.Status401Unauthorized);

    public static IResult NotFound(string code = "not_found", string message = "El recurso no existe o no está disponible.") =>
        Results.Json(new ApiError(code, message), statusCode: StatusCodes.Status404NotFound);
}

public sealed record DevicePrincipal(Guid OwnerId, Guid DeviceId);

public interface IDeviceSessionReader
{
    Task<DevicePrincipal?> ReadAsync(HttpContext context, CancellationToken cancellationToken);
}

public interface IDeviceSessionIssuer
{
    Task<IssuedDeviceSession> CreateAsync(Guid ownerId, Guid deviceId, CancellationToken cancellationToken);
}

public sealed record IssuedDeviceSession(string Token, DateTimeOffset ExpiresAtUtc);

public sealed class DeviceSessionService(
    WardrobeDbContext db,
    IClock clock,
    ITokenGenerator tokenGenerator,
    SessionSettings settings) : IDeviceSessionReader, IDeviceSessionIssuer
{
    public async Task<IssuedDeviceSession> CreateAsync(Guid ownerId, Guid deviceId, CancellationToken cancellationToken)
    {
        var device = await db.Devices.SingleOrDefaultAsync(
            candidate => candidate.Id == deviceId && candidate.OwnerId == ownerId && candidate.RevokedAtUtc == null,
            cancellationToken);
        if (device is null)
            throw new UnauthorizedAccessException("La solicitud de seguridad no es válida.");

        var token = tokenGenerator.Create();
        if (string.IsNullOrWhiteSpace(token))
            throw new InvalidOperationException("No se pudo crear la sesión del dispositivo.");

        var expiresAtUtc = clock.UtcNow.AddDays(settings.LifetimeDays);
        db.Sessions.Add(new SessionEntity
        {
            Id = Guid.NewGuid(),
            OwnerId = ownerId,
            DeviceId = deviceId,
            TokenHash = HashToken(token),
            ExpiresAtUtc = expiresAtUtc
        });
        await db.SaveChangesAsync(cancellationToken);
        return new IssuedDeviceSession(token, expiresAtUtc);
    }

    public async Task<DevicePrincipal?> ReadAsync(HttpContext context, CancellationToken cancellationToken)
    {
        var token = ReadBearerToken(context.Request) ?? context.Request.Cookies[SessionCookie.Name];
        if (string.IsNullOrWhiteSpace(token))
            return null;

        var tokenHash = HashToken(token);
        var now = clock.UtcNow;
        var session = await db.Sessions.SingleOrDefaultAsync(
            candidate => candidate.TokenHash == tokenHash && candidate.RevokedAtUtc == null,
            cancellationToken);
        if (session is null || session.ExpiresAtUtc <= now || session.DeviceId is not Guid deviceId)
            return null;

        var device = await db.Devices.SingleOrDefaultAsync(
            candidate => candidate.Id == deviceId && candidate.OwnerId == session.OwnerId && candidate.RevokedAtUtc == null,
            cancellationToken);
        return device is null ? null : new DevicePrincipal(session.OwnerId, device.Id);
    }

    private static string? ReadBearerToken(HttpRequest request)
    {
        var authorization = request.Headers.Authorization.ToString();
        const string prefix = "Bearer ";
        return authorization.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            ? authorization[prefix.Length..].Trim()
            : null;
    }

    private static string HashToken(string token) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token))).ToLowerInvariant();
}

public sealed class SessionSettings
{
    public int LifetimeDays { get; init; } = 30;
}

public static class SessionCookie
{
    public const string Name = "mi_ropero_session";

    public static void Append(HttpResponse response, IssuedDeviceSession session)
    {
        response.Cookies.Append(Name, session.Token, new CookieOptions
        {
            HttpOnly = true,
            Secure = true,
            SameSite = SameSiteMode.Strict,
            IsEssential = true,
            Path = "/",
            Expires = session.ExpiresAtUtc
        });
    }
}

public static class DeviceSessionEndpointExtensions
{
    private const string PrincipalKey = "wardrobe.device-principal";

    public static RouteHandlerBuilder RequireDeviceSession(this RouteHandlerBuilder builder)
    {
        builder.AddEndpointFilter(async (context, next) =>
        {
            var reader = context.HttpContext.RequestServices.GetRequiredService<IDeviceSessionReader>();
            var principal = await reader.ReadAsync(context.HttpContext, context.HttpContext.RequestAborted);
            if (principal is null)
                return ApiResults.Unauthorized();

            context.HttpContext.Items[PrincipalKey] = principal;
            return await next(context);
        });
        return builder;
    }

    public static DevicePrincipal GetDevicePrincipal(this HttpContext context) =>
        context.Items.TryGetValue(PrincipalKey, out var value) && value is DevicePrincipal principal
            ? principal
            : throw new InvalidOperationException("Falta la identidad del dispositivo autorizado.");
}

public static class ApiExceptionHandlingExtensions
{
    public static void UseApiExceptionResponses(this WebApplication app)
    {
        app.UseExceptionHandler(handler => handler.Run(async context =>
        {
            var exception = context.Features.Get<Microsoft.AspNetCore.Diagnostics.IExceptionHandlerFeature>()?.Error;
            var (statusCode, code, message) = exception switch
            {
                SyncWriteContentionException => (StatusCodes.Status503ServiceUnavailable, "sync_write_contention", "Otro dispositivo ha actualizado el armario. Vuelve a sincronizar."),
                UnauthorizedAccessException => (StatusCodes.Status401Unauthorized, "security_request_rejected", "La solicitud de seguridad no es válida."),
                ArgumentException or InvalidDataException => (StatusCodes.Status400BadRequest, "invalid_request", "La solicitud no es válida."),
                _ => (StatusCodes.Status500InternalServerError, "server_error", "No se pudo completar la solicitud.")
            };
            context.Response.StatusCode = statusCode;
            await context.Response.WriteAsJsonAsync(new ApiError(code, message));
        }));
    }
}
