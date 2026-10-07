using System.IO;
using Wardrobe.Domain;
using Wardrobe.Media;

namespace Wardrobe.App;

public sealed record PreparedGarmentPhoto(ImportedPhoto Imported, string CandidatePath, string SourceSha256,
    string CandidateSha256, StudioProcessingMode Mode, StudioPhotoResult Result)
{
    public string? ExternalSourcePath { get; init; }
    public string? ExternalSourceSha256 { get; init; }

    public void Validate()
    {
        if (StudioPublicationService.Hash(Imported.LocalSourcePath) != SourceSha256 ||
            StudioPublicationService.Hash(CandidatePath) != CandidateSha256 ||
            (ExternalSourcePath is not null && StudioPublicationService.Hash(ExternalSourcePath) != ExternalSourceSha256))
            throw new IOException("La foto ha cambiado desde la vista previa. Vuelve a prepararla antes de aplicar.");
    }
}

public sealed record ReviewedGarmentPhoto(PreparedGarmentPhoto Prepared);

public sealed class GarmentPhotoPreparation
{
    public PreparedGarmentPhoto PrepareExisting(string itemId, string stageRoot, ImportedPhoto existing,
        IEnumerable<ClothingPhoto> itemPhotos)
    {
        _ = new Wardrobe.Persistence.Photos.StudioApprovalStore(stageRoot).ValidateRelativePath(itemId + "/front.webp");
        var originalHash = StudioPublicationService.Hash(existing.LocalSourcePath);
        var imported = new PhotoImportService().Import(itemId, stageRoot, new[] { existing.LocalSourcePath }, itemPhotos).Single();
        // No role inference for an existing photo. New WebP name; both prior original and studio remain untouched.
        imported = imported with { Photo = new ClothingPhoto(imported.Photo.RelativePath, existing.Photo.Role,
            existing.Photo.SourceFileName, existing.Photo.SourceRelativePath) };
        if (StudioPublicationService.Hash(existing.LocalSourcePath) != originalHash)
            throw new IOException("La original ha cambiado durante la preparación.");
        return PrepareCandidate(imported, existing.Photo.Role == PhotoRole.Label ? StudioProcessingMode.FrameOnly : StudioProcessingMode.SeparateBackground)
            with { ExternalSourcePath = existing.LocalSourcePath, ExternalSourceSha256 = originalHash };
    }

    public IReadOnlyList<PreparedGarmentPhoto> Prepare(string itemId, string stageRoot,
        IReadOnlyList<string> sourcePaths, IEnumerable<ClothingPhoto> existing)
    {
        // Validate the id before PhotoImportService creates any directories.
        _ = new Wardrobe.Persistence.Photos.StudioApprovalStore(stageRoot).ValidateRelativePath(itemId + "/front.webp");
        var paths = sourcePaths.Distinct(StringComparer.OrdinalIgnoreCase).Select(Path.GetFullPath).ToArray();
        var externalHashes = paths.Select(StudioPublicationService.Hash).ToArray();
        var imported = new PhotoImportService().Import(itemId, stageRoot, paths, existing);
        var result = new List<PreparedGarmentPhoto>();
        for (var i = 0; i < imported.Count; i++)
        {
            if (StudioPublicationService.Hash(paths[i]) != externalHashes[i])
                throw new IOException("Una original ha cambiado durante la preparación.");
            var entry = imported[i];
            result.Add(PrepareCandidate(entry, entry.Photo.Role == PhotoRole.Label ? StudioProcessingMode.FrameOnly : StudioProcessingMode.SeparateBackground)
                with { ExternalSourcePath = paths[i], ExternalSourceSha256 = externalHashes[i] });
        }
        return result;
    }

    public PreparedGarmentPhoto Reprocess(PreparedGarmentPhoto previous, StudioProcessingMode mode)
    {
        previous.Validate();
        if (previous.Imported.Photo.Role == PhotoRole.Label) mode = StudioProcessingMode.FrameOnly;
        return PrepareCandidate(previous.Imported, mode) with
        { ExternalSourcePath = previous.ExternalSourcePath, ExternalSourceSha256 = previous.ExternalSourceSha256 };
    }

    private static PreparedGarmentPhoto PrepareCandidate(ImportedPhoto imported, StudioProcessingMode mode)
    {
        var before = StudioPublicationService.Hash(imported.LocalSourcePath);
        Directory.CreateDirectory(Path.GetDirectoryName(imported.StudioPath)!);
        var candidate = Path.Combine(Path.GetDirectoryName(imported.StudioPath)!, "candidate-" + Guid.NewGuid().ToString("N") + ".webp");
        var result = new StudioPhotoProcessor().Process(imported.LocalSourcePath, candidate, mode);
        if (!result.Success) throw new IOException("No se pudo preparar la foto: " + result.Error);
        if (StudioPublicationService.Hash(imported.LocalSourcePath) != before)
            throw new IOException("La fuente ha cambiado durante la preparación.");
        return new(imported, candidate, before, StudioPublicationService.Hash(candidate), mode, result);
    }
}
