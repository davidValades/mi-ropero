using Wardrobe.Contracts;
using Wardrobe.DesktopSync;
using Wardrobe.Domain;
using Wardrobe.Persistence.Sync;
using Xunit;
using Wardrobe.Persistence.Photos;
using System.Security.Cryptography;

namespace Wardrobe.Domain.Tests;

public sealed class LocalPhotoProviderTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PendingOrChangedApprovalNeverUploads(bool changed)
    {
        var (store, root) = LocalSyncFixtures.CreateStore();
        var photos = Path.Combine(root, "photos");
        var studio = Path.Combine(photos, "W901", "studio", "front.webp");
        Directory.CreateDirectory(Path.GetDirectoryName(studio)!);
        File.WriteAllBytes(studio, [1]);
        var approvals = new StudioApprovalStore(photos);
        var lease = approvals.MarkPending("W901/front.webp");
        if (changed)
        {
            Assert.True(approvals.TryApprove("W901/front.webp", lease.Generation,
                Convert.ToHexString(SHA256.HashData(new byte[] { 1 })).ToLowerInvariant()));
            File.WriteAllBytes(studio, [2]);
        }
        var item = ClothingItem.Create("W901", "Camisa");
        item.AddPhoto(new("W901/front.webp", PhotoRole.Front, "front.webp", "W901/front.webp"));
        store.Save(item);
        var error = await Assert.ThrowsAsync<DesktopPhotoReviewRequiredException>(() =>
            new LocalPhotoProvider(photos).PrepareAsync(Assert.Single(store.GetPendingSyncOperations()), CancellationToken.None));
        Assert.Equal(changed ? StudioApprovalStatus.Changed : StudioApprovalStatus.Pending, error.Status);
        Assert.Single(store.GetPendingSyncOperations());
        // The rejected upload stream must be closed, including the duplicate-hash route.
        using var exclusive = new FileStream(studio, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UnreviewedStudioNeverUploads(bool corruptLedger)
    {
        var (store, root) = LocalSyncFixtures.CreateStore();
        var photos = Path.Combine(root, "photos");
        var studio = Path.Combine(photos, "W901", "studio", "front.webp");
        Directory.CreateDirectory(Path.GetDirectoryName(studio)!);
        File.WriteAllBytes(studio, [1, 2, 3]);
        File.WriteAllBytes(Path.Combine(photos, "W901", "front.webp"), [9, 8, 7]);
        File.WriteAllText(Path.Combine(photos, corruptLedger ? "studio-approvals.json" : "studio-review.md"),
            corruptLedger ? "{broken" : "- `W901/front.webp` — Necesita revisión");
        var item = ClothingItem.Create("W901", "Camisa");
        item.AddPhoto(new ClothingPhoto("W901/front.webp", PhotoRole.Front, "front.webp", "W901/front.webp"));
        store.Save(item);
        var pending = Assert.Single(store.GetPendingSyncOperations());
        var exception = await Record.ExceptionAsync(async () =>
        {
            var result = await new LocalPhotoProvider(photos).PrepareAsync(pending, CancellationToken.None);
            foreach (var media in result.MediaUploads) await media.Content.DisposeAsync();
        });
        Assert.IsAssignableFrom<IOException>(exception);
        Assert.Single(store.GetPendingSyncOperations());
        Assert.Equal(new byte[] { 9, 8, 7 }, File.ReadAllBytes(Path.Combine(photos, "W901", "front.webp")));
    }

    [Theory]
    [InlineData("styleProfile")]
    [InlineData("StyleProfile")]
    public async Task LegacyPhotoPreparationKeepsStyleFieldAbsent(string propertyName)
    {
        var (store, root) = LocalSyncFixtures.CreateStore();
        store.Save(ClothingItem.Create("W1", "Camisa"));
        var pending = Assert.Single(store.GetPendingSyncOperations());
        var json = System.Text.Json.Nodes.JsonNode.Parse(pending.Operation.PayloadJson)!.AsObject();
        json.Remove("styleProfile"); json.Remove("StyleProfile");
        // Preserve legacy spelling of another property while the style field is absent.
        if (propertyName == "StyleProfile") { json["Id"] = json["id"]!.DeepClone(); json.Remove("id"); }
        var legacy = pending with { Operation = pending.Operation with { PayloadJson = json.ToJsonString() } };
        var result = await new LocalPhotoProvider(Path.Combine(root, "photos")).PrepareAsync(legacy, CancellationToken.None);
        var outgoing = System.Text.Json.Nodes.JsonNode.Parse(result.Operation.PayloadJson)!.AsObject();
        Assert.DoesNotContain(outgoing, p => p.Key.Equals("styleProfile", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(pending.Operation.OperationId, result.Operation.OperationId);
        Assert.Equal(legacy.Operation.PayloadJson, json.ToJsonString());
    }

    [Theory]
    [InlineData(GarmentStyleProfile.Unknown)]
    [InlineData(GarmentStyleProfile.SmartCasual)]
    public async Task ExplicitStyleSurvivesPhotoPreparation(GarmentStyleProfile profile)
    {
        var (store, root) = LocalSyncFixtures.CreateStore();
        var photos = Path.Combine(root, "photos");
        var studio = Path.Combine(photos, "W1", "studio", "front.webp");
        Directory.CreateDirectory(Path.GetDirectoryName(studio)!);
        File.WriteAllBytes(studio, [1, 2, 3]);
        var item = StyleFixtures.Item("W1", "Zapatillas", profile);
        item.AddPhoto(new("W1/front.webp", PhotoRole.Front, "front.jpeg", "W1/originals/front.jpeg"));
        store.Save(item);
        var pending = Assert.Single(store.GetPendingSyncOperations());
        // Populate the operation explicitly to isolate photo enrichment from persistence mapping.
        var snapshot = CatalogSnapshotMapper.Deserialize<GarmentSnapshot>(pending.Operation.PayloadJson) with { StyleProfile = profile };
        pending = pending with { Operation = pending.Operation with { PayloadJson = CatalogSnapshotMapper.Serialize(snapshot) } };
        var result = await new LocalPhotoProvider(photos).PrepareAsync(pending, CancellationToken.None);
        try
        {
            var outgoing = CatalogSnapshotMapper.Deserialize<GarmentSnapshot>(result.Operation.PayloadJson);
            Assert.Equal(profile, outgoing.StyleProfile);
            Assert.NotNull(Assert.Single(outgoing.Photos).Sha256);
            Assert.Null(outgoing.Photos[0].SourceSha256);
            Assert.Single(result.MediaUploads);
        }
        finally { foreach (var upload in result.MediaUploads) await upload.Content.DisposeAsync(); }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OnlyStudioPhotosAreUploadedEvenWhenTheOriginalIsMissing(bool hasOriginal)
    {
        var (store, root) = LocalSyncFixtures.CreateStore();
        var photos = Path.Combine(root, "photos");
        var studio = Path.Combine(photos, "W901", "studio", "front.jpg");
        Directory.CreateDirectory(Path.GetDirectoryName(studio)!);
        byte[] approved = [1, 2, 3, 4];
        File.WriteAllBytes(studio, approved);
        if (hasOriginal) File.WriteAllBytes(Path.Combine(photos, "W901", "front.jpg"), [5, 6, 7, 8]);
        var item = ClothingItem.Create("W901", "Camisa");
        item.AddPhoto(new ClothingPhoto("W901/front.jpg", PhotoRole.Front, "front.jpg", "W901/front.jpg"));
        store.Save(item);

        var pending = Assert.Single(store.GetPendingSyncOperations());
        var legacy = CatalogSnapshotMapper.Deserialize<GarmentSnapshot>(pending.Operation.PayloadJson);
        legacy = legacy with { Photos = legacy.Photos.Select(photo => photo with {
            SourceSha256 = new string('a', 64), SourceBytes = 999, SourceContentType = "image/jpeg"
        }).ToArray() };
        pending = pending with { Operation = pending.Operation with { PayloadJson = CatalogSnapshotMapper.Serialize(legacy) } };
        var prepared = await new LocalPhotoProvider(photos).PrepareAsync(pending, CancellationToken.None);
        try
        {
            var upload = Assert.Single(prepared.MediaUploads);
            using var bytes = new MemoryStream();
            await upload.Content.CopyToAsync(bytes);
            Assert.Equal(approved, bytes.ToArray());
            var photo = Assert.Single(CatalogSnapshotMapper.Deserialize<GarmentSnapshot>(prepared.Operation.PayloadJson).Photos);
            Assert.Equal(upload.Sha256, photo.Sha256);
            Assert.Null(photo.SourceSha256);
            Assert.Null(photo.SourceBytes);
            Assert.Null(photo.SourceContentType);
        }
        finally { foreach (var media in prepared.MediaUploads) await media.Content.DisposeAsync(); }
    }

    [Fact]
    public async Task MissingStudioPhotoStopsSyncInsteadOfUploadingTheOriginal()
    {
        var (store, root) = LocalSyncFixtures.CreateStore();
        var photos = Path.Combine(root, "photos");
        Directory.CreateDirectory(Path.Combine(photos, "W901"));
        File.WriteAllBytes(Path.Combine(photos, "W901", "front.jpg"), [5, 6, 7, 8]);
        var item = ClothingItem.Create("W901", "Camisa");
        item.AddPhoto(new ClothingPhoto("W901/front.jpg", PhotoRole.Front, "front.jpg", "W901/front.jpg"));
        store.Save(item);

        await Assert.ThrowsAsync<IOException>(() => new LocalPhotoProvider(photos).PrepareAsync(
            Assert.Single(store.GetPendingSyncOperations()), CancellationToken.None));
        Assert.Single(store.GetPendingSyncOperations());
    }
}
