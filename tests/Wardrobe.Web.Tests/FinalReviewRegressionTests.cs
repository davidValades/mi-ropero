using Wardrobe.Contracts;
using Wardrobe.Domain;
using Wardrobe.Web.Auth;
using Wardrobe.Web.Offline;
using Wardrobe.Web.State;
using Wardrobe.Web.Sync;
using Wardrobe.Web.Tests.Fakes;
using Xunit;

namespace Wardrobe.Web.Tests;

public sealed class FinalReviewRegressionTests
{
    [Fact]
    public async Task LaterSelectionDuringSaveRemainsDirtyAndUsesSameIdOnNextSave()
    {
        var store = await Store();
        var session = OutfitEditorSession.Open(await store.ReadAsync(default), "O001", OutfitEditMode.Edit);
        session.Name = "Primero";
        store.PauseNextWrite();
        var state = State(store);
        var saving = state.SaveOutfitAsync(session, default);
        await store.WaitForWriteAsync();
        session.Choose(CategoryGroup.Outerwear, "W007");
        session.Name = "Después";
        store.ResumeWrite();
        var saved = await saving;
        Assert.DoesNotContain("W007", saved.ItemIds);
        Assert.Equal("Después", session.Name);
        Assert.Contains("W007", session.IntendedIds);
        Assert.Equal("W007", session.Composer!.Selected(CategoryGroup.Outerwear)!.Id);
        Assert.True(session.IsDirty);
        var next = await state.SaveOutfitAsync(session, default);
        Assert.Equal(saved.Id, next.Id);
        Assert.Contains("W007", next.ItemIds);
        Assert.False(session.IsDirty);
    }

    [Fact]
    public async Task ReauthorizationRacingSavePreservesLatestOutfitAndOperation()
    {
        var store = await Store();
        var authentication = new WebAuthenticationState(new FakeWardrobeApiClient().WithSuccessfulSignIn(), new FakePasskeyBrowser(), store);
        store.PauseNextWrite();
        var authorizing = authentication.SignInAsync(default);
        await store.WaitForWriteAsync();
        var edit = OutfitEditorSession.Open(await store.ReadAsync(default), "O001", OutfitEditMode.Edit);
        edit.Name = "Guardado mientras autorizo";
        await State(store).SaveOutfitAsync(edit, default);
        var operationId = Assert.Single((await store.ReadAsync(default)).Outbox).OperationId;
        store.ResumeWrite();
        var identity = await authorizing;
        var latest = await store.ReadAsync(default);
        Assert.Equal(edit.Name, latest.Outfits["O001"].Name);
        var pending = Assert.Single(latest.Outbox);
        Assert.Equal(operationId, pending.OperationId);
        Assert.Equal(identity.DeviceId, pending.DeviceId);
        Assert.Equal(identity.DeviceId, latest.DeviceId);
    }

    [Fact]
    public async Task RecategorizedOptionalPieceCannotBeSilentlyOmitted()
    {
        var store = await Store();
        var session = OutfitEditorSession.Open(await store.ReadAsync(default), "O001", OutfitEditMode.Edit);
        session.Choose(CategoryGroup.Outerwear, "W007");
        await ChangeGarment(store, "W007", garment => garment with { Category = "Accesorio" });
        await Assert.ThrowsAsync<InvalidOperationException>(() => State(store).SaveOutfitAsync(session, default));
        Assert.Contains("W007", session.IntendedIds);
        Assert.Empty((await store.ReadAsync(default)).Outbox);
        Assert.Equal("Mi conjunto", (await store.ReadAsync(default)).Outfits["O001"].Name);
    }

    [Fact]
    public async Task FailedRecoveryCopyRemainsDirtyAndDoesNotCreateOutfit()
    {
        var store = await Store();
        var original = OutfitEditorSession.Open(await store.ReadAsync(default), "O001", OutfitEditMode.Edit);
        original.Name = "Mi borrador";
        var copy = original.CopyDraft();
        await ChangeGarment(store, "W003", garment => garment with { Availability = Availability.Laundry });
        await Assert.ThrowsAsync<InvalidOperationException>(() => State(store).SaveOutfitAsync(copy, default));
        Assert.True(copy.IsDirty);
        Assert.Equal("Mi borrador — copia", copy.Name);
        Assert.Single((await store.ReadAsync(default)).Outfits);
        Assert.Empty((await store.ReadAsync(default)).Outbox);
    }

