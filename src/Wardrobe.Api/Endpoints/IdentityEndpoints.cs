using Wardrobe.Api.Identity;

namespace Wardrobe.Api.Endpoints;

public static class IdentityEndpoints
{
    public static void MapIdentityEndpoints(this WebApplication app)
    {
        var bootstrap = app.MapGroup("/api/bootstrap");
        bootstrap.MapPost("/begin", async (BootstrapBeginRequest request, IdentityApplicationService identity, CancellationToken cancellationToken) =>
            Results.Ok(await identity.BeginBootstrapAsync(request.BootstrapToken, request.OwnerId, request.DeviceName, cancellationToken)));
        bootstrap.MapPost("/complete", CompleteBootstrapAsync);

        var authentication = app.MapGroup("/api/auth");
        authentication.MapPost("/begin", async (IdentityApplicationService identity, CancellationToken cancellationToken) =>
            Results.Ok(await identity.BeginAuthenticationAsync(cancellationToken)));
        authentication.MapPost("/complete", CompleteAuthenticationAsync);

        var devices = app.MapGroup("/api/devices");
        devices.MapGet("", async (HttpContext context, IdentityApplicationService identity, CancellationToken cancellationToken) =>
            Results.Ok(await identity.ListDevicesAsync(context.GetDevicePrincipal().OwnerId, cancellationToken)))
            .RequireDeviceSession();
        devices.MapDelete("/{deviceId:guid}", async (Guid deviceId, HttpContext context, IdentityApplicationService identity, CancellationToken cancellationToken) =>
        {
            var principal = context.GetDevicePrincipal();
            var revoked = await identity.RevokeDeviceAsync(principal.OwnerId, deviceId, cancellationToken);
            return revoked ? Results.NoContent() : ApiResults.NotFound("device_not_found", "El dispositivo no está registrado en este armario.");
        }).RequireDeviceSession();

        var pairings = devices.MapGroup("/pairings");
        pairings.MapPost("", async (PairingCreateRequest request, HttpContext context, IdentityApplicationService identity, CancellationToken cancellationToken) =>
            Results.Ok(await identity.CreatePairingAsync(context.GetDevicePrincipal().DeviceId, request.DeviceName, cancellationToken)))
            .RequireDeviceSession();
        pairings.MapPost("/begin", async (PairingBeginRequest request, IdentityApplicationService identity, CancellationToken cancellationToken) =>
            Results.Ok(await identity.BeginPairingAsync(request.PairingToken, cancellationToken)));
        pairings.MapPost("/complete", CompletePairingAsync);

        var recovery = app.MapGroup("/api/recovery");
        recovery.MapPost("/begin", async (RecoveryBeginRequest request, IdentityApplicationService identity, CancellationToken cancellationToken) =>
            Results.Ok(await identity.BeginRecoveryAsync(request.RecoveryCode, cancellationToken)));
        recovery.MapPost("/complete", CompleteRecoveryAsync);
    }

    private static async Task<IResult> CompleteBootstrapAsync(
        BootstrapCompleteRequest request,
        HttpContext context,
        IdentityApplicationService identity,
        IDeviceSessionIssuer sessions,
        CancellationToken cancellationToken)
    {
        var device = await identity.CompleteBootstrapAsync(
            request.BootstrapToken,
            new PasskeyRegistrationResponse(request.CeremonyId, request.ResponseJson),
            request.DeviceName,
            cancellationToken);
        var session = await sessions.CreateAsync(device.OwnerId, device.DeviceId, cancellationToken);
        return CreateSessionResult(context, request.Client, device.OwnerId, device.DeviceId, session, device.RecoveryCode);
    }

    private static async Task<IResult> CompleteAuthenticationAsync(
        AuthenticationCompleteRequest request,
        HttpContext context,
        IdentityApplicationService identity,
        IDeviceSessionIssuer sessions,
        CancellationToken cancellationToken)
    {
        var device = await identity.CompleteAuthenticationAsync(
            new PasskeyAuthenticationResponse(request.CeremonyId, request.ResponseJson),
            cancellationToken);
        var session = await sessions.CreateAsync(device.OwnerId, device.DeviceId, cancellationToken);
        return CreateSessionResult(context, request.Client, device.OwnerId, device.DeviceId, session, null);
    }

    private static async Task<IResult> CompletePairingAsync(
        PairingCompleteRequest request,
        HttpContext context,
        IdentityApplicationService identity,
        IDeviceSessionIssuer sessions,
        CancellationToken cancellationToken)
    {
        var device = await identity.CompletePairingAsync(
            request.PairingToken,
            new PasskeyRegistrationResponse(request.CeremonyId, request.ResponseJson),
            request.DeviceName,
            cancellationToken);
        var session = await sessions.CreateAsync(device.OwnerId, device.DeviceId, cancellationToken);
        return CreateSessionResult(context, request.Client, device.OwnerId, device.DeviceId, session, null);
    }

    private static async Task<IResult> CompleteRecoveryAsync(
        RecoveryCompleteRequest request,
        HttpContext context,
        IdentityApplicationService identity,
        IDeviceSessionIssuer sessions,
        CancellationToken cancellationToken)
    {
        var device = await identity.CompleteRecoveryAsync(
            request.OwnerId,
            request.RecoveryCode,
            new PasskeyRegistrationResponse(request.CeremonyId, request.ResponseJson),
            request.DeviceName,
            cancellationToken);
        var session = await sessions.CreateAsync(device.OwnerId, device.DeviceId, cancellationToken);
        return CreateSessionResult(context, request.Client, device.OwnerId, device.DeviceId, session, device.RecoveryCode);
    }

    private static IResult CreateSessionResult(
        HttpContext context,
        string? client,
        Guid ownerId,
        Guid deviceId,
        IssuedDeviceSession session,
        string? recoveryCode)
    {
        var desktop = string.Equals(client, "desktop", StringComparison.OrdinalIgnoreCase);
        if (!desktop)
            SessionCookie.Append(context.Response, session);

        return Results.Ok(new SessionResponse(ownerId, deviceId, session.ExpiresAtUtc, desktop ? session.Token : null, recoveryCode));
    }
}

public sealed record BootstrapBeginRequest(string BootstrapToken, Guid OwnerId, string DeviceName);
public sealed record BootstrapCompleteRequest(string BootstrapToken, string CeremonyId, string ResponseJson, string DeviceName, string? Client);
public sealed record AuthenticationCompleteRequest(string CeremonyId, string ResponseJson, string? Client);
public sealed record PairingCreateRequest(string DeviceName);
public sealed record PairingBeginRequest(string PairingToken);
public sealed record PairingCompleteRequest(string PairingToken, string CeremonyId, string ResponseJson, string DeviceName, string? Client);
public sealed record RecoveryBeginRequest(string RecoveryCode);
public sealed record RecoveryCompleteRequest(Guid OwnerId, string RecoveryCode, string CeremonyId, string ResponseJson, string DeviceName, string? Client);
public sealed record SessionResponse(Guid OwnerId, Guid DeviceId, DateTimeOffset ExpiresAtUtc, string? DeviceToken, string? RecoveryCode);
