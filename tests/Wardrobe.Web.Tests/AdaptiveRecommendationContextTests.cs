using System.Reflection;
using System.Text.Json;
using Wardrobe.Contracts;
using Wardrobe.Domain;
using Wardrobe.Today;
using Wardrobe.Today.Models;
using Wardrobe.Web.Offline;
using Wardrobe.Web.State;
using Wardrobe.Web.Sync;
using Wardrobe.Web.Tests.Fakes;
using Wardrobe.Web.Today;
using Xunit;

namespace Wardrobe.Web.Tests;

public sealed class AdaptiveRecommendationContextTests
{
    private static readonly DateOnly Day = new(2026, 10, 5);
    private static readonly DateTimeOffset Now = new(2026, 10, 5, 10, 0, 0, TimeSpan.Zero);
    private static readonly Guid AcceptedId = Guid.Parse("10000000-0000-4000-8000-000000000001");
    private static readonly Guid CandidateId = Guid.Parse("10000000-0000-4000-8000-000000000002");

    [Fact]
    public void AcceptedActualLookPreservesCapturedIdentityDateOrderAndSourceWithoutIndividualHistory()
    {
        var look = Look(AcceptedId, Day.AddDays(-1));
        var catalog = WebFixtures.OutfitReadyWardrobe() with { WearLooks = [look] };
        var before = JsonSerializer.Serialize(catalog);

        var context = Map(catalog);

        var mapped = Assert.Single(context.WornLooks);
        Assert.Equal(look.Id, mapped.Id);
        Assert.Equal(look.Date, mapped.Date);
        Assert.Equal(new[] { "W002", "W001", "W003" }, mapped.ItemIds);
        Assert.Equal("captured-outfit", mapped.SourceOutfitId);
        Assert.Equal("Captured before editing", mapped.SourceOutfitName);
        Assert.NotSame(look.ItemIds, mapped.ItemIds);
        Assert.Empty(context.History);
        Assert.NotNull(context.LearningWardrobe);
        Assert.Equal(new[] { "W001", "W002", "W003" }, context.LearningWardrobe.Select(g => g.Id));
        Assert.Equal(before, JsonSerializer.Serialize(catalog));
    }

    [Fact]
    public async Task UserConfirmedPendingLookSurvivesOfflineSerializationBeforeServerAcceptance()
    {
        var (store, state) = await OfflineState();
        var recorded = await state.RecordOutfitWearTodayAsync(["W002", "W001", "W003"], null, default);
        var pending = await store.ReadAsync(default);
        Assert.Equal(WearLookPhase.Pending, pending.WearLookProjections[recorded.LookId!.Value].Phase);
        Assert.Equal(3, pending.Outbox.Count);
        Assert.All(pending.Outbox, operation => Assert.Equal(SyncOperationKind.WearWithLaundry, operation.Kind));

        var storage = new SerializedLocalStoreJavascript();
        await using (var writer = new IndexedDbWardrobeStore(storage)) await writer.SaveSnapshotAsync(pending, default);
        await using var reader = new IndexedDbWardrobeStore(storage);
        var reloaded = await reader.ReadAsync(default);

        var context = Map(reloaded);

        var look = Assert.Single(context.WornLooks);
        Assert.Equal(recorded.LookId, look.Id);
        Assert.Equal(Day, look.Date);
        Assert.Equal(new[] { "W002", "W001", "W003" }, look.ItemIds);
        Assert.Null(look.SourceOutfitId);
        Assert.Equal(3, context.History.Count);
        Assert.Empty(context.Preferences);
        Assert.Equal(pending.Outbox.Select(o => o.OperationId), reloaded.Outbox.Select(o => o.OperationId));
    }

