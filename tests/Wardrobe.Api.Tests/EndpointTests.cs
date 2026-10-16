using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using Wardrobe.Api.Identity;
using Wardrobe.Api.Storage;
using Wardrobe.Contracts;
using Xunit;

namespace Wardrobe.Api.Tests;

public sealed class EndpointTests(ApiFactory factory) : IClassFixture<ApiFactory>, IAsyncLifetime
{
    public async Task InitializeAsync() => await factory.ResetDatabaseAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task OutfitPreferencesRequireDeviceSession()
    {
        using var client = factory.CreateClient();
        var response = await client.GetAsync("/api/outfit-preferences");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("device_session_required", (await response.Content.ReadFromJsonAsync<EndpointError>())!.Code);
    }

    [Fact]
    public async Task OutfitPreferencesHttpCatalogNeverReturnsAnotherOwnersReaction()
    {
        var owner = Guid.NewGuid(); var device = Guid.NewGuid();
        await factory.SeedDeviceSessionAsync(owner, device, "preference-owner-token");
        await factory.SeedDeviceSessionAsync(Guid.NewGuid(), Guid.NewGuid(), "preference-other-token", singletonKey: 2);
        using var client = CreateAuthorizedClient("preference-owner-token");
        var garment = SyncFixtures.GarmentOperation(device);
        var created = await client.PostAsJsonAsync("/api/sync/push", new SyncPushRequest([garment]));
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        var key = Wardrobe.Domain.OutfitPreferenceKey.Create([garment.EntityId]);
        var value = new OutfitPreferenceSnapshot(key, [garment.EntityId], Wardrobe.Domain.OutfitPreferenceValue.Like, false, 0);
        var operation = new SyncOperation(Guid.NewGuid(), device, SyncEntityKind.OutfitPreference, key,
            SyncOperationKind.Upsert, 0, DateTimeOffset.UtcNow, System.Text.Json.JsonSerializer.Serialize(value));
        var response = await client.PostAsJsonAsync("/api/sync/push", new SyncPushRequest([operation]) { RecommendationProtocol = 1 });
        response.EnsureSuccessStatusCode();
        Assert.Equal(SyncApplyStatus.Applied, (await response.Content.ReadFromJsonAsync<List<SyncOperationReceipt>>())!.Single().Status);
        var mine = await client.GetFromJsonAsync<OutfitPreferenceCatalogSnapshot>("/api/outfit-preferences");
        Assert.Equal(key, Assert.Single(mine!.Preferences).Key);
        using var other = CreateAuthorizedClient("preference-other-token");
        var foreign = await other.GetFromJsonAsync<OutfitPreferenceCatalogSnapshot>("/api/outfit-preferences");
        Assert.Empty(foreign!.Preferences);
        Assert.Equal(0, foreign.Revision);
    }

    [Fact]
    public async Task PushWithoutADeviceSessionReturnsAStableJson401()
    {
        using var client = factory.CreateClient();

        var response = await client.PostAsJsonAsync("/api/sync/push", new SyncPushRequest([SyncFixtures.GarmentOperation(Guid.NewGuid())]));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        var error = await response.Content.ReadFromJsonAsync<EndpointError>();
        Assert.NotNull(error);
        Assert.Equal("device_session_required", error.Code);
        Assert.False(string.IsNullOrWhiteSpace(error.Message));
    }

    [Fact]
    public async Task AuthorizedPushIsIdempotent()
    {
        var ownerId = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
        var deviceId = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");
        const string token = "owner-device-token";
        await factory.SeedDeviceSessionAsync(ownerId, deviceId, token);
        using var client = CreateAuthorizedClient(token);
        var request = new SyncPushRequest([SyncFixtures.GarmentOperation(deviceId)]);

        var firstResponse = await client.PostAsJsonAsync("/api/sync/push", request);
        var secondResponse = await client.PostAsJsonAsync("/api/sync/push", request);

        Assert.True(firstResponse.IsSuccessStatusCode, await firstResponse.Content.ReadAsStringAsync());
        Assert.True(secondResponse.IsSuccessStatusCode, await secondResponse.Content.ReadAsStringAsync());
        var first = await firstResponse.Content.ReadFromJsonAsync<List<SyncOperationReceipt>>();
        var second = await secondResponse.Content.ReadFromJsonAsync<List<SyncOperationReceipt>>();
        Assert.NotNull(first);
        Assert.NotNull(second);
        Assert.Equal(first.Single().ServerRevision, second.Single().ServerRevision);
    }

