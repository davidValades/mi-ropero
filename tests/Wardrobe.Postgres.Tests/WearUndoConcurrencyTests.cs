using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Npgsql;
using Wardrobe.Api.Application;
using Wardrobe.Contracts;
using Xunit;

namespace Wardrobe.Postgres.Tests;

public sealed class WearUndoConcurrencyTests
{
    [Fact]
    public async Task StaleUndoCannotDeleteRemoteRecreatedWear()
    {
        await using var f = await PostgresUndoFixture.CreateAsync();
        var source = f.Wear(f.DeviceA);
        await Push(f, f.DeviceA, source);
        await Recreate(f);
        var undo = f.Undo(source);
        // CI's RED characterization substitutes the old ordinary Delete path.
        // It must fail the same preservation assertion, not a build or setup error.
        if (Environment.GetEnvironmentVariable("WARDROBE_TEST_UNSAFE_UNDO") == "1")
            undo = f.Wear(f.DeviceA, kind: SyncOperationKind.Delete, version: 1, minute: 10);
        await Push(f, f.DeviceA, undo);
        await using var check = f.CreateContext();
        var current = await check.EntityStates.SingleAsync(e => e.EntityKind == SyncEntityKind.Wear);
        Assert.False(current.IsDeleted);
        Assert.Equal(3, current.Version);
    }

    [Fact]
    public async Task ConcurrentRemoteRecreateCannotBeOverwrittenByStaleUndo()
    {
        await using var f = await PostgresUndoFixture.CreateAsync();
        var source = f.Wear(f.DeviceA);
        await Push(f, f.DeviceA, source);
        var undo = f.Undo(source);
        var pause = new PauseBeforeUndoUpdate();
        await using var a = f.CreateContext(pause);
        var pausedUndo = f.CreateService(a).PushAsync(f.OwnerId, f.DeviceA, new([undo]), default);
        await pause.Entered.Task.WaitAsync(TimeSpan.FromSeconds(20));
        try { await Recreate(f); }
        finally { pause.Release.TrySetResult(); }
        await Assert.ThrowsAsync<SyncWriteContentionException>(() => pausedUndo);
        await using (var check = f.CreateContext())
        {
            var current = await check.EntityStates.SingleAsync(e => e.EntityKind == SyncEntityKind.Wear && e.EntityId == "W001|2026-10-06");
            Assert.False(current.IsDeleted);
            Assert.Equal(3, current.Version);
            Assert.False(await check.SyncOperations.AnyAsync(o => o.OperationId == undo.OperationId));
        }
        var retry = Assert.Single(await Push(f, f.DeviceA, undo));
        Assert.Equal(SyncApplyStatus.Rejected, retry.Status);
        Assert.Equal("undo_target_changed", retry.Detail);
    }

    [Fact]
    public async Task AbortedPushReturnsNoSuccessfulReceiptOrPartialRevision()
    {
        await using var f = await PostgresUndoFixture.CreateAsync();
        var source = f.Wear(f.DeviceA);
        await Push(f, f.DeviceA, source);
        var first = f.Wear(f.DeviceA, "W002");
        var undo = f.Undo(source);
        await using (var a = f.CreateContext(new AbortBeforeUndoUpdate()))
            await Assert.ThrowsAsync<SyncWriteContentionException>(() => f.CreateService(a).PushAsync(f.OwnerId, f.DeviceA, new([first, undo]), default));
        await using var check = f.CreateContext();
        Assert.False(await check.SyncOperations.AnyAsync(o => o.OperationId == first.OperationId || o.OperationId == undo.OperationId));
        Assert.False(await check.EntityStates.AnyAsync(e => e.EntityKind == SyncEntityKind.Wear && e.EntityId == "W002|2026-10-06"));
        Assert.Equal(3, await check.SyncRevisions.CountAsync());
        Assert.False((await check.EntityStates.SingleAsync(e => e.EntityKind == SyncEntityKind.Wear)).IsDeleted);
        var retry = await Push(f, f.DeviceA, first, undo);
        Assert.All(retry, r => Assert.Equal(SyncApplyStatus.Applied, r.Status));
    }

