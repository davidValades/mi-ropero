using System.Security.Cryptography;
using Wardrobe.Persistence.Photos;
using Wardrobe.App;
using Wardrobe.Domain;
using Microsoft.Data.Sqlite;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Wardrobe.DesktopSync;
using Xunit;

namespace Wardrobe.Domain.Tests;

public sealed class StudioApprovalTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("wardrobe-approval-").FullName;
    private const string Relative = "W901/front.webp";
    private static string Hash(byte value) => Convert.ToHexString(SHA256.HashData(new byte[] { value })).ToLowerInvariant();
    private StudioApprovalStore Store => new(_root);

    [Fact]
    public void PendingStudioNeverUploads()
    {
        Assert.Equal(StudioApprovalStatus.LegacyApproved, Store.GetStatus(Relative, Hash(1)));
        var lease = Store.MarkPending(Relative);
        Assert.Equal(StudioApprovalStatus.Pending, Store.GetStatus(Relative, Hash(1)));
        Assert.True(Store.TryApprove(Relative, lease.Generation, Hash(1)));
        Assert.Equal(StudioApprovalStatus.Approved, Store.GetStatus(Relative, Hash(1)));
    }

    [Fact]
    public void ChangedApprovedBytesNeverUpload()
    {
        var lease = Store.MarkPending(Relative);
        Assert.True(Store.TryApprove(Relative, lease.Generation, Hash(1)));
        Assert.Equal(StudioApprovalStatus.Changed, Store.GetStatus(Relative, Hash(2)));
    }

    [Fact]
    public void LegacyReviewRemainsPending()
    {
        File.WriteAllText(Path.Combine(_root, "studio-review.md"), "- `W901/front.webp` — Revisar");
        Assert.Equal(StudioApprovalStatus.Pending, Store.GetStatus(Relative, Hash(1)));
        var lease = Store.MarkPending(Relative);
        Assert.True(Store.TryApprove(Relative, lease.Generation, Hash(1)));
        Assert.Equal(StudioApprovalStatus.Approved, Store.GetStatus(Relative, Hash(1)));
        Assert.Contains("Revisar", File.ReadAllText(Path.Combine(_root, "studio-review.md")));
    }

    [Theory]
    [InlineData("{broken")]
    [InlineData("{}")]
    [InlineData("null")]
    public void CorruptApprovalLedgerFailsClosed(string data)
    {
        File.WriteAllText(Path.Combine(_root, "studio-approvals.json"), data);
        Assert.Equal(StudioApprovalStatus.Unavailable, Store.GetStatus(Relative, Hash(1)));
        Assert.Throws<IOException>(() => Store.MarkPending(Relative));
        Assert.Equal(data, File.ReadAllText(Path.Combine(_root, "studio-approvals.json")));
    }

    [Fact]
    public void StaleApprovalCannotReplaceLaterChoice()
    {
        var old = Store.MarkPending(Relative);
        var latest = Store.MarkPending(Relative);
        Assert.False(Store.TryApprove(Relative, old.Generation, Hash(1)));
        Assert.False(Store.TryRestore(Relative, old));
        Assert.True(Store.TryApprove(Relative, latest.Generation, Hash(2)));
        Assert.Equal(StudioApprovalStatus.Approved, Store.GetStatus(Relative, Hash(2)));
    }

    [Fact]
    public void RollbackRestoresPreviousApprovalWithoutReusingGeneration()
    {
        var first = Store.MarkPending(Relative);
        Assert.True(Store.TryApprove(Relative, first.Generation, Hash(1)));
        var replacement = Store.MarkPending(Relative);
        Assert.True(Store.TryRestore(Relative, replacement));
        Assert.Equal(StudioApprovalStatus.Approved, Store.GetStatus(Relative, Hash(1)));
        Assert.False(Store.TryApprove(Relative, replacement.Generation, Hash(2)));
        Assert.True(Store.MarkPending(Relative).Generation > replacement.Generation);
    }

    [Fact]
    public void FailureAfterFileMoveCannotApproveNewBytes()
    {
        var destination = Path.Combine(_root, "W901", "studio", "front.webp");
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        File.WriteAllBytes(destination, [1]);
        var candidate = Path.Combine(_root, "candidate.webp");
        File.WriteAllBytes(candidate, [2]);
        var publisher = new StudioPublicationService(_root, Store, new FailAfterMove());
        Assert.Throws<IOException>(() => publisher.Publish(Relative, candidate, Hash(2)));
        Assert.Equal(new byte[] { 1 }, File.ReadAllBytes(destination));
        Assert.NotEqual(StudioApprovalStatus.Approved, Store.GetStatus(Relative, Hash(2)));
        Assert.Equal(new byte[] { 2 }, File.ReadAllBytes(candidate));
    }

    [Fact]
    public void PublicationRollbackRestoresOldBytesAndApproval()
    {
        var destination = Path.Combine(_root, "W901", "studio", "front.webp");
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        File.WriteAllBytes(destination, [1]);
        var initial = Store.MarkPending(Relative);
        Assert.True(Store.TryApprove(Relative, initial.Generation, Hash(1)));
        var candidate = Path.Combine(_root, "candidate.webp");
        File.WriteAllBytes(candidate, [2]);
        var publisher = new StudioPublicationService(_root, Store);
        var receipt = publisher.Publish(Relative, candidate, Hash(2));
        Assert.Equal(StudioApprovalStatus.Pending, Store.GetStatus(Relative, Hash(2)));
        Assert.True(publisher.RollBack(receipt));
        Assert.Equal(new byte[] { 1 }, File.ReadAllBytes(destination));
        Assert.Equal(StudioApprovalStatus.Approved, Store.GetStatus(Relative, Hash(1)));
    }

    [Fact]
    public void ChangedCandidateAndStaleReceiptCannotOverwriteLaterChoice()
    {
        var candidate = Path.Combine(_root, "candidate.webp");
        File.WriteAllBytes(candidate, [2]);
        var publisher = new StudioPublicationService(_root, Store);
        Assert.Throws<IOException>(() => publisher.Publish(Relative, candidate, Hash(1)));
        var first = publisher.Publish(Relative, candidate, Hash(2));
        File.WriteAllBytes(candidate, [3]);
        var second = publisher.Publish(Relative, candidate, Hash(3));
        Assert.False(publisher.RollBack(first));
        Assert.Equal(new byte[] { 3 }, File.ReadAllBytes(second.DestinationPath));
        publisher.Complete(second);
        Assert.True(File.Exists(candidate));
    }

    [Fact]
    public void PublicationUnderUploadLockKeepsPriorApproval()
    {
        if (!OperatingSystem.IsWindows()) return;
        var destination = Path.Combine(_root, "W901", "studio", "front.webp");
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        File.WriteAllBytes(destination, [1]);
        var candidate = Path.Combine(_root, "candidate.webp");
        File.WriteAllBytes(candidate, [2]);
        using var uploading = new FileStream(destination, FileMode.Open, FileAccess.Read, FileShare.Read);
        var error = Record.Exception(() => new StudioPublicationService(_root, Store).Publish(Relative, candidate, Hash(2)));
        Assert.NotNull(error);
        Assert.Equal(new byte[] { 1 }, File.ReadAllBytes(destination));
        Assert.Equal(StudioApprovalStatus.LegacyApproved, Store.GetStatus(Relative, Hash(1)));
    }

    [Fact]
    public async Task SynchronizationAfterPublishCannotApproveFailedCatalogSave()
    {
        var database = Path.Combine(_root, "wardrobe.db");
        var store = new Wardrobe.Persistence.WardrobeStore(database);
        store.Initialize();
        var item = ClothingItem.Create("W901", "Camisa");
        item.AddPhoto(new(Relative, PhotoRole.Front, "front.webp", Relative));
        store.Save(item);
        var destination = Path.Combine(_root, "W901", "studio", "front.webp");
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        File.WriteAllBytes(destination, [1]);
        var initial = Store.MarkPending(Relative);
        Assert.True(Store.TryApprove(Relative, initial.Generation, Hash(1)));
        var candidate = Path.Combine(_root, "candidate.webp");
        File.WriteAllBytes(candidate, [2]);
        var publisher = new StudioPublicationService(_root, Store);
        var receipt = publisher.Publish(Relative, candidate, Hash(2));
        PreparedDesktopOperation? upload = null;
        Exception? uploadError = null;
        try
        {
            try { upload = await new LocalPhotoProvider(_root).PrepareAsync(Assert.Single(store.GetPendingSyncOperations()), CancellationToken.None); }
            catch (Exception exception) { uploadError = exception; }
            using var connection = new SqliteConnection("Data Source=" + database + ";Pooling=False");
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "CREATE TRIGGER fail_photo_save BEFORE UPDATE ON clothing_items BEGIN SELECT RAISE(ABORT, 'synthetic save failure'); END;";
            command.ExecuteNonQuery();
            Assert.Throws<SqliteException>(() => store.Save(item));
            var rollbackError = Record.Exception(() => publisher.RollBack(receipt));
            Assert.NotEqual(StudioApprovalStatus.Approved, Store.GetStatus(Relative, Hash(2)));
            Assert.IsType<DesktopPhotoReviewRequiredException>(uploadError);
            Assert.Null(upload);
            Assert.Null(rollbackError);
            Assert.Equal(new byte[] { 1 }, File.ReadAllBytes(destination));
            Assert.Single(store.GetPendingSyncOperations());
        }
        finally { if (upload is not null) foreach (var media in upload.MediaUploads) await media.Content.DisposeAsync(); }
    }

    [Fact]
    public async Task BusyApprovalWriterCannotMasqueradeAsCleanupFailure()
    {
        var candidate = Path.Combine(_root, "candidate.webp");
        File.WriteAllBytes(candidate, [2]);
        var publisher = new StudioPublicationService(_root, Store);
        var receipt = publisher.Publish(Relative, candidate, Hash(2));
        var canonical = Path.TrimEndingDirectorySeparator(Path.GetFullPath(_root));
        if (OperatingSystem.IsWindows()) canonical = canonical.ToUpperInvariant();
        var name = "WardrobeStudioApproval-" + Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(canonical)));
        using var ready = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var blocker = Task.Run(() =>
        {
            using var mutex = new Mutex(false, name);
            mutex.WaitOne(); ready.Set();
            try { release.Wait(); }
            finally { mutex.ReleaseMutex(); }
        });
        try
        {
            Assert.True(ready.Wait(TimeSpan.FromSeconds(5)));
            var error = Record.Exception(() => publisher.Complete(receipt));
            Assert.IsType<StudioPublicationApprovalException>(error);
            Assert.True(File.Exists(receipt.DestinationPath));
        }
        finally { release.Set(); await blocker; }
        Assert.Equal(StudioApprovalStatus.Pending, Store.GetStatus(Relative, Hash(2)));
    }

    private sealed class FailAfterMove : StudioPublicationFiles
    {
        private bool _failed;
        public override void Move(string source, string destination, bool overwrite)
        {
            base.Move(source, destination, overwrite);
            if (!_failed && source.EndsWith(".pending", StringComparison.Ordinal))
            { _failed = true; throw new IOException("Synthetic failure after move"); }
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PhotoReplacementQueuesGarmentUpsertAndSaveFailureRestoresOldBytes(bool failSave)
    {
        var database = Path.Combine(_root, "wardrobe.db");
        var store = new Wardrobe.Persistence.WardrobeStore(database);
        store.Initialize();
        var item = ClothingItem.Create("W901", "Camisa");
        item.Brand = "Marca sin modificar";
        item.AddPhoto(new(Relative, PhotoRole.Front, "front.webp", Relative));
        store.Save(item);
        var before = store.GetPendingSyncOperations().Count;
        var destination = Path.Combine(_root, "W901", "studio", "front.webp");
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        File.WriteAllBytes(destination, [1]);
        var candidate = Path.Combine(_root, "candidate.webp");
        File.WriteAllBytes(candidate, [2]);
        if (failSave)
        {
            using var connection = new SqliteConnection("Data Source=" + database + ";Pooling=False");
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "CREATE TRIGGER fail_photo_save BEFORE UPDATE ON clothing_items BEGIN SELECT RAISE(ABORT, 'synthetic save failure'); END;";
            command.ExecuteNonQuery();
            Assert.Throws<SqliteException>(() => GarmentSaveService.SaveReplacement(store, _root, Relative, candidate, Hash(2)));
            Assert.Equal(new byte[] { 1 }, File.ReadAllBytes(destination));
            Assert.Equal(before, store.GetPendingSyncOperations().Count);
            Assert.NotEqual(StudioApprovalStatus.Approved, Store.GetStatus(Relative, Hash(2)));
        }
        else
        {
            GarmentSaveService.SaveReplacement(store, _root, Relative, candidate, Hash(2));
            Assert.Equal(new byte[] { 2 }, File.ReadAllBytes(destination));
            Assert.Equal(before + 1, store.GetPendingSyncOperations().Count);
            Assert.Equal(StudioApprovalStatus.Approved, Store.GetStatus(Relative, Hash(2)));
        }
        Assert.Equal("Marca sin modificar", Assert.Single(store.GetAll()).Brand);
        Assert.True(File.Exists(candidate));
    }

    [Fact]
    public void UnreviewedImportCannotBecomeLegacyApproved()
    {
        var store = new Wardrobe.Persistence.WardrobeStore(Path.Combine(_root, "wardrobe.db"));
        store.Initialize();
        var source = Path.Combine(_root, "outside.png");
        using (var image = new Image<Rgba32>(100, 150, new Rgba32(180, 180, 180)))
        {
            for (var y = 20; y < 130; y++) for (var x = 20; x < 80; x++) image[x, y] = new Rgba32(40, 60, 80);
            image.SaveAsPng(source);
        }
        var item = ClothingItem.Create("W902", "Camiseta");
        var photos = Path.Combine(_root, "photos");
        GarmentSaveService.Save(store, item, photos, new[] { source });
        var photo = Assert.Single(item.Photos);
        var studio = Path.Combine(photos, "W902", "studio", Path.GetFileName(photo.RelativePath));
        Assert.Equal(StudioApprovalStatus.Pending, new StudioApprovalStore(photos).GetStatus(photo.RelativePath, StudioPublicationService.Hash(studio)));
        Assert.True(File.Exists(source));
    }

    [Theory]
    [InlineData("../front.webp")]
    [InlineData("W901/../../front.webp")]
    [InlineData("W901/studio/front.webp")]
    [InlineData("W901/front.exe")]
    public void ForeignOrInvalidPathsCannotBeApproved(string relative)
    {
        Assert.Throws<IOException>(() => Store.MarkPending(relative));
        Assert.Equal(StudioApprovalStatus.Unavailable, Store.GetStatus(relative, Hash(1)));
        Assert.False(File.Exists(Path.Combine(_root, "studio-approvals.json")));
    }

    public void Dispose() => Directory.Delete(_root, true);
}
