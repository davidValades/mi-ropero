using System.Text.Json;
using Wardrobe.Contracts;
using Wardrobe.Domain.Brands;
using Wardrobe.Web.Offline;
using Wardrobe.Web.State;
using Wardrobe.Web.Tests.Fakes;
using Xunit;

namespace Wardrobe.Web.Tests;

public sealed class BrandSelectionTests
{
    private static BrandSnapshot Scalpers => new(Guid.Parse("ed901001-a714-4000-8000-000000000003"), "Scalpers", "scalpers", ["Scalpers Co."], 0);
    private static GarmentSnapshot Garment => WebFixtures.OutfitReadyWardrobe().Garments["W001"] with { Brand = "Scalpers", BrandId = Scalpers.Id, BrandSelectionProtocol = 1 };

    [Fact]
    public void SearchKeepsSelectionUntilConfirmed()
    {
        var session = BrandSelectionSession.Open(Garment, [Scalpers]);
        session.Search("Scaplers");
        Assert.Equal(Scalpers.Id, session.Selected!.BrandId);
        Assert.True(session.HasUnresolvedSearch);
        Assert.Throws<ArgumentException>(() => session.Capture());
        session.Select(Scalpers);
        Assert.False(session.HasUnresolvedSearch);
        Assert.Equal("Scalpers", session.Capture().DisplayName);
    }

    [Fact]
    public void ExactAliasReusesIdentity()
    {
        var session = BrandSelectionSession.Open(Garment with { Brand = null, BrandId = null }, [Scalpers]);
        session.Search("SCALPERS Co."); session.ConfirmNew(session.SearchText);
        Assert.Equal(Scalpers.Id, session.Capture().BrandId);
        Assert.Null(session.PendingNewBrand);
    }