    [Fact]
    public async Task MediaIsReturnedOnlyToItsOwner()
    {
        var ownerId = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
        var otherOwnerId = Guid.Parse("cccccccc-cccc-cccc-cccc-cccccccccccc");
        var ownerDeviceId = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");
        var otherDeviceId = Guid.Parse("dddddddd-dddd-dddd-dddd-dddddddddddd");
        var bytes = "imagen privada"u8.ToArray();
        var sha256 = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
        await factory.SeedDeviceSessionAsync(ownerId, ownerDeviceId, "owner-token");
        await factory.SeedDeviceSessionAsync(otherOwnerId, otherDeviceId, "other-token", singletonKey: 2);
        await factory.SeedMediaAsync(ownerId, sha256, bytes);

        using var ownerClient = CreateAuthorizedClient("owner-token");
        using var otherClient = CreateAuthorizedClient("other-token");
        var ownerResponse = await ownerClient.GetAsync("/api/media/" + sha256);
        var otherResponse = await otherClient.GetAsync("/api/media/" + sha256);

        Assert.Equal(HttpStatusCode.OK, ownerResponse.StatusCode);
        Assert.Equal(bytes, await ownerResponse.Content.ReadAsByteArrayAsync());
        Assert.Equal(HttpStatusCode.NotFound, otherResponse.StatusCode);
    }

    [Fact]
    public async Task MediaUploadCreatesPrivateMetadataAndCanBeReadBack()
    {
        var ownerId = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
        var deviceId = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");
        var bytes = "foto subida"u8.ToArray();
        var sha256 = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
        await factory.SeedDeviceSessionAsync(ownerId, deviceId, "owner-token");
        using var client = CreateAuthorizedClient("owner-token");
        using var upload = new HttpRequestMessage(HttpMethod.Put, "/api/media/" + sha256)
        {
            Content = new ByteArrayContent(bytes)
        };
        upload.Content.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");

        var uploadResponse = await client.SendAsync(upload);
        var downloadResponse = await client.GetAsync("/api/media/" + sha256);

        Assert.Equal(HttpStatusCode.NoContent, uploadResponse.StatusCode);
        Assert.Equal(HttpStatusCode.OK, downloadResponse.StatusCode);
        Assert.Equal(bytes, await downloadResponse.Content.ReadAsByteArrayAsync());
    }

    [Fact]
    public async Task MediaUploadWithAnIncorrectChecksumDoesNotCreateAReadableObject()
    {
        var ownerId = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
        var deviceId = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");
        const string claimedSha256 = "0000000000000000000000000000000000000000000000000000000000000000";
        await factory.SeedDeviceSessionAsync(ownerId, deviceId, "owner-token");
        using var client = CreateAuthorizedClient("owner-token");
        using var upload = new HttpRequestMessage(HttpMethod.Put, "/api/media/" + claimedSha256)
        {
            Content = new ByteArrayContent("contenido-diferente"u8.ToArray())
        };
        upload.Content.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");

        var uploadResponse = await client.SendAsync(upload);
        var downloadResponse = await client.GetAsync("/api/media/" + claimedSha256);

        Assert.Equal(HttpStatusCode.BadRequest, uploadResponse.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, downloadResponse.StatusCode);
    }

    [Fact]
    public async Task OwnerCanRevokeOnlyTheirRegisteredDevice()
    {
        var ownerId = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
        var ownerDeviceId = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");
        var otherOwnerId = Guid.Parse("cccccccc-cccc-cccc-cccc-cccccccccccc");
        var otherDeviceId = Guid.Parse("dddddddd-dddd-dddd-dddd-dddddddddddd");
        await factory.SeedDeviceSessionAsync(ownerId, ownerDeviceId, "owner-token");
        await factory.SeedDeviceSessionAsync(otherOwnerId, otherDeviceId, "other-token", singletonKey: 2);
        using var client = CreateAuthorizedClient("owner-token");

        var foreignResponse = await client.DeleteAsync("/api/devices/" + otherDeviceId);
        var ownResponse = await client.DeleteAsync("/api/devices/" + ownerDeviceId);
        var postRevocation = await client.GetAsync("/api/devices");

        Assert.Equal(HttpStatusCode.NotFound, foreignResponse.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, ownResponse.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, postRevocation.StatusCode);
    }

    [Fact]
    public async Task AuthenticationBeginIsAvailableWithoutAnExistingSession()
    {
        using var client = factory.CreateClient();

        var response = await client.PostAsync("/api/auth/begin", null);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var ceremony = await response.Content.ReadFromJsonAsync<PasskeyCeremony>();
        Assert.NotNull(ceremony);
        Assert.False(string.IsNullOrWhiteSpace(ceremony.CeremonyId));
        Assert.Contains("challenge", ceremony.PublicKeyOptionsJson, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task SameOriginHostServesThePwaShellAndPreservesApiErrors()
    {
        using var client = factory.CreateClient();

        var shell = await client.GetAsync("/");
        var runtime = await client.GetAsync("/_framework/blazor.webassembly.js");
        var missingApi = await client.GetAsync("/api/no-existe");

        Assert.Equal(HttpStatusCode.OK, shell.StatusCode);
        Assert.Contains("Mi Ropero", await shell.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.OK, runtime.StatusCode);
        Assert.Equal("text/javascript", runtime.Content.Headers.ContentType?.MediaType);
        Assert.Equal(HttpStatusCode.NotFound, missingApi.StatusCode);
        var error = await missingApi.Content.ReadFromJsonAsync<EndpointError>();
        Assert.NotNull(error);
        Assert.Equal("endpoint_not_found", error.Code);
    }

    private HttpClient CreateAuthorizedClient(string token)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    private sealed record EndpointError(string Code, string Message);
}
