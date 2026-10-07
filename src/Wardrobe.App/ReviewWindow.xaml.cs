using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using Wardrobe.Media;
using Wardrobe.Persistence;
using Wardrobe.Persistence.Photos;

namespace Wardrobe.App;

public partial class ReviewWindow : Window
{
    private readonly string _photosRoot;
    private readonly StudioReviewStore _reviewStore = new();
    private readonly ObservableCollection<ReviewRow> _rows = [];
    private StudioReviewEntry? _selectedEntry;
    private readonly WardrobeStore? _catalog;
    private string? _shownStudioHash;
    private string? _shownSourceHash;

    public ReviewWindow(string photosRoot, WardrobeStore? catalog = null)
    {
        InitializeComponent();
        _photosRoot = Path.GetFullPath(photosRoot);
        _catalog = catalog;
        ReviewList.ItemsSource = _rows;
        LoadReviews();
    }

    private void LoadReviews()
    {
        _rows.Clear();
        foreach (var entry in _reviewStore.Load(_photosRoot)) _rows.Add(new ReviewRow(entry));

        ReviewSummary.Text = _rows.Count == 0
            ? "No quedan fotos pendientes de revisión."
            : $"{_rows.Count} foto(s) pendientes. Compara ambas fotos antes de aprobar.";
        ReviewList.SelectedIndex = _rows.Count == 0 ? -1 : 0;
        if (_rows.Count == 0) ClearSelection();
    }

    private void ReviewList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ReviewList.SelectedItem is not ReviewRow row)
        {
            ClearSelection();
            return;
        }

        _selectedEntry = row.Entry;
        var sourcePath = GetSourcePath(row.Entry.RelativeSourcePath);
        var studioPath = Path.Combine(
            Path.GetDirectoryName(sourcePath) ?? _photosRoot,
            "studio",
            Path.GetFileName(sourcePath));
        OriginalImage.Source = LoadImageIfExists(sourcePath);
        StudioImage.Source = LoadImageIfExists(studioPath);
        _shownStudioHash = File.Exists(studioPath) ? StudioPublicationService.Hash(studioPath) : null;
        _shownSourceHash = File.Exists(sourcePath) ? StudioPublicationService.Hash(sourcePath) : null;
        ActionStatus.Text = $"{row.Entry.RelativeSourcePath} · {row.Entry.Reason}";
        AdjustCropButton.IsEnabled = _catalog is not null && File.Exists(sourcePath);
        ApproveButton.IsEnabled = _catalog is not null && _shownStudioHash is not null;
        DeleteSourceButton.IsEnabled = File.Exists(sourcePath);
    }

    private void AdjustCropButton_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedEntry is null || _catalog is null) return;
        var sourcePath = GetSourcePath(_selectedEntry.RelativeSourcePath);
        var studioPath = Path.Combine(Path.GetDirectoryName(sourcePath) ?? _photosRoot, "studio", Path.GetFileName(sourcePath));
        var cropWindow = new ManualCropWindow(sourcePath) { Owner = this };
        try
        {
            if (cropWindow.ShowDialog() != true || string.IsNullOrWhiteSpace(cropWindow.PreparedOutputPath)) return;

            if (StudioPublicationService.Hash(sourcePath) != _shownSourceHash)
                throw new IOException("La original ha cambiado. Vuelve a revisar la foto.");
            var pendingPath = cropWindow.PreparedOutputPath;
            GarmentSaveService.SaveReplacement(_catalog, _photosRoot, _selectedEntry.RelativeSourcePath,
                pendingPath, StudioPublicationService.Hash(pendingPath), new StudioDestinationExpectation(_shownStudioHash));
            _reviewStore.Approve(_photosRoot, _selectedEntry.RelativeSourcePath);

            ActionStatus.Text = "Encuadre aplicado. La fuente local se conserva sin cambios.";
            LoadReviews();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or Microsoft.Data.Sqlite.SqliteException)
        {
            ActionStatus.Text = "No se pudo aplicar el encuadre: " + exception.Message;
        }
        finally
        {
            cropWindow.CleanupTemporaryFiles();
        }
    }

    private void ApproveButton_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedEntry is null || _catalog is null || _shownStudioHash is null) return;

        try
        {
            var source = GetSourcePath(_selectedEntry.RelativeSourcePath);
            var studio = Path.Combine(Path.GetDirectoryName(source)!, "studio", Path.GetFileName(source));
            if (_shownSourceHash is not null && StudioPublicationService.Hash(source) != _shownSourceHash)
                throw new IOException("La original ha cambiado. Vuelve a revisar la foto.");
            GarmentSaveService.SaveReplacement(_catalog, _photosRoot, _selectedEntry.RelativeSourcePath, studio, _shownStudioHash,
                new StudioDestinationExpectation(_shownStudioHash));
            _reviewStore.Approve(_photosRoot, _selectedEntry.RelativeSourcePath);
            ActionStatus.Text = "Presentación aprobada. La fuente local se conserva.";
            LoadReviews();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or Microsoft.Data.Sqlite.SqliteException)
        {
            ActionStatus.Text = $"No se pudo aprobar la foto: {exception.Message}";
        }
    }

    private void DeleteSourceButton_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedEntry is null) return;

        var answer = MessageBox.Show(
            this,
            $"Se eliminará únicamente la copia local de «{_selectedEntry.RelativeSourcePath}».\n\nLa foto original del iPhone o del PC no se tocará.\n\n¿Continuar?",
            "Confirmar eliminación local",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning,
            MessageBoxResult.No);
        if (answer != MessageBoxResult.Yes) return;

        try
        {
            // Deleting a source must not turn a pending studio into legacy-approved by removing its report row.
            new StudioApprovalStore(_photosRoot).MarkPending(_selectedEntry.RelativeSourcePath);
            var remainingReviews = _reviewStore.Load(_photosRoot);
            _reviewStore.DeleteLocalSource(_photosRoot, _selectedEntry.RelativeSourcePath);
            _reviewStore.Replace(_photosRoot, remainingReviews);
            ActionStatus.Text = "Copia local eliminada. La salida de estudio se conserva.";
            LoadReviews();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or Microsoft.Data.Sqlite.SqliteException)
        {
            ActionStatus.Text = $"No se pudo eliminar la copia local: {exception.Message}";
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private string GetSourcePath(string relativePath) =>
        Path.Combine(_photosRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));

    private void ClearSelection()
    {
        _selectedEntry = null;
        _shownStudioHash = _shownSourceHash = null;
        OriginalImage.Source = null;
        StudioImage.Source = null;
        AdjustCropButton.IsEnabled = false;
        ApproveButton.IsEnabled = false;
        DeleteSourceButton.IsEnabled = false;
        ActionStatus.Text = "Las fuentes externas no se modifican.";
    }

    private static BitmapImage? LoadImageIfExists(string path)
    {
        if (!File.Exists(path)) return null;

        return PhotoBitmapLoader.Load(path);
    }
}

public sealed class ReviewRow
{
    public ReviewRow(StudioReviewEntry entry)
    {
        Entry = entry;
        Label = entry.RelativeSourcePath.Replace('/', '·');
        Reason = entry.Reason;
    }

    public StudioReviewEntry Entry { get; }
    public string Label { get; }
    public string Reason { get; }
}
