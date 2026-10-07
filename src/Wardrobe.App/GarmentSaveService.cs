using System.IO;
using Wardrobe.Domain;
using Wardrobe.Media;
using Wardrobe.Persistence;
using Wardrobe.Persistence.Photos;

namespace Wardrobe.App;

/// <summary>Stages new photos before publishing them. Existing originals and studio images are never overwritten.</summary>
public static class GarmentSaveService
{
    public static void SaveReplacement(WardrobeStore store, string photosRoot, string relativePath,
        string candidatePath, string expectedCandidateSha256)
    {
        var approvals = new StudioApprovalStore(photosRoot);
        var key = approvals.ValidateRelativePath(relativePath);
        var ownerId = key.Split('/')[0];
        ClothingItem Owner() => store.GetAll().SingleOrDefault(item => item.Id == ownerId &&
            item.Photos.Any(photo => photo.RelativePath.Equals(key, StringComparison.OrdinalIgnoreCase)))
            ?? throw new IOException("La foto ya no pertenece a una prenda disponible en este catálogo.");
        _ = Owner();
        var publisher = new StudioPublicationService(photosRoot, approvals);
        var receipt = publisher.Publish(key, candidatePath, expectedCandidateSha256);
        try { store.Save(Owner()); }
        catch
        {
            publisher.RollBack(receipt);
            throw;
        }
        // Cleanup is after the durable Save; its failure must never roll back committed catalog data.
        try { publisher.Complete(receipt); }
        catch (IOException) { /* Own backup retained for recovery, no user source removed. */ }
        catch (UnauthorizedAccessException) { }
    }

    public static int Save(WardrobeStore store, ClothingItem item, string photosRoot, IReadOnlyCollection<string> sourcePaths)
    {
        if (sourcePaths.Count == 0) { store.Save(item); return 0; }
        var stage = Directory.CreateTempSubdirectory("wardrobe-edit-");
        var published = new List<string>();
        var addedPhotos = new List<ClothingPhoto>();
        var reviewStore = new StudioReviewStore();
        var previousReviews = reviewStore.Load(photosRoot);
        var addedReviews = new List<StudioReviewEntry>();
        var reviewPublished = false;
        var approvals = new StudioApprovalStore(photosRoot);
        var leases = new List<(string Path, StudioApprovalLease Lease)>();
        try
        {
            var imported = new PhotoImportService().Import(item.Id, stage.FullName, sourcePaths, item.Photos);
            foreach (var entry in imported)
            {
                var processed = new StudioPhotoProcessor().Process(entry.LocalSourcePath, entry.StudioPath);
                if (!processed.Success) throw new IOException("No se pudo preparar " + entry.Photo.SourceFileName + ": " + processed.Error);
                addedReviews.Add(new StudioReviewEntry(entry.Photo.RelativePath,
                    processed.ReviewReason ?? "Nueva foto: compara la original y aprueba el resultado antes de sincronizar."));
            }
            var root = Path.GetFullPath(photosRoot).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            foreach (var entry in imported)
            {
                var source = Path.GetFullPath(Path.Combine(photosRoot, entry.Photo.RelativePath.Replace('/', Path.DirectorySeparatorChar)));
                if (!source.StartsWith(root, StringComparison.OrdinalIgnoreCase)) throw new IOException("Ruta fotográfica fuera del catálogo.");
                var studio = Path.Combine(Path.GetDirectoryName(source)!, "studio", Path.GetFileName(source));
                Directory.CreateDirectory(Path.GetDirectoryName(studio)!);
                leases.Add((entry.Photo.RelativePath, approvals.MarkPending(entry.Photo.RelativePath)));
                File.Copy(entry.LocalSourcePath, source, overwrite: false); published.Add(source);
                File.Copy(entry.StudioPath, studio, overwrite: false); published.Add(studio);
                item.AddPhoto(entry.Photo); addedPhotos.Add(entry.Photo);
            }
            if (addedReviews.Count > 0)
            {
                reviewStore.Replace(photosRoot, previousReviews.Concat(addedReviews).ToList());
                reviewPublished = true;
            }
            store.Save(item);
            return imported.Count;
        }
        catch
        {
            foreach (var photo in addedPhotos) item.Photos.Remove(photo);
            foreach (var file in published)
            {
                try { File.Delete(file); }
                catch (IOException) { /* Keep the recoverable file if another process has it open. */ }
                catch (UnauthorizedAccessException) { }
            }
            if (reviewPublished) reviewStore.Replace(photosRoot, previousReviews);
            foreach (var (path, lease) in leases) approvals.TryRestore(path, lease);
            throw;
        }
        finally
        {
            // Only this newly-created staging directory is removed, never the user's source files.
            try { stage.Delete(recursive: true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
