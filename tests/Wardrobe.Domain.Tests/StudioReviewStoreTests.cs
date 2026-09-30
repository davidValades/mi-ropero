using Wardrobe.Media;
using Xunit;

namespace Wardrobe.Domain.Tests;

public sealed class StudioReviewStoreTests
{
    [Fact]
    public void ApprovingReviewRemovesReportEntryAndKeepsSource()
    {
        var directory = CreateReviewDirectory();
        try
        {
            var sourcePath = Path.Combine(directory, "W001", "front.jpg");
            File.WriteAllText(sourcePath, "source");
            WriteReport(directory, "W001/front.jpg", "Comprueba el recorte.");

            var store = new StudioReviewStore();
            store.Approve(directory, "W001/front.jpg");

            Assert.True(File.Exists(sourcePath));
            Assert.Empty(store.Load(directory));
        }
        finally
        {
            DeleteReviewDirectory(directory);
        }
    }

    [Fact]
    public void DeletingReviewSourceRemovesOnlyLocalCopyAndReportEntry()
    {
        var directory = CreateReviewDirectory();
        var externalDirectory = Path.Combine(Path.GetTempPath(), $"wardrobe-external-{Guid.NewGuid():N}");
        Directory.CreateDirectory(externalDirectory);
        var externalPath = Path.Combine(externalDirectory, "original.jpg");
        try
        {
            var sourcePath = Path.Combine(directory, "W001", "front.jpg");
            File.WriteAllText(sourcePath, "local copy");
            File.WriteAllText(externalPath, "outside source");
            WriteReport(directory, "W001/front.jpg", "Comprueba el recorte.");

            new StudioReviewStore().DeleteLocalSource(directory, "W001/front.jpg");

            Assert.False(File.Exists(sourcePath));
            Assert.True(File.Exists(externalPath));
            Assert.Empty(new StudioReviewStore().Load(directory));
        }
        finally
        {
            DeleteReviewDirectory(directory);
            if (Directory.Exists(externalDirectory)) Directory.Delete(externalDirectory, recursive: true);
        }
    }

    [Fact]
    public void DeletingPathOutsidePhotosRootIsRejected()
    {
        var directory = CreateReviewDirectory();
        try
        {
            Assert.Throws<ArgumentException>(() => new StudioReviewStore().DeleteLocalSource(directory, "../outside.jpg"));
        }
        finally
        {
            DeleteReviewDirectory(directory);
        }
    }

    private static string CreateReviewDirectory()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"wardrobe-review-store-{Guid.NewGuid():N}");
        Directory.CreateDirectory(Path.Combine(directory, "W001"));
        return directory;
    }

    private static void WriteReport(string photosRoot, string relativePath, string reason)
    {
        File.WriteAllText(
            Path.Combine(photosRoot, "studio-review.md"),
            $"# Revisión manual de fotos\n\n- `{relativePath}` — {reason}\n");
    }

    private static void DeleteReviewDirectory(string directory)
    {
        if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
    }
}
