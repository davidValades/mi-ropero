using System.Text.Json;
using Microsoft.Playwright;
using Wardrobe.Contracts;
using Wardrobe.Web.Offline;
using Wardrobe.Web.Tests.Fakes;
using Xunit;

namespace Wardrobe.Web.Tests;

public sealed class WearLookStorageTests
{
    [Fact]
    public async Task PendingUndoLaundrySurvivesRealStoreSerializationAndReload()
    {
        var originalId = Guid.Parse("11111111-1111-4111-8111-111111111111");
        var state = WebFixtures.OutfitReadyWardrobe();
        var undo = GarmentPendingSyncTests.Operation(state, SyncEntityKind.Wear, "W001|2026-10-05",
            new WearUndoSnapshot("W001", new(2026, 10, 5), originalId), SyncOperationKind.UndoWear);
        var started = new DateTimeOffset(2026, 10, 5, 10, 0, 0, TimeSpan.Zero);
        var hold = new Wardrobe.Domain.LaundryHold(originalId, originalId, started, started.AddDays(4));
        state = state with { Outbox = [undo], PendingUndoLaundry = new Dictionary<Guid, Wardrobe.Domain.LaundryHold> { [undo.OperationId] = hold } };
        var storage = new SerializedLocalStoreJavascript();
        await using (var writer = new IndexedDbWardrobeStore(storage)) await writer.SaveSnapshotAsync(state, default);
        await using var reader = new IndexedDbWardrobeStore(storage);
        var saved = await reader.ReadAsync(default);
        Assert.Equal(hold, Assert.Single(saved.PendingUndoLaundry).Value);
        Assert.Equal(undo.OperationId, Assert.Single(saved.Outbox).OperationId);
        Assert.Equal(undo.PayloadJson, saved.Outbox[0].PayloadJson);
    }

