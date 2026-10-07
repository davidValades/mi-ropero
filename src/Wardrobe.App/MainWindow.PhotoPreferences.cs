using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Wardrobe.Domain;
using Wardrobe.Persistence.Photos;

namespace Wardrobe.App;

public partial class MainWindow
{
    private PrimaryPhotoPreferencesStore _primaryPhotoPreferences = null!;
    private void InitializePhotoPreferences()
    {
        _primaryPhotoPreferences = new(_dataRoot);
        _primaryPhotoPreferences.Changed += RefreshPrimaryPhoto;
    }

    private void SavePrimaryPhoto(PhotoViewer viewer, string itemId, PrimaryPhotoChoice? choice)
    {
        if (_mediaBusy || PhotoModalContent.Content != viewer) return;
        try
        {
            var item = _store.GetById(itemId) ?? throw new IOException("La prenda ya no está disponible. Cierra el visor y vuelve al armario.");
            if (choice is not null)
            {
                var resolved = new PrimaryPhotoResolver(new(_photosRoot)).Resolve(item, _photosRoot, choice);
                if (resolved.IsFallback || resolved.DisplayPath is null) throw new IOException("La versión elegida no está disponible.");
                // Decode before saving: an existing but unusable file must not be advertised as a saved image.
                PhotoBitmapLoader.Load(resolved.DisplayPath, 480);
                _primaryPhotoPreferences.Save(itemId, choice);
            }
            else _primaryPhotoPreferences.Reset(itemId);
            viewer.ShowPrimaryStatus(choice is null ? "Foto principal restablecida." : "Foto principal guardada solo en este escritorio.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or Microsoft.Data.Sqlite.SqliteException or
            SixLabors.ImageSharp.UnknownImageFormatException or SixLabors.ImageSharp.InvalidImageContentException)
        { viewer.ShowPrimaryStatus("No se pudo guardar la foto principal: " + ex.Message); }
    }

    private void RefreshPrimaryPhoto(string itemId)
    {
        var focus = Keyboard.FocusedElement;
        foreach (var row in _allRows.Where(row => row.Item.Id == itemId)) row.RefreshPhotoPresentation();
        if (RecommendationsList.ItemsSource is IEnumerable<SuggestionRow> suggestions)
            foreach (var suggestion in suggestions.Where(s => s.Row.Item.Id == itemId)) suggestion.Row.RefreshPhotoPresentation();
        if (_selectedItem?.Id == itemId && ItemsList.SelectedItem is ItemRow selected)
        {
            HeroImage.Source = LoadPreview(selected.PreviewPath);
            PhotoGallery.ItemsSource = selected.Photos;
            PhotoSummary.Text = selected.PhotoSummary + (selected.PhotoNotice is null ? "" : " · " + selected.PhotoNotice);
            if (_editorOpen) EditorPhotoGallery.ItemsSource = selected.Photos;
        }
        _dashboardBehindPhoto?.RefreshPhotoPresentation(itemId);
        _todayView?.RefreshPhotoPresentation(itemId);
        if (focus is not null) Keyboard.Focus(focus);
    }
}

internal static class PrimaryPhotoPreferencesStoreForApp
{
    internal static void ValidatePhotoPaths(string root, string relativePath, string itemId)
    {
        var item = ClothingItem.Create(itemId, "Prenda");
        item.AddPhoto(new(relativePath, PhotoRole.Front, "photo", "photo"));
        // The resolver validates membership, variants and all path components, including parent links.
        new PrimaryPhotoResolver(new(root)).Resolve(item, root, new(relativePath, PhotoVariant.Original));
        new PrimaryPhotoResolver(new(root)).Resolve(item, root, new(relativePath, PhotoVariant.Studio));
    }
}
