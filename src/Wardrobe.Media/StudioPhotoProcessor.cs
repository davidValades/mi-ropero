using OpenCvSharp;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.Formats.Webp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;
using ImagePoint = SixLabors.ImageSharp.Point;
using ImageSize = SixLabors.ImageSharp.Size;

namespace Wardrobe.Media;

public sealed record StudioPhotoResult(
    bool Success,
    string OutputPath,
    string? Error = null,
    bool NeedsReview = false,
    string? ReviewReason = null);

public sealed record StudioBatchResult(
    int Processed,
    int Skipped,
    int Failed,
    IReadOnlyList<string> Errors,
    IReadOnlyList<string> ReviewItems);

internal sealed record ForegroundExtraction(Image<Rgba32> Image, bool NeedsReview, string? ReviewReason);

internal sealed class ForegroundComponent
{
    public List<(int X, int Y)> Pixels { get; } = [];
    public int MinX { get; private set; } = int.MaxValue;
    public int MinY { get; private set; } = int.MaxValue;
    public int MaxX { get; private set; } = -1;
    public int MaxY { get; private set; } = -1;
    public int Area => Pixels.Count;
    public int Width => MaxX - MinX + 1;
    public int Height => MaxY - MinY + 1;

    public void Add(int x, int y)
    {
        Pixels.Add((x, y));
        MinX = Math.Min(MinX, x);
        MinY = Math.Min(MinY, y);
        MaxX = Math.Max(MaxX, x);
        MaxY = Math.Max(MaxY, y);
    }
}

internal sealed record ForegroundSelection(bool[,] Mask, bool RemovedDetachedObject);

public sealed class StudioPhotoProcessor
{
    public const string CurrentVersion = "safe-cutout-webp-v4";
    public const int CanvasWidth = 1200;
    public const int CanvasHeight = 1500;
    public static readonly Rgba32 CreamBackground = new(246, 239, 230);

    public StudioPhotoResult Process(string sourcePath, string outputPath)
        => Process(sourcePath, outputPath, StudioProcessingMode.SeparateBackground);

    public StudioPhotoResult Process(string sourcePath, string outputPath, StudioProcessingMode mode)
    {
        if (string.IsNullOrWhiteSpace(sourcePath)) return new(false, outputPath, "La fuente es obligatoria.");
        if (string.IsNullOrWhiteSpace(outputPath)) return new(false, outputPath, "La salida es obligatoria.");
        if (!Enum.IsDefined(mode)) return new(false, outputPath, "El modo de preparación no es válido.");

        try
        {
            if (SamePath(sourcePath, outputPath))
                return new(false, outputPath, "No se puede escribir el resultado sobre la foto original.");
            using var source = Image.Load<Rgba32>(sourcePath);
            source.Mutate(context => context.AutoOrient());

            return ProcessLoadedImage(source, outputPath, mode);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidImageContentException or OpenCvSharpException or ArgumentException)
        {
            return new(false, outputPath, exception.Message);
        }
    }

    public StudioPhotoResult ProcessManualCrop(string sourcePath, string outputPath, double centerX, double centerY, double cropScale)
    {
        if (string.IsNullOrWhiteSpace(sourcePath)) return new(false, outputPath, "La fuente es obligatoria.");
        if (string.IsNullOrWhiteSpace(outputPath)) return new(false, outputPath, "La salida es obligatoria.");
        if (double.IsNaN(centerX) || double.IsNaN(centerY) || double.IsNaN(cropScale) ||
            centerX is < 0 or > 1 || centerY is < 0 or > 1 || cropScale is < 0.1 or > 1)
            return new(false, outputPath, "El encuadre manual debe quedar dentro de la foto y usar una escala entre el 10 % y el 100 %.");

        try
        {
            if (SamePath(sourcePath, outputPath))
                return new(false, outputPath, "No se puede escribir el resultado sobre la foto original.");
            using var source = Image.Load<Rgba32>(sourcePath);
            source.Mutate(context => context.AutoOrient());
            source.Mutate(context => context.Crop(CalculateManualCrop(source.Width, source.Height, centerX, centerY, cropScale)));

            return ProcessLoadedImage(source, outputPath, StudioProcessingMode.FrameOnly);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidImageContentException or OpenCvSharpException or ArgumentOutOfRangeException)
        {
            return new(false, outputPath, exception.Message);
        }
    }

