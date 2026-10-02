using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Wardrobe.Media;
using Xunit;

namespace Wardrobe.Domain.Tests;

public sealed class StudioPhotoProcessorTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("old-version")]
    [InlineData(StudioPhotoProcessor.CurrentVersion)]
    public void LibraryNeverOverwritesAnExistingRetouchedPhoto(string? version)
    {
        var root = Path.Combine(Path.GetTempPath(), "wardrobe-preserve-studio-" + Guid.NewGuid().ToString("N"));
        var item = Path.Combine(root, "W901");
        var studio = Path.Combine(item, "studio", "front.jpg");
        Directory.CreateDirectory(Path.GetDirectoryName(studio)!);
        try
        {
            using (var source = new Image<Rgba32>(100, 100, new Rgba32(220, 40, 40)))
                source.SaveAsJpeg(Path.Combine(item, "front.jpg"));
            using (var approved = new Image<Rgba32>(80, 100, new Rgba32(30, 90, 210)))
                approved.SaveAsJpeg(studio);
            var approvedBytes = File.ReadAllBytes(studio);
            File.SetLastWriteTimeUtc(studio, DateTime.UtcNow.AddDays(-10));
            if (version is not null) File.WriteAllText(Path.Combine(root, ".studio-version"), version);

            var result = new StudioPhotoProcessor().ProcessLibrary(root);

            Assert.Equal(approvedBytes, File.ReadAllBytes(studio));
            Assert.Equal(0, result.Processed);
            Assert.Equal(1, result.Skipped);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void LibraryWritesProcessorVersionAndSkipsUnchangedOutputs()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"wardrobe-library-{Guid.NewGuid():N}");
        var itemDirectory = Path.Combine(directory, "W001");
        Directory.CreateDirectory(itemDirectory);
        var sourcePath = Path.Combine(itemDirectory, "front.jpg");
        try
        {
            using (var source = new Image<Rgba32>(100, 100, new Rgba32(220, 40, 40))) source.SaveAsJpeg(sourcePath);
            var processor = new StudioPhotoProcessor();

            var first = processor.ProcessLibrary(directory);
            var second = processor.ProcessLibrary(directory);

            Assert.Equal(1, first.Processed);
            Assert.Equal(0, first.Skipped);
            Assert.Equal(0, second.Processed);
            Assert.Equal(1, second.Skipped);
            Assert.Equal(StudioPhotoProcessor.CurrentVersion, File.ReadAllText(Path.Combine(directory, ".studio-version")));
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void StudioOutputRemovesAFlatBackgroundAroundTheGarment()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"wardrobe-cutout-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        var sourcePath = Path.Combine(directory, "source.png");
        var outputPath = Path.Combine(directory, "studio.jpg");
        try
        {
            using (var source = new Image<Rgba32>(400, 300, new Rgba32(160, 160, 160)))
            {
                for (var y = 40; y < 260; y++)
                    for (var x = 140; x < 260; x++)
                        source[x, y] = new Rgba32(220, 40, 40);
                source.SaveAsPng(sourcePath);
            }

            var result = new StudioPhotoProcessor().Process(sourcePath, outputPath);

            Assert.True(result.Success);
            using var output = Image.Load<Rgba32>(outputPath);
            var preservedGarment = output[600, 750];
            var removedBackground = output[132, 412];
            Assert.True(preservedGarment.R > 180 && preservedGarment.G < 100);
            Assert.InRange(removedBackground.R, 244, 248);
            Assert.InRange(removedBackground.G, 237, 241);
            Assert.InRange(removedBackground.B, 228, 232);
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void StudioOutputRejectsAConnectedBackgroundRegionBesideTheGarment()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"wardrobe-connected-background-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        var sourcePath = Path.Combine(directory, "source.png");
        var outputPath = Path.Combine(directory, "studio.jpg");
        try
        {
            using (var source = new Image<Rgba32>(600, 400, new Rgba32(180, 180, 180)))
            {
                for (var y = 90; y < 310; y++)
                    for (var x = 150; x < 350; x++)
                        source[x, y] = new Rgba32(35, 75, 190);

                for (var y = 60; y < 340; y++)
                    for (var x = 340; x < 600; x++)
                        source[x, y] = new Rgba32(170, 82, 42);

                source.SaveAsPng(sourcePath);
            }

            var result = new StudioPhotoProcessor().Process(sourcePath, outputPath);

            Assert.True(result.Success);
            using var output = Image.Load<Rgba32>(outputPath);
            var orangePixels = 0;
            for (var y = 0; y < output.Height; y++)
            {
                for (var x = 0; x < output.Width; x++)
                {
                    var pixel = output[x, y];
                    if (pixel.R > 120 && pixel.R > pixel.G * 1.5 && pixel.G > pixel.B * 1.25) orangePixels++;
                }
            }

            Assert.True(orangePixels < 100, $"La salida conserva {orangePixels} píxeles del fondo conectado.");
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void StudioOutputRejectsDetachedObjectsOutsideTheGarment()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"wardrobe-detached-object-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        var sourcePath = Path.Combine(directory, "source.png");
        var outputPath = Path.Combine(directory, "studio.jpg");
        try
        {
            using (var source = new Image<Rgba32>(600, 400, new Rgba32(180, 180, 180)))
            {
                for (var y = 70; y < 330; y++)
                    for (var x = 200; x < 380; x++)
                        source[x, y] = new Rgba32(35, 75, 190);

                // A separate object (for example, a hanger or a label) must not become part of the garment.
                for (var y = 90; y < 170; y++)
                    for (var x = 460; x < 540; x++)
                        source[x, y] = new Rgba32(220, 75, 30);
                source.SaveAsPng(sourcePath);
            }

            var result = new StudioPhotoProcessor().Process(sourcePath, outputPath);

            Assert.True(result.Success);
            using var output = Image.Load<Rgba32>(outputPath);
            var orangePixels = 0;
            for (var y = 0; y < output.Height; y++)
            {
                for (var x = 0; x < output.Width; x++)
                {
                    var pixel = output[x, y];
                    if (pixel.R > 150 && pixel.R > pixel.G * 1.7 && pixel.G > pixel.B * 1.3) orangePixels++;
                }
            }

            Assert.True(orangePixels < 100, $"La salida conserva {orangePixels} píxeles de un objeto separado.");
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void LibraryCreatesStudioCopiesForEverySyntheticSource()
    {
        var photosRoot = Path.Combine(Path.GetTempPath(), $"wardrobe-prepared-library-{Guid.NewGuid():N}");
        var firstItem = Path.Combine(photosRoot, "W001");
        var secondItem = Path.Combine(photosRoot, "W002");
        Directory.CreateDirectory(firstItem);
        Directory.CreateDirectory(secondItem);
        var sources = new[]
        {
            Path.Combine(firstItem, "front.jpg"),
            Path.Combine(secondItem, "back.jpg")
        };
        foreach (var sourcePath in sources)
        {
            using var source = new Image<Rgba32>(100, 100, new Rgba32(220, 40, 40));
            source.SaveAsJpeg(sourcePath);
        }

        try
        {
            var result = new StudioPhotoProcessor().ProcessLibrary(photosRoot);

            Assert.Equal(2, result.Processed);
            Assert.Equal(0, result.Skipped);
            Assert.Equal(0, result.Failed);
            foreach (var sourcePath in sources)
            {
                var outputPath = Path.Combine(Path.GetDirectoryName(sourcePath)!, "studio", Path.GetFileName(sourcePath));
                Assert.True(File.Exists(outputPath));
                using var output = Image.Load<Rgba32>(outputPath);
                Assert.Equal(1200, output.Width);
                Assert.Equal(1500, output.Height);
            }
        }
        finally
        {
            if (Directory.Exists(photosRoot)) Directory.Delete(photosRoot, recursive: true);
        }
    }

    [Fact]
    public void StudioOutputIsFourByFiveAndKeepsSource()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"wardrobe-studio-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        var sourcePath = Path.Combine(directory, "source.jpg");
        var outputPath = Path.Combine(directory, "studio.jpg");
        try
        {
            using (var source = new Image<Rgba32>(200, 400, new Rgba32(30, 80, 120))) source.SaveAsJpeg(sourcePath);

            var result = new StudioPhotoProcessor().Process(sourcePath, outputPath);

            Assert.True(result.Success);
            Assert.True(File.Exists(sourcePath));
            using var output = Image.Load<Rgba32>(outputPath);
            Assert.Equal(1200, output.Width);
            Assert.Equal(1500, output.Height);
            var background = output[0, 0];
            Assert.InRange(background.R, 244, 248);
            Assert.InRange(background.G, 237, 241);
            Assert.InRange(background.B, 228, 232);
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void StudioOutputCanBeStoredAsWebpWithoutChangingTheOriginal()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"wardrobe-studio-webp-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        var sourcePath = Path.Combine(directory, "source.png");
        var outputPath = Path.Combine(directory, "studio.webp");
        try
        {
            using (var source = new Image<Rgba32>(200, 400, new Rgba32(30, 80, 120))) source.SaveAsPng(sourcePath);
            var originalBytes = File.ReadAllBytes(sourcePath);

            var result = new StudioPhotoProcessor().Process(sourcePath, outputPath);

            Assert.True(result.Success);
            Assert.Equal(originalBytes, File.ReadAllBytes(sourcePath));
            using var output = Image.Load<Rgba32>(outputPath);
            Assert.Equal(1200, output.Width);
            Assert.Equal(1500, output.Height);
            Assert.Equal("RIFF", System.Text.Encoding.ASCII.GetString(File.ReadAllBytes(outputPath), 0, 4));
            Assert.Equal("WEBP", System.Text.Encoding.ASCII.GetString(File.ReadAllBytes(outputPath), 8, 4));
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void UnseparableSourceIsMarkedForManualReview()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"wardrobe-review-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        var sourcePath = Path.Combine(directory, "source.jpg");
        var outputPath = Path.Combine(directory, "studio.jpg");
        try
        {
            using (var source = new Image<Rgba32>(200, 200, new Rgba32(120, 120, 120))) source.SaveAsJpeg(sourcePath);

            var result = new StudioPhotoProcessor().Process(sourcePath, outputPath);

            Assert.True(result.Success);
            Assert.True(result.NeedsReview);
            Assert.Contains("fondo", result.ReviewReason!, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void ManualCropUsesTheRequestedFourByFiveRegionAndKeepsTheSource()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"wardrobe-manual-crop-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        var sourcePath = Path.Combine(directory, "source.png");
        var outputPath = Path.Combine(directory, "studio.jpg");
        try
        {
            using (var source = new Image<Rgba32>(1000, 1000, new Rgba32(220, 50, 45)))
            {
                for (var y = 0; y < source.Height; y++)
                    for (var x = 500; x < source.Width; x++)
                        source[x, y] = new Rgba32(30, 90, 210);
                source.SaveAsPng(sourcePath);
            }
            var originalHash = System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(sourcePath));

            var result = new StudioPhotoProcessor().ProcessManualCrop(sourcePath, outputPath, centerX: 0.75, centerY: 0.5, cropScale: 0.5);

            Assert.True(result.Success);
            Assert.False(result.NeedsReview);
            Assert.True(originalHash.SequenceEqual(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(sourcePath))));
            using var output = Image.Load<Rgba32>(outputPath);
            Assert.Equal(1200, output.Width);
            Assert.Equal(1500, output.Height);
            var center = output[600, 750];
            Assert.True(center.B > center.R * 1.5, "El encuadre manual debe centrarse en la zona azul elegida.");
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
    }

}

// The extension makes the missing feature fail as a normal test. Once the production method exists,
// C# resolves the instance method instead and the same assertions exercise the real processor.
internal static class StudioPhotoProcessorManualCropFallback
{
    public static StudioPhotoResult ProcessManualCrop(
        this StudioPhotoProcessor processor,
        string sourcePath,
        string outputPath,
        double centerX,
        double centerY,
        double cropScale) => new(false, outputPath, "El encuadre manual todavía no está disponible.");
}
