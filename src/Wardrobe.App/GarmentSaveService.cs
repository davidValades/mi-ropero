using System.IO;
using Wardrobe.Domain;
using Wardrobe.Media;
using Wardrobe.Persistence;

namespace Wardrobe.App;

/// <summary>Stages new photos before publishing them. Existing originals and studio images are never overwritten.</summary>
public static class GarmentSaveService
{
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
        try
        {
            var imported = new PhotoImportService().Import(item.Id, stage.FullName, sourcePaths, item.Photos);
            foreach (var entry in imported)
            {
                var processed = new StudioPhotoProcessor().Process(entry.LocalSourcePath, entry.StudioPath);
                if (!processed.Success) throw new IOException("No se pudo preparar " + entry.Photo.SourceFileName + ": " + processed.Error);
                if (processed.NeedsReview) addedReviews.Add(new StudioReviewEntry(entry.Photo.RelativePath, processed.ReviewReason ?? "Revisión manual recomendada."));
            }
            var root = Path.GetFullPath(photosRoot).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            foreach (var entry in imported)
            {
                var source = Path.GetFullPath(Path.Combine(photosRoot, entry.Photo.RelativePath.Replace('/', Path.DirectorySeparatorChar)));
                if (!source.StartsWith(root, StringComparison.OrdinalIgnoreCase)) throw new IOException("Ruta fotográfica fuera del catálogo.");
                var studio = Path.Combine(Path.GetDirectoryName(source)!, "studio", Path.GetFileName(source));
                Directory.CreateDirectory(Path.GetDirectoryName(studio)!);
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
