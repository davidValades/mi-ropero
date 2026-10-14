using System.Text.Json;
using System.Text.Json.Nodes;
using Wardrobe.Contracts;
using Wardrobe.Web.Offline;
using Wardrobe.Web.Sync;
using Wardrobe.Web.Tests.Fakes;
using Xunit;

namespace Wardrobe.Web.Tests;

public sealed class BrandOfflineSyncTests
{
    private static readonly JsonSerializerOptions Json = JsonSerializerOptions.Web;
    private static BrandSnapshot Brand(Guid? id = null, long version = 1) => new(id ?? Guid.NewGuid(), "Scalpers", "scalpers", ["Scalpers Co."], version);

    [Theory]
    [InlineData(true, SyncOperationKind.Upsert)]
    [InlineData(false, SyncOperationKind.Upsert)]
    [InlineData(true, SyncOperationKind.Delete)]
    [InlineData(false, SyncOperationKind.Delete)]
    [InlineData(true, SyncOperationKind.Restore)]
    [InlineData(false, SyncOperationKind.Restore)]
    public void ReconciliationDoesNotRewriteUnrelatedLegacyQueue(bool camel, SyncOperationKind kind)
    {
        var template = WebFixtures.OutfitReadyWardrobe().Garments["W001"] with { IsDeleted = kind == SyncOperationKind.Delete };
        var node = JsonSerializer.SerializeToNode(template, camel ? Json : new JsonSerializerOptions())!.AsObject();
        node.Remove(camel ? "styleProfile" : "StyleProfile");
        node.Remove(camel ? "brandId" : "BrandId");
        node.Remove(camel ? "brandSelectionProtocol" : "BrandSelectionProtocol");
        node["futureField"] = new JsonObject { ["value"] = "retained" };
        var raw = node.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
        var op = new SyncOperation(Guid.NewGuid(), Guid.NewGuid(), SyncEntityKind.Garment, template.Id, kind,
            0, DateTimeOffset.UtcNow, raw);
        var before = LocalWardrobeState.Empty with { DeviceId = op.DeviceId, Outbox = [op],
            Garments = new Dictionary<string, GarmentSnapshot> { [template.Id] = template } };
        var after = LocalWardrobeState.ApplyRemote(before, [], new(0, []));
        Assert.Equal(op, Assert.Single(after.Outbox));
        Assert.Equal(raw, after.Outbox[0].PayloadJson);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void CanonicalRemapPreservesLegacyPayloadShape(bool camel)
    {
        var alias = Guid.NewGuid(); var canonical = Brand(); var device = Guid.NewGuid();
        var create = new SyncOperation(Guid.NewGuid(), device, SyncEntityKind.Brand, alias.ToString("D"),
            SyncOperationKind.Upsert, 0, DateTimeOffset.UtcNow,
            JsonSerializer.Serialize(new BrandWriteSnapshot(canonical with { Id = alias, Version = 0 }), Json));
        var garment = WebFixtures.OutfitReadyWardrobe().Garments["W001"] with { BrandId = alias,
            Brand = "Scalpers Co.", BrandSelectionProtocol = 1 };
        var beforeJson = JsonSerializer.SerializeToNode(garment, camel ? Json : new JsonSerializerOptions())!.AsObject();
        beforeJson.Remove(camel ? "styleProfile" : "StyleProfile");
        beforeJson["futureField"] = new JsonObject { ["value"] = "retained" };
        var edit = create with { OperationId = Guid.NewGuid(), EntityKind = SyncEntityKind.Garment,
            EntityId = garment.Id, PayloadJson = beforeJson.ToJsonString() };
        var before = LocalWardrobeState.Empty with { DeviceId = device, Outbox = [create, edit],
            Garments = new Dictionary<string, GarmentSnapshot> { [garment.Id] = garment } };
        var after = LocalWardrobeState.ApplyRemote(before,
            [new(create.OperationId, SyncApplyStatus.Applied, 5, null, new(canonical.Id, canonical.DisplayName))],
            new(5, [new(5, SyncEntityKind.Brand, canonical.Id.ToString("D"), SyncOperationKind.Upsert, 1,
                create.ClientChangedAtUtc, JsonSerializer.Serialize(canonical, Json))]));
        var pending = Assert.Single(after.Outbox);
        Assert.Equal(edit.OperationId, pending.OperationId);
        var actual = JsonNode.Parse(pending.PayloadJson)!.AsObject();
        Assert.Equal(beforeJson.Count, actual.Count);
        Assert.False(actual.ContainsKey(camel ? "styleProfile" : "StyleProfile"));
        Assert.Equal(canonical.Id, actual[camel ? "brandId" : "BrandId"]!.GetValue<Guid>());
        Assert.Equal("Scalpers", actual[camel ? "brand" : "Brand"]!.GetValue<string>());
        foreach (var property in beforeJson.Where(p => !p.Key.Equals("Brand", StringComparison.OrdinalIgnoreCase)
            && !p.Key.Equals("BrandId", StringComparison.OrdinalIgnoreCase)))
            Assert.True(JsonNode.DeepEquals(property.Value, actual[property.Key]), property.Key);
    }

    [Fact]
    public async Task LegacyStateHasEmptyBrandsWithoutResettingCursor()
    {
        var wire = JsonSerializer.SerializeToNode(LocalWardrobeState.Empty with { Cursor = 42 }, Json)!.AsObject();
        wire.Remove("brands"); wire.Remove("brandCatalogInitialized"); wire.Remove("brandCatalogRevision");
        var javascript = new SerializedLocalStoreJavascript();
        await javascript.InvokeAsync<object>("saveSnapshot", [wire.ToJsonString(Json), "[]"]);
        await using var store = new IndexedDbWardrobeStore(javascript);
        var state = await store.ReadAsync(default);
        Assert.Empty(state.Brands); Assert.Equal(42, state.Cursor); Assert.False(state.BrandCatalogInitialized);
    }

    [Fact]
    public async Task BrandCatalogSurvivesSerializedLocalReload()
    {
        var javascript = new SerializedLocalStoreJavascript(); var brand = Brand();
        await using (var store = new IndexedDbWardrobeStore(javascript))
            await store.SaveSnapshotAsync((LocalWardrobeState.Empty with { Cursor = 42 }).WithBrandCatalog(new(70, [brand])), default);
        await using var reload = new IndexedDbWardrobeStore(javascript);
        var saved = await reload.ReadAsync(default);
        Assert.Equal(brand.Id, Assert.Single(saved.Brands).Key);
        Assert.True(saved.BrandCatalogInitialized); Assert.Equal(70, saved.BrandCatalogRevision); Assert.Equal(42, saved.Cursor);
    }

    [Fact]
    public async Task UpgradedCursorLoadsCatalogWithoutSkippingGarmentChanges()
    {
        var store = new FakeLocalWardrobeStore(); var device = Guid.NewGuid(); var brand = Brand();
        await store.SaveSnapshotAsync(LocalWardrobeState.Empty with { Cursor = 42, DeviceId = device }, default);
        var api = new BrandApi { Catalog = new(70, [brand]), Pull = new(42, []) };
        var result = await new WebSyncClient(api, store).SynchronizeAsync(default);
        Assert.Equal(SyncStatus.Synchronized, result);
        var saved = await store.ReadAsync(default);
        Assert.True(saved.BrandCatalogInitialized); Assert.Equal(42, saved.Cursor);
        Assert.Equal(70, saved.BrandCatalogRevision); Assert.Equal(brand.Id, Assert.Single(saved.Brands).Key);
        Assert.Equal(42, api.PulledAfter);
    }

    [Fact]
    public void ReceiptRemapsUnsentDependentGarmentWithoutLosingOperationIdentity()
    {
        var alias = Guid.NewGuid(); var canonical = Brand();
        var device = Guid.NewGuid();
        var create = new SyncOperation(Guid.NewGuid(), device, SyncEntityKind.Brand, alias.ToString("D"), SyncOperationKind.Upsert,
            0, DateTimeOffset.UtcNow, JsonSerializer.Serialize(new BrandWriteSnapshot(canonical with { Id = alias }), Json));
        var template = WebFixtures.OutfitReadyWardrobe().Garments["W001"];
        var garment = template with { Brand = "Scalpers Co.", BrandId = alias, BrandSelectionProtocol = 1 };
        var edit = create with { OperationId = Guid.NewGuid(), EntityKind = SyncEntityKind.Garment,
            EntityId = garment.Id, ClientChangedAtUtc = create.ClientChangedAtUtc.AddSeconds(1), PayloadJson = JsonSerializer.Serialize(garment, Json) };
        var current = LocalWardrobeState.Empty with { DeviceId = device, Brands = new Dictionary<Guid,BrandSnapshot> { [alias] = canonical with { Id = alias, Version = 0 } },
            Garments = new Dictionary<string,GarmentSnapshot> { [garment.Id] = garment }, Outbox = [create, edit] };
        var result = LocalWardrobeState.ApplyRemote(current,
            [new(create.OperationId, SyncApplyStatus.Applied, 5, null, new(canonical.Id, canonical.DisplayName))],
            new(5, [new(5, SyncEntityKind.Brand, canonical.Id.ToString("D"), SyncOperationKind.Upsert, 1, create.ClientChangedAtUtc, JsonSerializer.Serialize(canonical, Json))]));
        var pending = Assert.Single(result.Outbox);
        Assert.Equal(edit.OperationId, pending.OperationId);
        Assert.Equal(canonical.Id, JsonSerializer.Deserialize<GarmentSnapshot>(pending.PayloadJson, Json)!.BrandId);
        Assert.Equal(canonical.Id, result.Garments[garment.Id].BrandId);
        Assert.Equal(garment.Photos, result.Garments[garment.Id].Photos);
    }

    [Fact]
    public async Task CatalogFailurePreservesOutboxAndOlderServerDoesNotReceiveBrands()
    {
        var store = new FakeLocalWardrobeStore(); var brand = Brand();
        var operation = new SyncOperation(Guid.NewGuid(), Guid.NewGuid(), SyncEntityKind.Brand, brand.Id.ToString("D"),
            SyncOperationKind.Upsert, 0, DateTimeOffset.UtcNow, JsonSerializer.Serialize(new BrandWriteSnapshot(brand), Json));
        await store.SaveSnapshotAsync(LocalWardrobeState.Empty with { DeviceId = operation.DeviceId, Outbox = [operation] }, default);
        var old = new BrandApi { Protocol = 0 };
        Assert.Equal(SyncStatus.CompatibilityRequired, await new WebSyncClient(old, store).SynchronizeAsync(default));
        Assert.False(old.Pushed); Assert.Single((await store.ReadAsync(default)).Outbox);
        var unavailable = new BrandApi { FailCatalog = true };
        Assert.Equal(SyncStatus.OfflineWithPendingChanges, await new WebSyncClient(unavailable, store).SynchronizeAsync(default));
        Assert.False(unavailable.Pushed); Assert.Single((await store.ReadAsync(default)).Outbox);
    }

    private sealed class BrandApi : IWardrobeApiClient
    {
        public int Protocol { get; init; } = 1;
        public bool FailCatalog { get; init; }
        public BrandCatalogSnapshot Catalog { get; init; } = new(0, []);
        public SyncPullResponse Pull { get; init; } = new(0, []);
        public long PulledAfter { get; private set; }
        public bool Pushed { get; private set; }
        public Task<SyncCapabilities> GetCapabilitiesAsync(CancellationToken ct) => Task.FromResult(new SyncCapabilities(1, 2) { BrandCatalogProtocol = Protocol });
        public Task<BrandCatalogSnapshot> GetBrandsAsync(CancellationToken ct) => FailCatalog ? throw new HttpRequestException("Offline") : Task.FromResult(Catalog);
        public Task<IReadOnlyList<SyncOperationReceipt>> PushAsync(SyncPushRequest request, CancellationToken ct)
        { Pushed = true; return Task.FromResult<IReadOnlyList<SyncOperationReceipt>>([]); }
        public Task<SyncPullResponse> PullAsync(long afterRevision, CancellationToken ct)
        { PulledAfter = afterRevision; return Task.FromResult(Pull); }
    }
}
