using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Wardrobe.Domain;
using Wardrobe.Media;
using Xunit;

namespace Wardrobe.Domain.Tests;

public sealed class PhotoImportTests
{
    [Fact]
    public void ImportCreatesSemanticLocalPhotoAndKeepsSelectedSource()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"wardrobe-import-{Guid.NewGuid():N}");
        var sourceDirectory = Path.Combine(directory, "incoming");
        var photosRoot = Path.Combine(directory, "photos");
        Directory.CreateDirectory(sourceDirectory);
        var sourcePath = Path.Combine(sourceDirectory, "IMG_1234.png");
        try
        {
            using (var source = new Image<Rgba32>(120, 80, new Rgba32(40, 120, 200))) source.SaveAsPng(sourcePath);
            var sourceBytes = File.ReadAllBytes(sourcePath);

            var imported = new PhotoImportService().Import("W100", photosRoot, [sourcePath]);

            var photo = Assert.Single(imported).Photo;
            Assert.Equal("W100/front.webp", photo.RelativePath);
            Assert.Equal(PhotoRole.Front, photo.Role);
            Assert.Equal("IMG_1234.png", photo.SourceFileName);
            Assert.Equal("external/W100/IMG_1234.png", photo.SourceRelativePath);
            Assert.True(File.Exists(Path.Combine(photosRoot, "W100", "front.webp")));
            Assert.True(File.Exists(sourcePath));
            using var normalized = Image.Load<Rgba32>(Path.Combine(photosRoot, "W100", "front.webp"));
            Assert.Equal(120, normalized.Width);
            Assert.Equal(80, normalized.Height);
            var encoded = File.ReadAllBytes(Path.Combine(photosRoot, "W100", "front.webp"));
            Assert.Equal("RIFF", System.Text.Encoding.ASCII.GetString(encoded, 0, 4));
            Assert.Equal("WEBP", System.Text.Encoding.ASCII.GetString(encoded, 8, 4));
            Assert.Equal(sourceBytes, File.ReadAllBytes(sourcePath));
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
    }
}
