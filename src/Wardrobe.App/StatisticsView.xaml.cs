using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Wardrobe.Domain;
using Wardrobe.Persistence;
namespace Wardrobe.App;
public partial class StatisticsView : UserControl
{
    public event EventHandler? CloseRequested;
    public StatisticsView(WardrobeStore store)
    {
        InitializeComponent(); var items = store.GetAll(); var summary = WardrobeVisualStatistics.Compute(items);
        TotalLabel.Text = $"{summary.Total} prendas"; EmptyNotice.Visibility = summary.Total == 0 ? Visibility.Visible : Visibility.Collapsed;
        var prices = items.Where(i => i.Price is not null).ToArray();
        ValueLabel.Text = prices.Length == 0 ? "Sin precios registrados" : $"Valor registrado: {prices.Sum(i => i.Price):0.00} € · {prices.Length} de {items.Count} prendas con precio";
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
        var history = store.GetWearHistory();
        WearRows.ItemsSource = items.Select(i =>
        {
            var stats = WearStatistics.Calculate(i.Price, history.Where(h => h.ItemId == i.Id));
            return new { Title = string.Join(" · ", new[] { i.Category, i.Brand, i.Model }.Where(s => !string.IsNullOrWhiteSpace(s))),
                Detail = $"{stats.Count} usos · " + (stats.CostPerWear is decimal cost ? $"{cost:0.00} € por uso" : "Coste por uso pendiente de precio o usos") };
        }).ToArray();
    }
    private void Close_Click(object sender, RoutedEventArgs e) => CloseRequested?.Invoke(this, EventArgs.Empty);
}
public sealed record StatisticBar(string Label, int Count, int Total, Brush Swatch);
