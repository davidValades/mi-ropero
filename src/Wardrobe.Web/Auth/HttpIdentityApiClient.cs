using System.Net.Http.Json;
using System.Text.Json;

namespace Wardrobe.Web.Auth;

public sealed class HttpIdentityApiClient(HttpClient http) : IIdentityApiClient
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<bool> IsReachableAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var response = await http.GetAsync("/health", cancellationToken);
            return response.IsSuccessStatusCode;
        }
        catch (HttpRequestException)
        {
            return false;
        }
    }

    public Task<WebPasskeyCeremony> BeginAuthenticationAsync(CancellationToken cancellationToken) =>
        PostAsync<WebPasskeyCeremony>("/api/auth/begin", null, cancellationToken);

    public Task<BrowserSession> CompleteAuthenticationAsync(string ceremonyId, PasskeyBrowserResponse response, CancellationToken cancellationToken) =>
        PostAsync<BrowserSession>("/api/auth/complete", new AuthenticationCompleteRequest(ceremonyId, response.Json, null), cancellationToken);

    public Task<WebPasskeyCeremony> BeginBootstrapAsync(string bootstrapToken, Guid ownerId, string deviceName, CancellationToken cancellationToken) =>
        PostAsync<WebPasskeyCeremony>("/api/bootstrap/begin", new BootstrapBeginRequest(bootstrapToken, ownerId, deviceName), cancellationToken);

    public Task<BrowserSession> CompleteBootstrapAsync(string bootstrapToken, string ceremonyId, PasskeyBrowserResponse response, string deviceName, CancellationToken cancellationToken) =>
        PostAsync<BrowserSession>("/api/bootstrap/complete", new BootstrapCompleteRequest(bootstrapToken, ceremonyId, response.Json, deviceName, null), cancellationToken);

    public Task<WebPasskeyCeremony> BeginPairingAsync(string pairingToken, CancellationToken cancellationToken) =>
        PostAsync<WebPasskeyCeremony>("/api/devices/pairings/begin", new PairingBeginRequest(pairingToken), cancellationToken);

    public Task<BrowserSession> CompletePairingAsync(string pairingToken, string ceremonyId, PasskeyBrowserResponse response, string deviceName, CancellationToken cancellationToken) =>
        PostAsync<BrowserSession>("/api/devices/pairings/complete", new PairingCompleteRequest(pairingToken, ceremonyId, response.Json, deviceName, null), cancellationToken);

    public Task<BrowserSession> CompleteDesktopPairingAsync(string pairingToken, string ceremonyId, PasskeyBrowserResponse response, string deviceName, CancellationToken cancellationToken) =>
        PostAsync<BrowserSession>("/api/devices/pairings/complete", new PairingCompleteRequest(pairingToken, ceremonyId, response.Json, deviceName, "desktop"), cancellationToken);

    public Task<RecoveryBeginResponse> BeginRecoveryAsync(string recoveryCode, CancellationToken cancellationToken) =>
        PostAsync<RecoveryBeginResponse>("/api/recovery/begin", new RecoveryBeginRequest(recoveryCode), cancellationToken);

    public Task<BrowserSession> CompleteRecoveryAsync(Guid ownerId, string recoveryCode, string ceremonyId, PasskeyBrowserResponse response, string deviceName, CancellationToken cancellationToken) =>
        PostAsync<BrowserSession>("/api/recovery/complete", new RecoveryCompleteRequest(ownerId, recoveryCode, ceremonyId, response.Json, deviceName, null), cancellationToken);

    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web);

    private async Task<T> PostAsync<T>(string path, object? body, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path);
        if (body is not null)
            request.Content = JsonContent.Create(body, options: SerializerOptions);

        using var response = await http.SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode)
            throw await ReadFailureAsync(response, cancellationToken);

        return await response.Content.ReadFromJsonAsync<T>(Json, cancellationToken)
            ?? throw new InvalidDataException("La API devolvió una respuesta de identidad incompleta.");
    }

    private static async Task<IdentityApiException> ReadFailureAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        var error = await response.Content.ReadFromJsonAsync<ApiErrorResponse>(Json, cancellationToken);
        return error is null
            ? new IdentityApiException("identity_request_failed", "No se pudo completar la solicitud de seguridad.")
            : new IdentityApiException(error.Code, error.Message);
    }

    private sealed record ApiErrorResponse(string Code, string Message);
    private sealed record BootstrapBeginRequest(string BootstrapToken, Guid OwnerId, string DeviceName);
    private sealed record BootstrapCompleteRequest(string BootstrapToken, string CeremonyId, string ResponseJson, string DeviceName, string? Client);
    private sealed record AuthenticationCompleteRequest(string CeremonyId, string ResponseJson, string? Client);
    private sealed record PairingBeginRequest(string PairingToken);
    private sealed record PairingCompleteRequest(string PairingToken, string CeremonyId, string ResponseJson, string DeviceName, string? Client);
    private sealed record RecoveryBeginRequest(string RecoveryCode);
    private sealed record RecoveryCompleteRequest(Guid OwnerId, string RecoveryCode, string CeremonyId, string ResponseJson, string DeviceName, string? Client);
}
