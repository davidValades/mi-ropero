using System.Text.Json;
using Wardrobe.Contracts;
using Wardrobe.Web.Offline;
using Wardrobe.Web.Tests.Fakes;
using Xunit;

namespace Wardrobe.Web.Tests;

public sealed class LocalWardrobeStateTests
{
    [Fact]
    public void OlderRemoteResponseCannotRollbackKnownOutfitVersion()
    {
        var known = new OutfitSnapshot("O001", "Ya actualizado", ["W001", "W002", "W003"], false, 9);
        var current = LocalWardrobeState.Empty with { Cursor = 12, Outfits = new Dictionary<string, OutfitSnapshot> { [known.Id] = known } };
        var older = new SyncChange(10, SyncEntityKind.Outfit, known.Id, SyncOperationKind.Upsert, 7,
            DateTimeOffset.UtcNow, JsonSerializer.Serialize(known with { Name = "Anterior", Version = 7 }));

        var merged = LocalWardrobeState.ApplyRemote(current, [], new SyncPullResponse(10, [older]));

        Assert.Equal(12, merged.Cursor);
        Assert.Equal(9, merged.Outfits[known.Id].Version);
        Assert.Equal("Ya actualizado", merged.Outfits[known.Id].Name);
    }

    [Fact]
    public void PendingOutfitSurvivesOlderPullAndRetainsServerVersion()
    {
        var pending = WebFixtures.SavedOutfitOperation() with
        {
            PayloadJson = JsonSerializer.Serialize(new OutfitSnapshot("O001", "Última edición local", ["W001", "W002", "W003"], false, 2))
        };
        var current = LocalWardrobeState.Empty with { Outbox = [pending] };
        var remote = new SyncChange(10, SyncEntityKind.Outfit, "O001", SyncOperationKind.Upsert, 7,
            pending.ClientChangedAtUtc, JsonSerializer.Serialize(new OutfitSnapshot("O001", "Anterior", ["W001"], false, 7)));

        var merged = LocalWardrobeState.ApplyRemote(current, [], new SyncPullResponse(10, [remote]));

        Assert.Equal("Última edición local", merged.Outfits["O001"].Name);
        Assert.Equal(["W001", "W002", "W003"], merged.Outfits["O001"].ItemIds);
        Assert.Equal(7, merged.Outfits["O001"].Version);
        Assert.Equal([pending.OperationId], merged.Outbox.Select(operation => operation.OperationId));
    }

    [Fact]
    public void ReceiptDoesNotRemoveLaterSave()
    {
        var earlier = WebFixtures.SavedOutfitOperation();
        var later = earlier with
        {
            OperationId = Guid.Parse("22222222-2222-2222-2222-222222222222"),
            ClientChangedAtUtc = earlier.ClientChangedAtUtc.AddMilliseconds(1),
            PayloadJson = JsonSerializer.Serialize(new OutfitSnapshot("O001", "Posterior", ["W001", "W003"], false, 0))
        };
        var current = LocalWardrobeState.Empty with { Outbox = [earlier, later] };
        var pull = new SyncPullResponse(1, [new SyncChange(1, SyncEntityKind.Outfit, "O001", SyncOperationKind.Upsert,
            1, earlier.ClientChangedAtUtc, earlier.PayloadJson)]);

        var merged = LocalWardrobeState.ApplyRemote(current,
            [new SyncOperationReceipt(earlier.OperationId, SyncApplyStatus.Applied, 1, null)], pull);

        Assert.Equal([later.OperationId], merged.Outbox.Select(operation => operation.OperationId));
        Assert.Equal("Posterior", merged.Outfits["O001"].Name);
        Assert.Equal(1, merged.Outfits["O001"].Version);
    }

    [Fact]
    public void QueueChronologyDoesNotDependOnUuidOrder()
    {
        var earlier = WebFixtures.SavedOutfitOperation() with { OperationId = Guid.Parse("ffffffff-ffff-ffff-ffff-ffffffffffff") };
        var later = earlier with { OperationId = Guid.Parse("00000000-0000-0000-0000-000000000001"), ClientChangedAtUtc = earlier.ClientChangedAtUtc.AddMilliseconds(1) };

        var normalized = (LocalWardrobeState.Empty with { Outbox = [later, earlier] }).Normalize();

        Assert.Equal([earlier.OperationId, later.OperationId], normalized.Outbox.Select(operation => operation.OperationId));
    }

    [Fact]
    public async Task EnqueueThenReloadKeepsExactlyOneOperation()
    {
        var store = new FakeLocalWardrobeStore();
        var operation = WebFixtures.SavedOutfitOperation();

        await store.EnqueueAsync(operation, CancellationToken.None);
        await store.EnqueueAsync(operation, CancellationToken.None);

        Assert.Equal([operation], await store.GetOutboxAsync(CancellationToken.None));
    }

    [Fact]
    public async Task AppliedCursorNeverMovesBackward()
    {
        var store = new FakeLocalWardrobeStore();

        await store.MarkAppliedAsync([], 12, CancellationToken.None);
        await store.MarkAppliedAsync([], 5, CancellationToken.None);

        Assert.Equal(12, (await store.ReadAsync(CancellationToken.None)).Cursor);
    }
}
