using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Wardrobe.App;

/// <summary>Recycled cards clear immediately and only accept their own current photo request.</summary>
public sealed class AsyncPhoto : Image
{
    public static readonly DependencyProperty PhotoPathProperty = DependencyProperty.Register(nameof(PhotoPath), typeof(string), typeof(AsyncPhoto),
        new PropertyMetadata(null, (sender, _) => ((AsyncPhoto)sender).Request()));
    public string? PhotoPath { get => (string?)GetValue(PhotoPathProperty); set => SetValue(PhotoPathProperty, value); }
    public static readonly DependencyProperty IsPathPendingProperty = DependencyProperty.Register(nameof(IsPathPending), typeof(bool), typeof(AsyncPhoto),
        new PropertyMetadata(false, (sender, _) => PhotoBatch.Notify((AsyncPhoto)sender)));
    public bool IsPathPending { get => (bool)GetValue(IsPathPendingProperty); set => SetValue(IsPathPendingProperty, value); }
    internal bool IsLoading { get; private set; }
    private CancellationTokenSource? _request;
    private readonly Func<string, int, CancellationToken, Task<System.Windows.Media.Imaging.BitmapImage>> _load;
    public AsyncPhoto() : this(GalleryThumbnailStore.Shared.GetOrCreateAsync) { }
    internal AsyncPhoto(Func<string, int, CancellationToken, Task<System.Windows.Media.Imaging.BitmapImage>> load)
    {
        _load = load;
        Stretch = Stretch.Uniform;
        Loaded += (_, _) => Request();
        IsVisibleChanged += (_, _) => { if (IsVisible) Request(); else Cancel(); };
        Unloaded += (_, _) => { Cancel(); Source = null; };
    }
    private void Cancel() { _request?.Cancel(); _request?.Dispose(); _request = null; SetLoading(false); }
    private void SetLoading(bool value) { if (IsLoading == value) return; IsLoading = value; PhotoBatch.Notify(this); }
    private async void Request()
    {
        Cancel(); Source = null;
        if (!IsLoaded || !IsVisible || string.IsNullOrWhiteSpace(PhotoPath)) return;
        var path = PhotoPath; var request = _request = new CancellationTokenSource(); var token = request.Token;
        SetLoading(true);
        try
        {
            var width = ActualWidth > 0 ? ActualWidth * VisualTreeHelper.GetDpi(this).DpiScaleX : 300;
            var image = await _load(path, (int)Math.Ceiling(width), token);
            if (!token.IsCancellationRequested && ReferenceEquals(_request, request) && path == PhotoPath && IsLoaded) Source = image;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        { System.Diagnostics.Trace.TraceWarning("Thumbnail unavailable: {0}", ex.Message); }
        finally { if (ReferenceEquals(_request, request)) SetLoading(false); }
    }
}
