using System.Text.Json;
using Wardrobe.Contracts;
using Wardrobe.Domain;
using Wardrobe.Web.Offline;
using Wardrobe.Web.State;
using Xunit;

namespace Wardrobe.Api.Tests;

public sealed class BrandLegacyCompatibilityTests
{
    private static readonly JsonSerializerOptions Json = JsonSerializerOptions.Web;
    private static readonly DateTimeOffset Now = new(2026, 10, 14, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task LegacyQueuedMetadataPreservesRemoteStyleDuringBrandReconciliation()
    {
        await using var h = await Fakes.GarmentSyncHarness.CreateAsync(Now);
        var create = SyncFixtures.GarmentOperation(h.DeviceId, changedAt: Now);
        var garment = JsonSerializer.Deserialize<GarmentSnapshot>(create.PayloadJson, Json)! with { StyleProfile = GarmentStyleProfile.SmartCasual };
        create = create with { PayloadJson = JsonSerializer.Serialize(garment, Json) };
        Assert.Equal(SyncApplyStatus.Applied, Assert.Single(await h.Service.PushAsync(h.OwnerId, h.DeviceId, new([create]), default)).Status);
        var legacy = JsonSerializer.SerializeToNode(garment with { Size = "XL" }, Json)!.AsObject();
        legacy.Remove("styleProfile"); legacy.Remove("brandId"); legacy.Remove("brandSelectionProtocol");
        var edit = create with { OperationId = Guid.NewGuid(), BaseVersion = 1, ClientChangedAtUtc = Now.AddMinutes(1), PayloadJson = legacy.ToJsonString() };
        var local = LocalWardrobeState.Empty with { DeviceId = h.DeviceId, Outbox = [edit],
            Garments = new Dictionary<string, GarmentSnapshot> { [garment.Id] = garment } };
        var reconciled = LocalWardrobeState.ApplyRemote(local, [], new(1, []));
        Assert.Equal(SyncApplyStatus.Applied, Assert.Single(await h.Service.PushAsync(h.OwnerId, h.DeviceId, new(reconciled.Outbox), default)).Status);
        var saved = JsonSerializer.Deserialize<GarmentSnapshot>(h.Db.EntityStates.Single().PayloadJson, Json)!;
        Assert.Equal("XL", saved.Size);
        Assert.Equal(GarmentStyleProfile.SmartCasual, saved.StyleProfile);
    }

    [Fact]
    public async Task ManualEditorCanChangeAndClearMigratedBrandWithoutReverting()
    {
        await using var h = await Fakes.GarmentSyncHarness.CreateAsync(Now);
        var create = SyncFixtures.GarmentOperation(h.DeviceId, changedAt: Now);
        var garment = JsonSerializer.Deserialize<GarmentSnapshot>(create.PayloadJson, Json)! with { Brand = "Scalpers",
            BrandId = Guid.Parse("ed901001-a714-4000-8000-000000000003"), BrandSelectionProtocol = 1 };
        create = create with { PayloadJson = JsonSerializer.Serialize(garment, Json) };
        Assert.Equal(SyncApplyStatus.Applied, Assert.Single(await h.Service.PushAsync(h.OwnerId, h.DeviceId, new([create]), default)).Status);
        var editor = GarmentEditorSession.Open(garment);
        editor.Update(editor.Values with { Brand = "Zara" });
        var change = create with { OperationId = Guid.NewGuid(), BaseVersion = 1, ClientChangedAtUtc = Now.AddMinutes(1),
            PayloadJson = JsonSerializer.Serialize(editor.CaptureForSave(2026), Json) };
        Assert.Equal(SyncApplyStatus.Applied, Assert.Single(await h.Service.PushAsync(h.OwnerId, h.DeviceId, new([change]), default)).Status);
        var changed = JsonSerializer.Deserialize<GarmentSnapshot>(h.Db.EntityStates.Single().PayloadJson, Json)!;
        Assert.Equal("Zara", changed.Brand);
        Assert.Equal(Guid.Parse("ed901001-a714-4000-8000-000000000001"), changed.BrandId);
        var clearEditor = GarmentEditorSession.Open(changed);
        clearEditor.Update(clearEditor.Values with { Brand = "" });
        var clear = change with { OperationId = Guid.NewGuid(), BaseVersion = 2, ClientChangedAtUtc = Now.AddMinutes(2),
            PayloadJson = JsonSerializer.Serialize(clearEditor.CaptureForSave(2026), Json) };
        Assert.Equal(SyncApplyStatus.Applied, Assert.Single(await h.Service.PushAsync(h.OwnerId, h.DeviceId, new([clear]), default)).Status);
        var cleared = JsonSerializer.Deserialize<GarmentSnapshot>(h.Db.EntityStates.Single().PayloadJson, Json)!;
        Assert.Null(cleared.Brand); Assert.Null(cleared.BrandId);
        Assert.Equal("L", cleared.Size); Assert.Equal(49.95m, cleared.Price);
    }
}