    private static bool SamePath(string sourcePath, string outputPath) =>
        string.Equals(Path.GetFullPath(sourcePath), Path.GetFullPath(outputPath),
            OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

    private static StudioPhotoResult ProcessLoadedImage(Image<Rgba32> source, string outputPath, StudioProcessingMode mode)
    {
        var outputDirectory = Path.GetDirectoryName(Path.GetFullPath(outputPath));
        if (!string.IsNullOrWhiteSpace(outputDirectory)) Directory.CreateDirectory(outputDirectory);

        var processingScale = Math.Min(1d, 800d / Math.Max(source.Width, source.Height));
        var processingWidth = Math.Max(1, (int)Math.Round(source.Width * processingScale));
        var processingHeight = Math.Max(1, (int)Math.Round(source.Height * processingScale));
        source.Mutate(context => context.Resize(new ResizeOptions
        {
            Size = new ImageSize(processingWidth, processingHeight),
            Mode = ResizeMode.Stretch,
            Sampler = KnownResamplers.Lanczos3
        }));

        var extraction = mode == StudioProcessingMode.FrameOnly
            ? new ForegroundExtraction(source.Clone(), false, null)
            : ExtractForeground(source);
        using var artwork = extraction.Image;
        var maxWidth = CanvasWidth - 160;
        var maxHeight = CanvasHeight - 180;
        var scale = Math.Min((double)maxWidth / artwork.Width, (double)maxHeight / artwork.Height);
        var targetWidth = Math.Max(1, (int)Math.Round(artwork.Width * scale));
        var targetHeight = Math.Max(1, (int)Math.Round(artwork.Height * scale));
        artwork.Mutate(context => context.Resize(new ResizeOptions
        {
            Size = new ImageSize(targetWidth, targetHeight),
            Mode = ResizeMode.Stretch,
            Sampler = KnownResamplers.Lanczos3
        }));

        using var canvas = new Image<Rgba32>(CanvasWidth, CanvasHeight, CreamBackground);
        var position = new ImagePoint((CanvasWidth - targetWidth) / 2, (CanvasHeight - targetHeight) / 2);
        canvas.Mutate(context => context.DrawImage(artwork, position, 1f));
        if (Path.GetExtension(outputPath).Equals(".webp", StringComparison.OrdinalIgnoreCase))
            canvas.Save(outputPath, new WebpEncoder { Quality = 90 });
        else
            canvas.Save(outputPath, new JpegEncoder { Quality = 94 });

        return new(true, outputPath, null, extraction.NeedsReview, extraction.ReviewReason);
    }

    private static Rectangle CalculateManualCrop(int sourceWidth, int sourceHeight, double centerX, double centerY, double cropScale)
    {
        var maximumWidth = Math.Min(sourceWidth, sourceHeight * (double)CanvasWidth / CanvasHeight);
        var cropWidth = Math.Max(1, (int)Math.Round(maximumWidth * cropScale));
        var cropHeight = Math.Max(1, (int)Math.Round(cropWidth * (double)CanvasHeight / CanvasWidth));
        if (cropHeight > sourceHeight)
        {
            cropHeight = sourceHeight;
            cropWidth = Math.Max(1, (int)Math.Round(cropHeight * (double)CanvasWidth / CanvasHeight));
        }

        var requestedLeft = (int)Math.Round(centerX * sourceWidth - cropWidth / 2d);
        var requestedTop = (int)Math.Round(centerY * sourceHeight - cropHeight / 2d);
        var left = Math.Clamp(requestedLeft, 0, sourceWidth - cropWidth);
        var top = Math.Clamp(requestedTop, 0, sourceHeight - cropHeight);
        return new Rectangle(left, top, cropWidth, cropHeight);
    }

    private static ForegroundExtraction ExtractForeground(Image<Rgba32> source)
    {
        using var encoded = new MemoryStream();
        source.SaveAsPng(encoded);
        using var input = Cv2.ImDecode(encoded.ToArray(), ImreadModes.Color);
        if (input.Empty()) return new(source.Clone(), true, "No se pudo analizar la imagen para separar el fondo.");

        var borderBackground = FindBorderConnectedBackground(input);
        using var mask = new Mat(input.Size(), MatType.CV_8UC1, new Scalar(2));
        using var backgroundModel = new Mat();
        using var foregroundModel = new Mat();
        var marginX = Math.Max(1, input.Width / 50);
        var marginY = Math.Max(1, input.Height / 12);
        var rectangle = new Rect(marginX, marginY, Math.Max(1, input.Width - marginX * 2), Math.Max(1, input.Height - marginY * 2));
        Cv2.GrabCut(input, mask, rectangle, backgroundModel, foregroundModel, 5, GrabCutModes.InitWithRect);

        var rawForeground = new bool[source.Height, source.Width];
        for (var y = 0; y < source.Height; y++)
        {
            for (var x = 0; x < source.Width; x++)
            {
                var classValue = mask.Get<byte>(y, x);
                rawForeground[y, x] = !borderBackground.Mask[y, x] && classValue is 1 or 3;
            }
        }

        var selection = SelectGarmentComponents(rawForeground);
        var result = new Image<Rgba32>(source.Width, source.Height, new Rgba32(0, 0, 0, 0));
        var foregroundPixels = 0;
        var minX = source.Width;
        var minY = source.Height;
        var maxX = -1;
        var maxY = -1;
        for (var y = 0; y < source.Height; y++)
        {
            for (var x = 0; x < source.Width; x++)
            {
                if (!selection.Mask[y, x]) continue;
                var pixel = source[x, y];
                pixel.A = 255;
                result[x, y] = pixel;
                foregroundPixels++;
                minX = Math.Min(minX, x);
                minY = Math.Min(minY, y);
                maxX = Math.Max(maxX, x);
                maxY = Math.Max(maxY, y);
            }
        }

        var ratio = (double)foregroundPixels / (source.Width * source.Height);
        if (HasAmbiguousRemovedSurroundings(selection.Mask, borderBackground.Ambiguous) ||
            foregroundPixels == 0 || ratio < 0.08 || ratio > 0.97 ||
            (double)(maxX - minX + 1) / source.Width < 0.20 ||
            (double)(maxY - minY + 1) / source.Height < 0.30 ||
            (double)foregroundPixels / ((maxX - minX + 1) * (maxY - minY + 1)) < 0.18)
        {
            result.Dispose();
            return new(source.Clone(), true,
                "No se pudo separar el fondo sin arriesgar partes de la prenda. Se conserva la imagen completa; revisa el encuadre.");
        }

        var padding = Math.Max(4, (int)(Math.Max(maxX - minX, maxY - minY) * 0.06));
        var crop = new Rectangle(
            Math.Max(0, minX - padding),
            Math.Max(0, minY - padding),
            Math.Min(source.Width - Math.Max(0, minX - padding), maxX - minX + padding * 2 + 1),
            Math.Min(source.Height - Math.Max(0, minY - padding), maxY - minY + padding * 2 + 1));
        result.Mutate(context => context.Crop(crop));
        var reviewReasons = new List<string>();
        if (minX == 0 || minY == 0 || maxX == source.Width - 1 || maxY == source.Height - 1)
            reviewReasons.Add("La selección toca el borde de la foto; conviene comprobar que no conserve parte del fondo.");
        if (selection.RemovedDetachedObject)
            reviewReasons.Add("Se ha separado un objeto ajeno de la prenda; comprueba el resultado antes de eliminar la fuente.");
        return new(result, reviewReasons.Count > 0, string.Join(" ", reviewReasons));
    }

    private static ForegroundSelection SelectGarmentComponents(bool[,] foreground)
    {
        var height = foreground.GetLength(0);
        var width = foreground.GetLength(1);
        var visited = new bool[height, width];
        var components = new List<ForegroundComponent>();

        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                if (!foreground[y, x] || visited[y, x]) continue;
                var component = new ForegroundComponent();
                var queue = new Queue<(int X, int Y)>();
                queue.Enqueue((x, y));
                visited[y, x] = true;
                while (queue.Count > 0)
                {
                    var current = queue.Dequeue();
                    component.Add(current.X, current.Y);
                    foreach (var neighbor in Neighbors8(current.X, current.Y, width, height))
                    {
                        if (!foreground[neighbor.Y, neighbor.X] || visited[neighbor.Y, neighbor.X]) continue;
                        visited[neighbor.Y, neighbor.X] = true;
                        queue.Enqueue(neighbor);
                    }
                }

                components.Add(component);
            }
        }

