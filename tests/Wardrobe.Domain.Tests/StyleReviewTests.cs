using System.Reflection;
using Microsoft.Data.Sqlite;
using Wardrobe.Contracts;
using Wardrobe.Domain;
using Wardrobe.Persistence;
using Wardrobe.Persistence.Sync;
using Xunit;

namespace Wardrobe.Domain.Tests;

public sealed class StyleReviewTests
{
    private static string Fingerprint(ClothingItem item)
    {
        var type = typeof(WardrobeStore).Assembly.GetType("Wardrobe.Persistence.StyleReviewFingerprint");
        Assert.NotNull(type);
        return (string)type!.GetMethod("For")!.Invoke(null, [item])!;
    }
    private static string Apply(WardrobeStore store, string id, string fingerprint, GarmentStyleProfile profile)
    {
        var method = typeof(WardrobeStore).GetMethod("TrySetStyleProfile");
        Assert.NotNull(method);
        try { return method!.Invoke(store, [id, fingerprint, profile])!.ToString()!; }
        catch (TargetInvocationException ex) when (ex.InnerException is not null) { throw ex.InnerException; }
    }
    [Fact]
    public void StyleReviewRepeatDoesNotQueueTwice()
    {
        var (store, _) = LocalSyncFixtures.CreateStore();
        var item = StyleFixtures.Item("W1", "Chino", GarmentStyleProfile.Unknown); item.Size = "42";
        store.Save(item); var fingerprint = Fingerprint(item); var before = store.GetPendingSyncOperations().Count;
        Assert.Equal("Applied", Apply(store, item.Id, fingerprint, GarmentStyleProfile.SmartCasual));
        Assert.Equal("AlreadyApplied", Apply(store, item.Id, fingerprint, GarmentStyleProfile.SmartCasual));
        Assert.Equal(before + 1, store.GetPendingSyncOperations().Count);
        Assert.Equal("42", store.GetById(item.Id)!.Size);
        Assert.Equal(GarmentStyleProfile.SmartCasual, CatalogSnapshotMapper.Deserialize<GarmentSnapshot>(store.GetPendingSyncOperations().Last().Operation.PayloadJson).StyleProfile);
    }
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void StaleManifestCannotOverwriteCorrectedProfileOrMetadata(bool changeProfile)
    {
        var (store, _) = LocalSyncFixtures.CreateStore();
        var item = StyleFixtures.Item("W1", "Chino", GarmentStyleProfile.Unknown); store.Save(item);
        var fingerprint = Fingerprint(item);
        if (changeProfile) item.SetStyleProfile(GarmentStyleProfile.Casual); else item.Size = "44";
        store.Save(item); var before = store.GetPendingSyncOperations().Count;
        Assert.Equal("Stale", Apply(store, item.Id, fingerprint, GarmentStyleProfile.SmartCasual));
        Assert.Equal(before, store.GetPendingSyncOperations().Count);
        Assert.Equal(Fingerprint(item), Fingerprint(store.GetById(item.Id)!));
    }
    [Fact]
    public void ProfileApplyRollsBackWithoutDetachedOutbox()
    {
        var (store, root) = LocalSyncFixtures.CreateStore();
        var item = StyleFixtures.Item("W1", "Camisa", GarmentStyleProfile.Unknown); store.Save(item);
        using var connection = new SqliteConnection("Data Source=" + Path.Combine(root, "wardrobe.db")); connection.Open();
        using var trigger = connection.CreateCommand();
        trigger.CommandText = "CREATE TRIGGER reject_style_outbox BEFORE INSERT ON sync_outbox BEGIN SELECT RAISE(ABORT, 'test outbox failure'); END";
        trigger.ExecuteNonQuery();
        var before = store.GetPendingSyncOperations().Count;
        Assert.Throws<SqliteException>(() => Apply(store, item.Id, Fingerprint(item), GarmentStyleProfile.SmartCasual));
        Assert.Equal(GarmentStyleProfile.Unknown, store.GetById(item.Id)!.StyleProfile);
        Assert.Equal(before, store.GetPendingSyncOperations().Count);
    }
    [Fact]
    public void DeletedGarmentIsNotReclassified()
    {
        var (store, _) = LocalSyncFixtures.CreateStore();
        var item = StyleFixtures.Item("W1", "Camisa", GarmentStyleProfile.Unknown); store.Save(item); store.Trash(item.Id);
        var before = store.GetPendingSyncOperations().Count;
        Assert.Equal("Missing", Apply(store, item.Id, Fingerprint(item), GarmentStyleProfile.SmartCasual));
        Assert.Equal("Missing", Apply(store, "not-present", Fingerprint(item), GarmentStyleProfile.SmartCasual));
        Assert.Equal(before, store.GetPendingSyncOperations().Count);
    }
    [Fact]
    public void StyleReviewFingerprintIsPhotoOrderIndependentAndIncludesMetadata()
    {
        var a = StyleFixtures.Item("W1", "Camisa", GarmentStyleProfile.Unknown);
        var b = StyleFixtures.Item("W1", "Camisa", GarmentStyleProfile.Unknown);
        var front = new ClothingPhoto("W1/front.webp", PhotoRole.Front, "front.jpg", "W1/front.jpg");
        var back = new ClothingPhoto("W1/back.webp", PhotoRole.Back, "back.jpg", "W1/back.jpg");
        a.AddPhoto(front); a.AddPhoto(back); b.AddPhoto(back); b.AddPhoto(front);
        Assert.Equal(Fingerprint(a), Fingerprint(b)); b.Materials = "Lino";
        Assert.NotEqual(Fingerprint(a), Fingerprint(b));
    }
    [Fact]
    public void StyleReviewRejectsInvalidProfileWithoutWriting()
    {
        var (store, _) = LocalSyncFixtures.CreateStore();
        var item = StyleFixtures.Item("W1", "Camisa", GarmentStyleProfile.Unknown); store.Save(item);
        Assert.Throws<ArgumentOutOfRangeException>(() => Apply(store, item.Id, Fingerprint(item), (GarmentStyleProfile)999));
        Assert.Single(store.GetPendingSyncOperations());
    }
}