    [Theory]
    [InlineData(WearLookPhase.Pending)]
    [InlineData(WearLookPhase.AwaitingRevision)]
    [InlineData(WearLookPhase.Accepted)]
    public async Task VisibleConfirmedLookIsNotDroppedWhileWaitingForItsRemoteRevision(WearLookPhase phase)
    {
        var (store, state) = await OfflineState();
        var recorded = await state.RecordOutfitWearTodayAsync(["W002", "W001", "W003"], null, default);
        var pending = await store.ReadAsync(default);
        Assert.Equal(3, pending.WearLookProjections[recorded.LookId!.Value].SourceOperationIds.Count);
        if (phase == WearLookPhase.Accepted) await AcceptQueuedLooks(store, state);
        else if (phase == WearLookPhase.AwaitingRevision)
        {
            var receipts = pending.Outbox.Select((op, index) => new SyncOperationReceipt(op.OperationId,
                SyncApplyStatus.Applied, index + 1, null)).ToArray();
            await store.ApplyRemoteAsync(receipts, new(pending.Cursor, []), default);
        }
        var catalog = await store.ReadAsync(default);
        if (phase != WearLookPhase.Accepted) Assert.Equal(phase, catalog.WearLookProjections[recorded.LookId.Value].Phase);
        else Assert.Equal(1, Assert.Single(catalog.WearLooks).Version);

        Assert.Equal(recorded.LookId, Assert.Single(Map(catalog).WornLooks).Id);
    }

    [Theory]
    [InlineData("needs-review")]
    [InlineData("hidden")]
    [InlineData("deleted")]
    [InlineData("future")]
    [InlineData("missing-identity")]
    [InlineData("missing-date")]
    [InlineData("empty-selection")]
    [InlineData("blank-item")]
    [InlineData("duplicate-item")]
    [InlineData("unknown-item")]
    [InlineData("deleted-item")]
    [InlineData("mismatched-known-id")]
    [InlineData("unknown-phase")]
    public void InvalidOrUnconfirmedLookIsExcludedWithoutDiscardingOtherAcceptedEvidence(string scenario)
    {
        var accepted = Look(AcceptedId, Day.AddDays(-3));
        WearLookSnapshot candidate = scenario switch
        {
            "deleted" => Look(CandidateId, Day) with { IsDeleted = true },
            "future" => Look(CandidateId, Day.AddDays(1)),
            "missing-identity" => Look(Guid.Empty, Day),
            "missing-date" => Look(CandidateId, default),
            "empty-selection" => new(CandidateId, Day, [], null, null, 1, false),
            "blank-item" => new(CandidateId, Day, ["W001", " "], null, null, 1, false),
            "duplicate-item" => new(CandidateId, Day, ["W001", "W001"], null, null, 1, false),
            "unknown-item" => new(CandidateId, Day, ["W001", "unknown"], null, null, 1, false),
            "deleted-item" => new(CandidateId, Day, ["W001", "deleted"], null, null, 1, false),
            "mismatched-known-id" => new(CandidateId, Day, ["W001", "mismatched"], null, null, 1, false),
            _ => Look(CandidateId, Day)
        };
        var garments = WebFixtures.OutfitReadyWardrobe().Garments.ToDictionary();
        garments["deleted"] = garments["W001"] with { Id = "deleted", IsDeleted = true };
        garments["mismatched"] = garments["W001"];
        var catalog = WebFixtures.OutfitReadyWardrobe() with
        {
            Garments = scenario is "deleted-item" or "mismatched-known-id" ? garments : WebFixtures.OutfitReadyWardrobe().Garments,
            WearLooks = [candidate, accepted],
            WearHistory = candidate.ItemIds.Distinct().Select(id => new WearSnapshot(id, Day, false, 1)).ToArray(),
            WearLookProjections = scenario switch
            {
                "needs-review" => new Dictionary<Guid, WearLookProjection> { [candidate.Id] = new(WearLookPhase.NeedsReview, []) },
                "hidden" => new Dictionary<Guid, WearLookProjection> { [candidate.Id] = new(WearLookPhase.Pending, [], Hidden: true) },
                "unknown-phase" => new Dictionary<Guid, WearLookProjection> { [candidate.Id] = new((WearLookPhase)999, []) },
                _ => new Dictionary<Guid, WearLookProjection>()
            }
        };

        Assert.Equal(accepted.Id, Assert.Single(Map(catalog).WornLooks).Id);
        // Only eligible evidence contributes to cache identity; rejected raw rows do not.
        Assert.Equal(TodayInput(catalog with { WearLooks = [accepted] }).Fingerprint, TodayInput(catalog).Fingerprint);
    }