    [Fact]
    public async Task SameUndoReplayedAfterLostResponseHasOneEffect()
    {
        await using var f = await PostgresUndoFixture.CreateAsync();
        var source = f.Wear(f.DeviceA);
        await Push(f, f.DeviceA, source);
        var undo = f.Undo(source);
        var first = Assert.Single(await Push(f, f.DeviceA, undo));
        Assert.Equal(first, Assert.Single(await Push(f, f.DeviceA, undo)));
        await using var check = f.CreateContext();
        Assert.Equal(4, await check.SyncRevisions.CountAsync());
        Assert.Equal(2, (await check.EntityStates.SingleAsync(e => e.EntityKind == SyncEntityKind.Wear)).Version);
    }

    [Fact]
    public async Task TwoDifferentUndosForSameSourceDoNotDeleteLaterWear()
    {
        await using var f = await PostgresUndoFixture.CreateAsync();
        var source = f.Wear(f.DeviceA);
        await Push(f, f.DeviceA, source);
        var undo = f.Undo(source);
        await Push(f, f.DeviceA, undo);
        await Push(f, f.DeviceB, f.Wear(f.DeviceB, version: 2, minute: 11));
        Assert.Equal("undo_target_changed", Assert.Single(await Push(f, f.DeviceA, f.Undo(source))).Detail);
        await Push(f, f.DeviceA, undo); // Positive old receipt does not delete again.
        await using var check = f.CreateContext();
        var current = await check.EntityStates.SingleAsync(e => e.EntityKind == SyncEntityKind.Wear);
        Assert.False(current.IsDeleted);
        Assert.Equal(3, current.Version);
    }

    [Fact]
    public async Task FixtureRefusesRemoteDatabaseBeforeOpeningConnection()
    {
        var previous = Environment.GetEnvironmentVariable("WARDROBE_TEST_POSTGRES");
        try
        {
            Environment.SetEnvironmentVariable("WARDROBE_TEST_POSTGRES", "Host=must-not-connect.example.test;Database=private;Username=synthetic");
            var error = await Assert.ThrowsAsync<InvalidOperationException>(() => PostgresUndoFixture.CreateAsync());
            Assert.Contains("loopback", error.Message);
        }
        finally { Environment.SetEnvironmentVariable("WARDROBE_TEST_POSTGRES", previous); }
    }

    private static async Task<IReadOnlyList<SyncOperationReceipt>> Push(PostgresUndoFixture f, Guid device, params SyncOperation[] operations)
    { await using var db = f.CreateContext(); return await f.CreateService(db).PushAsync(f.OwnerId, device, new(operations), default); }
    private static async Task Recreate(PostgresUndoFixture f) => await Push(f, f.DeviceB,
        f.Wear(f.DeviceB, kind: SyncOperationKind.Delete, version: 1, minute: 1), f.Wear(f.DeviceB, version: 2, minute: 2));
    private static bool IsUndoUpdate(DbCommand command) => command.CommandText.StartsWith("UPDATE \"EntityStates\"", StringComparison.Ordinal) && command.CommandText.Contains("LastServerRevision", StringComparison.Ordinal);
    private sealed class PauseBeforeUndoUpdate : DbCommandInterceptor
    {
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken ct = default)
        {
            if (IsUndoUpdate(command)) { Entered.TrySetResult(); await Release.Task.WaitAsync(TimeSpan.FromSeconds(30), ct); }
            return result;
        }
    }
    private sealed class AbortBeforeUndoUpdate : DbCommandInterceptor
    {
        public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken ct = default)
        {
            if (IsUndoUpdate(command))
            {
                await using var abort = new NpgsqlCommand("DO $$ BEGIN RAISE EXCEPTION USING ERRCODE = '40001', MESSAGE = 'synthetic serialization conflict'; END $$;",
                    (NpgsqlConnection)command.Connection!, (NpgsqlTransaction?)command.Transaction);
                await abort.ExecuteNonQueryAsync(ct);
            }
            return result;
        }
    }
}
