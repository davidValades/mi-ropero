using System.Net.Http.Json;
using System.Text.Json;
using Wardrobe.Contracts;

namespace Wardrobe.Web.Sync;

public sealed class HttpWardrobeApiClient(HttpClient http) : IWardrobeApiClient
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private int _brandProtocol;
    private int _recommendationProtocol;

    public async Task<SyncCapabilities> GetCapabilitiesAsync(CancellationToken cancellationToken)
    {
        using var response = await http.GetAsync("/health", cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        var capabilities = await response.Content.ReadFromJsonAsync<SyncCapabilities>(Json, cancellationToken)
            ?? new SyncCapabilities(0, 0);
        _brandProtocol = capabilities.BrandCatalogProtocol;
        _recommendationProtocol = capabilities.RecommendationProtocol;
        return capabilities;
    }

    public async Task<BrandCatalogSnapshot> GetBrandsAsync(CancellationToken cancellationToken)
    {
        using var response = await http.GetAsync("/api/brands", cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        return await response.Content.ReadFromJsonAsync<BrandCatalogSnapshot>(Json, cancellationToken)
            ?? throw new InvalidDataException("Falta el catálogo de marcas.");
    }

    public async Task<OutfitPreferenceCatalogSnapshot> GetOutfitPreferencesAsync(CancellationToken cancellationToken)
    {
        using var response = await http.GetAsync("/api/outfit-preferences", cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        return await response.Content.ReadFromJsonAsync<OutfitPreferenceCatalogSnapshot>(Json, cancellationToken)
            ?? throw new InvalidDataException("Faltan las preferencias del armario.");
    }

    public async Task<IReadOnlyList<SyncOperationReceipt>> PushAsync(SyncPushRequest request, CancellationToken cancellationToken)
    {
        using var response = await http.PostAsJsonAsync("/api/sync/push", request, Json, cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        return await response.Content.ReadFromJsonAsync<List<SyncOperationReceipt>>(Json, cancellationToken)
            ?? throw new InvalidDataException("La API devolvió una respuesta de sincronización incompleta.");
    }

    public async Task<SyncPullResponse> PullAsync(long afterRevision, CancellationToken cancellationToken)
    {
        using var response = await http.GetAsync($"/api/sync/pull?after={afterRevision}&brandCatalogProtocol={_brandProtocol}&recommendationProtocol={_recommendationProtocol}", cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        return await response.Content.ReadFromJsonAsync<SyncPullResponse>(Json, cancellationToken)
            ?? throw new InvalidDataException("La API devolvió un catálogo incompleto.");
    }

    private static async Task EnsureSuccessAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        if (response.IsSuccessStatusCode)
            return;

        ApiErrorResponse? error = null;
        // A sleeping/unavailable host or proxy may return HTML or plain text, not the API contract.
        try { error = await response.Content.ReadFromJsonAsync<ApiErrorResponse>(Json, cancellationToken); }
        catch (JsonException) { }
        throw error is null || string.IsNullOrWhiteSpace(error.Code)
            ? new SyncApiException("sync_request_failed", "No se ha podido sincronizar el armario.")
            : new SyncApiException(error.Code, error.Message);
    }

    private sealed record ApiErrorResponse(string Code, string Message);
}
