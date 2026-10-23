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
    private StatisticsView? _statisticsView;
    private System.Windows.Threading.DispatcherTimer? _todayTimer;
    private ForegroundUsageRefresh? _foregroundRefresh;
    private bool _foregroundClosed;
    private void InitializeTodayNavigation()
    {
        _foregroundRefresh = new(_clock, () => !_foregroundClosed && !_editorOpen && !_editorBusy && !_mediaBusy,
            RefreshForegroundPresentationAsync, ReportForegroundFailure);
        ScheduleForegroundAvailability();
        _todayTimer = new(TimeSpan.FromMinutes(1), System.Windows.Threading.DispatcherPriority.Background,
            (_, _) => { if (IsActive) RefreshForegroundUsage(); }, Dispatcher);
        _todayTimer.Start(); Activated += (_, _) => RefreshForegroundUsage();
        Closed += (_, _) => { _foregroundClosed = true; _todayTimer.Stop(); DisposeToday(); };
    }
    private void ScheduleForegroundAvailability()
    {
        if (_foregroundRefresh is null) return;
        DateTimeOffset? next = null;
        foreach (var row in _allRows)
        {
            if (row.Item.Availability == Availability.Laundry && row.Item.Laundry is { } hold &&
                (next is null || hold.AvailableAtUtc < next)) next = hold.AvailableAtUtc;
        }
        _foregroundRefresh.ScheduleAvailability(next);
    }
    private Task RefreshForegroundUsageAsync() => _foregroundRefresh?.RefreshAsync() ?? Task.CompletedTask;
    private async void RefreshForegroundUsage()
    {
        try { await RefreshForegroundUsageAsync(); }
        catch (Exception ex) { ReportForegroundFailure(ex); }
    }
    private async Task RefreshForegroundPresentationAsync()
    {
        _retainedAfterEditId = _selectedItem?.Id;
        // Exactly one catalog reload; suppress LoadCatalog's event refresh and await Today once below.
        LoadCatalog(refreshToday: false); UpdateWearSummary();
        if (PhotoModalContent.Content is WearCalendarView calendar) calendar.Refresh();
        if (_todayOpen && _todayView is { } today) await today.CatalogChangedAsync();
    }
    private void ReportForegroundFailure(Exception ex)
    {
        if (_foregroundClosed) return;
        NavigationStatus.Text = StatusText.Text = "No se pudo actualizar el armario. Se reintentará al volver a la ventana.";
        System.Diagnostics.Trace.TraceError("Foreground usage refresh failed: {0}", ex);
    }
    private async void RefreshTodayCatalogFromEvent()
    {
        var today = _todayView;
        if (today is null) return;
        try { await today.CatalogChangedAsync(); }
        catch (Exception ex) { ReportForegroundFailure(ex); }
    }
    private async void Today_Click(object sender, RoutedEventArgs e)
    {
        if (!IsCatalogReady) { _startupSection = DesktopSection.Today; return; }
        if (_editorOpen || _editorBusy || _mediaBusy || PhotoOverlay.Visibility == Visibility.Visible) return;
        var navigation = NavigateTo(DesktopSection.Today);
        if (_todayOpen)
        {
            if (_todayView is not null) await _todayView.RefreshAsync();
            if (!_navigation.IsCurrent(navigation.Generation)) return;
            return;
        }
        try
        {
            if (_todayView is { } retained)
            {
                _todayOpen = true; ShowNavigationPage();
                await retained.EnterAsync();
                return;
            }
            if (_todayFactory is not null)
            {
                AttachToday(_todayFactory(_store, _photosRoot, _clock));
                await _todayView!.EnterAsync();
                if (!_navigation.IsCurrent(navigation.Generation)) return;
                return;
            }
            var clock = _clock;
            var localProfile = new LocalWeatherProfileStore(_dataRoot);
            var identity = new DesktopWeatherIdentity(localProfile, () => _desktopTokenStore?.TryRead()?.DeviceId);
            var catalog = new DesktopTodayCatalog(_store, () => identity.ReadProfileIdAsync(default).GetAwaiter().GetResult() ?? Guid.Empty);
            _todayWeatherStore = new(_dataRoot);
            _todayWeatherClient = new(new HttpClient { Timeout = TimeSpan.FromSeconds(15) }, clock);
            var environment = new DesktopWeatherEnvironment(new WindowsGeolocationApi(Dispatcher), clock);
            _todayWeather = new(identity, _todayWeatherStore, _todayWeatherClient, environment, clock);
            var controller = new DesktopTodayController(catalog, _todayWeather, clock);
            var view = new TodayView(controller, _todayWeather, environment, _store, _photosRoot, clock);
            AttachToday(view);
            await view.EnterAsync();
            if (!_navigation.IsCurrent(navigation.Generation)) return;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or System.Security.Cryptography.CryptographicException)
        { DisposeToday(); ShowNavigationPage(); NavigationStatus.Text = "No se pudo abrir Hoy. Tu armario sigue disponible."; }
    }
    private void AttachToday(TodayView view)
    {
        _todayView = view; view.ActionRequested += TodayAction; view.ProposalRequested += OpenTodayProposal;
        view.GapRequested += OpenTodayGap; view.EditRequested += EditQualityItem;
        view.UsageChanged += RefreshUsagePresentation;
        _todayOpen = true; TodayHost.Content = view; ShowNavigationPage(); _todayTimer?.Start();
    }
    private void LeaveToday()
    {
        _todayOpen = false;
        _todayView?.Suspend();
        TodayHost.Visibility = Visibility.Collapsed;
    }
    private void DisposeToday()
    {
        LeaveToday();
        if (_todayView is { } view)
        { view.ActionRequested -= TodayAction; view.ProposalRequested -= OpenTodayProposal; view.GapRequested -= OpenTodayGap; view.EditRequested -= EditQualityItem; view.Dispose(); }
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
            case "calendar": OpenWearCalendar(); break;
            case "preferences": OpenTodayPreferences(); break;
        }
    }
    private void OpenTodayStatistics()
    {
        NavigateTo(_settingsOpen ? DesktopSection.Settings : DesktopSection.Statistics);
        if (_statisticsView is null || !_statisticsView.MatchesCatalog(_store))
        {
            _statisticsView = new StatisticsView(_store);
            _statisticsView.CloseRequested += ClosePhotos;
            _statisticsView.EditRequested += EditQualityItem;
        }
        ShowTodaySection(_statisticsView);
        ShowSidebarModalSection(DesktopSection.Statistics);
    }
    private void OpenWearCalendar()
    {
        var view = new WearCalendarView(_store, _photosRoot, _clock);
        view.CloseRequested += ClosePhotos; view.GarmentRequested += OpenHistoryGarment; ShowTodaySection(view);
    }
    private void OpenHistoryGarment(string id)
    {
        var item = _store.GetById(id); if (item is null) return;
        ClosePhotos(this, EventArgs.Empty); LeaveToday();
        NavigateTo(DesktopSection.Wardrobe);
        ClearFilters_Click(this, new()); _family = null; _favoritesOnly = false; LoadCatalog();
        ItemsList.SelectedItem = _allRows.FirstOrDefault(r => r.Item.Id == id); ShowSelectedDetail();
    }
    private void EditQualityItem(string id)
    {
        var item = _store.GetById(id); if (item is null || item.Availability == Availability.Retired) return;
        OpenHistoryGarment(id); OpenEditor(item, false);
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
        body.Children.Add(new TextBlock { Text = $"{DesktopInsightLabels.Role(idea.Slot)} · {ColorGuideOptions.All.FirstOrDefault(c => c.Family == idea.Color)?.Label ?? idea.Color.ToString()} (propuesta de compra, no está en tu armario)", Margin = new(0, 12, 0, 12), TextWrapping = TextWrapping.Wrap });
        if (idea.Impact is { } impact) body.Children.Add(new TextBlock { Text = DesktopInsightLabels.Impact(impact), TextWrapping = TextWrapping.Wrap });
        var photos = new WrapPanel();
        foreach (var item in current)
        {
            var row = new ItemRow(item!, _photosRoot, preparePhotoPresentation: false);
            var tile = new StackPanel { Width = 180, Margin = new(0, 0, 10, 10) };
            var image = new AsyncPhoto { Height = 220 };
            image.SetBinding(AsyncPhoto.PhotoPathProperty, new System.Windows.Data.Binding(nameof(ItemRow.PreviewPath)) { Source = row });
            tile.Children.Add(image);
            tile.Children.Add(new TextBlock { Text = row.Title, TextWrapping = TextWrapping.Wrap }); photos.Children.Add(tile);
            DeferredPhotos.Attach(tile, row);
        }
        body.Children.Add(photos);
        var close = new Button { Content = "Volver a Hoy", HorizontalAlignment = HorizontalAlignment.Left };
        close.Click += ClosePhotos; body.Children.Add(close);
        _focusBeforePhoto = Keyboard.FocusedElement; PhotoModalContent.Content = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        CatalogContent.IsEnabled = false; PhotoOverlay.Visibility = Visibility.Visible; close.Focus();
    }
}
