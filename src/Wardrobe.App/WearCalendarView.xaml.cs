using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using Wardrobe.Domain;
using Wardrobe.Persistence;

namespace Wardrobe.App;

public partial class WearCalendarView : UserControl
{
    private readonly WardrobeStore _store;
    private readonly string _photos;
    private readonly TimeProvider _clock;
    private IReadOnlyList<WearLookStatus> _looks = [];
    private IReadOnlyList<WearEntry> _history = [];
    private static readonly CultureInfo Spanish = CultureInfo.GetCultureInfo("es-ES");
    public DateOnly Month { get; private set; }
    public DateOnly SelectedDay { get; private set; }
    public event EventHandler? CloseRequested;
    public event Action<string>? GarmentRequested;

    public WearCalendarView(WardrobeStore store, string photos, TimeProvider clock)
    {
        _store = store; _photos = photos; _clock = clock;
        InitializeComponent();
        SelectedDay = DateOnly.FromDateTime(clock.GetLocalNow().DateTime);
        SetMonth(SelectedDay.Year, SelectedDay.Month);
    }
    public void SetMonth(int year, int month)
    {
        Month = new(year, month, 1);
        if (SelectedDay.Year != year || SelectedDay.Month != month) SelectedDay = Month;
        Refresh();
    }
    public void SelectDay(DateOnly day)
    {
        SelectedDay = day;
        if (day.Year != Month.Year || day.Month != Month.Month) SetMonth(day.Year, day.Month);
        else { RenderMonth(); RenderDay(); }
    }
    public void Refresh()
    {
        var end = Month.AddDays(DateTime.DaysInMonth(Month.Year, Month.Month) - 1);
        _looks = _store.GetWearLookStatuses(Month, end);
        _history = _store.GetWearHistory().Where(h => h.Date >= Month && h.Date <= end).ToArray();
        RenderMonth(); RenderDay();
    }
    private void RenderMonth()
    {
        MonthLabel.Text = Month.ToString("MMMM yyyy", Spanish); MonthDays.Children.Clear();
        for (var i = 0; i < ((int)Month.DayOfWeek + 6) % 7; i++) MonthDays.Children.Add(new Border());
        var today = DateOnly.FromDateTime(_clock.GetLocalNow().DateTime);
        for (var i = 0; i < DateTime.DaysInMonth(Month.Year, Month.Month); i++)
        {
            var day = Month.AddDays(i);
            var count = _looks.Count(l => !l.Hidden && l.Look.Date == day);
            var hasLegacy = Legacy(day).Any();
            var button = new Button { Tag = day, MinHeight = 44, Margin = new(2), Padding = new(2),
                Content = new TextBlock { Text = $"{day.Day}" + (count > 0 || hasLegacy ? " ·" : "") + (day == today ? " hoy" : ""), TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center },
                ToolTip = $"{day:dd/MM/yyyy} · {count} conjuntos" + (hasLegacy ? " · usos sin outfit guardado" : "") };
            System.Windows.Automation.AutomationProperties.SetName(button, button.ToolTip.ToString());
            if (day == SelectedDay) { button.Background = (Brush)FindResource("AccentBrush"); button.Foreground = Brushes.White; }
            button.Click += (_, _) => SelectDay(day); MonthDays.Children.Add(button);
        }
        PreviousMonthButton.IsEnabled = Month > new DateOnly(1, 1, 1);
        NextMonthButton.IsEnabled = Month < new DateOnly(9999, 12, 1);
    }
    private IEnumerable<WearEntry> Legacy(DateOnly day)
    {
        var captured = _looks.Where(l => l.Look.Date == day).SelectMany(l => l.Look.ItemIds).ToHashSet(StringComparer.Ordinal);
        return _history.Where(h => h.Date == day && !captured.Contains(h.ItemId));
    }
    private void RenderDay()
    {
        SelectedDayLabel.Text = SelectedDay.ToString("dddd, d MMMM yyyy", Spanish); DayLooks.Children.Clear();
        foreach (var entry in _looks.Where(l => !l.Hidden && l.Look.Date == SelectedDay))
        {
            var body = new StackPanel();
            body.Children.Add(Label(entry.Look.SourceOutfitName ?? "Uso de una prenda", 18));
            body.Children.Add(Label(entry.Phase switch { WearLookPhase.Pending => "Pendiente de sincronizar", WearLookPhase.AwaitingRevision => "Esperando confirmación", WearLookPhase.NeedsReview => "Necesita revisión", _ => "Confirmado" }));
            if (entry.Phase == WearLookPhase.NeedsReview && entry.RejectionDetail is { } detail) body.Children.Add(Label(detail));
            var strip = new WrapPanel();
            foreach (var id in entry.Look.ItemIds) strip.Children.Add(GarmentTile(id));
            body.Children.Add(strip);
            DayLooks.Children.Add(new Border { Child = body, Background = (Brush)FindResource("PanelBrush"), CornerRadius = new(14), Padding = new(14), Margin = new(0, 0, 0, 12) });
        }
        var legacy = Legacy(SelectedDay).ToArray();
        if (legacy.Length > 0)
        {
            DayLooks.Children.Add(Label("Sin outfit guardado", 18));
            var strip = new WrapPanel(); foreach (var entry in legacy) strip.Children.Add(GarmentTile(entry.ItemId)); DayLooks.Children.Add(strip);
        }
        if (DayLooks.Children.Count == 0) DayLooks.Children.Add(Label("Sin usos registrados este día."));
    }
    private Button GarmentTile(string id)
    {
        var item = _store.GetById(id);
        var body = new StackPanel { Width = 130 };
        var button = new Button { Tag = id, Content = body, Margin = new(0, 8, 8, 0), Padding = new(6), IsEnabled = item is not null };
        body.Children.Add(Label(item is null ? "Prenda eliminada" : ItemRow.TitleFor(item)));
        body.Children.Add(Label(id));
        if (item is not null)
        {
            var row = new ItemRow(item, _photos, preparePhotoPresentation: false);
            var image = new Image { Height = 110, Stretch = Stretch.Uniform, Tag = row };
            image.SetBinding(Image.SourceProperty, new Binding(nameof(ItemRow.PreviewPath)) { Source = row, Converter = new PhotoPathConverter() });
            body.Children.Insert(0, image);
            var placeholder = Label("Sin foto disponible"); body.Children.Insert(1, placeholder);
            row.PropertyChanged += (_, args) => { if (args.PropertyName == nameof(ItemRow.PreviewPath)) placeholder.Visibility = row.PreviewPath is null ? Visibility.Visible : Visibility.Collapsed; };
            DeferredPhotos.Attach(button, row);
            button.Click += (_, _) => GarmentRequested?.Invoke(id);
        }
        return button;
    }
    private static TextBlock Label(string text, double size = 13) => new() { Text = text, FontSize = size, TextWrapping = TextWrapping.Wrap, Margin = new(0, 3, 0, 3) };
    private void Previous_Click(object sender, RoutedEventArgs e) { var month = Month.AddMonths(-1); SetMonth(month.Year, month.Month); }
    private void Next_Click(object sender, RoutedEventArgs e) { var month = Month.AddMonths(1); SetMonth(month.Year, month.Month); }
    private void Today_Click(object sender, RoutedEventArgs e) => SelectDay(DateOnly.FromDateTime(_clock.GetLocalNow().DateTime));
    private void Close_Click(object sender, RoutedEventArgs e) => CloseRequested?.Invoke(this, EventArgs.Empty);
}
