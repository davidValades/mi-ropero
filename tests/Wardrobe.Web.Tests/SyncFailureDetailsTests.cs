using System.Text.Json;
using Wardrobe.Contracts;
using Wardrobe.Web.Offline;
using Wardrobe.Web.State;
using Wardrobe.Web.Sync;
using Wardrobe.Web.Tests.Fakes;
using Xunit;

namespace Wardrobe.Web.Tests;

public sealed class SyncFailureDetailsTests
{
    [Theory]
    [InlineData("api", SyncStatus.Failed, "sync_request_failed")]
    [InlineData("network", SyncStatus.OfflineWithPendingChanges, "connection_unavailable")]
    [InlineData("json", SyncStatus.Failed, "invalid_sync_data")]
    public async Task FailedPullKeepsPendingOperationsAndIdentifiesTheDownloadStep(string failure, SyncStatus status, string code)
    {
        var store = new FakeLocalWardrobeStore();
        var operation = WebFixtures.SavedOutfitOperation();
        await store.SaveSnapshotAsync(LocalWardrobeState.Empty with { DeviceId = operation.DeviceId, Outbox = [operation] }, default);
        var api = new ScriptedWardrobeApiClient { OnPull = (_, _) => throw failure switch
        {
            "api" => new SyncApiException("unexpected_server_code", "PRIVATE_SERVER_DETAIL"),
            "network" => new HttpRequestException("PRIVATE_NETWORK_DETAIL"),
            _ => new JsonException("PRIVATE_JSON_DETAIL")
        } };
        var result = await new WebSyncClient(api, store).SynchronizeWithReceiptsAsync(default);
        Assert.Equal(status, result.Status);
        Assert.NotNull(result.Failure);
        Assert.Equal(SyncStage.Pull, result.Failure.Stage);
        Assert.Equal(code, result.Failure.SafeCode);
        Assert.DoesNotContain("PRIVATE", result.Failure.Message);
        Assert.Empty(result.Receipts);
        Assert.Equal(operation, Assert.Single((await store.ReadAsync(default)).Outbox));
    }

    [Fact]
    public async Task LocalCasFailureKeepsTheOperationEvenAfterTheServerAcceptedIt()
    {
        var store = new FakeLocalWardrobeStore();
        var operation = WebFixtures.SavedOutfitOperation();
        await store.SaveSnapshotAsync(LocalWardrobeState.Empty with { DeviceId = operation.DeviceId, Outbox = [operation] }, default);
        var result = await new WebSyncClient(new ScriptedWardrobeApiClient(), new ContendedLocalWardrobeStore(store))
            .SynchronizeWithReceiptsAsync(default);
        Assert.Equal(SyncStatus.Failed, result.Status);
        Assert.NotNull(result.Failure);
        Assert.Equal(SyncStage.ApplyLocal, result.Failure.Stage);
        Assert.Equal("local_snapshot_conflict", result.Failure.SafeCode);
        Assert.Empty(result.Receipts);
        Assert.Equal(operation, Assert.Single((await store.ReadAsync(default)).Outbox));
    }

    [Fact]
    public async Task LocalStorageFailureIsNotReportedAsAServerFailure()
    {
        var store = new FakeLocalWardrobeStore();
        var operation = WebFixtures.SavedOutfitOperation();
        await store.SaveSnapshotAsync(LocalWardrobeState.Empty with { DeviceId = operation.DeviceId, Outbox = [operation] }, default);
        store.FailWrites = true;
        var result = await new WebSyncClient(new ScriptedWardrobeApiClient(), store).SynchronizeWithReceiptsAsync(default);
        Assert.NotNull(result.Failure);
        Assert.Equal("local_storage_unavailable", result.Failure.SafeCode);
        Assert.Equal(SyncStage.ApplyLocal, result.Failure.Stage);
        Assert.Equal(operation, Assert.Single((await store.ReadAsync(default)).Outbox));
    }

    [Fact]
    public async Task SuccessfulRetryClearsThePreviousFailureInTheUiState()
    {
        var store = new FakeLocalWardrobeStore();
        var operation = WebFixtures.SavedOutfitOperation();
        await store.SaveSnapshotAsync(LocalWardrobeState.Empty with { DeviceId = operation.DeviceId, Outbox = [operation] }, default);
        var fail = true;
        var api = new ScriptedWardrobeApiClient { OnPush = (request, _) => fail
            ? throw new SyncApiException("sync_write_contention", "PRIVATE_SERVER_DETAIL")
            : Task.FromResult<IReadOnlyList<SyncOperationReceipt>>(request.Operations.Select(o => new SyncOperationReceipt(o.OperationId, SyncApplyStatus.Applied, 1, null)).ToArray()) };
        var wardrobe = new PwaWardrobeState(store, new WebSyncClient(api, store));
        Assert.Equal(SyncStatus.Failed, await wardrobe.SynchronizeAsync(default));
        Assert.Equal("sync_write_contention", wardrobe.LastSyncFailure?.SafeCode);
        Assert.Single(wardrobe.Local.Outbox);
        fail = false;
        Assert.Equal(SyncStatus.Synchronized, await wardrobe.SynchronizeAsync(default));
        Assert.Null(wardrobe.LastSyncFailure);
        Assert.Empty(wardrobe.Local.Outbox);
    }
}