    [Fact]
    public async Task NewlyUnavailableBaseExposesRepairWithoutLosingDraft()
    {
        var store = await Store();
        var state = State(store);
        var session = OutfitEditorSession.Open(await store.ReadAsync(default), "O001", OutfitEditMode.Edit);
        session.Name = "Nombre conservado";
        await ChangeGarment(store, "W001", garment => garment with { Availability = Availability.Laundry });
        await Assert.ThrowsAsync<InvalidOperationException>(() => state.SaveOutfitAsync(session, default));
        Assert.True(session.RequiresBaseRepair);
        Assert.Equal("Nombre conservado", session.Name);
        Assert.Contains("W001", session.IntendedIds);
        Assert.True(session.IsDirty);
        session.RepairBase("W004");
        var saved = await state.SaveOutfitAsync(session, default);
        Assert.Equal("O001", saved.Id);
        Assert.Equal(new[] { "W002", "W003", "W004" }, saved.ItemIds.Order());
    }

    [Fact]
    public void UnavailableHarmonyCannotClaimAnActiveStyle()
    {
        var local = WebFixtures.EditingWardrobe();
        local = local with { Garments = local.Garments.ToDictionary(pair => pair.Key, pair => pair.Value with { PrimaryColor = ColorFamily.White, Colors = "White" }) };
        var session = OutfitEditorSession.Create(local, "W002");
        var unavailable = session.Proposals.First(proposal => !proposal.StyleAvailable);
        var before = session.IntendedIds.ToArray();
        var active = session.ActiveStyle;
        Assert.False(session.ApplyStyle(unavailable.Intent));
        Assert.Equal(active, session.ActiveStyle);
        Assert.Equal(before, session.IntendedIds);
    }

    private static PwaWardrobeState State(ILocalWardrobeStore store) => new(store, new WebSyncClient(new FakeWardrobeApiClient(), store));
    private static async Task<PausingStore> Store()
    {
        var store = new PausingStore();
        await store.SaveSnapshotAsync(WebFixtures.EditingWardrobe(), default);
        return store;
    }
    private static async Task ChangeGarment(ILocalWardrobeStore store, string id, Func<GarmentSnapshot, GarmentSnapshot> change)
    {
        var local = await store.ReadAsync(default);
        var garments = new Dictionary<string, GarmentSnapshot>(local.Garments) { [id] = change(local.Garments[id]) };
        await store.SaveSnapshotAsync(local with { Garments = garments }, default);
    }

    private sealed class PausingStore : ILocalWardrobeStore
    {
        private readonly FakeLocalWardrobeStore _inner = new();
        private bool _pause;
        private readonly TaskCompletionSource _entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public void PauseNextWrite() => _pause = true;
        public Task WaitForWriteAsync() => _entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        public void ResumeWrite() => _release.TrySetResult();
        private async Task BeforeWrite(CancellationToken token)
        {
            if (!_pause) return;
            _pause = false; _entered.TrySetResult();
            await _release.Task.WaitAsync(token);
        }
        public Task<LocalWardrobeState> ReadAsync(CancellationToken token) => _inner.ReadAsync(token);
        public async Task SaveSnapshotAsync(LocalWardrobeState next, CancellationToken token) { await BeforeWrite(token); await _inner.SaveSnapshotAsync(next, token); }
        public async Task<bool> TrySaveSnapshotAsync(LocalWardrobeState expected, LocalWardrobeState next, CancellationToken token) { await BeforeWrite(token); return await _inner.TrySaveSnapshotAsync(expected, next, token); }
        public Task EnqueueAsync(SyncOperation operation, CancellationToken token) => _inner.EnqueueAsync(operation, token);
        public Task<IReadOnlyList<SyncOperation>> GetOutboxAsync(CancellationToken token) => _inner.GetOutboxAsync(token);
        public Task MarkAppliedAsync(IEnumerable<Guid> ids, long cursor, CancellationToken token) => _inner.MarkAppliedAsync(ids, cursor, token);
        public Task ApplyRemoteAsync(IReadOnlyList<SyncOperationReceipt> receipts, SyncPullResponse pull, CancellationToken token) => _inner.ApplyRemoteAsync(receipts, pull, token);
        public Task ClearForSignOutAsync(CancellationToken token) => _inner.ClearForSignOutAsync(token);
    }
}
