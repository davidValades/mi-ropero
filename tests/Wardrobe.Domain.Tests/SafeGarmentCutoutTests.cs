using System.Security.Cryptography;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Wardrobe.Media;
using Xunit;

namespace Wardrobe.Domain.Tests;

public sealed class SafeGarmentCutoutTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ProcessingCannotOverwriteItsSource(bool manual)
    {
        using var fixture = new PhotoFixture(nameof(ProcessingCannotOverwriteItsSource) + manual);
        using var source = new Image<Rgba32>(400, 500, new(30, 50, 70));
        fixture.SaveSource(source);
        var original = File.ReadAllBytes(fixture.Source);
        var alias = Path.Combine(Path.GetDirectoryName(fixture.Source)!, ".", "source.png");

        var processor = new StudioPhotoProcessor();
        var result = manual
            ? processor.ProcessManualCrop(fixture.Source, alias, 0.5, 0.5, 1)
            : processor.Process(fixture.Source, alias);

        Assert.False(result.Success, "Processing must reject an output that aliases its source.");
        Assert.Equal(original, File.ReadAllBytes(fixture.Source));
    }

    [Fact]
    public void InvalidProcessingModeDoesNotWriteAnOutput()
    {
        using var fixture = new PhotoFixture(nameof(InvalidProcessingModeDoesNotWriteAnOutput));
        using var source = new Image<Rgba32>(400, 500, new(30, 50, 70));
        fixture.SaveSource(source);

        var result = new StudioPhotoProcessor().Process(fixture.Source, fixture.Output, (StudioProcessingMode)99);

        Assert.False(result.Success);
        Assert.False(File.Exists(fixture.Output));
    }

    // These fixtures fail if background selection removes the pale cloth but
    // accepts the remaining dark print as a complete garment.
    [Fact]
    public void PalePrintedGarmentIsNotReducedToLetters()
    {
        using var fixture = new PhotoFixture(nameof(PalePrintedGarmentIsNotReducedToLetters));
        using var source = new Image<Rgba32>(400, 500, new(244, 244, 244));
        Fill(source, 75, 60, 250, 380, new(230, 230, 224));
        Print(source);
        fixture.SaveSource(source);

        var result = new StudioPhotoProcessor().Process(fixture.Source, fixture.Output);

        using var output = fixture.ReadResult(result);
        Assert.True(CountNear(output, new(230, 230, 224)) > 250_000,
            "The complete pale fabric must remain, not only the printed letters.");
        Assert.True(CountDark(output) > 18_000, "Preserving the cloth must also preserve its print.");
        Assert.True(result.NeedsReview, "Low-contrast separation must be explicitly reviewed.");
    }

    [Fact]
    public void GradualBackgroundCannotFloodAcrossCloth()
    {
        using var fixture = new PhotoFixture(nameof(GradualBackgroundCannotFloodAcrossCloth));
        using var source = new Image<Rgba32>(400, 500);
        for (var y = 0; y < source.Height; y++)
            for (var x = 0; x < source.Width; x++)
            {
                var shade = (byte)(200 + x / 10);
                source[x, y] = new(shade, shade, shade);
            }
        Fill(source, 75, 60, 250, 380, new(210, 223, 235));
        Print(source);
        fixture.SaveSource(source);

        var result = new StudioPhotoProcessor().Process(fixture.Source, fixture.Output);

        using var output = fixture.ReadResult(result);
        Assert.True(CountNear(output, new(210, 223, 235)) > 250_000,
            "A chain of nearby background colors must not consume the cloth.");
        Assert.True(CountDark(output) > 18_000);
    }

    [Fact]
    public void FrameOnlyKeepsSelectedPixels()
    {
        using var fixture = new PhotoFixture(nameof(FrameOnlyKeepsSelectedPixels));
        using var source = new Image<Rgba32>(400, 500, new(85, 110, 145));
        Fill(source, 100, 90, 200, 320, new(35, 140, 75));
        fixture.SaveSource(source);

        var result = new StudioPhotoProcessor().ProcessManualCrop(
            fixture.Source, fixture.Output, 0.5, 0.5, 1);

        using var output = fixture.ReadResult(result);
        // Full 400x500 framing fits to 1040x1300 at (80,100).
        // Input (10,10) is output (106,126): it is selected background,
        // which an explicit framing operation must keep, not separate again.
        var selectedPixel = output[106, 126];
        Assert.InRange(selectedPixel.R, 80, 90);
        Assert.InRange(selectedPixel.G, 105, 115);
        Assert.InRange(selectedPixel.B, 140, 150);
        Assert.True(CountNear(output, new(35, 140, 75)) > 300_000);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DarkGarmentAndDetachedShoePairKeepTheirExtent(bool shoePair)
    {
        using var fixture = new PhotoFixture(nameof(DarkGarmentAndDetachedShoePairKeepTheirExtent) + shoePair);
        using var source = new Image<Rgba32>(500, 400, new(180, 180, 180));
        if (shoePair)
        {
            Fill(source, 60, 60, 120, 270, new(30, 50, 70));
            Fill(source, 310, 75, 120, 250, new(45, 65, 85));
        }
        else Fill(source, 160, 60, 180, 280, new(30, 50, 70));
        fixture.SaveSource(source);

        var result = new StudioPhotoProcessor().Process(fixture.Source, fixture.Output);

        using var output = fixture.ReadResult(result);
        Assert.False(result.NeedsReview, "A clear, complete foreground should still separate normally.");
        Assert.True(CountNear(output, new(30, 50, 70)) > 40_000);
        if (shoePair) Assert.True(CountNear(output, new(45, 65, 85)) > 40_000,
            "Both detached shoes must remain, not just the largest component.");
        Assert.True(CountNear(output, new(180, 180, 180)) < 1_000,
            "A safety fallback must not silently replace all clear cutouts with full photographs.");
    }

    private static void Print(Image<Rgba32> source)
    {
        for (var glyph = 0; glyph < 5; glyph++)
            Fill(source, 130 + glyph * 30, 220, 20, 70, new(15, 22, 30));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LargePrintCannotStandInForSurroundingPaleFabric(bool gradient)
    {
        using var fixture = new PhotoFixture(nameof(LargePrintCannotStandInForSurroundingPaleFabric) + gradient);
        using var source = new Image<Rgba32>(400, 500, new Rgba32(244, 244, 244));
        if (gradient)
            for (var y = 0; y < 500; y++) for (var x = 0; x < 400; x++) source[x, y] = new Rgba32((byte)(200 + x / 10), (byte)(200 + x / 10), (byte)(200 + x / 10));
        var fabric = gradient ? new Rgba32(210, 223, 235) : new Rgba32(230, 230, 224);
        Fill(source, 75, 60, 250, 380, fabric);
        // This print exceeds every geometric guard by itself: 19.8% area, 45% width, 44% height.
        Fill(source, 110, 140, 180, 220, new Rgba32(15, 22, 30));
        fixture.SaveSource(source);
        var result = new StudioPhotoProcessor().Process(fixture.Source, fixture.Output);
        using var output = fixture.ReadResult(result);
        Assert.True(CountNear(output, fabric) > 200_000, "Large print is not a substitute for the surrounding fabric.");
        Assert.True(CountDark(output) > 200_000, "Preserve the actual large printed design as well.");
    }

    [Fact]
    public void ClearDarkWebpStillSeparatesItsUniformBackdrop()
    {
        using var fixture = new PhotoFixture(nameof(ClearDarkWebpStillSeparatesItsUniformBackdrop));
        using var source = new Image<Rgba32>(400, 500, new Rgba32(180, 180, 180));
        Fill(source, 90, 70, 220, 360, new Rgba32(30, 50, 70));
        fixture.SaveSource(source);
        var compressed = Path.Combine(Path.GetDirectoryName(fixture.Source)!, "compressed.webp");
        source.Save(compressed, new SixLabors.ImageSharp.Formats.Webp.WebpEncoder { Quality = 88 });
        var result = new StudioPhotoProcessor().Process(compressed, fixture.Output);
        using var output = fixture.ReadResult(result);
        Assert.False(result.NeedsReview, "Compression noise must not be confused with an extended pale fabric region.");
        var backgroundPixels = CountNear(output, new Rgba32(180, 180, 180));
        // Lossy input and resampling produce a narrow edge halo (measured 1,409 pixels), not a retained backdrop.
        Assert.True(backgroundPixels < output.Width * (double)output.Height * 0.002, $"Remaining backdrop pixels: {backgroundPixels}");
        Assert.InRange(output[100, 750].R, (byte)241, (byte)251);
        Assert.InRange(output[1100, 750].R, (byte)241, (byte)251);
    }

    private static void Fill(Image<Rgba32> image, int left, int top, int width, int height, Rgba32 color)
    {
        for (var y = top; y < top + height; y++)
            for (var x = left; x < left + width; x++) image[x, y] = color;
    }

    private static int CountNear(Image<Rgba32> image, Rgba32 color)
    {
        var count = 0;
        for (var y = 0; y < image.Height; y++)
            for (var x = 0; x < image.Width; x++)
            {
                var pixel = image[x, y];
                if (Math.Abs(pixel.R - color.R) <= 5 && Math.Abs(pixel.G - color.G) <= 5 &&
                    Math.Abs(pixel.B - color.B) <= 5) count++;
            }
        return count;
    }

    private static int CountDark(Image<Rgba32> image)
    {
        var count = 0;
        for (var y = 0; y < image.Height; y++)
            for (var x = 0; x < image.Width; x++)
            {
                var pixel = image[x, y];
                if (pixel.R < 65 && pixel.G < 65 && pixel.B < 65) count++;
            }
        return count;
    }

    private sealed class PhotoFixture : IDisposable
    {
        private readonly DirectoryInfo _ownedDirectory = Directory.CreateTempSubdirectory("wardrobe-safe-cutout-");
        private readonly string _name;
        private byte[] _sourceHash = [];
        public string Source => Path.Combine(_ownedDirectory.FullName, "source.png");
        public string Output => Path.Combine(_ownedDirectory.FullName, "studio.webp");
        public PhotoFixture(string name) => _name = name;
        public void SaveSource(Image<Rgba32> source)
        {
            source.SaveAsPng(Source);
            _sourceHash = SHA256.HashData(File.ReadAllBytes(Source));
        }
        public Image<Rgba32> ReadResult(StudioPhotoResult result)
        {
            Assert.True(result.Success, result.Error);
            Assert.Equal(_sourceHash, SHA256.HashData(File.ReadAllBytes(Source)));
            var bytes = File.ReadAllBytes(Output);
            Assert.Equal("WEBP", System.Text.Encoding.ASCII.GetString(bytes, 8, 4));
            var root = new DirectoryInfo(AppContext.BaseDirectory);
            while (!File.Exists(Path.Combine(root.FullName, "Wardrobe.sln")))
                root = root.Parent ?? throw new InvalidOperationException("Test repository not found.");
            var artifacts = Path.Combine(root.FullName, "artifacts", "safe-photos", "task1");
            Directory.CreateDirectory(artifacts);
            File.Copy(Source, Path.Combine(artifacts, _name + "-source.png"), true);
            File.Copy(Output, Path.Combine(artifacts, _name + "-studio.webp"), true);
            var output = Image.Load<Rgba32>(Output);
            Assert.Equal(1200, output.Width);
            Assert.Equal(1500, output.Height);
            Assert.InRange(output[0, 0].R, 244, 248);
            Assert.InRange(output[0, 0].G, 237, 241);
            Assert.InRange(output[0, 0].B, 228, 232);
            return output;
        }
        public void Dispose() => _ownedDirectory.Delete(recursive: true);
    }
}