    [Fact]
    public void TypoRequiresSelection()
    {
        var draft = GarmentEditorSession.Open(Garment);
        draft.EnableBrandSelection([Scalpers]); draft.Brands!.Search("Scaplers");
        Assert.Single(draft.Brands.Suggestions);
        Assert.True(draft.IsDirty);
        Assert.Equal("Brand", Assert.Throws<ArgumentException>(() => draft.CaptureForSave(2026)).ParamName);
        Assert.Equal("Scalpers", draft.Source.Brand);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void InvalidNewNamesRejected(int caseId)
    {
        var text = caseId switch { 0 => "   ", 1 => "...", _ => new string('a', 129) };
        var session = BrandSelectionSession.Open(Garment, [Scalpers]);
        Assert.Throws<ArgumentException>(() => session.ConfirmNew(text));
        Assert.Null(session.PendingNewBrand);
    }

    [Fact]
    public void ClearIsExplicit()
    {
        var source = Garment;
        var draft = GarmentEditorSession.Open(source); draft.EnableBrandSelection([Scalpers]);
        draft.Brands!.Clear();
        var result = draft.CaptureForSave(2026);
        Assert.Null(result.Brand); Assert.Null(result.BrandId); Assert.Equal(1, result.BrandSelectionProtocol);
        Assert.Same(source.Photos, result.Photos);
    }

    [Fact]
    public void CatalogRefreshKeepsPendingSearchAndSize()
    {
        var draft = GarmentEditorSession.Open(Garment); draft.EnableBrandSelection([Scalpers]);
        draft.Update(draft.Values with { Size = "XL" });
        draft.Brands!.Search("otra");
        draft.EnableBrandSelection([Scalpers with { DisplayName = "Scalpers Original", NormalizedKey = "scalpersoriginal", Version = 2 }]);
        Assert.Equal("otra", draft.Brands.SearchText); Assert.True(draft.Brands.HasUnresolvedSearch);
        Assert.Equal("XL", draft.Values.Size); Assert.Equal("Scalpers Original", draft.Brands.Selected!.DisplayName);
        Assert.Equal("Scalpers", draft.Source.Brand);
    }

    [Fact]
    public async Task UsedBrandsRankFirstWithoutMigratingLegacyData()
    {
        var source = WebFixtures.OutfitReadyWardrobe();
        var garments = source.Garments.ToDictionary(p => p.Key, p => p.Value with { Brand = "Scalpers Co." });
        var store = new FakeLocalWardrobeStore();
        await store.SaveSnapshotAsync(source with { Garments = garments }, default);
        var state = new PwaWardrobeState(store, new(new FakeWardrobeApiClient(), store));
        await state.LoadAsync(default);
        var selection = BrandSelectionSession.Open(Garment, state.BrandCatalog);
        selection.Search("");
        Assert.Equal("Scalpers", selection.Find(state.BrandUsage)[0].DisplayName);
        Assert.Equal(6, selection.Find(state.BrandUsage).Count);
        Assert.All(state.Local.Garments.Values, g => Assert.Null(g.BrandId));
    }

    [Fact]
    public async Task NewBrandAndGarmentSaveAtomically()
    {
        var source = WebFixtures.OutfitReadyWardrobe(); var store = new FakeLocalWardrobeStore();
        await store.SaveSnapshotAsync(source, default);
        var state = new PwaWardrobeState(store, new(new FakeWardrobeApiClient(), store));
        var draft = GarmentEditorSession.Open(source.Garments["W001"]); draft.EnableBrandSelection([Scalpers]);
        draft.Brands!.ConfirmNew("Mi Marca"); var id = draft.Brands.Selected!.BrandId!.Value;
        Assert.Empty((await store.ReadAsync(default)).Brands);
        var saved = await state.SaveGarmentAsync(draft, default); var persisted = await store.ReadAsync(default);
        Assert.Equal(id, saved.BrandId); Assert.Equal("Mi Marca", saved.Brand);
        Assert.Equal("Mi Marca", Assert.Single(persisted.Brands).Value.DisplayName);
        Assert.Equal(new[] { SyncEntityKind.Brand, SyncEntityKind.Garment }, persisted.Outbox.Select(o => o.EntityKind));
        Assert.True(persisted.Outbox[0].ClientChangedAtUtc < persisted.Outbox[1].ClientChangedAtUtc);
        var write = JsonSerializer.Deserialize<GarmentSnapshot>(persisted.Outbox[1].PayloadJson, JsonSerializerOptions.Web)!;
        Assert.Equal(id, write.BrandId); Assert.Equal(1, write.BrandSelectionProtocol);
        Assert.False(draft.IsDirty); Assert.Equal(source.Garments["W001"].Photos, saved.Photos);
    }

    [Fact]
    public async Task ConcurrentDuplicateReusesLatestCatalog()
    {
        var source = WebFixtures.OutfitReadyWardrobe(); var store = new FakeLocalWardrobeStore();
        await store.SaveSnapshotAsync(source, default);
        var draft = GarmentEditorSession.Open(source.Garments["W001"]); draft.EnableBrandSelection([Scalpers]);
        draft.Brands!.ConfirmNew("Mi Marca");
        var canonical = new BrandSnapshot(Guid.NewGuid(), "MI MARCA", "mimarca", [], 1);
        await store.SaveSnapshotAsync(source.WithBrandCatalog(new(1, [canonical])), default);
        var state = new PwaWardrobeState(store, new(new FakeWardrobeApiClient(), store));
        var saved = await state.SaveGarmentAsync(draft, default);
        Assert.Equal(canonical.Id, saved.BrandId); Assert.Equal("MI MARCA", saved.Brand);
        Assert.Single((await store.ReadAsync(default)).Outbox);
    }

    [Fact]
    public async Task StorageFailureKeepsNewBrandDraftUnpersisted()
    {
        var source = WebFixtures.OutfitReadyWardrobe(); var store = new FakeLocalWardrobeStore();
        await store.SaveSnapshotAsync(source, default); store.FailWrites = true;
        var state = new PwaWardrobeState(store, new(new FakeWardrobeApiClient(), store));
        var draft = GarmentEditorSession.Open(source.Garments["W001"]); draft.EnableBrandSelection([Scalpers]);
        draft.Brands!.ConfirmNew("Mi Marca");
        await Assert.ThrowsAsync<IOException>(() => state.SaveGarmentAsync(draft, default));
        Assert.True(draft.IsDirty); Assert.NotNull(draft.Brands.PendingNewBrand);
        var persisted = await store.ReadAsync(default); Assert.Empty(persisted.Brands); Assert.Empty(persisted.Outbox);
        Assert.Equal(source.Garments["W001"], persisted.Garments["W001"]);
    }

    [Fact]
    public void CanonicalDisplayPreservesRawSource()
    {
        var source = Garment with { Brand = "Scalpers Co." };
        var result = BrandDisplayResolver.Resolve(source, new Dictionary<Guid, BrandSnapshot> { [Scalpers.Id] = Scalpers });
        Assert.Equal("Scalpers", result.Brand); Assert.Equal("Scalpers Co.", source.Brand);
        Assert.Equal(source with { Brand = "Scalpers" }, result);
        Assert.Equal(source, BrandDisplayResolver.Resolve(source, new Dictionary<Guid, BrandSnapshot>()));
    }

    [Fact]
    public async Task LegacyUsedBrandIsSelectableButCreatedOnlyOnSave()
    {
        var source = WebFixtures.OutfitReadyWardrobe();
        var garments = source.Garments.ToDictionary(p => p.Key, p => p.Value with { Brand = "New Balance" });
        source = source with { Garments = garments };
        var store = new FakeLocalWardrobeStore(); await store.SaveSnapshotAsync(source, default);
        var state = new PwaWardrobeState(store, new(new FakeWardrobeApiClient(), store)); await state.LoadAsync(default);
        var draft = GarmentEditorSession.Open(garments["W001"]); draft.EnableBrandSelection(state.BrandCatalog);
        draft.Brands!.Search("new"); var result = Assert.Single(draft.Brands.Find(state.BrandUsage));
        Assert.Equal("New Balance", result.DisplayName); draft.Brands.Select(result);
        Assert.NotNull(draft.Brands.PendingNewBrand);
        Assert.Empty((await store.ReadAsync(default)).Brands);
        var saved = await state.SaveGarmentAsync(draft, default);
        Assert.Equal(result.Id, saved.BrandId); Assert.Equal("New Balance", saved.Brand);
        Assert.Equal(new[] { SyncEntityKind.Brand, SyncEntityKind.Garment }, (await store.ReadAsync(default)).Outbox.Select(o => o.EntityKind));
    }

    [Fact]
    public async Task ResendingReviewedGarmentCreatesBrandBeforeItsReference()
    {
        var source = WebFixtures.OutfitReadyWardrobe(); var garment = source.Garments["W001"];
        var attempted = GarmentPendingSyncTests.Operation(source, SyncEntityKind.Garment, garment.Id, garment with { Size = "XL" });
        var review = new LocalChangeReview(attempted.OperationId, attempted, "conflict_lost", null,
            JsonSerializer.Serialize(garment, JsonSerializerOptions.Web), garment.Version);
        source = source with { ChangeReviews = [review] };
        var store = new FakeLocalWardrobeStore(); await store.SaveSnapshotAsync(source, default);
        var state = new PwaWardrobeState(store, new(new FakeWardrobeApiClient(), store));
        var draft = GarmentEditorSession.Open(garment); draft.EnableBrandSelection([Scalpers]); draft.Brands!.ConfirmNew("Marca Revisada");
        await state.ResendReviewAsync(attempted.OperationId, draft, default);
        var persisted = await store.ReadAsync(default);
        Assert.Empty(persisted.ChangeReviews);
        Assert.Equal(new[] { SyncEntityKind.Brand, SyncEntityKind.Garment }, persisted.Outbox.Select(o => o.EntityKind));
        Assert.Equal("Marca Revisada", Assert.Single(persisted.Brands).Value.DisplayName);
        Assert.Equal(draft.Source.BrandId, persisted.Garments[garment.Id].BrandId);
    }

    [Fact]
    public async Task BrandRenameRebasesOnlyBrandProjectionAndKeepsSizeEditSaveable()
    {
        var source = WebFixtures.OutfitReadyWardrobe(); var original = Garment with { Version = 1 };
        source = source with { Garments = source.Garments.ToDictionary(p => p.Key, p => p.Key == original.Id ? original : p.Value) };
        var store = new FakeLocalWardrobeStore(); await store.SaveSnapshotAsync(source, default);
        var draft = GarmentEditorSession.Open(original); draft.EnableBrandSelection([Scalpers]); draft.Update(draft.Values with { Size = "XL" });
        var renamed = Scalpers with { DisplayName = "Scalpers Original", NormalizedKey = "scalpersoriginal", Version = 2 };
        var changed = original with { Brand = renamed.DisplayName, Version = 2 };
        await store.SaveSnapshotAsync(source.WithBrandCatalog(new(2, [renamed])) with
            { Garments = source.Garments.ToDictionary(p => p.Key, p => p.Key == original.Id ? changed : p.Value) }, default);
        var state = new PwaWardrobeState(store, new(new FakeWardrobeApiClient(), store));
        var saved = await state.SaveGarmentAsync(draft, default);
        Assert.Equal("XL", saved.Size); Assert.Equal("Scalpers Original", saved.Brand); Assert.Equal(Scalpers.Id, saved.BrandId);
        var op = Assert.Single((await store.ReadAsync(default)).Outbox); Assert.Equal(2, op.BaseVersion);
        Assert.False(draft.IsDirty);
    }

    [Fact]
    public async Task BrandRenameCannotOverwriteConcurrentNonBrandMetadata()
    {
        var source = WebFixtures.OutfitReadyWardrobe(); var original = Garment with { Version = 1 };
        source = source with { Garments = source.Garments.ToDictionary(p => p.Key, p => p.Key == original.Id ? original : p.Value) };
        var store = new FakeLocalWardrobeStore(); await store.SaveSnapshotAsync(source, default);
        var draft = GarmentEditorSession.Open(original); draft.EnableBrandSelection([Scalpers]); draft.Update(draft.Values with { Size = "XL" });
        var renamed = Scalpers with { DisplayName = "Scalpers Original", NormalizedKey = "scalpersoriginal", Version = 2 };
        var changed = original with { Brand = renamed.DisplayName, Version = 2, Notes = "Nota de otro dispositivo" };
        await store.SaveSnapshotAsync(source.WithBrandCatalog(new(2, [renamed])) with
            { Garments = source.Garments.ToDictionary(p => p.Key, p => p.Key == original.Id ? changed : p.Value) }, default);
        var state = new PwaWardrobeState(store, new(new FakeWardrobeApiClient(), store));
        await Assert.ThrowsAsync<GarmentChangedException>(() => state.SaveGarmentAsync(draft, default));
        Assert.Equal("XL", draft.Values.Size); Assert.True(draft.IsDirty);
        Assert.Equal("Nota de otro dispositivo", (await store.ReadAsync(default)).Garments[original.Id].Notes);
        Assert.Empty((await store.ReadAsync(default)).Outbox);
    }
}
