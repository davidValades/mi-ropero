using System.Text.Json;
using Microsoft.Data.Sqlite;
using Wardrobe.Domain;
using Wardrobe.Persistence;
using Wardrobe.Persistence.Sync;
using Wardrobe.StyleReview;
using Xunit;

namespace Wardrobe.Domain.Tests;

public sealed class StyleReviewCliTests
{
    private static (WardrobeStore Store, string Root, string Db, string Manifest) Fixture()
    {
        var (store, root) = LocalSyncFixtures.CreateStore();
        store.Save(StyleFixtures.Item("W1", "Chino", GarmentStyleProfile.Unknown));
        return (store, root, Path.Combine(root, "wardrobe.db"), Path.Combine(root, "review.json"));
    }
    private static int Run(params string[] args) => StyleReviewCli.Run(args, new StringWriter());
    private static void WriteManifest(string file, ClothingItem item, int profile, string evidence, bool duplicate = false)
    {
        var entry = new { itemId = item.Id, expectedFingerprint = StyleReviewFingerprint.For(item), profile, evidence };
        File.WriteAllText(file, JsonSerializer.Serialize(duplicate ? new[] { entry, entry } : [entry]));
    }
    [Fact]
    public void StyleReviewCliExportAndCheckAreReadOnlyEvenWithLegacySchema()
    {
        var fixture = Fixture();
        using (var connection = new SqliteConnection("Data Source=" + fixture.Db + ";Pooling=False"))
        {
            connection.Open(); using var command = connection.CreateCommand();
            command.CommandText = "ALTER TABLE clothing_items DROP COLUMN style_profile"; command.ExecuteNonQuery();
        }
        var before = File.ReadAllBytes(fixture.Db);
        Assert.Equal(0, Run("export", "--database", fixture.Db, "--output", fixture.Manifest));
        using var manifest = JsonDocument.Parse(File.ReadAllText(fixture.Manifest));
        Assert.Equal(0, manifest.RootElement[0].GetProperty("profile").GetInt32());
        Assert.Equal("", manifest.RootElement[0].GetProperty("evidence").GetString());
        Assert.Equal(0, Run("check", "--database", fixture.Db, "--manifest", fixture.Manifest));
        Assert.Equal(before, File.ReadAllBytes(fixture.Db));
    }
    [Theory]
    [InlineData(3, "", false)] [InlineData(999, "Visible", false)] [InlineData(3, "Visible", true)]
    public void StyleReviewCliRejectsUnsafeManifest(int profile, string evidence, bool duplicate)
    {
        var fixture = Fixture(); WriteManifest(fixture.Manifest, fixture.Store.GetById("W1")!, profile, evidence, duplicate);
        var before = fixture.Store.GetPendingSyncOperations().Count;
        Assert.NotEqual(0, Run("check", "--database", fixture.Db, "--manifest", fixture.Manifest));
        Assert.NotEqual(0, Run("apply", "--database", fixture.Db, "--manifest", fixture.Manifest, "--backup-directory", Path.Combine(fixture.Root, "backups"), "--confirm"));
        Assert.Equal(before, fixture.Store.GetPendingSyncOperations().Count);
    }
    [Fact]
    public void StyleReviewCliApplyRequiresConfirmationAndHasVerifiedPreChangeBackup()
    {
        var fixture = Fixture(); WriteManifest(fixture.Manifest, fixture.Store.GetById("W1")!, 3, "Chino de sarga, cintura estructurada y corte recto.");
        var backups = Path.Combine(fixture.Root, "backups");
        var args = new[] { "apply", "--database", fixture.Db, "--manifest", fixture.Manifest, "--backup-directory", backups };
        Assert.NotEqual(0, Run(args));
        Assert.Equal(GarmentStyleProfile.Unknown, fixture.Store.GetById("W1")!.StyleProfile);
        Assert.Equal(0, Run([.. args, "--confirm"]));
        var backup = Assert.Single(Directory.GetFiles(backups, "*.db"));
        Assert.Equal(GarmentStyleProfile.Unknown, new WardrobeStore(backup).GetById("W1")!.StyleProfile);
        Assert.Equal(GarmentStyleProfile.SmartCasual, fixture.Store.GetById("W1")!.StyleProfile);
        var before = fixture.Store.GetPendingSyncOperations().Count;
        Assert.Equal(0, Run([.. args, "--confirm"]));
        Assert.Equal(before, fixture.Store.GetPendingSyncOperations().Count);
    }
    [Fact]
    public void StyleReviewCliExportCanKeepConsistentSnapshotWithoutMigratingSource()
    {
        var fixture = Fixture();
        var snapshot = Path.Combine(fixture.Root, "review-snapshot.db");
        Assert.Equal(0, Run("export", "--database", fixture.Db, "--output", fixture.Manifest, "--snapshot-output", snapshot));
        Assert.Equal(StyleReviewFingerprint.For(fixture.Store.GetById("W1")!), StyleReviewFingerprint.For(new WardrobeStore(snapshot).GetById("W1")!));
        Assert.Single(fixture.Store.GetPendingSyncOperations());
    }
    [Fact]
    public void StyleReviewCliMissingDatabaseIsNotCreated()
    {
        var fixture = Fixture(); var missing = Path.Combine(fixture.Root, "missing.db");
        Assert.NotEqual(0, Run("export", "--database", missing, "--output", fixture.Manifest));
        Assert.False(File.Exists(missing));
    }
    [Fact]
    public void StyleReviewCliStaleCheckDoesNotWriteAndUnknownEmptyIsPending()
    {
        var fixture = Fixture(); var item = fixture.Store.GetById("W1")!;
        WriteManifest(fixture.Manifest, item, 3, "Photo reviewed"); item.Size = "44"; fixture.Store.Save(item);
        var before = fixture.Store.GetPendingSyncOperations().Count;
        Assert.NotEqual(0, Run("check", "--database", fixture.Db, "--manifest", fixture.Manifest));
        Assert.Equal(before, fixture.Store.GetPendingSyncOperations().Count);
        WriteManifest(fixture.Manifest, item, 0, ""); item.SetStyleProfile(GarmentStyleProfile.Casual); fixture.Store.Save(item);
        Assert.Equal(0, Run("apply", "--database", fixture.Db, "--manifest", fixture.Manifest, "--backup-directory", Path.Combine(fixture.Root, "backups"), "--confirm"));
        Assert.Equal(GarmentStyleProfile.Casual, fixture.Store.GetById("W1")!.StyleProfile);
    }
}
