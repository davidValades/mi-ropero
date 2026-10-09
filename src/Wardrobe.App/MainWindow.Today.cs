using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Wardrobe.App.Today;
using Wardrobe.Domain;
using Wardrobe.Persistence.Today;
using Wardrobe.Today;

namespace Wardrobe.App;
public partial class MainWindow
{
    private TodayView? _todayView;
    private TodayWeatherCoordinator? _todayWeather;
    private FileTodayWeatherStore? _todayWeatherStore;
    private OpenMeteoWeatherClient? _todayWeatherClient;
    private bool _todayOpen;
    private System.Windows.Threading.DispatcherTimer? _todayTimer;
    private void InitializeTodayNavigation()
    {
        _todayTimer = new(TimeSpan.FromMinutes(1), System.Windows.Threading.DispatcherPriority.Background,
            (_, _) => { if (_todayOpen && IsActive) _todayWeatherStore?.Revalidate(); }, Dispatcher);
        _todayTimer.Stop(); Activated += (_, _) => _todayWeatherStore?.Revalidate(); Closed += (_, _) => LeaveToday();
    }
    private async void Today_Click(object sender, RoutedEventArgs e)
    {
        if (_editorOpen || _editorBusy || _mediaBusy || PhotoOverlay.Visibility == Visibility.Visible) return;
        if (_todayOpen) { if (_todayView is not null) await _todayView.RefreshAsync(); return; }
        try
        {
            var clock = TimeProvider.System;
            var localProfile = new LocalWeatherProfileStore(_dataRoot);
            var identity = new DesktopWeatherIdentity(localProfile, () => _desktopTokenStore?.TryRead()?.DeviceId);
            var catalog = new DesktopTodayCatalog(_store, () => identity.ReadProfileIdAsync(default).GetAwaiter().GetResult() ?? Guid.Empty);
            _todayWeatherStore = new(_dataRoot);
            _todayWeatherClient = new(new HttpClient { Timeout = TimeSpan.FromSeconds(15) }, clock);
            var environment = new DesktopWeatherEnvironment(new WindowsGeolocationApi(Dispatcher), clock);
            _todayWeather = new(identity, _todayWeatherStore, _todayWeatherClient, environment, clock);
            var controller = new DesktopTodayController(catalog, _todayWeather, clock);
            var view = new TodayView(controller, _todayWeather, environment, _store, _photosRoot, clock);
            _todayView = view; view.ActionRequested += TodayAction; view.ProposalRequested += OpenTodayProposal; view.GapRequested += OpenTodayGap;
            _todayOpen = true; TodayHost.Content = view; ShowNavigationPage();
            _todayTimer?.Start();
            await view.EnterAsync();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or System.Security.Cryptography.CryptographicException)
        { LeaveToday(); ShowNavigationPage(); NavigationStatus.Text = "No se pudo abrir Hoy. Tu armario sigue disponible."; }
    }
    private void LeaveToday()
    {
        _todayOpen = false;
        _todayTimer?.Stop();
        if (_todayView is { } view)
        { view.ActionRequested -= TodayAction; view.ProposalRequested -= OpenTodayProposal; view.GapRequested -= OpenTodayGap; view.Dispose(); }
        _todayView = null; TodayHost.Content = null; TodayHost.Visibility = Visibility.Collapsed;
        if (_todayWeather is { } weather) _ = weather.DisposeAsync();
        _todayWeather = null; _todayWeatherStore?.Dispose(); _todayWeatherStore = null;
        _todayWeatherClient?.Dispose(); _todayWeatherClient = null;
    }
    private void TodayAction(string action)
    {
        if (_editorBusy || _mediaBusy || PhotoOverlay.Visibility == Visibility.Visible) return;
        switch (action)
        {
            case "wardrobe": LeaveToday(); FamilyHome_Click(this, new()); HomeButton.Focus(); break;
            case "add": ManageModeButton.IsChecked = true; NewItem_Click(this, new()); break;
            case "create": CreateOutfit_Click(this, new()); break;
            case "statistics": OpenTodayStatistics(); break;
            case "preferences": OpenTodayPreferences(); break;
        }
    }
    private void OpenTodayStatistics()
    {
        var view = new StatisticsView(_store); view.CloseRequested += ClosePhotos; ShowTodaySection(view);
    }
    private void OpenTodayPreferences()
    {
        var view = new PreferencesView(new(_dataRoot)); view.CloseRequested += ClosePhotos;
        view.Saved += preferences => _todayView?.ApplyPreferences(preferences); ShowTodaySection(view);
    }
    private void ShowTodaySection(UserControl view)
    {
        _focusBeforePhoto = Keyboard.FocusedElement; PhotoModalContent.Content = view;
        CatalogContent.IsEnabled = false; PhotoOverlay.Visibility = Visibility.Visible;
        view.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
    }
    private void OpenTodayProposal(TodayOutfitProposal proposal)
    {
        if (_editorOpen || _mediaBusy || PhotoOverlay.Visibility == Visibility.Visible) return;
        ShowDashboard(0);
        if (PhotoModalContent.Content is WardrobeDashboard panel) panel.OpenTodayProposal(proposal);
    }
    private void OpenTodayGap(GapIdea idea, GapExample example)
    {
        if (_editorOpen || _mediaBusy || PhotoOverlay.Visibility == Visibility.Visible) return;
        var current = example.ItemIds.Select(id => _store.GetById(id)).ToArray();
        if (current.Any(i => i is null || i.Availability != Availability.Available)) return;
        var body = new StackPanel { Margin = new(20) };
        body.Children.Add(new TextBlock { Text = "Un color que falta, con tu ropa", FontSize = 24, TextWrapping = TextWrapping.Wrap });
        body.Children.Add(new TextBlock { Text = $"{idea.Slot} · {ColorGuideOptions.All.FirstOrDefault(c => c.Family == idea.Color)?.Label ?? idea.Color.ToString()} (propuesta de compra, no está en tu armario)", Margin = new(0, 12, 0, 12), TextWrapping = TextWrapping.Wrap });
        var photos = new WrapPanel();
        foreach (var item in current)
        {
            var row = new ItemRow(item!, _photosRoot, preparePhotoPresentation: false);
            var tile = new StackPanel { Width = 180, Margin = new(0, 0, 10, 10) };
            var image = new Image { Height = 220, Stretch = System.Windows.Media.Stretch.Uniform };
            image.SetBinding(Image.SourceProperty, new System.Windows.Data.Binding(nameof(ItemRow.PreviewPath)) { Source = row, Converter = new PhotoPathConverter() });
            tile.Children.Add(image);
            tile.Children.Add(new TextBlock { Text = row.Title, TextWrapping = TextWrapping.Wrap }); photos.Children.Add(tile);
            _ = row.RefreshPhotoPresentationAsync();
        }
        body.Children.Add(photos);
        var close = new Button { Content = "Volver a Hoy", HorizontalAlignment = HorizontalAlignment.Left };
        close.Click += ClosePhotos; body.Children.Add(close);
        _focusBeforePhoto = Keyboard.FocusedElement; PhotoModalContent.Content = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        CatalogContent.IsEnabled = false; PhotoOverlay.Visibility = Visibility.Visible; close.Focus();
    }
}
