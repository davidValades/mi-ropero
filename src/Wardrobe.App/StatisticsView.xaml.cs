using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Security.Cryptography;
using System.Text.Json;
using Wardrobe.Domain;
using Wardrobe.Persistence;
namespace Wardrobe.App;
public partial class StatisticsView : UserControl
{
    public event EventHandler? CloseRequested;
    public event Action<string>? EditRequested;
    private readonly WardrobeStore _sourceStore;
    private readonly string _catalogFingerprint;
    public StatisticsView(WardrobeStore store)
    {
        _sourceStore = store;
        InitializeComponent(); var items = store.GetAll().Where(i => i.Availability != Availability.Retired).ToArray();
        var history = store.GetWearHistory();
        _catalogFingerprint = Fingerprint(items, history);
        var usage = WardrobeUsageInsights.ComputeUsageSummary(items, history); var summary = usage.Visual;
        var prices = items.Where(i => i.Price is not null).ToArray();
        MetricItems.Text = summary.Total.ToString();
        MetricValue.Text = prices.Length == 0 ? "—" : $"{prices.Sum(i => i.Price):0} €";
        MetricWears.Text = history.Count.ToString();
        var knownCosts = usage.CostPerWearItems.Select(entry => entry.Stats.CostPerWear).OfType<decimal>().ToArray();
        MetricCostPerWear.Text = knownCosts.Length == 0 ? "—" : $"{knownCosts.Average():0.00} €";
        TotalLabel.Text = $"{summary.Total} prendas"; EmptyNotice.Visibility = summary.Total == 0 ? Visibility.Visible : Visibility.Collapsed;
        ValueLabel.Text = prices.Length == 0 ? "Sin precios registrados" : $"Valor registrado: {prices.Sum(i => i.Price):0.00} € · {prices.Length} de {items.Length} prendas con precio";
        var accent = (Brush)FindResource("AccentBrush");
        CategoryBars.ItemsSource = summary.Categories.OrderByDescending(p => p.Value).ThenBy(p => p.Key).Select(p => new StatisticBar(p.Key, p.Value, summary.Total, accent));
        BrandBars.ItemsSource = summary.Brands.OrderByDescending(p => p.Value).ThenBy(p => p.Key).Select(p => new StatisticBar(p.Key, p.Value, summary.Total, accent));
        var colors = summary.Colors.OrderByDescending(p => p.Value).ThenBy(p => p.Key).Select(p =>
        {
            var guide = ColorGuideOptions.All.FirstOrDefault(g => g.Family == p.Key);
            return new StatisticBar(guide?.Label ?? p.Key.ToString(), p.Value, summary.Total, guide?.Swatch ?? accent);
        }).ToList();
        if (summary.UnknownColors > 0) colors.Add(new("Color sin identificar", summary.UnknownColors, summary.Total, (Brush)FindResource("MutedBrush")));
        ColorBars.ItemsSource = colors;
        UnusedLabel.Text = $"{usage.UnusedItemIds.Count} prendas sin usos registrados";
        var byId = items.ToDictionary(i => i.Id);
        MostUsedRows.ItemsSource = usage.MostUsed.Take(3).Select(u => new { Title = ItemRow.TitleFor(byId[u.ItemId]), Detail = $"{u.Stats.Count} usos registrados · último: {u.Stats.LastWorn:dd/MM/yyyy}" }).ToArray();
        UnusedRows.ItemsSource = usage.UnusedItemIds.Take(3).Select(id => new { Title = ItemRow.TitleFor(byId[id]), Detail = "Sin usos registrados · coste por uso desconocido" }).ToArray();
        MoreUnused.Visibility = usage.UnusedItemIds.Count > 3 ? Visibility.Visible : Visibility.Collapsed;
        MoreUnused.Click += (_, _) => { UnusedRows.ItemsSource = usage.UnusedItemIds.Select(id => new { Title = ItemRow.TitleFor(byId[id]), Detail = "Sin usos registrados · coste por uso desconocido" }).ToArray(); MoreUnused.Visibility = Visibility.Collapsed; };
        MoreUsed.Visibility = usage.MostUsed.Count > 3 ? Visibility.Visible : Visibility.Collapsed;
        MoreUsed.Click += (_, _) => { MostUsedRows.ItemsSource = usage.MostUsed.Select(u => new { Title = ItemRow.TitleFor(byId[u.ItemId]), Detail = $"{u.Stats.Count} usos registrados · último: {u.Stats.LastWorn:dd/MM/yyyy}" }).ToArray(); MoreUsed.Visibility = Visibility.Collapsed; };
        var queue = WardrobeUsageInsights.GetDataQualityQueue(items);
        QualitySummary.Text = $"{queue.Count} prendas con datos por completar";
        QualityAction.Visibility = queue.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        if (queue.FirstOrDefault() is { } next)
        {
            QualityFields.Text = ItemRow.TitleFor(byId[next.GarmentId]) + " · " + string.Join(" · ", next.MissingFields.Select(DesktopInsightLabels.Field));
            QualityAction.Click += (_, _) => EditRequested?.Invoke(next.GarmentId);
        }
        var costRows = usage.CostPerWearItems
            .Concat(usage.MostUsed.Where(u => u.Stats.CostPerWear is null))
            .Concat(usage.UnusedItemIds.Select(id => new ItemUsageEntry(id, new WearStats(0, null, null))))
            .Select(u =>
        {
            var item = byId[u.ItemId]; var stats = u.Stats;
            var countLabel = stats.Count switch { 0 => "Sin usos registrados", 1 => "1 uso registrado", _ => $"{stats.Count} usos registrados" };
            return new { Title = ItemRow.TitleFor(item),
                Detail = countLabel + " · " + (stats.CostPerWear is decimal cost ? $"{cost:0.00} € por uso" : "Coste por uso desconocido: falta precio o usos") };
        }).ToArray();
        WearRows.ItemsSource = costRows.Take(3).ToArray();
        MoreCost.Visibility = costRows.Length > 3 ? Visibility.Visible : Visibility.Collapsed;
        MoreCost.Click += (_, _) => { WearRows.ItemsSource = costRows; MoreCost.Visibility = Visibility.Collapsed; };
    }
    public bool MatchesCatalog(WardrobeStore store) => ReferenceEquals(store, _sourceStore) &&
        _catalogFingerprint == Fingerprint(store.GetAll().Where(i => i.Availability != Availability.Retired), store.GetWearHistory());

    private static string Fingerprint(IEnumerable<ClothingItem> items, IEnumerable<WearEntry> history) =>
        Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            Items = items.OrderBy(item => item.Id, StringComparer.Ordinal),
            History = history.OrderBy(entry => entry.Date).ThenBy(entry => entry.ItemId, StringComparer.Ordinal)
        })));

    private void Close_Click(object sender, RoutedEventArgs e) => CloseRequested?.Invoke(this, EventArgs.Empty);
}
public sealed record StatisticBar(string Label, int Count, int Total, Brush Swatch);