        var selected = new bool[height, width];
        if (components.Count == 0) return new(selected, false);

        var centerX = (width - 1) / 2d;
        var centerY = (height - 1) / 2d;
        var primary = components
            .OrderByDescending(component => component.Area)
            .ThenBy(component => SquaredDistanceToCenter(component, centerX, centerY))
            .First();
        var detachedObjectRemoved = false;
        foreach (var component in components)
        {
            var isPrimary = ReferenceEquals(component, primary);
            var isComparablePart = component.Area >= primary.Area * 0.4;
            var isNearbyPart = component.Area >= primary.Area * 0.05 && DistanceBetween(primary, component) <= Math.Max(primary.Width, primary.Height) * 0.2;
            var keep = isPrimary || isComparablePart || isNearbyPart;
            if (!keep)
            {
                detachedObjectRemoved |= component.Area >= width * height * 0.02;
                continue;
            }

            foreach (var pixel in component.Pixels) selected[pixel.Y, pixel.X] = true;
        }

        return new(selected, detachedObjectRemoved);
    }

    private static double SquaredDistanceToCenter(ForegroundComponent component, double centerX, double centerY)
    {
        var componentX = (component.MinX + component.MaxX) / 2d;
        var componentY = (component.MinY + component.MaxY) / 2d;
        return Math.Pow(componentX - centerX, 2) + Math.Pow(componentY - centerY, 2);
    }

    private static int DistanceBetween(ForegroundComponent first, ForegroundComponent second)
    {
        var horizontal = Math.Max(0, Math.Max(first.MinX - second.MaxX - 1, second.MinX - first.MaxX - 1));
        var vertical = Math.Max(0, Math.Max(first.MinY - second.MaxY - 1, second.MinY - first.MaxY - 1));
        return Math.Max(horizontal, vertical);
    }

    private static (bool[,] Mask, bool[,] Ambiguous) FindBorderConnectedBackground(Mat input)
    {
        var background = new bool[input.Height, input.Width];
        var ambiguous = new bool[input.Height, input.Width];
        var seedColors = new Vec3b[input.Height, input.Width];
        var queue = new Queue<(int X, int Y)>();
        var seeds = new List<(int X, int Y)>();
        for (var x = 0; x < input.Width; x++)
        {
            seeds.Add((x, 0));
            seeds.Add((x, input.Height - 1));
        }

        for (var y = 1; y < input.Height - 1; y++)
        {
            seeds.Add((0, y));
            seeds.Add((input.Width - 1, y));
        }

        foreach (var seed in seeds)
        {
            if (background[seed.Y, seed.X]) continue;
            background[seed.Y, seed.X] = true;
            seedColors[seed.Y, seed.X] = input.Get<Vec3b>(seed.Y, seed.X);
            queue.Enqueue(seed);
        }

        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            var currentPixel = input.Get<Vec3b>(current.Y, current.X);
            var seedColor = seedColors[current.Y, current.X];
            foreach (var neighbor in Neighbors(current.X, current.Y, input.Width, input.Height))
            {
                if (background[neighbor.Y, neighbor.X]) continue;
                var neighborPixel = input.Get<Vec3b>(neighbor.Y, neighbor.X);
                if (ColorDistance(currentPixel, neighborPixel) > 38 ||
                    ColorDistance(seedColor, neighborPixel) > 38) continue;
                background[neighbor.Y, neighbor.X] = true;
                // A connected, slightly different interior region may be pale fabric, not backdrop.
                // Record ambiguity instead of allowing a large surviving print to certify a garment.
                ambiguous[neighbor.Y, neighbor.X] = neighbor.X >= input.Width / 10 && neighbor.X < input.Width * 9 / 10 &&
                    neighbor.Y >= input.Height / 10 && neighbor.Y < input.Height * 9 / 10 && ColorDistance(seedColor, neighborPixel) >= 8;
                seedColors[neighbor.Y, neighbor.X] = seedColor;
                queue.Enqueue(neighbor);
            }
        }

        return (background, ambiguous);
    }

    private static bool HasAmbiguousRemovedSurroundings(bool[,] kept, bool[,] ambiguous)
    {
        var height = kept.GetLength(0);
        var width = kept.GetLength(1);
        var ambiguousPixels = 0;
        for (var y = 0; y < height; y++)
            for (var x = 0; x < width; x++)
                if (ambiguous[y, x] && !kept[y, x]) ambiguousPixels++;
        // A compression halo is not an extended near-background region around a printed object.
        if (ambiguousPixels < width * (double)height * 0.02) return false;
        var adjacent = new HashSet<(int X, int Y)>();
        var minimum = Math.Max(12, (width + height) / 50);
        for (var y = 0; y < height; y++)
            for (var x = 0; x < width; x++)
            {
                if (!kept[y, x]) continue;
                foreach (var neighbor in Neighbors8(x, y, width, height))
                    if (!kept[neighbor.Y, neighbor.X] && ambiguous[neighbor.Y, neighbor.X])
                    {
                        adjacent.Add(neighbor);
                        if (adjacent.Count >= minimum) return true;
                    }
            }
        return false;
    }

    private static IEnumerable<(int X, int Y)> Neighbors(int x, int y, int width, int height)
    {
        if (x > 0) yield return (x - 1, y);
        if (x + 1 < width) yield return (x + 1, y);
        if (y > 0) yield return (x, y - 1);
        if (y + 1 < height) yield return (x, y + 1);
    }

    private static IEnumerable<(int X, int Y)> Neighbors8(int x, int y, int width, int height)
    {
        for (var deltaY = -1; deltaY <= 1; deltaY++)
        {
            for (var deltaX = -1; deltaX <= 1; deltaX++)
            {
                if (deltaX == 0 && deltaY == 0) continue;
                var neighborX = x + deltaX;
                var neighborY = y + deltaY;
                if (neighborX >= 0 && neighborX < width && neighborY >= 0 && neighborY < height)
                    yield return (neighborX, neighborY);
            }
        }
    }

    private static int ColorDistance(Vec3b left, Vec3b right)
    {
        var blue = (int)left.Item0 - right.Item0;
        var green = (int)left.Item1 - right.Item1;
        var red = (int)left.Item2 - right.Item2;
        return (int)Math.Sqrt(blue * blue + green * green + red * red);
    }

    public StudioBatchResult ProcessLibrary(string photosRoot)
    {
        var processed = 0;
        var skipped = 0;
        var failed = 0;
        var errors = new List<string>();

        if (!Directory.Exists(photosRoot)) return new(0, 0, 0, errors, []);

        var versionPath = Path.Combine(photosRoot, ".studio-version");
        var reviewPath = Path.Combine(photosRoot, "studio-review.md");
        var reviewBySource = ReadReviewReport(reviewPath);
        var knownSources = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var itemDirectory in Directory.EnumerateDirectories(photosRoot).OrderBy(path => path))
        {
            var studioDirectory = Path.Combine(itemDirectory, "studio");
            foreach (var sourcePath in Directory.EnumerateFiles(itemDirectory, "*.*", SearchOption.TopDirectoryOnly)
                         .Where(IsSupportedPhoto)
                         .OrderBy(path => path))
            {
                var relativeSource = Path.GetRelativePath(photosRoot, sourcePath).Replace(Path.DirectorySeparatorChar, '/');
                knownSources.Add(relativeSource);
                var outputPath = Path.Combine(studioDirectory, Path.GetFileName(sourcePath));
                // Existing outputs may be approved AI retouches or manual edits, not products
                // of this processor. Startup must never replace them, even after an upgrade.
                if (File.Exists(outputPath))
                {
                    skipped++;
                    continue;
                }

                var result = Process(sourcePath, outputPath);
                if (result.Success) processed++;
                else
                {
                    failed++;
                    errors.Add($"{sourcePath}: {result.Error}");
                }

                if (result.Success && result.NeedsReview)
                {
                    reviewBySource[relativeSource] = result.ReviewReason ?? "Revisión manual recomendada.";
                }
                else if (result.Success)
                {
                    reviewBySource.Remove(relativeSource);
                }
            }
        }

        if (failed == 0)
        {
            File.WriteAllText(versionPath, CurrentVersion);
            foreach (var staleSource in reviewBySource.Keys.Where(source => !knownSources.Contains(source)).ToList())
            {
                reviewBySource.Remove(staleSource);
            }

            if (reviewBySource.Count == 0)
            {
                if (File.Exists(reviewPath)) File.Delete(reviewPath);
            }
            else
            {
                var report = new List<string>
                {
                    "# Revisión manual de fotos",
                    "",
                    "Estas imágenes conservan una salida de estudio, pero el recorte local ha detectado un posible fondo o borde. Compruébalas antes de eliminar las fuentes.",
                    ""
                };
                report.AddRange(reviewBySource.OrderBy(pair => pair.Key).Select(pair => $"- `{pair.Key}` — {pair.Value}"));
                File.WriteAllLines(reviewPath, report);
            }
        }

        return new(processed, skipped, failed, errors, reviewBySource.Select(pair => $"{pair.Key}: {pair.Value}").ToList());
    }

    private static bool IsSupportedPhoto(string path)
    {
        var extension = Path.GetExtension(path);
        return extension.Equals(".jpg", StringComparison.OrdinalIgnoreCase) ||
               extension.Equals(".jpeg", StringComparison.OrdinalIgnoreCase) ||
               extension.Equals(".webp", StringComparison.OrdinalIgnoreCase);
    }

    private static Dictionary<string, string> ReadReviewReport(string path)
    {
        var reviews = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (!File.Exists(path)) return reviews;

        foreach (var line in File.ReadLines(path))
        {
            if (!line.StartsWith("- `", StringComparison.Ordinal)) continue;
            var closingTick = line.IndexOf('`', 3);
            if (closingTick < 0) continue;
            var separator = line.IndexOf(" — ", closingTick, StringComparison.Ordinal);
            if (separator < 0) continue;
            var source = line[3..closingTick];
            var reason = line[(separator + 3)..].Trim();
            if (!string.IsNullOrWhiteSpace(source) && !string.IsNullOrWhiteSpace(reason)) reviews[source] = reason;
        }

        return reviews;
    }
}
