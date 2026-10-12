using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using Wardrobe.App.Today;
using Wardrobe.Domain;
using Wardrobe.Persistence;
using Wardrobe.Today;

namespace Wardrobe.App;
public partial class TodayView : UserControl, IDisposable
{
    private readonly DesktopTodayController _controller;
    private readonly TodayWeatherCoordinator _weather;
    private readonly DesktopWeatherEnvironment _environment;
    private readonly WardrobeStore _store;
    private readonly string _photos;
    private readonly TimeProvider _clock;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly List<ItemRow> _rows = [];
    private bool _closed, _ready, _weatherAction;
    private long _weatherActionCycle;
    private long _citySearchCycle;
    private Task? _catalogRefresh;
    private bool _catalogRefreshing;
    private long _catalogInvalidation;
    public event Action<string>? ActionRequested;
    public event Action<TodayOutfitProposal>? ProposalRequested;
    public event Action<GapIdea, GapExample>? GapRequested;
    public event Action<string>? EditRequested;
    private string? _qualityItemId;
    public TodayView(DesktopTodayController controller, TodayWeatherCoordinator weather, DesktopWeatherEnvironment environment,
        WardrobeStore store, string photos, TimeProvider clock)
    {
        _controller = controller; _weather = weather; _environment = environment; _store = store; _photos = photos; _clock = clock;
        InitializeComponent(); TodayDate.Text = clock.GetLocalNow().ToString("dddd, d MMMM");
        TodayOccasion.ItemsSource = FeatureOptions.Occasions; TodayOccasion.SelectedValue = new DesktopPreferencesStore(Path.GetDirectoryName(photos)!).Read().Occasion;
        _ready = true; controller.Changed += ControllerChanged; weather.Changed += WeatherChanged;
        RenderWeather(); RenderIdeas();
    }
    public async Task EnterAsync() => await WeatherAction(() => _weather.EnterAsync(_lifetime.Token));
    public Task CatalogChangedAsync()
    {
        if (_closed) return Task.CompletedTask;
        _catalogInvalidation++;
        return _catalogRefresh ??= RefreshCatalogPresentationAsync();
    }
    private async Task RefreshCatalogPresentationAsync()
    {
        await Task.Yield();
        _catalogRefreshing = true;
        try
        {
            long observed;
            do
            {
                // Requests before this pass coalesce; newer local catalog notifications
                // received during calculation require one serialized trailing pass.
                observed = _catalogInvalidation;
                await _weather.RefreshPresentationAsync(_lifetime.Token);
                if (!_closed) await RefreshAsync();
            } while (!_closed && observed != _catalogInvalidation);
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        finally { _catalogRefreshing = false; _catalogRefresh = null; }
    }
    public void ApplyPreferences(DesktopPreferences preferences) => TodayOccasion.SelectedValue = preferences.Occasion;
    public async Task RefreshAsync()
    {
        if (_closed) return;
        TodayDate.Text = _clock.GetLocalNow().ToString("dddd, d MMMM");
        await _controller.RefreshAsync(TodayOccasion.SelectedValue is OutfitOccasion occasion ? occasion : OutfitOccasion.Daily, _lifetime.Token);
    }
    private void ControllerChanged()
    { if (_closed) return; if (!Dispatcher.CheckAccess()) { Dispatcher.BeginInvoke(ControllerChanged); return; } RenderIdeas(); }
    private async void WeatherChanged()
    {
        if (_closed) return;
        if (!Dispatcher.CheckAccess()) { _ = Dispatcher.BeginInvoke(WeatherChanged); return; }
        RenderWeather(); if (!_weather.Display.IsBusy && !_weatherAction && !_catalogRefreshing) await RefreshAsync();
    }
    private void RenderWeather()
    {
        TodayDate.Text = _clock.GetLocalNow().ToString("dddd, d MMMM");
        var display = _weather.Display; var forecast = display.Forecast;
        WeatherTitle.Text = display.Selection.Area?.Label ?? "Elige tu zona";
        WeatherSummary.Text = forecast is null ? "Tu armario también funciona sin el tiempo." :
            $"{forecast.TemperatureC?.ToString("0") ?? "—"} °C · sensación {forecast.ApparentC?.ToString("0") ?? "—"} °C · {forecast.MinC?.ToString("0") ?? "—"}–{forecast.MaxC?.ToString("0") ?? "—"} °C";
        WeatherStatus.Text = display.Error ?? display.Status;
        LocationButton.IsEnabled = !display.IsBusy; SearchCityButton.IsEnabled = !display.IsBusy;
    }
    private void RenderIdeas()
    {
        _rows.Clear(); IdeaCards.Children.Clear(); GapCards.Children.Clear(); LaundryCards.Children.Clear(); TodayStatus.Text = _controller.Status ?? "";
        RenderLaundryBasket();
        RenderQuality();
        foreach (var proposal in _controller.Proposals)
        {
            var body = Card(IdeaCards); body.Children.Add(Text(proposal.Reason));
            body.Children.Add(Text(proposal.LastWorn is { } last ? $"Último uso de sus prendas: {last:dd/MM/yyyy}" : "Sin usos registrados en sus prendas"));
            body.Children.Add(PhotoStrip(proposal.ItemIds));
            var open = new Button { Content = "Ver y personalizar", Margin = new(0, 10, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
            open.Click += (_, _) => { var current = _controller.TryOpenProposal(proposal.Key); if (current is not null) ProposalRequested?.Invoke(current); };
            body.Children.Add(open);
        }
        foreach (var idea in _controller.Gaps?.Ideas ?? [])
        {
            var category = DesktopInsightLabels.Role(idea.Slot);
            var body = Card(GapCards); body.Children.Add(Text($"{category} · {ColorGuideOptions.All.FirstOrDefault(c => c.Family == idea.Color)?.Label ?? idea.Color.ToString()}"));
            if (idea.Impact is { } impact) body.Children.Add(Text(DesktopInsightLabels.Impact(impact)));
            body.Children.Add(Text($"{idea.Examples.Count} ejemplos mostrados con prendas de tu armario."));
            for (var i = 0; i < idea.Examples.Count; i++)
            {
                var index = i; var button = new Button { Content = $"Ver ejemplo {i + 1}", HorizontalAlignment = HorizontalAlignment.Left, Margin = new(0, 6, 0, 0) };
                button.Click += (_, _) => { var example = _controller.TryOpenGapExample(idea.Key, index); if (example is not null) GapRequested?.Invoke(idea, example); };
                body.Children.Add(button);
            }
        }
        if (_controller.Gaps is { Ideas.Count: 0, ReviewItemIds.Count: > 0 }) GapCards.Children.Add(Text("Completa color y estilo en las fichas para descubrir oportunidades."));
        else if (_controller.Gaps is { Ideas.Count: 0 }) GapCards.Children.Add(Text("No hay un color pendiente con suficientes combinaciones comprobadas."));
    }
    private void RenderQuality()
    {
        var items = _store.GetAll(); var queue = WardrobeUsageInsights.GetDataQualityQueue(items);
        QualitySummary.Text = $"{queue.Count} prendas con datos por completar";
        var next = queue.FirstOrDefault(); _qualityItemId = next?.GarmentId;
        QualityAction.Visibility = next is null ? Visibility.Collapsed : Visibility.Visible;
        QualityFields.Text = next is null ? "Datos completos." : ItemRow.TitleFor(items.Single(i => i.Id == next.GarmentId)) + " · " + string.Join(" · ", next.MissingFields.Select(DesktopInsightLabels.Field));
    }
    private void Quality_Click(object sender, RoutedEventArgs e) { if (_qualityItemId is { } id) EditRequested?.Invoke(id); }
    private void RenderLaundryBasket()
    {
        var now = _clock.GetUtcNow();
        var laundry = _store.GetAll().Where(item => item.Availability == Availability.Laundry &&
            (item.Laundry is null || LaundryPolicy.EffectiveAvailability(item.Availability, item.Laundry, now) == Availability.Laundry)).ToArray();
        LaundryBasket.Visibility = laundry.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        if (laundry.Length == 0) return;
        LaundryTitle.Text = laundry.Length == 1 ? "1 prenda en la cesta de lavado" : $"{laundry.Length} prendas en la cesta de lavado";
        foreach (var item in laundry)
        {
            var title = new ItemRow(item, _photos, preparePhotoPresentation: false).Title;
            var label = item.Laundry is not { } hold ? "Lavado manual · márcala limpia desde su ficha." :
                LaundryLabel(hold.AvailableAtUtc, now);
            LaundryCards.Children.Add(Text($"{title} · {label}"));
        }
    }
    private static string LaundryLabel(DateTimeOffset availableAtUtc, DateTimeOffset now)
    {
        var days = DateOnly.FromDateTime(availableAtUtc.LocalDateTime).DayNumber - DateOnly.FromDateTime(now.LocalDateTime).DayNumber;
        return days switch { <= 0 => "lista hoy", 1 => "lista mañana", _ => $"lista en {days} días" };
    }
    private static TextBlock Text(string value) => new() { Text = value, TextWrapping = TextWrapping.Wrap, Margin = new(0, 4, 0, 4) };
    private StackPanel Card(Panel parent)
    {
        var body = new StackPanel(); parent.Children.Add(new Border { Child = body, Padding = new(16), Margin = new(0, 0, 0, 12), CornerRadius = new(14), Background = (System.Windows.Media.Brush)FindResource("PanelBrush") }); return body;
    }
    private WrapPanel PhotoStrip(IEnumerable<string> ids)
    {
        var panel = new WrapPanel();
        foreach (var id in ids)
        {
            var item = _store.GetById(id); if (item is null) continue;
            var row = new ItemRow(item, _photos, preparePhotoPresentation: false); _rows.Add(row);
            var tile = new StackPanel { Width = 145, Margin = new(0, 6, 8, 0) };
            var image = new Image { Height = 170, Stretch = System.Windows.Media.Stretch.Uniform, Tag = row };
            image.SetBinding(Image.SourceProperty, new Binding(nameof(ItemRow.PreviewPath)) { Source = row, Converter = new PhotoPathConverter() });
            tile.Children.Add(image); tile.Children.Add(Text(row.Title)); panel.Children.Add(tile);
            DeferredPhotos.Attach(tile, row);
        }
        return panel;
    }
    public void RefreshPhotoPresentation(string id)
    { foreach (var row in _rows.Where(r => r.Item.Id == id)) row.RefreshPhotoPresentation(); }
    private async Task WeatherAction(Func<Task> action, bool supersede = false)
    {
        if (_closed || _weatherAction && !supersede) return;
        var cycle = ++_weatherActionCycle;
        _weatherAction = true;
        try { await action(); if (!_closed && cycle == _weatherActionCycle) await RefreshAsync(); }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        { if (!_closed && cycle == _weatherActionCycle) WeatherStatus.Text = "No se pudo consultar el tiempo. Puedes elegir una ciudad o reintentar."; }
        finally { if (!_closed && cycle == _weatherActionCycle) _weatherAction = false; }
    }
    private async void Location_Click(object sender, RoutedEventArgs e)
    { _environment.PermitPermissionRequest(); await WeatherAction(() => _weather.ActivateLocationAsync(_lifetime.Token)); }
    private async void WeatherRefresh_Click(object sender, RoutedEventArgs e) => await WeatherAction(() => _weather.RefreshAsync(_lifetime.Token));
    private async void Forget_Click(object sender, RoutedEventArgs e) => await WeatherAction(() => _weather.ForgetAsync(_lifetime.Token), supersede: true);
    private async void IdeasRefresh_Click(object sender, RoutedEventArgs e) => await RefreshAsync();
    private async void Occasion_Changed(object sender, SelectionChangedEventArgs e) { if (_ready) await RefreshAsync(); }
    private void Action_Click(object sender, RoutedEventArgs e) { if (sender is Button { Tag: string action }) ActionRequested?.Invoke(action); }
    private async void SearchCity_Click(object sender, RoutedEventArgs e)
    {
        if (_closed) return;
        var searchCycle = ++_citySearchCycle; var query = CityQuery.Text.Trim();
        CityResults.Children.Clear();
        if (query.Length < 2) { WeatherStatus.Text = "Escribe al menos dos letras."; return; }
        try
        {
            var results = await _weather.SearchCitiesAsync(query, _lifetime.Token);
            if (_closed || searchCycle != _citySearchCycle || query != CityQuery.Text.Trim()) return;
            foreach (var city in results)
            {
                var button = new Button { Content = string.Join(" · ", new[] { city.Name, city.Region, city.Country }.Where(s => !string.IsNullOrWhiteSpace(s))), Margin = new(0, 4, 0, 0) };
                button.Click += async (_, _) => { _citySearchCycle++; CityResults.Children.Clear(); await WeatherAction(() => _weather.ChooseCityAsync(city, _lifetime.Token), supersede: true); };
                CityResults.Children.Add(button);
            }
            if (results.Count == 0) WeatherStatus.Text = "No se encontraron ciudades. Prueba otro nombre.";
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        catch (Exception ex) when (ex is IOException or InvalidDataException or System.Net.Http.HttpRequestException or InvalidOperationException or
            OperationCanceledException or System.Text.Json.JsonException or KeyNotFoundException or FormatException or ArgumentException)
        { if (!_closed && searchCycle == _citySearchCycle && query == CityQuery.Text.Trim()) WeatherStatus.Text = "No se pudieron buscar ciudades. Puedes reintentar o usar tu ubicación."; }
    }
    public void Dispose()
    { if (_closed) return; _closed = true; _weatherActionCycle++; _weatherAction = false; _lifetime.Cancel(); _controller.Changed -= ControllerChanged; _weather.Changed -= WeatherChanged; _weather.Leave(); _controller.Dispose(); _lifetime.Dispose(); }
}
