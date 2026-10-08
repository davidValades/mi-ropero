using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Wardrobe.Media;

namespace Wardrobe.App;

public partial class ManualCropWindow : Window
{
    private readonly string _sourcePath;
    private readonly string _temporaryDirectory;
    private readonly DispatcherTimer _previewTimer;
    private readonly int _sourceWidth;
    private readonly int _sourceHeight;
    private int _previewRevision;
    private bool _ready;
    private readonly string _sourceSha256;
    private bool _closed;
    private bool _cleanupRequested;
    private int _previewsRunning;

    public ManualCropWindow(string sourcePath)
    {
        if (string.IsNullOrWhiteSpace(sourcePath)) throw new ArgumentException("La foto local es obligatoria.", nameof(sourcePath));
        _sourcePath = Path.GetFullPath(sourcePath);
        if (!File.Exists(_sourcePath)) throw new FileNotFoundException("No se encontró la foto local.", _sourcePath);
        _sourceSha256 = StudioPublicationService.Hash(_sourcePath);

        InitializeComponent();
        var source = LoadImage(_sourcePath);
        _sourceWidth = source.PixelWidth;
        _sourceHeight = source.PixelHeight;
        SourceImage.Source = source;
        _temporaryDirectory = Directory.CreateTempSubdirectory("wardrobe-manual-crop-").FullName;
        _previewTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(180) };
        _previewTimer.Tick += PreviewTimer_Tick;
        Closed += (_, _) => { _closed = true; _previewRevision++; _previewTimer.Stop(); };
        Loaded += (_, _) =>
        {
            _ready = true;
            UpdateFrame();
            SchedulePreview();
        };
    }

    public string? PreparedOutputPath { get; private set; }

    public void CleanupTemporaryFiles()
    {
        _cleanupRequested = true;
        if (_previewsRunning > 0) return;
        try { if (Directory.Exists(_temporaryDirectory)) Directory.Delete(_temporaryDirectory, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private void SourcePreviewHost_SizeChanged(object sender, SizeChangedEventArgs e) => UpdateFrame();

    private void CropSettingChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_ready) return;
        UpdateFrame();
        SchedulePreview();
    }

    private void ResetButton_Click(object sender, RoutedEventArgs e)
    {
        HorizontalSlider.Value = 0.5;
        VerticalSlider.Value = 0.5;
        ScaleSlider.Value = 0.82;
    }

    private void CancelButton_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }

    private void ApplyButton_Click(object sender, RoutedEventArgs e)
    {
        if (!SourceIsCurrent())
        { PreviewStatus.Text = "La original ha cambiado. Cancela y vuelve a abrir el encuadre."; return; }
        ApplyButton.IsEnabled = false;
        _previewTimer.Stop();
        PreviewStatus.Text = "Preparando el ajuste local…";
        var outputExtension = Path.GetExtension(_sourcePath).Equals(".webp", StringComparison.OrdinalIgnoreCase) ? ".webp" : ".jpg";
        var pendingPath = Path.Combine(_temporaryDirectory, $"studio-{Guid.NewGuid():N}{outputExtension}");
        var result = new StudioPhotoProcessor().ProcessManualCrop(_sourcePath, pendingPath, HorizontalSlider.Value, VerticalSlider.Value, ScaleSlider.Value);
        if (!SourceIsCurrent())
        { TryDelete(pendingPath); PreviewStatus.Text = "La original ha cambiado durante el encuadre."; ApplyButton.IsEnabled = true; return; }
        if (!result.Success)
        {
            PreviewStatus.Text = "No se pudo preparar el ajuste: " + result.Error;
            ApplyButton.IsEnabled = true;
            return;
        }

        PreparedOutputPath = pendingPath;
        DialogResult = true;
        Close();
    }

    private void SchedulePreview()
    {
        if (_closed) return;
        _previewRevision++;
        HorizontalValue.Text = $"{HorizontalSlider.Value:P0}";
        VerticalValue.Text = $"{VerticalSlider.Value:P0}";
        ScaleValue.Text = $"{ScaleSlider.Value:P0}";
        PreviewStatus.Text = "Actualizando vista previa local…";
        _previewTimer.Stop();
        _previewTimer.Start();
    }

    private async void PreviewTimer_Tick(object? sender, EventArgs e)
    {
        _previewTimer.Stop();
        var revision = _previewRevision;
        var outputExtension = Path.GetExtension(_sourcePath).Equals(".webp", StringComparison.OrdinalIgnoreCase) ? ".webp" : ".jpg";
        var previewPath = Path.Combine(_temporaryDirectory, $"preview-{revision:N0}{outputExtension}");
        var horizontal = HorizontalSlider.Value;
        var vertical = VerticalSlider.Value;
        var scale = ScaleSlider.Value;
        _previewsRunning++;
        StudioPhotoResult result;
        try { result = await Task.Run(() => new StudioPhotoProcessor().ProcessManualCrop(_sourcePath, previewPath, horizontal, vertical, scale)); }
        finally
        {
            _previewsRunning--;
            if (_cleanupRequested) CleanupTemporaryFiles();
        }
        if (_closed || revision != _previewRevision)
        {
            TryDelete(previewPath);
            return;
        }

        if (!result.Success)
        {
            PreviewStatus.Text = "No se pudo actualizar la vista previa: " + result.Error;
            return;
        }

        PreviewImage.Source = LoadImage(previewPath);
        PreviewStatus.Text = "Vista previa local lista. La foto original no se ha modificado.";
        foreach (var stalePreview in Directory.EnumerateFiles(_temporaryDirectory, "preview-*.*").Where(path => !string.Equals(path, previewPath, StringComparison.OrdinalIgnoreCase)))
            TryDelete(stalePreview);
    }

    private void UpdateFrame()
    {
        if (!_ready || SourcePreviewHost.ActualWidth <= 0 || SourcePreviewHost.ActualHeight <= 0) return;
        var displayWidth = Math.Min(SourcePreviewHost.ActualWidth, SourcePreviewHost.ActualHeight * _sourceWidth / _sourceHeight);
        var displayHeight = displayWidth * _sourceHeight / _sourceWidth;
        var crop = CalculateCrop();
        CropFrame.Width = crop.Width * displayWidth / _sourceWidth;
        CropFrame.Height = crop.Height * displayHeight / _sourceHeight;
        Canvas.SetLeft(CropFrame, (SourcePreviewHost.ActualWidth - displayWidth) / 2 + crop.X * displayWidth / _sourceWidth);
        Canvas.SetTop(CropFrame, (SourcePreviewHost.ActualHeight - displayHeight) / 2 + crop.Y * displayHeight / _sourceHeight);
    }

    private Int32Rect CalculateCrop()
    {
        var maximumWidth = Math.Min(_sourceWidth, _sourceHeight * (double)StudioPhotoProcessor.CanvasWidth / StudioPhotoProcessor.CanvasHeight);
        var width = Math.Max(1, (int)Math.Round(maximumWidth * ScaleSlider.Value));
        var height = Math.Max(1, (int)Math.Round(width * (double)StudioPhotoProcessor.CanvasHeight / StudioPhotoProcessor.CanvasWidth));
        if (height > _sourceHeight)
        {
            height = _sourceHeight;
            width = Math.Max(1, (int)Math.Round(height * (double)StudioPhotoProcessor.CanvasWidth / StudioPhotoProcessor.CanvasHeight));
        }

        var requestedLeft = (int)Math.Round(HorizontalSlider.Value * _sourceWidth - width / 2d);
        var requestedTop = (int)Math.Round(VerticalSlider.Value * _sourceHeight - height / 2d);
        return new Int32Rect(Math.Clamp(requestedLeft, 0, _sourceWidth - width), Math.Clamp(requestedTop, 0, _sourceHeight - height), width, height);
    }

    private static BitmapImage LoadImage(string path)
    {
        return PhotoBitmapLoader.Load(path);
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private bool SourceIsCurrent()
    {
        try { return StudioPublicationService.Hash(_sourcePath) == _sourceSha256; }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }
}
