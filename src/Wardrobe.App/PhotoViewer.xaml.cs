using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;

namespace Wardrobe.App;

public partial class PhotoViewer : UserControl
{
    private readonly IReadOnlyList<PhotoCard> _photos;
    private int _index;
    private double _zoom = 1;
    private BitmapImage? _bitmap;
    private readonly bool _canRemake;

    public event EventHandler? CloseRequested;
    public event EventHandler<PhotoCard>? RemakeRequested;

    public PhotoViewer(string title, IReadOnlyList<PhotoCard> photos, string? selectedPath, bool canRemake = false)
    {
        InitializeComponent();
        _photos = photos;
        _canRemake = canRemake;
        RemakeButton.Visibility = canRemake ? Visibility.Visible : Visibility.Collapsed;
        _index = Math.Max(0, photos.ToList().FindIndex(photo => photo.DisplayPath == selectedPath));
        GarmentTitle.Text = title;
        if (photos.Count > 0 && !File.Exists(photos[_index].StudioPath) && File.Exists(photos[_index].OriginalPath))
            OriginalToggle.IsChecked = true;
    }

    private void Viewer_Loaded(object sender, RoutedEventArgs e)
    {
        ShowPhoto();
        CloseButton.Focus();
    }

    private void ShowPhoto()
    {
        if (_photos.Count == 0) return;
        var photo = _photos[_index];
        RemakeButton.IsEnabled = _canRemake && File.Exists(photo.OriginalPath);
        RemakeButton.ToolTip = File.Exists(photo.OriginalPath) ? "Preparar y comparar una nueva versión, conservando ambas fotos anteriores." : "La original no está disponible.";
        var original = OriginalToggle.IsChecked == true;
        var path = original ? photo.OriginalPath : photo.StudioPath;
        PhotoCaption.Text = $"{photo.RoleLabel} · {_index + 1} de {_photos.Count} · {(original ? "Original" : "Estudio")}";
        PreviousButton.IsEnabled = _index > 0;
        NextButton.IsEnabled = _index < _photos.Count - 1;
        _bitmap = null;
        DetailImage.Source = null;
        PhotoError.Visibility = Visibility.Collapsed;
        try
        {
            var bitmap = PhotoBitmapLoader.Load(path);
            _bitmap = bitmap;
            DetailImage.Source = bitmap;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException or System.IO.FileFormatException)
        {
            PhotoError.Visibility = Visibility.Visible;
        }
        _zoom = 1;
        ResizePhoto();
        PhotoScroll.ScrollToHome();
    }

    private void Version_Checked(object sender, RoutedEventArgs e)
    {
        if (_photos is not null && IsLoaded) ShowPhoto();
    }

    private void ResizePhoto()
    {
        ZoomLabel.Text = $"{_zoom * 100:0}%";
        ZoomInButton.IsEnabled = _bitmap is not null && _zoom < 4;
        ZoomOutButton.IsEnabled = _bitmap is not null && _zoom > 1;
        if (_bitmap is null) return;
        var width = Math.Max(1, PhotoScroll.ActualWidth - 24);
        var height = Math.Max(1, PhotoScroll.ActualHeight - 24);
        var fit = Math.Min(width / _bitmap.PixelWidth, height / _bitmap.PixelHeight);
        DetailImage.Width = _bitmap.PixelWidth * fit * _zoom;
        DetailImage.Height = _bitmap.PixelHeight * fit * _zoom;
    }

    private void ChangeZoom(double factor)
    {
        _zoom = Math.Clamp(_zoom * factor, 1, 4);
        ResizePhoto();
    }

    private void Previous_Click(object sender, RoutedEventArgs e) { if (_index > 0) { _index--; ShowPhoto(); } }
    private void Next_Click(object sender, RoutedEventArgs e) { if (_index + 1 < _photos.Count) { _index++; ShowPhoto(); } }
    private void ZoomIn_Click(object sender, RoutedEventArgs e) => ChangeZoom(1.25);
    private void ZoomOut_Click(object sender, RoutedEventArgs e) => ChangeZoom(0.8);
    private void Fit_Click(object sender, RoutedEventArgs e) { _zoom = 1; ResizePhoto(); PhotoScroll.ScrollToHome(); }
    private void Close_Click(object sender, RoutedEventArgs e) => CloseRequested?.Invoke(this, EventArgs.Empty);
    private void Remake_Click(object sender, RoutedEventArgs e)
    { if (_canRemake && _photos.Count > 0 && File.Exists(_photos[_index].OriginalPath)) RemakeRequested?.Invoke(this, _photos[_index]); }
    private void PhotoScroll_SizeChanged(object sender, SizeChangedEventArgs e) => ResizePhoto();
    private void PhotoScroll_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        ChangeZoom(e.Delta > 0 ? 1.25 : 0.8);
        e.Handled = true;
    }

    private void Viewer_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Escape: CloseRequested?.Invoke(this, EventArgs.Empty); break;
            case Key.Left: Previous_Click(sender, e); break;
            case Key.Right: Next_Click(sender, e); break;
            default: return;
        }
        e.Handled = true;
    }
}
