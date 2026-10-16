using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Wardrobe.Contracts;

namespace Wardrobe.DesktopSync;

public sealed class CloudWardrobeClient : ICloudWardrobeClient
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly HttpClient _http;
    private readonly string _deviceToken;
    private int _brandProtocol;
    private int _recommendationProtocol;

    public CloudWardrobeClient(HttpClient http, string deviceToken)
    {
        _http = http ?? throw new ArgumentNullException(nameof(http));
        if (string.IsNullOrWhiteSpace(deviceToken))
            throw new ArgumentException("La credencial del dispositivo es obligatoria.", nameof(deviceToken));
        _deviceToken = deviceToken;
    }

    public async Task<SyncCapabilities> GetCapabilitiesAsync(CancellationToken cancellationToken)
    {
        using var request = CreateRequest(HttpMethod.Get, "health");
        using var response = await _http.SendAsync(request, cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        var capabilities = await response.Content.ReadFromJsonAsync<SyncCapabilities>(Json, cancellationToken)
            ?? new SyncCapabilities(1, 0);
        _brandProtocol = capabilities.BrandCatalogProtocol;
        _recommendationProtocol = capabilities.RecommendationProtocol;
        return capabilities;
    }

    public async Task<BrandCatalogSnapshot> GetBrandsAsync(CancellationToken cancellationToken)
    {
        using var request = CreateRequest(HttpMethod.Get, "api/brands");
        using var response = await _http.SendAsync(request, cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        return await response.Content.ReadFromJsonAsync<BrandCatalogSnapshot>(Json, cancellationToken)
            ?? throw new InvalidDataException("Falta el catálogo de marcas.");
    }

    public async Task<OutfitPreferenceCatalogSnapshot> GetOutfitPreferencesAsync(CancellationToken cancellationToken)
    {
        using var request = CreateRequest(HttpMethod.Get, "api/outfit-preferences");
        using var response = await _http.SendAsync(request, cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        return await response.Content.ReadFromJsonAsync<OutfitPreferenceCatalogSnapshot>(Json, cancellationToken)
            ?? throw new InvalidDataException("Faltan las preferencias del armario.");
    }

    public async Task UploadIfMissingAsync(DesktopMediaUpload upload, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(upload);
        using var request = CreateRequest(HttpMethod.Put, $"api/media/{upload.Sha256}");
        var content = new StreamContent(upload.Content);
        content.Headers.ContentType = MediaTypeHeaderValue.Parse(upload.ContentType);
        request.Content = content;
        using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
    }

    public async Task<IReadOnlyList<SyncOperationReceipt>> PushAsync(SyncPushRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        using var message = CreateRequest(HttpMethod.Post, "api/sync/push");
        message.Content = JsonContent.Create(request, options: Json);
        using var response = await _http.SendAsync(message, cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        return await response.Content.ReadFromJsonAsync<List<SyncOperationReceipt>>(Json, cancellationToken)
            ?? throw new InvalidDataException("La API devolvió una respuesta de sincronización incompleta.");
    }

    public async Task<SyncPullResponse> PullAsync(long afterRevision, CancellationToken cancellationToken)
    {
        if (afterRevision < 0) throw new ArgumentOutOfRangeException(nameof(afterRevision));
        using var request = CreateRequest(HttpMethod.Get, $"api/sync/pull?after={afterRevision}&brandCatalogProtocol={_brandProtocol}&recommendationProtocol={_recommendationProtocol}");
        using var response = await _http.SendAsync(request, cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        return await response.Content.ReadFromJsonAsync<SyncPullResponse>(Json, cancellationToken)
            ?? throw new InvalidDataException("La API devolvió un catálogo incompleto.");
    }

    private HttpRequestMessage CreateRequest(HttpMethod method, string requestUri)
    {
        var request = new HttpRequestMessage(method, requestUri);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _deviceToken);
        return request;
    }

    private static async Task EnsureSuccessAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        if (response.IsSuccessStatusCode) return;
        var error = await response.Content.ReadFromJsonAsync<ApiErrorResponse>(Json, cancellationToken);
        throw error is null
            ? new DesktopSyncApiException("sync_request_failed", "No se ha podido sincronizar el armario.")
            : new DesktopSyncApiException(error.Code, error.Message);
    }

    private sealed record ApiErrorResponse(string Code, string Message);
}
