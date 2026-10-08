using System.IO;
using System.Windows;
using System.Windows.Controls;
using Wardrobe.Domain;
using Wardrobe.Media;

namespace Wardrobe.App;

public partial class PhotoPreparationReview : UserControl
{
    private readonly List<PreparedGarmentPhoto> _photos;
    private readonly HashSet<int> _reviewed = [];
    public bool IsBusy { get; private set; }
    public IReadOnlyList<ReviewedGarmentPhoto>? ReviewedPhotos { get; private set; }
    public event EventHandler? Finished;

    public PhotoPreparationReview(IReadOnlyList<PreparedGarmentPhoto> photos)
    {
        if (photos.Count == 0) throw new ArgumentException("No hay fotos para revisar.", nameof(photos));
        _photos = photos.ToList();
        InitializeComponent();
        PhotoList.ItemsSource = _photos;
        PhotoList.SelectedIndex = 0;
        Loaded += (_, _) => ApplyButton.Focus();
    }

    private PreparedGarmentPhoto Selected => _photos[PhotoList.SelectedIndex];
    private void PhotoList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    { if (PhotoList.SelectedIndex >= 0) ShowSelected(); }

    private void ShowSelected()
    {
        OriginalImage.Source = PhotoBitmapLoader.Load(Selected.Imported.LocalSourcePath, 600);
        ResultImage.Source = PhotoBitmapLoader.Load(Selected.CandidatePath, 600);
        PhotoTitle.Text = $"{PhotoList.SelectedIndex + 1}/{_photos.Count} · {Selected.Imported.Photo.SourceFileName}";
        ReviewStatus.Text = Selected.Result.NeedsReview ? Selected.Result.ReviewReason : "Comprueba tela, estampado y bordes. Aún no se ha guardado ninguna foto.";
        SeparateButton.IsEnabled = Selected.Imported.Photo.Role != PhotoRole.Label;
    }

    public void Cancel()
    {
        if (IsBusy) return;
        ReviewedPhotos = null;
        Finished?.Invoke(this, EventArgs.Empty);
    }
    private void Cancel_Click(object sender, RoutedEventArgs e) => Cancel();

    private void Apply_Click(object sender, RoutedEventArgs e)
    {
        if (IsBusy) return;
        try
        {
            Selected.Validate();
            _reviewed.Add(PhotoList.SelectedIndex);
            if (_reviewed.Count == _photos.Count)
            {
                foreach (var photo in _photos) photo.Validate();
                ReviewedPhotos = _photos.Select(photo => new ReviewedGarmentPhoto(photo)).ToArray();
                Finished?.Invoke(this, EventArgs.Empty);
            }
            else PhotoList.SelectedIndex = Enumerable.Range(0, _photos.Count).First(index => !_reviewed.Contains(index));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { ReviewStatus.Text = ex.Message; }
    }

    private async void Separate_Click(object sender, RoutedEventArgs e) => await ReprocessAsync(StudioProcessingMode.SeparateBackground);
    private async void KeepComplete_Click(object sender, RoutedEventArgs e) => await ReprocessAsync(StudioProcessingMode.FrameOnly);

    private async Task ReprocessAsync(StudioProcessingMode mode)
    {
        if (IsBusy) return;
        var index = PhotoList.SelectedIndex;
        SetBusy(true);
        try
        {
            _photos[index] = await Task.Run(() => new GarmentPhotoPreparation().Reprocess(_photos[index], mode));
            _reviewed.Remove(index);
            ShowSelected();
            ReviewStatus.Text = mode == StudioProcessingMode.FrameOnly
                ? "Imagen completa conservada, incluido su fondo. Comprueba la vista previa y pulsa Aplicar resultado."
                : Selected.Result.ReviewReason ?? "Comprueba la nueva separación y pulsa Aplicar resultado.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { ReviewStatus.Text = ex.Message; }
        finally { SetBusy(false); }
    }

    private void Frame_Click(object sender, RoutedEventArgs e)
    {
        if (IsBusy) return;
        ManualCropWindow? crop = null;
        try
        {
            Selected.Validate();
            crop = new ManualCropWindow(Selected.Imported.LocalSourcePath) { Owner = Window.GetWindow(this) };
            if (crop.ShowDialog() != true || crop.PreparedOutputPath is null) return;
            Selected.Validate();
            var path = Path.Combine(Path.GetDirectoryName(Selected.CandidatePath)!, "framed-" + Guid.NewGuid().ToString("N") + ".webp");
            File.Copy(crop.PreparedOutputPath, path, overwrite: false);
            _photos[PhotoList.SelectedIndex] = Selected with { CandidatePath = path, CandidateSha256 = StudioPublicationService.Hash(path),
                Mode = StudioProcessingMode.FrameOnly, Result = new StudioPhotoResult(true, path, null, false, null) };
            _reviewed.Remove(PhotoList.SelectedIndex);
            ShowSelected();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { ReviewStatus.Text = ex.Message; }
        finally { crop?.CleanupTemporaryFiles(); }
    }

    private void SetBusy(bool busy)
    {
        IsBusy = busy;
        PhotoList.IsEnabled = ApplyButton.IsEnabled = CancelButton.IsEnabled = FrameButton.IsEnabled = KeepCompleteButton.IsEnabled = !busy;
        SeparateButton.IsEnabled = !busy && Selected.Imported.Photo.Role != PhotoRole.Label;
    }
}
