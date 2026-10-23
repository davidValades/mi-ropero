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
    private bool _closed, _ready, _weatherAction, _active = true;
    private Task? _entryTask;
    private long _entryVisit;
    private IReadOnlyList<TodayOutfitProposal>? _renderedProposals;
    private IReadOnlyList<ClothingItem>? _renderedGarments;
    private long _weatherActionCycle;
    private long _citySearchCycle;
    private Task? _catalogRefresh;
    private bool _catalogRefreshing;
    private long _catalogInvalidation;
    public event Action<string>? ActionRequested;
    public event Action<TodayOutfitProposal>? ProposalRequested;
    public event Action<GapIdea, GapExample>? GapRequested;
    public event Action<string>? EditRequested;
    public event Action? UsageChanged;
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
    public Task EnterAsync()
    {
        if (_closed) return Task.CompletedTask;
        if (_active && _entryTask is not null) return _entryTask;
        _active = true;
        // Keep the measured layout/scroll, but do not expose an old profile's cards before validation.
        IdeaCards.Visibility = Visibility.Hidden;
        GapCards.Visibility = Visibility.Hidden;
        return _entryTask = EnterCoreAsync(++_entryVisit);
    }
    private bool OwnsVisit(long visit) => !_closed && _active && visit == _entryVisit;
    private async Task EnterCoreAsync(long visit)
    {
        using var batch = PhotoBatch.Prepare(TodayLoadingSurface);
        // Ensure _entryTask is assigned even when the entire visit can finish synchronously.
        await Task.Yield();
        try
        {
            if (!OwnsVisit(visit)) return;
            await WeatherAction(async () =>
            {
                // Restore cached consent/weather and validate local data before optional GPS/HTTP.
                await _weather.RefreshPresentationAsync(_lifetime.Token);
                if (!OwnsVisit(visit)) return;
                await _controller.ResumeAsync(TodayOccasion.SelectedValue is OutfitOccasion occasion ? occasion : OutfitOccasion.Daily, _lifetime.Token);
                if (!OwnsVisit(visit)) return;
                IdeaCards.Visibility = GapCards.Visibility = Visibility.Visible;
                // Local structure/photos share one reveal; optional weather HTTP
                // must never keep a usable offline wardrobe behind a skeleton.
                batch.Dispose();
                await _weather.EnterAsync(_lifetime.Token);
            }, resume: true);
        }
        finally
        {
            if (OwnsVisit(visit)) { IdeaCards.Visibility = GapCards.Visibility = Visibility.Visible; _entryTask = null; }
        }
    }
    public void Suspend()
    {
        if (_closed || !_active) return;
        _active = false; _entryVisit++; _entryTask = null; _weatherActionCycle++; _citySearchCycle++; _weatherAction = false;
        CityResults.Children.Clear(); _weather.Leave(); _controller.Suspend();
    }
    public Task CatalogChangedAsync()
    {
        if (_closed) return Task.CompletedTask;
        _catalogInvalidation++;
        if (!_active) return Task.CompletedTask;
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
                if (!_closed && _active) await RefreshAsync();
            } while (!_closed && _active && observed != _catalogInvalidation);
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        finally { _catalogRefreshing = false; _catalogRefresh = null; }
    }
    public void ApplyPreferences(DesktopPreferences preferences) => TodayOccasion.SelectedValue = preferences.Occasion;
    public async Task RefreshAsync()
    {
        if (_closed || !_active) return;
        using var batch = PhotoBatch.Prepare(TodayLoadingSurface);
        TodayDate.Text = _clock.GetLocalNow().ToString("dddd, d MMMM");
        await _controller.RefreshAsync(TodayOccasion.SelectedValue is OutfitOccasion occasion ? occasion : OutfitOccasion.Daily, _lifetime.Token);
    }
    private void ControllerChanged()
    { if (_closed || !_active) return; if (!Dispatcher.CheckAccess()) { Dispatcher.BeginInvoke(ControllerChanged); return; } RenderIdeas(); }
    private async void WeatherChanged()
    {
        if (_closed || !_active) return;
        if (!Dispatcher.CheckAccess()) { _ = Dispatcher.BeginInvoke(WeatherChanged); return; }
        RenderWeather(); if (!_weather.Display.IsBusy && !_weatherAction && !_catalogRefreshing) await RefreshAsync();
    }
    private void RenderWeather()
    {
        TodayDate.Text = _clock.GetLocalNow().ToString("dddd, d MMMM");
        var display = _weather.Display; var forecast = display.Forecast;
        WeatherTitle.Text = display.Selection.Area?.Label ?? "Tiempo de hoy";
        WeatherSummary.Text = forecast is null
            ? display.Selection.Area is null ? "Elige tu zona" : display.IsBusy ? "Consultando el tiempo" : "Tiempo no disponible"
            :
            $"{forecast.MinC?.ToString("0") ?? "—"}° / {forecast.MaxC?.ToString("0") ?? "—"}° · hoy";
        WeatherStatus.Text = display.Error ?? (display.Status == "Elige tu zona" ? "" : display.Status);
        LocationButton.IsEnabled = !display.IsBusy; SearchCityButton.IsEnabled = !display.IsBusy;
    }
    private void RenderIdeas()
    {
        if (ReferenceEquals(_renderedProposals, _controller.Proposals) && ReferenceEquals(_renderedGarments, _controller.Garments))
        { TodayStatus.Text = _controller.Status ?? ""; return; }
        _renderedProposals = _controller.Proposals;
        _renderedGarments = _controller.Garments;
        _rows.Clear(); IdeaCards.Children.Clear(); GapCards.Children.Clear(); LaundryCards.Children.Clear(); TodayStatus.Text = _controller.Status ?? "";
        RenderLaundryBasket();
        RenderQuality();
        foreach (var proposal in _controller.Proposals)
        {
            var body = Card(IdeaCards);
            body.Children.Add(PhotoStrip(proposal.ItemIds));
            body.Children.Add(new TextBlock { Text = proposal.Reason, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new(0, 12, 0, 4) });
            body.Children.Add(new TextBlock { Text = proposal.LastWorn is { } last ? $"Último uso: {last:dd/MM/yyyy}" : "Una nueva combinación", Foreground = (System.Windows.Media.Brush)FindResource("MutedBrush"), FontSize = 12 });
            var actions = new WrapPanel { Margin = new(0, 12, 0, 0) };
            var wear = new Button { Content = "Me lo pongo hoy", Tag = proposal.Key, Style = (Style)FindResource("PrimaryButton"), Margin = new(0, 0, 6, 6) };
            var open = new Button { Content = "Ajustar outfit", Margin = new(0, 0, 0, 6) };
            open.Click += (_, _) => { var current = _controller.TryOpenProposal(proposal.Key); if (current is not null) ProposalRequested?.Invoke(current); };
            actions.Children.Add(wear); actions.Children.Add(open); body.Children.Add(actions);
            var confirmation = new StackPanel { Visibility = Visibility.Collapsed, Margin = new(0, 10, 0, 0) };
            confirmation.Children.Add(Text("Se registrará el uso sin guardar el outfit. Solo las prendas de lavado frecuente irán a la cesta durante 4 días."));
            var confirmActions = new WrapPanel { Margin = new(0, 8, 0, 0) };
            var confirm = new Button { Content = "Confirmar uso", Style = (Style)FindResource("PrimaryButton"), Margin = new(0, 0, 6, 6) };
            var cancel = new Button { Content = "Cancelar uso", Margin = new(0, 0, 0, 6) };
            var message = Text(""); message.TextWrapping = TextWrapping.Wrap;
            confirmActions.Children.Add(confirm); confirmActions.Children.Add(cancel);
            confirmation.Children.Add(confirmActions); confirmation.Children.Add(message); body.Children.Add(confirmation);
            wear.Click += (_, _) => { actions.Visibility = Visibility.Collapsed; confirmation.Visibility = Visibility.Visible; confirm.Focus(); };
            cancel.Click += (_, _) => { confirmation.Visibility = Visibility.Collapsed; actions.Visibility = Visibility.Visible; message.Text = ""; wear.Focus(); };
            confirm.Click += async (_, _) =>
            {
                if (_closed || !_active || !confirm.IsEnabled) return;
                confirm.IsEnabled = false;
                try
                {
                    var current = _controller.TryOpenProposal(proposal.Key);
                    if (current is null) { message.Text = "La propuesta ha cambiado. Cancela y actualiza las ideas antes de registrar el uso."; return; }
                    var count = _store.RecordLookWear(current.ItemIds, DateOnly.FromDateTime(_clock.GetLocalNow().DateTime));
                    if (count > 0) UsageChanged?.Invoke();
                    await CatalogChangedAsync();
                    if (!_closed && _active) TodayStatus.Text = count > 0 ? "Uso registrado sin guardar el outfit." : "Este uso ya estaba registrado.";
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException or Microsoft.Data.Sqlite.SqliteException)
                { if (!_closed) message.Text = "No se pudo registrar el uso. Revisa la disponibilidad de las prendas y vuelve a intentarlo."; }
                finally { if (!_closed) confirm.IsEnabled = true; }
            };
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
        var items = _controller.Garments; var queue = WardrobeUsageInsights.GetDataQualityQueue(items);
        QualitySummary.Text = $"{queue.Count} prendas con datos por completar";
        var next = queue.FirstOrDefault(); _qualityItemId = next?.GarmentId;
        QualityAction.Visibility = next is null ? Visibility.Collapsed : Visibility.Visible;
        QualityFields.Text = next is null ? "Datos completos." : ItemRow.TitleFor(items.Single(i => i.Id == next.GarmentId)) + " · " + string.Join(" · ", next.MissingFields.Select(DesktopInsightLabels.Field));
    }
    private void Quality_Click(object sender, RoutedEventArgs e) { if (_qualityItemId is { } id) EditRequested?.Invoke(id); }
    private void RenderLaundryBasket()
    {
        var now = _clock.GetUtcNow();
        var laundry = _controller.Garments.Where(item => item.Availability == Availability.Laundry &&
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
    private System.Windows.Controls.Primitives.UniformGrid PhotoStrip(IEnumerable<string> ids)
    {
        var selectedIds = ids.ToArray();
        var panel = new System.Windows.Controls.Primitives.UniformGrid { Columns = selectedIds.Length > 4 ? 3 : 2 };
        foreach (var id in selectedIds)
        {
            var item = _controller.Garments.FirstOrDefault(i => i.Id == id); if (item is null) continue;
            var row = new ItemRow(item, _photos, preparePhotoPresentation: false); _rows.Add(row);
            var tile = new Border { Margin = new(3), CornerRadius = new(10), Background = (System.Windows.Media.Brush)FindResource("CanvasBrush"), ToolTip = row.Title };
            var image = new AsyncPhoto { Height = 96, Margin = new(5), Tag = row };
            image.SetBinding(AsyncPhoto.PhotoPathProperty, new Binding(nameof(ItemRow.PreviewPath)) { Source = row });
            tile.Child = image; panel.Children.Add(tile);
            DeferredPhotos.Attach(tile, row);
        }
        return panel;
    }
    public void RefreshPhotoPresentation(string id)
    { foreach (var row in _rows.Where(r => r.Item.Id == id)) row.RefreshPhotoPresentation(); }
    private async Task WeatherAction(Func<Task> action, bool supersede = false, bool resume = false)
    {
        if (_closed || !_active || _weatherAction && !supersede) return;
        var cycle = ++_weatherActionCycle;
        _weatherAction = true;
        try
        {
            await action();
            if (!_closed && _active && cycle == _weatherActionCycle)
            {
                if (resume)
                {
                    using var batch = PhotoBatch.Prepare(TodayLoadingSurface);
                    await _controller.ResumeAsync(TodayOccasion.SelectedValue is OutfitOccasion occasion ? occasion : OutfitOccasion.Daily, _lifetime.Token);
                }
                else await RefreshAsync();
            }
        }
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
    private async void Occasion_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (TodayDailyChoice is not null && TodaySmartChoice is not null && TodaySportChoice is not null)
        {
            var occasion = TodayOccasion.SelectedValue is OutfitOccasion selected ? selected : OutfitOccasion.Daily;
            TodayDailyChoice.IsChecked = occasion == OutfitOccasion.Daily;
            TodaySmartChoice.IsChecked = occasion == OutfitOccasion.Smart;
            TodaySportChoice.IsChecked = occasion == OutfitOccasion.Sport;
        }
        if (_ready) await RefreshAsync();
    }
    private void OccasionChoice_Checked(object sender, RoutedEventArgs e)
    {
        if (TodayOccasion is not null && sender is RadioButton { Tag: OutfitOccasion occasion } &&
            !Equals(TodayOccasion.SelectedValue, occasion)) TodayOccasion.SelectedValue = occasion;
    }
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