    [Fact]
    public void AcceptedLookWithLocalUndoProvenanceIsExcludedBeforeItsRemoteTombstoneArrives()
    {
        var accepted = Look(AcceptedId, Day.AddDays(-2));
        var undone = Look(CandidateId, Day.AddDays(-1));
        var catalog = WebFixtures.OutfitReadyWardrobe() with
        {
            WearLooks = [accepted, undone],
            WearSources = new Dictionary<string, WearSourceProvenance>
            {
                ["W001|2026-10-04"] = new(Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa"), CandidateId, AcceptedId,
                    CandidateId, 1, IsCurrent: true, IsUndone: true)
            }
        };

        Assert.Empty(catalog.WearLookProjections);
        Assert.Equal(accepted.Id, Assert.Single(Map(catalog).WornLooks).Id);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AcceptedWholeLookDoesNotRelearnAfterPartialUndoAndIndividualSameDayRewear(bool memberAlreadyWorn)
    {
        var clock = new ReviewClock();
        var (store, state) = await OfflineState(clock);
        if (memberAlreadyWorn)
        {
            Assert.True((await state.RecordWearTodayAsync("W002", true, default)).Changed);
            clock.Advance();
        }
        var whole = await state.RecordOutfitWearTodayAsync(["W001", "W002", "W003"], null, default);
        await AcceptQueuedLooks(store, state);
        var accepted = await store.ReadAsync(default);
        var original = Assert.Single(accepted.WearLooks, look => look.Id == whole.LookId);
        Assert.Equal(1, original.Version);
        Assert.Contains(Map(accepted).WornLooks, look => look.Id == whole.LookId);

        clock.Advance();
        Assert.True((await state.RecordWearTodayAsync("W002", false, default)).Changed);
        Assert.DoesNotContain(Map(await store.ReadAsync(default)).WornLooks, look => look.Id == original.Id);
        clock.Advance();
        Assert.True((await state.RecordWearTodayAsync("W002", true, default)).Changed);

        var rewritten = await store.ReadAsync(default);
        var replacement = rewritten.WearSources["W002|2026-10-05"];
        Assert.NotEqual(original.Id, replacement.LookId);
        Assert.True(replacement.IsCurrent);
        Assert.False(replacement.IsUndone);
        Assert.Equal(3, rewritten.WearHistory.Count(wear => wear.Date == Day && !wear.IsDeleted));
        Assert.Contains(state.GetWearLooks(), look => look.Id == original.Id);
        Assert.Equal(original.ItemIds, rewritten.WearLooks.Single(look => look.Id == original.Id).ItemIds);

        var storage = new SerializedLocalStoreJavascript();
        await using (var writer = new IndexedDbWardrobeStore(storage)) await writer.SaveSnapshotAsync(rewritten, default);
        await using var reader = new IndexedDbWardrobeStore(storage);
        var reloaded = await reader.ReadAsync(default);
        var context = Map(reloaded);

        Assert.DoesNotContain(context.WornLooks, look => look.Id == original.Id);
        Assert.Empty(context.WornLooks); // The replacement source is an individual wear.
    }

    [Fact]
    public async Task WebIndividualRecordWearDoesNotManufactureImplicitOutfitLearning()
    {
        var (store, state) = await OfflineState();
        Assert.True((await state.RecordWearTodayAsync("W002", true, default)).Changed);
        var catalog = await store.ReadAsync(default);

        Assert.Equal(new[] { "W002" }, Assert.Single(state.GetWearLooks()).ItemIds);
        Assert.Single(Map(catalog).History);
        Assert.Empty(Map(catalog).WornLooks);
    }

    [Fact]
    public async Task MissingPendingCompanionCannotRebindReusedMemberToItsLaterIndividualWear()
    {
        var clock=new ReviewClock();
        var (store,state)=await OfflineState(clock);
        await state.RecordWearTodayAsync("W002",true,default);
        clock.Advance();
        var whole=await state.RecordOutfitWearTodayAsync(["W001","W002","W003"],null,default);
        clock.Advance();
        Assert.True((await state.RecordWearTodayAsync("W002",false,default)).Changed);
        clock.Advance();
        Assert.True((await state.RecordWearTodayAsync("W002",true,default)).Changed);
        var current=await store.ReadAsync(default);
        var incomplete=current with
        {
            WearLooks=current.WearLooks.Where(l=>l.Id!=whole.LookId).ToArray(),
            WearLookProjections=current.WearLookProjections.Where(p=>p.Key!=whole.LookId).ToDictionary(),
            WearLookVersions=current.WearLookVersions.Where(p=>p.Key!=whole.LookId).ToDictionary()
        };

        var recovered=incomplete.Normalize();

        Assert.Contains(recovered.WearLooks,l=>l.Id==whole.LookId&&l.ItemIds.SequenceEqual(new[]{"W001","W002","W003"}));
        Assert.DoesNotContain(Map(recovered).WornLooks,l=>l.Id==whole.LookId);
        Assert.DoesNotContain("W002",recovered.WearLookProjections[whole.LookId!.Value].MemberSources.Keys);
        Assert.Equal(current.Outbox.Select(o=>o.OperationId),recovered.Outbox.Select(o=>o.OperationId));
    }

    [Fact]
    public async Task CanonicalAcceptanceRetainsOriginalLocalManifestAcrossSerialization()
    {
        var (store, state) = await OfflineState();
        var whole = await state.RecordOutfitWearTodayAsync(["W001", "W002", "W003"], null, default);
        var manifest = (await store.ReadAsync(default)).WearLookProjections[whole.LookId!.Value].SourceOperationIds.ToArray();
        await AcceptQueuedLooks(store, state);
        var accepted = await store.ReadAsync(default);
        var storage = new SerializedLocalStoreJavascript();
        await using (var writer = new IndexedDbWardrobeStore(storage)) await writer.SaveSnapshotAsync(accepted, default);
        await using var reader = new IndexedDbWardrobeStore(storage);

        var reloaded = await reader.ReadAsync(default);

        var projection = reloaded.WearLookProjections.GetValueOrDefault(whole.LookId.Value);
        Assert.NotNull(projection);
        Assert.Equal(WearLookPhase.Accepted, projection.Phase);
        Assert.False(projection.Hidden);
        Assert.Equal(manifest.Order(), projection.SourceOperationIds.Order());
        Assert.Empty(reloaded.Outbox);
        Assert.Equal(1, Assert.Single(reloaded.WearLooks).Version);
        Assert.Equal(whole.LookId, Assert.Single(Map(reloaded).WornLooks).Id);
    }

    [Fact]
    public async Task PendingWholeLookWithInvalidatedOriginalSourceDoesNotLearnFromReplacementWear()
    {
        var (store, state) = await OfflineState();
        var whole = await state.RecordOutfitWearTodayAsync(["W001", "W002", "W003"], null, default);
        var pending = await store.ReadAsync(default);
        Assert.Equal(whole.LookId, Assert.Single(Map(pending).WornLooks).Id);
        var foreignWear = new WearSnapshot("W002", Day, false, 2);

        await store.ApplyRemoteAsync([], new(1, [new(1, SyncEntityKind.Wear, "W002|2026-10-05", SyncOperationKind.Upsert,
            2, Now, JsonSerializer.Serialize(foreignWear, JsonSerializerOptions.Web))]), default);
        await state.LoadAsync(default);
        var invalidated = await store.ReadAsync(default);

        Assert.False(invalidated.WearSources["W002|2026-10-05"].IsCurrent);
        Assert.Equal(WearLookPhase.Pending, invalidated.WearLookProjections[whole.LookId!.Value].Phase);
        Assert.Equal(3, invalidated.WearHistory.Count(wear => wear.Date == Day && !wear.IsDeleted));
        Assert.Contains(state.GetWearLooks(), look => look.Id == whole.LookId);
        Assert.DoesNotContain(Map(invalidated).WornLooks, look => look.Id == whole.LookId);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WholeConfirmationWithAnAlreadyWornMemberDoesNotInventAnExtraSource(bool accepted)
    {
        var clock = new ReviewClock();
        var (store, state) = await OfflineState(clock);
        Assert.True((await state.RecordWearTodayAsync("W002", true, default)).Changed);
        var individualSource = (await store.ReadAsync(default)).WearSources["W002|2026-10-05"];
        clock.Advance();
        var whole = await state.RecordOutfitWearTodayAsync(["W001", "W002", "W003"], null, default);
        var pending = await store.ReadAsync(default);
        Assert.Equal(1, whole.AlreadyRecorded);
        Assert.Equal(2, whole.Changes.Count);
        var manifest = pending.WearLookProjections[whole.LookId!.Value].SourceOperationIds.ToArray();
        Assert.Equal(2, manifest.Length);
        Assert.DoesNotContain(individualSource.OperationId, manifest);
        if (accepted) await AcceptQueuedLooks(store, state);

        var catalog = await store.ReadAsync(default);
        var mapped = Assert.Single(Map(catalog).WornLooks, look => look.Id == whole.LookId);

        Assert.Equal(new[] { "W001", "W002", "W003" }, mapped.ItemIds);
        Assert.Equal(individualSource.OperationId, catalog.WearSources["W002|2026-10-05"].OperationId);
        Assert.Equal(individualSource.LookId, catalog.WearSources["W002|2026-10-05"].LookId);
    }

    [Theory]
    [InlineData("rejected")]
    [InlineData("undone")]
    public async Task RejectionOrCompleteUndoRemovesPreviouslyMappedPendingLook(string transition)
    {
        var (store, state) = await OfflineState();
        var recorded = await state.RecordOutfitWearTodayAsync(["W002", "W001", "W003"], null, default);
        var pending = await store.ReadAsync(default);
        Assert.Equal(recorded.LookId, Assert.Single(Map(pending).WornLooks).Id);

        if (transition == "rejected")
        {
            var receipts = pending.Outbox.Select(o => new SyncOperationReceipt(o.OperationId,
                SyncApplyStatus.Rejected, 0, "laundry_target_changed")).ToArray();
            await store.ApplyRemoteAsync(receipts, new(pending.Cursor, []), default);
        }
        else await state.UndoOutfitWearAsync(recorded, default);

        var after = await store.ReadAsync(default);
        var projection = after.WearLookProjections[recorded.LookId!.Value];
        if (transition == "rejected") Assert.Equal(WearLookPhase.NeedsReview, projection.Phase);
        else Assert.True(projection.Hidden);
        Assert.Empty(Map(after).WornLooks);
    }

    [Fact]
    public void IndividualHistorySavedOutfitsAndLaundryPlanningEvidenceDoNotManufactureLooks()
    {
        var catalog = WebFixtures.OutfitReadyWardrobe() with
        {
            WearHistory = [new("W001", Day, false, 1), new("W002", Day, false, 1), new("W003", Day, false, 1)],
            Outfits = new Dictionary<string, OutfitSnapshot> { ["planned"] = new("planned", "Only a plan", ["W001", "W002", "W003"], false, 1) },
            PendingUndoLaundry = new Dictionary<Guid, LaundryHold> { [CandidateId] = new(CandidateId, CandidateId, Now, Now.AddHours(96)) }
        };

        var context = Map(catalog);

        Assert.Equal(3, context.History.Count);
        Assert.Empty(context.WornLooks);
        Assert.Empty(context.Preferences);
        Assert.Empty(TodayInput(catalog).WornLooks);
    }

    [Fact]
    public async Task FourDaySuggestionsDoNotTurnSimulatedHistoryIntoActualLooks()
    {
        var catalog = FourDayOutfitServiceTests.Catalog();
        var before = JsonSerializer.Serialize(catalog);
        var service = new FourDayOutfitService(new UnusedForecastClient(), new TodayBrowser { Day = Day }, new FixedClock());

        var days = await service.GenerateAsync(catalog, Day, new([], true, "Offline fixture"), OutfitOccasion.Daily, null, default);

        Assert.Equal(4, days.Count);
        Assert.All(days, day => Assert.NotNull(day.Proposal));
        Assert.Equal(4, days.Select(d => d.Proposal!.Key).Distinct().Count());
        Assert.Empty(Map(catalog).WornLooks);
        Assert.Empty(catalog.WearHistory);
        Assert.Equal(before, JsonSerializer.Serialize(catalog));
    }

    [Fact]
    public async Task FourDaySimulatedLaundryDoesNotEraseRealLearningWhenItsWornShirtBecomesUnavailable()
    {
        var catalog = FourDayOutfitServiceTests.Catalog() with
        {
            WearLooks = [new(AcceptedId, Day.AddDays(-1), ["T6", "W002", "W003"], null, null, 1, false)]
        };
        var before = JsonSerializer.Serialize(catalog);
        var service = new FourDayOutfitService(new UnusedForecastClient(), new TodayBrowser { Day = Day }, new FixedClock());

        var days = await service.GenerateAsync(catalog, Day, new([], true, "Offline fixture"), OutfitOccasion.Daily, null, default);

        Assert.Contains("T6", days[0].Proposal!.ItemIds);
        Assert.All(days.Skip(1), day =>
        {
            Assert.NotNull(day.Proposal);
            Assert.DoesNotContain("T6", day.Proposal.ItemIds);
            Assert.Contains("W002", day.Proposal.ItemIds);
            Assert.Contains("W003", day.Proposal.ItemIds);
            Assert.Contains("Incluye prendas que ya has usado juntas.", day.Proposal.Reason);
        });
        Assert.Single(Map(catalog).WornLooks);
        Assert.Empty(catalog.WearHistory);
        Assert.Equal(before, JsonSerializer.Serialize(catalog));
    }

    [Fact]
    public async Task FutureLookDoesNotBecomeTasteWhenTheFourDayPreviewAdvancesToItsDate()
    {
        var catalog = FourDayOutfitServiceTests.Catalog() with
        {
            WearLooks = [new(AcceptedId, Day.AddDays(-1), ["T6", "W002", "W003"], null, null, 1, false)]
        };
        var future = new WearLookSnapshot(CandidateId, Day.AddDays(1), ["T5", "W002", "W003"], null, null, 1, false);
        var withFuture = catalog with { WearLooks = [.. catalog.WearLooks, future] };
        var window = new ForecastWindowResult([], true, "Offline fixture");
        var baseline = new FourDayOutfitService(new UnusedForecastClient(), new TodayBrowser { Day = Day }, new FixedClock());
        var candidate = new FourDayOutfitService(new UnusedForecastClient(), new TodayBrowser { Day = Day }, new FixedClock());

        var expected = await baseline.GenerateAsync(catalog, Day, window, OutfitOccasion.Daily, null, default);
        var actual = await candidate.GenerateAsync(withFuture, Day, window, OutfitOccasion.Daily, null, default);

        Assert.Equal(AcceptedId, Assert.Single(Map(withFuture).WornLooks).Id);
        Assert.Equal(JsonSerializer.Serialize(expected), JsonSerializer.Serialize(actual));
        Assert.Equal(2, withFuture.WearLooks.Count);
        Assert.Empty(withFuture.WearHistory);
    }

    [Fact]
    public void WashedGarmentsKeepTheirRealAttributesInLearningMetadata()
    {
        var catalog = WebFixtures.OutfitReadyWardrobe();
        var garments = catalog.Garments.ToDictionary();
        garments["W001"] = garments["W001"] with
        {
            Availability = Availability.Laundry, Laundry = new(CandidateId, CandidateId, Now, Now.AddHours(96))
        };
        catalog = catalog with { Garments = garments, WearLooks = [Look(AcceptedId, Day.AddDays(-1))] };

        var context = Map(catalog);
        var input = TodayInput(catalog);

        Assert.NotNull(context.LearningWardrobe);
        Assert.NotNull(input.LearningWardrobe);
        foreach (var wardrobe in new[] { context.LearningWardrobe, input.LearningWardrobe })
        {
            var shirt = Assert.Single(wardrobe, g => g.Id == "W001");
            Assert.Equal(Availability.Laundry, shirt.Availability);
            Assert.Equal(garments["W001"].PrimaryColor, shirt.PrimaryColor);
            Assert.Equal(garments["W001"].StyleProfile, shirt.StyleProfile);
            Assert.Equal(CandidateId, shirt.Laundry!.Id);
        }
        Assert.Equal(AcceptedId, Assert.Single(input.WornLooks).Id);
        Assert.Equal(Availability.Laundry, catalog.Garments["W001"].Availability);
    }

    [Fact]
    public void TodayInputCarriesActualLooksSeparatelyFromIndividualHistoryAndPreferences()
    {
        var look = Look(AcceptedId, Day.AddDays(-1));
        var catalog = WebFixtures.OutfitReadyWardrobe() with
        {
            WearLooks = [look], WearHistory = [new("W003", Day.AddDays(-2), false, 1)]
        };

        var input = TodayInput(catalog);

        Assert.Equal(look.Id, Assert.Single(input.WornLooks).Id);
        Assert.Equal(look.ItemIds, input.WornLooks[0].ItemIds);
        Assert.Equal(new WearEntry("W003", Day.AddDays(-2)), Assert.Single(input.History));
        Assert.Empty(input.Preferences);
        Assert.NotNull(input.LearningWardrobe);
        Assert.Equal(input.Garments.Select(g => g.Id), input.LearningWardrobe.Select(g => g.Id));
    }

    [Fact]
    public void TodayFingerprintChangesWhenOnlyAnActualLookIsAddedAndReturnsAfterRemoval()
    {
        var catalog = WebFixtures.OutfitReadyWardrobe();
        var before = TodayInput(catalog);
        var after = TodayInput(catalog with { WearLooks = [Look(AcceptedId, Day.AddDays(-1))] });

        Assert.Equal(JsonSerializer.Serialize(before.Garments), JsonSerializer.Serialize(after.Garments));
        Assert.Equal(before.History, after.History);
        Assert.Equal(before.Preferences, after.Preferences);
        Assert.Equal(before.SavedOutfits, after.SavedOutfits);
        Assert.NotEqual(before.Fingerprint, after.Fingerprint);
        Assert.Equal(before.Fingerprint, TodayInput(catalog with { WearLooks = [] }).Fingerprint);
    }

    [Fact]
    public void TodayFingerprintUsesActualLookContentAndIsStableAcrossSnapshotEnumerationOrder()
    {
        var first = Look(AcceptedId, Day.AddDays(-2));
        var second = Look(CandidateId, Day.AddDays(-1));
        var catalog = WebFixtures.OutfitReadyWardrobe() with { WearLooks = [first, second] };
        var original = TodayInput(catalog);
        var changed = new WearLookSnapshot(second.Id, second.Date, ["W001", "W002"], second.SourceOutfitId, second.SourceOutfitName, 1, false);

        Assert.Equal(original.Fingerprint, TodayInput(catalog with { WearLooks = [second, first] }).Fingerprint);
        Assert.Equal(original.Fingerprint, TodayInput(catalog).Fingerprint);
        Assert.NotEqual(original.Fingerprint, TodayInput(catalog with { WearLooks = [first, changed] }).Fingerprint);
    }

    [Fact]
    public void TodayCatalogInputDefaultsToNoActualLooksForLegacyCallers()
        => Assert.Empty(new TodayCatalogInput(Guid.Empty, "legacy", [], []).WornLooks);

    private static WearLookSnapshot Look(Guid id, DateOnly day, long version = 1)
        => new(id, day, ["W002", "W001", "W003"], "captured-outfit", "Captured before editing", version, false);

    private static RecommendationContext Map(LocalWardrobeState catalog) => WebCatalogMapper.ToRecommendationContext(catalog, Day, Now);

    // Observe the adapter boundary without exposing a new production API solely for tests.
    private static TodayCatalogInput TodayInput(LocalWardrobeState catalog)
    {
        var service = new Wardrobe.Web.Today.TodayOutfitService(new FixedClock());
        var method = typeof(Wardrobe.Web.Today.TodayOutfitService).GetMethod("Input", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(method);
        return Assert.IsType<TodayCatalogInput>(method.Invoke(service, [catalog, Day]));
    }

    private static async Task<(FakeLocalWardrobeStore Store, PwaWardrobeState State)> OfflineState(TimeProvider? clock = null)
    {
        var store = new FakeLocalWardrobeStore();
        await store.SaveSnapshotAsync(WebFixtures.OutfitReadyWardrobe(), default);
        var state = new PwaWardrobeState(store, new WebSyncClient(new FakeWardrobeApiClient(), store),
            clock ?? new FixedClock(), new FakeClientDateProvider { Today = Day });
        await state.LoadAsync(default);
        return (store, state);
    }

    private static async Task AcceptQueuedLooks(FakeLocalWardrobeStore store, PwaWardrobeState state)
    {
        var pending = await store.ReadAsync(default);
        var operations = pending.Outbox.Where(op => op.Kind == SyncOperationKind.WearWithLaundry).ToArray();
        Assert.NotEmpty(operations);
        var changes = new List<SyncChange>();
        var receipts = new List<SyncOperationReceipt>();
        var looks = new Dictionary<Guid, WearLookSnapshot>();
        var revision = pending.Cursor;
        foreach (var operation in operations)
        {
            var envelope = JsonSerializer.Deserialize<WearWithLaundrySnapshot>(operation.PayloadJson, JsonSerializerOptions.Web)!;
            Assert.NotNull(envelope.Look);
            looks[envelope.Look.Id] = envelope.Look;
            var wear = envelope.Wear with { Version = operation.BaseVersion + 1 };
            receipts.Add(new(operation.OperationId, SyncApplyStatus.Applied, ++revision, null));
            changes.Add(new(revision, SyncEntityKind.Wear, operation.EntityId, SyncOperationKind.Upsert, wear.Version, Now,
                JsonSerializer.Serialize(wear, JsonSerializerOptions.Web)));
        }
        foreach (var captured in looks.Values)
        {
            var look = captured with { Version = 1 };
            changes.Add(new(++revision, SyncEntityKind.WearLook, look.Id.ToString("D"), SyncOperationKind.Upsert, 1, Now,
                JsonSerializer.Serialize(look, JsonSerializerOptions.Web)));
        }
        await store.ApplyRemoteAsync(receipts, new(revision, changes), default);
        await state.LoadAsync(default);
    }

    private sealed class ReviewClock : TimeProvider
    {
        private DateTimeOffset _now = Now;
        public void Advance() => _now = _now.AddSeconds(1);
        public override DateTimeOffset GetUtcNow() => _now;
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }

    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => Now;
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }

    private sealed class UnusedForecastClient : IForecastWindowClient
    {
        public Task<IReadOnlyList<ForecastSnapshot>> GetFourDayForecastAsync(WeatherArea area, CancellationToken cancellationToken)
            => throw new InvalidOperationException("Offline fixture must not fetch a forecast.");
    }
}
