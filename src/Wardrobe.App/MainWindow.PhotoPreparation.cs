using System.Windows;
using System.Windows.Input;
using System.IO;
using Wardrobe.Media;

namespace Wardrobe.App;

public partial class MainWindow
{
    private async Task RemakePhotoAsync(string itemId, PhotoCard card)
    {
        if (_mediaBusy || _editorOpen || _dashboardBehindPhoto is not null) return;
        var owner = _store.GetById(itemId);
        var oldPhoto = owner?.Photos.FirstOrDefault(photo => photo.RelativePath == card.Photo.RelativePath);
        if (owner is null || oldPhoto is null) return;
        ClosePhotos(this, EventArgs.Empty);
        _mediaBusy = true;
        CatalogContent.IsEnabled = false;
        DirectoryInfo? stage = null;
        try
        {
            var previousStudioHash = File.Exists(card.StudioPath) ? StudioPublicationService.Hash(card.StudioPath) : null;
            stage = Directory.CreateTempSubdirectory("wardrobe-remake-review-");
            var existing = new ImportedPhoto(oldPhoto, card.OriginalPath, card.StudioPath);
            var prepared = await Task.Run(() => new GarmentPhotoPreparation().PrepareExisting(itemId, stage.FullName, existing, owner.Photos));
            var reviewed = await ReviewPreparedPhotosAsync(new[] { prepared });
            if (reviewed is null) { StatusText.Text = "Rehacer cancelado. La original y la foto de estudio se conservan."; return; }
            owner = _store.GetById(itemId) ?? throw new IOException("La prenda ya no está disponible.");
            oldPhoto = owner.Photos.FirstOrDefault(photo => photo.RelativePath == card.Photo.RelativePath)
                ?? throw new IOException("La fotografía de la prenda ha cambiado. Vuelve a abrirla.");
            if ((File.Exists(card.StudioPath) ? StudioPublicationService.Hash(card.StudioPath) : null) != previousStudioHash)
                throw new IOException("La foto de estudio ha cambiado durante la revisión. Vuelve a abrirla.");
            owner.Photos.Remove(oldPhoto);
            await Task.Run(() => GarmentSaveService.SaveReviewed(_store, owner, _photosRoot, reviewed));
            _mediaBusy = false;
            LoadCatalog(); SelectItem(itemId);
            StatusText.Text = "Nueva foto de estudio aplicada. Ambas versiones anteriores se conservan en local.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or Microsoft.Data.Sqlite.SqliteException)
        { StatusText.Text = "No se pudo rehacer la foto: " + ex.Message; }
        finally
        {
            _mediaBusy = false;
            CatalogContent.IsEnabled = true;
            try { stage?.Delete(recursive: true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    private async Task<IReadOnlyList<ReviewedGarmentPhoto>?> ReviewPreparedPhotosAsync(IReadOnlyList<PreparedGarmentPhoto> photos)
    {
        var completion = new TaskCompletionSource<IReadOnlyList<ReviewedGarmentPhoto>?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var focus = Keyboard.FocusedElement;
        var review = new PhotoPreparationReview(photos);
        void Finish(object? sender, EventArgs e) => completion.TrySetResult(review.ReviewedPhotos);
        review.Finished += Finish;
        PhotoModalContent.Content = review;
        PhotoOverlay.Visibility = Visibility.Visible;
        EditorOverlay.IsEnabled = CatalogContent.IsEnabled = false;
        try { return await completion.Task; }
        finally
        {
            review.Finished -= Finish;
            PhotoModalContent.Content = null;
            PhotoOverlay.Visibility = Visibility.Collapsed;
            EditorOverlay.IsEnabled = true;
            CatalogContent.IsEnabled = !_editorOpen;
            if (focus is not null) Keyboard.Focus(focus);
        }
    }
}