    [Fact]
    public async Task BrowserCasIncludesPendingUndoLaundryPlanningEvidenceAndPrunesAcknowledgedIds()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !Directory.Exists(Path.Combine(root.FullName, "src", "Wardrobe.Web"))) root = root.Parent;
        var script = await File.ReadAllTextAsync(Path.Combine(root!.FullName, "src", "Wardrobe.Web", "wwwroot", "js", "wardrobe-indexeddb.js"));
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(new() { Headless = true });
        var page = await browser.NewPageAsync();
        await page.RouteAsync("https://wardrobe.test/**", route => route.FulfillAsync(new() { ContentType = route.Request.Url.EndsWith(".js") ? "text/javascript" : "text/html", Body = route.Request.Url.EndsWith(".js") ? script : "<html></html>" }));
        await page.GotoAsync("https://wardrobe.test/");
        var observations = await page.EvaluateAsync<bool[]>("""
            async () => {
                const m = await import('/wardrobe-indexeddb.js');
                const operationId = '11111111-1111-1111-1111-111111111111';
                const deviceId = 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa';
                const op = {operationId, deviceId, kind:3, entityKind:3, entityId:'W001|2026-10-12', baseVersion:1, clientChangedAtUtc:'2026-10-12T12:00:00Z', payloadJson:'{}'};
                const state = {cursor:0,deviceId,isOfflineEligible:true,garments:{},outfits:{},favoriteItemIds:[],wearHistory:[]};
                await m.saveSnapshot(JSON.stringify(state), JSON.stringify([op]));
                const before = JSON.parse(await m.read()); const next = structuredClone(before);
                next.state.pendingUndoLaundry = {[operationId]:{id:operationId,sourceWearOperationId:deviceId,startedAtUtc:'2026-10-12T12:00:00Z',availableAtUtc:'2026-10-16T12:00:00Z'}};
                const saved = await m.trySaveSnapshot(JSON.stringify(before),JSON.stringify(next));
                const staleRefused = !await m.trySaveSnapshot(JSON.stringify(before),JSON.stringify(before));
                const reloaded = JSON.parse(await m.read());
                const durable = reloaded.state.pendingUndoLaundry[operationId].availableAtUtc === '2026-10-16T12:00:00Z';
                await m.markApplied([operationId], 1);
                const drained = JSON.parse(await m.read()); const normalized = structuredClone(drained); normalized.state.pendingUndoLaundry = {};
                const acceptsPruned = await m.trySaveSnapshot(JSON.stringify(normalized),JSON.stringify(normalized));
                return [saved, staleRefused, durable, acceptsPruned];
            }
            """);
        Assert.Equal(new[] { true, true, true, true }, observations);
    }
    [Fact]
    public async Task LegacyStoredJsonDefaultsHistoryAndProvenanceWithoutInventingSources()
    {
        var storage = new SerializedLocalStoreJavascript();
        await storage.InvokeAsync<object>("saveSnapshot", ["{\"cursor\":4,\"deviceId\":null,\"isOfflineEligible\":false,\"garments\":{},\"outfits\":{},\"favoriteItemIds\":[],\"wearHistory\":[]}", "[]"]);
        await using var reader = new IndexedDbWardrobeStore(storage);
        var saved = await reader.ReadAsync(default);
        Assert.Equal(4, saved.Cursor);
        Assert.Empty(saved.WearLooks);
        Assert.Empty(saved.WearLookVersions);
        Assert.Empty(saved.WearSources);
        Assert.Empty(saved.WearLookProjections);
    }

    [Fact]
    public async Task AcceptedLookAndWearSourceVersionsRoundTripThroughRealStoreSerializer()
    {
        var (store, state) = await GarmentWearLookTests.Setup();
        var result = await state.RecordOutfitWearTodayAsync(["W001"], null, default);
        var pending = await store.ReadAsync(default);
        var source = pending.Outbox.Single();
        var look = pending.WearLooks.Single();
        var originalManifest = pending.WearLookProjections[look.Id].SourceOperationIds.ToArray();
        var originalMember = pending.WearLookProjections[look.Id].MemberSources["W001"];
        await store.ApplyRemoteAsync([new(source.OperationId, SyncApplyStatus.Applied, 1, null)], new(2, [
            new(1, SyncEntityKind.Wear, source.EntityId, SyncOperationKind.Upsert, 1, source.ClientChangedAtUtc,
                JsonSerializer.Serialize(new WearSnapshot("W001", result.Date, false, 1), JsonSerializerOptions.Web)),
            new(2, SyncEntityKind.WearLook, look.Id.ToString("D"), SyncOperationKind.Upsert, 7, source.ClientChangedAtUtc,
                JsonSerializer.Serialize(look, JsonSerializerOptions.Web))]), default);
        var storage = new SerializedLocalStoreJavascript();
        await using (var writer = new IndexedDbWardrobeStore(storage)) await writer.SaveSnapshotAsync(await store.ReadAsync(default), default);
        await using var reader = new IndexedDbWardrobeStore(storage);
        var reloaded = await reader.ReadAsync(default);
        Assert.Equal(7, reloaded.WearLookVersions[look.Id]);
        Assert.Equal(7, Assert.Single(reloaded.WearLooks).Version);
        Assert.Equal(1, reloaded.WearSources[source.EntityId].Version);
        Assert.Equal(source.OperationId, reloaded.WearSources[source.EntityId].OperationId);
        Assert.True(reloaded.WearSources[source.EntityId].IsCurrent);
        var projection = Assert.Single(reloaded.WearLookProjections);
        Assert.Equal(look.Id, projection.Key);
        Assert.Equal(WearLookPhase.Accepted, projection.Value.Phase);
        Assert.False(projection.Value.Hidden);
        Assert.Equal(originalManifest, projection.Value.SourceOperationIds);
        var member = Assert.Single(projection.Value.MemberSources);
        Assert.Equal("W001", member.Key);
        Assert.Equal(source.OperationId, member.Value.OperationId);
        Assert.Equal(originalMember, member.Value);
    }

    [Fact]
    public async Task BrowserCasIncludesEveryLookAndProvenanceFieldAndAcceptsLegacyDefaults()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !Directory.Exists(Path.Combine(root.FullName, "src", "Wardrobe.Web"))) root = root.Parent;
        Assert.NotNull(root);
        var script = await File.ReadAllTextAsync(Path.Combine(root.FullName, "src", "Wardrobe.Web", "wwwroot", "js", "wardrobe-indexeddb.js"));
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(new() { Headless = true });
        var page = await browser.NewPageAsync();
        await page.RouteAsync("https://wardrobe.test/**", route => route.FulfillAsync(new()
        {
            ContentType = route.Request.Url.EndsWith(".js") ? "text/javascript" : "text/html",
            Body = route.Request.Url.EndsWith(".js") ? script : "<html></html>"
        }));
        await page.GotoAsync("https://wardrobe.test/");
        var result = await page.EvaluateAsync<bool>("""
            async () => {
                const m = await import('/wardrobe-indexeddb.js');
                const legacy = {cursor: 0, deviceId: null, isOfflineEligible: false, garments: {}, outfits: {}, favoriteItemIds: [], wearHistory: []};
                const fields = {wearLooks: [{id: 'look'}], wearLookVersions: {look: 4}, wearSources: {wear: {operationId: 'source'}}, wearLookProjections: {look: {phase: 2}}};
                for (const [field, value] of Object.entries(fields)) {
                    await m.saveSnapshot(JSON.stringify(legacy), '[]');
                    const before = JSON.parse(await m.read());
                    const normalized = {state: {...legacy, pendingBasePayloads: {}, wearVersions: {}, changeReviews: [], wearLooks: [], wearLookVersions: {}, wearSources: {}, wearLookProjections: {}}, outbox: []};
                    if (!await m.trySaveSnapshot(JSON.stringify(before), JSON.stringify(normalized))) return false;
                    const next = structuredClone(normalized); next.state[field] = value;
                    if (!await m.trySaveSnapshot(JSON.stringify(normalized), JSON.stringify(next))) return false;
                    if (await m.trySaveSnapshot(JSON.stringify(normalized), JSON.stringify(normalized))) return false;
                    const saved = JSON.parse(await m.read());
                    if (JSON.stringify(saved.state[field]) !== JSON.stringify(value)) return false;
                }
                const lookId = '11111111-1111-1111-1111-111111111111';
                const operationId = '22222222-2222-2222-2222-222222222222';
                const look = {id: lookId, date: '2026-10-11', itemIds: ['W001'], sourceOutfitId: null, sourceOutfitName: null, version: 0, isDeleted: false};
                const operation = {operationId, deviceId: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa', entityKind: 3, entityId: 'W001|2026-10-11', kind: 4,
                    baseVersion: 0, clientChangedAtUtc: '2026-10-11T12:00:00Z', payloadJson: JSON.stringify({look, groupId: lookId, groupOperationIds: [operationId]})};
                const memberState = {...legacy, wearLooks: [{...look, version: 1}], wearLookVersions: {[lookId]: 1},
                    wearLookProjections: {[lookId]: {phase: 3, sourceOperationIds: [operationId], hidden: false,
                        memberSources: {W001: {operationId, version: 1}}}}};
                await m.saveSnapshot(JSON.stringify(memberState), '[]');
                const memberBefore = JSON.parse(await m.read());
                const memberAfter = structuredClone(memberBefore);
                const replacementId = '33333333-3333-3333-3333-333333333333';
                memberAfter.state.wearLookProjections[lookId].memberSources.W001.operationId = replacementId;
                if (!await m.trySaveSnapshot(JSON.stringify(memberBefore), JSON.stringify(memberAfter))) return false;
                if (await m.trySaveSnapshot(JSON.stringify(memberBefore), JSON.stringify(memberBefore))) return false;
                const memberSaved = JSON.parse(await m.read());
                if (memberSaved.state.wearLookProjections[lookId].memberSources.W001.operationId !== replacementId) return false;
                const missingLook = {...look, itemIds: ['W001','W002']};
                const missingOperation = {...operation, payloadJson: JSON.stringify({look: missingLook, groupId: lookId, groupOperationIds: [operationId]})};
                const missingState = {...legacy, wearHistory: [{itemId:'W002',date:look.date,isDeleted:false,version:1}],
                    wearSources: {
                        [`W001|${look.date}`]: {operationId,lookId,isCurrent:true,isUndone:false},
                        [`W002|${look.date}`]: {operationId:replacementId,lookId:replacementId,isCurrent:true,isUndone:false}}};
                await m.saveSnapshot(JSON.stringify(missingState),JSON.stringify([missingOperation]));
                const recoveredMissing = {state:{...missingState,wearVersions:{[`W002|${look.date}`]:1},
                    wearLooks:[missingLook],wearLookVersions:{[lookId]:0},wearLookProjections:{[lookId]:{
                        phase:0,sourceOperationIds:[operationId],hidden:false,
                        memberSources:{W001:{operationId,version:0}}}}},outbox:[missingOperation]};
                const afterMissing=structuredClone(recoveredMissing);afterMissing.state.cursor=1;
                if(!await m.trySaveSnapshot(JSON.stringify(recoveredMissing),JSON.stringify(afterMissing)))return false;
                await m.saveSnapshot(JSON.stringify(legacy), JSON.stringify([operation]));
                const recovered = {state: {...legacy, pendingBasePayloads: {}, wearVersions: {}, changeReviews: [], wearLooks: [look],
                    wearLookVersions: {[lookId]: 0}, wearSources: {}, wearLookProjections: {[lookId]: {phase: 0, sourceOperationIds: [operationId], hidden: false}}}, outbox: [operation]};
                const afterRecovery = structuredClone(recovered); afterRecovery.state.cursor = 1;
                return await m.trySaveSnapshot(JSON.stringify(recovered), JSON.stringify(afterRecovery));
            }
            """);
        Assert.True(result, "Every new field must participate in the same IndexedDB CAS.");
    }
}
