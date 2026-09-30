using System.Net.Http.Json;
using System.Text.Json;

namespace Wardrobe.Web.Security;

public sealed class HttpSecurityApiClient(HttpClient http) : ISecurityApiClient
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<IReadOnlyList<WebDevice>> ListDevicesAsync(CancellationToken cancellationToken)
    {
        using var response = await http.GetAsync("/api/devices", cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        return await response.Content.ReadFromJsonAsync<List<WebDevice>>(Json, cancellationToken)
            ?? throw new InvalidDataException("La API devolvió una lista de dispositivos incompleta.");
    }

    public async Task RevokeDeviceAsync(Guid deviceId, CancellationToken cancellationToken)
    {
        using var response = await http.DeleteAsync($"/api/devices/{deviceId:D}", cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
    }

    public async Task<WebPairingTicket> CreatePairingAsync(string deviceName, CancellationToken cancellationToken)
    {
        using var response = await http.PostAsJsonAsync("/api/devices/pairings", new PairingRequest(deviceName), Json, cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        return await response.Content.ReadFromJsonAsync<WebPairingTicket>(Json, cancellationToken)
            ?? throw new InvalidDataException("La API devolvió un código de emparejamiento incompleto.");
    }

    private static async Task EnsureSuccessAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        if (response.IsSuccessStatusCode)
            return;

        var error = await response.Content.ReadFromJsonAsync<ApiErrorResponse>(Json, cancellationToken);
        throw error is null
            ? new SecurityApiException("security_request_failed", "No se ha podido completar la solicitud de seguridad.")
            : new SecurityApiException(error.Code, error.Message);
    }

    private sealed record PairingRequest(string DeviceName);
    private sealed record ApiErrorResponse(string Code, string Message);
}
