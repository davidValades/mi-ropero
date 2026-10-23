using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Wardrobe.Domain;

namespace Wardrobe.App;

public partial class GarmentPicker : UserControl
{
    private static readonly PaletteIntent[] StrategyIntents = [PaletteIntent.Balanced, PaletteIntent.Related, PaletteIntent.Accent];
    private readonly IReadOnlyList<OutfitCandidate> _candidates;
    private readonly IReadOnlyList<OutfitCandidate> _manualCandidates;
    private bool _manual;
    private readonly string? _selectedId;
    private readonly Func<ClothingItem, FrameworkElement> _photo;
    private string? _subtype;
    private readonly IReadOnlySet<string> _favoriteIds;
    private readonly bool _usesHarmonyOrdering;
    private readonly Dictionary<PaletteIntent, Expander> _strategyGroups = [];
    private readonly Dictionary<PaletteIntent, RadioButton> _strategyFilterButtons = [];
    private RadioButton? _allStrategyFilter;
    private PaletteIntent? _strategyView = PaletteIntent.Balanced;
    private bool _showAllStrategies;
    private bool _updatingStrategyGroups;
    private IReadOnlyList<OutfitCandidate> _filteredCandidates = [];
    private readonly HashSet<PaletteIntent> _expandedStrategyIntents = [PaletteIntent.Balanced];
    public event EventHandler? CancelRequested;
    public event EventHandler<string>? ChooseRequested;

    public GarmentPicker(IReadOnlyList<ClothingItem> candidates, string? selectedId, string groupLabel,
        Func<ClothingItem, FrameworkElement> photo, IReadOnlySet<string>? favoriteIds = null)
        : this(candidates.Select(item => new OutfitCandidate(item, 0, OutfitHarmony.Unrated,
            "Elige otra prenda para ordenar por armonía cromática.")).ToArray(), selectedId, groupLabel, photo, favoriteIds)
    {
    }

    public GarmentPicker(IReadOnlyList<OutfitCandidate> candidates, string? selectedId, string groupLabel,
        Func<ClothingItem, FrameworkElement> photo, IReadOnlySet<string>? favoriteIds = null, string? harmonyContext = null,
        IReadOnlyList<ClothingItem>? manualCandidates = null)
    {
        _candidates = candidates;
        _manualCandidates = manualCandidates?.Select(item => new OutfitCandidate(item, 0, OutfitHarmony.Unrated, "Selección manual.")).ToArray() ?? candidates;
        _selectedId = selectedId;
        _photo = photo;
        _favoriteIds = favoriteIds ?? new HashSet<string>();
        _usesHarmonyOrdering = manualCandidates is not null || !string.IsNullOrWhiteSpace(harmonyContext);
        InitializeComponent();
        TitleText.Text = "Elegir prenda · " + groupLabel;
        HarmonyGuide.Visibility = _usesHarmonyOrdering ? Visibility.Visible : Visibility.Collapsed;
        PickerStrategyPanel.Visibility = _usesHarmonyOrdering ? Visibility.Visible : Visibility.Collapsed;
        HarmonyGuideText.Text = _usesHarmonyOrdering
            ? $"Combina con {harmonyContext}. Empieza por Fácil y equilibrada para neutros; Tonal y análoga reúne opciones Monocromática y Análoga; usa Contraste medido para un acento. Abre Todas si quieres compararlas."
            : "";
        ColorFilter.Items.Add(new ComboBoxItem { Content = "Todos los colores" });
        foreach (var color in _manualCandidates.Select(candidate => GarmentColor.For(candidate.Item)).Distinct().OrderBy(c => c))
            ColorFilter.Items.Add(new ComboBoxItem { Content = ColorGuideOptions.All.FirstOrDefault(c => c.Family == color)?.Label ?? "Sin color conocido", Tag = color });
        ColorFilter.SelectedIndex = 0;
        AddSubtype("Todos", null);
        foreach (var category in _manualCandidates.Select(candidate => candidate.Item.Category).Distinct().OrderBy(c => c)) AddSubtype(category, category);
        ((RadioButton)SubtypeChips.Children[0]).IsChecked = true;
        if (_usesHarmonyOrdering) RenderStrategyFilters();
        SearchBox.TextChanged += (_, _) => RenderTiles();
        ColorFilter.SelectionChanged += (_, _) => RenderTiles();
        FavoriteOnlyFilter.Checked += (_, _) => RenderTiles();
        FavoriteOnlyFilter.Unchecked += (_, _) => RenderTiles();
        CancelButton.Click += (_, _) => CancelRequested?.Invoke(this, EventArgs.Empty);
        Loaded += (_, _) => FocusSearch();
        RecommendationsButton.Checked += (_, _) => SetManualMode(false);
        ManualCatalogButton.Checked += (_, _) => SetManualMode(true);
        RecommendationsButton.IsChecked = true;
        RenderTiles();
    }

    public void FocusSearch() => SearchBox.Focus();
    public void ShowError(string message) => ResultsText.Text = message;

    private void Picker_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        // Expanded filters/help must not push the candidate list or Cancel out of view.
        PickerFiltersScroll.MaxHeight = Math.Max(80, Math.Min(ActualHeight * .6, ActualHeight - 240));
    }

    private void SetManualMode(bool manual)
    {
        _manual = manual;
        PickerStrategyFilters.Visibility = manual ? Visibility.Collapsed : Visibility.Visible;
        RenderTiles();
    }

    private void AddSubtype(string label, string? category)
    {
        var chip = new RadioButton { Content = label, GroupName = "PickerSubtype" };
        chip.Checked += (_, _) => { _subtype = category; RenderTiles(); };
        SubtypeChips.Children.Add(chip);
    }

    private void RenderTiles()
    {
        GarmentTiles.Children.Clear();
        PickerStrategyGroups.Children.Clear();
        _strategyGroups.Clear();
        var color = (ColorFilter.SelectedItem as ComboBoxItem)?.Tag as ColorFamily?;
        var query = SearchBox.Text.Trim();
        var matches = (_manual ? _manualCandidates : _candidates).Where(candidate =>
        {
            var item = candidate.Item;
            return (_subtype is null || item.Category == _subtype) &&
                (FavoriteOnlyFilter.IsChecked != true || _favoriteIds.Contains(item.Id)) &&
                (color is null || GarmentColor.For(item) == color) &&
                $"{item.Brand} {item.Model} {item.Colors}".Contains(query, StringComparison.OrdinalIgnoreCase);
        }).ToArray();
        _filteredCandidates = matches;
        var ordering = _usesHarmonyOrdering && !_manual ? " · por estilo y compatibilidad cromática" : "";
        ResultsText.Text = matches.Length == 0 ? $"0 prendas{ordering} · No hay coincidencias. Prueba otros filtros." :
            $"{matches.Length} {(matches.Length == 1 ? "prenda" : "prendas")}{ordering}";
        if (_usesHarmonyOrdering && !_manual)
        {
            if (_candidates.Count == 0) ResultsText.Text = "Faltan prendas revisadas para esta combinación. Puedes usar Ver todas las prendas.";
            RenderStrategyGroups(matches);
            return;
        }
        foreach (var candidate in matches) GarmentTiles.Children.Add(CreateTile(candidate));
    }

    private void RenderStrategyFilters()
    {
        _allStrategyFilter = StrategyFilter("Todas", "all", "Abrir las tres estrategias para compararlas");
        foreach (var intent in StrategyIntents)
            _strategyFilterButtons.Add(intent, StrategyFilter(intent switch { PaletteIntent.Balanced => "Fácil", PaletteIntent.Related => "Tonal", _ => "Contraste" }, intent, "Mostrar " + StrategyTitle(intent)));
    }

    private RadioButton StrategyFilter(string label, object tag, string toolTip)
    {
        var chip = new RadioButton
        {
            Content = label,
            Tag = tag,
            ToolTip = toolTip,
            GroupName = "picker-strategy-view",
            Style = (Style)FindResource("PickerStrategyChip")
        };
        chip.Checked += StrategyFilter_Checked;
        PickerStrategyFilters.Children.Add(chip);
        return chip;
    }

    private void RenderStrategyGroups(IReadOnlyList<OutfitCandidate> matches)
    {
        foreach (var intent in StrategyIntents)
        {
            var groupCandidates = matches.Where(candidate => StrategyFor(candidate.Harmony) == intent).ToArray();
            var content = new StackPanel();
            content.Children.Add(new TextBlock { Text = StrategyGuide(intent), Foreground = (Brush)FindResource("MutedBrush"), Margin = new Thickness(0, 0, 0, 10) });
            if (groupCandidates.Length == 0)
                content.Children.Add(new TextBlock { Text = "No hay prendas de este tipo con los filtros actuales.", Foreground = (Brush)FindResource("MutedBrush") });
            else
            {
                var tiles = new WrapPanel();
                foreach (var candidate in groupCandidates) tiles.Children.Add(CreateTile(candidate));
                content.Children.Add(tiles);
            }
            var section = new Expander
            {
                Header = StrategyHeader(intent, groupCandidates.Length),
                Content = content,
                Tag = intent,
                Style = (Style)FindResource("PickerStrategySection")
            };
            section.Expanded += StrategyGroup_ExpandedOrCollapsed;
            section.Collapsed += StrategyGroup_ExpandedOrCollapsed;
            _strategyGroups.Add(intent, section);
            PickerStrategyGroups.Children.Add(section);
        }
        ApplyStrategyView();
    }

    private Border CreateTile(OutfitCandidate candidate)
    {
        var item = candidate.Item;
        var body = new StackPanel();
        if (_favoriteIds.Contains(item.Id)) body.Children.Add(new TextBlock { Text = "★ Favorita", Foreground = (Brush)FindResource("AccentBrush") });
        body.Children.Add(_photo(item));
        body.Children.Add(new TextBlock { Text = ItemRow.TitleFor(item), FontWeight = FontWeights.SemiBold, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new(0, 6, 0, 2) });
        if (!string.IsNullOrWhiteSpace(item.Colors)) body.Children.Add(new TextBlock { Text = item.Colors, FontSize = 11, Foreground = (Brush)FindResource("MutedBrush"), TextWrapping = TextWrapping.Wrap, Margin = new(0, 0, 0, 6) });
        if (!string.IsNullOrWhiteSpace(item.Model)) body.Children.Add(new TextBlock { Text = item.Model, TextWrapping = TextWrapping.Wrap });
        if (item.Id == _selectedId)
            body.Children.Add(new TextBlock { Text = "Elegida en este conjunto", FontWeight = FontWeights.SemiBold });
        var choose = new Button { Content = "Elegir", Tag = item.Id, ToolTip = "Elegir " + item.Brand + " " + item.Category + " " + item.Model };
        System.Windows.Automation.AutomationProperties.SetName(choose, "Elegir " + item.Id + " " + item.Brand + " " + item.Category + " " + item.Model);
        choose.Click += (_, _) => ChooseRequested?.Invoke(this, item.Id);
        body.Children.Add(choose);
        return new Border { Child = body, Width = 148, Padding = new Thickness(10),
            Margin = new Thickness(0, 0, 8, 10), CornerRadius = new CornerRadius(12), Background = Brushes.White,
            BorderThickness = new Thickness(item.Id == _selectedId ? 2 : 1),
            BorderBrush = (Brush)FindResource(item.Id == _selectedId ? "AccentBrush" : "LineBrush") };
    }

    private void StrategyFilter_Checked(object sender, RoutedEventArgs e)
    {
        if (_updatingStrategyGroups || sender is not RadioButton chip || chip.IsChecked != true) return;
        _strategyView = chip.Tag is PaletteIntent intent ? intent : null;
        _showAllStrategies = chip.Tag is not PaletteIntent;
        _expandedStrategyIntents.Clear();
        if (_showAllStrategies) _expandedStrategyIntents.UnionWith(StrategyIntents);
        else if (_strategyView is not null) _expandedStrategyIntents.Add(_strategyView.Value);
        ApplyStrategyView();
    }

    private void ApplyStrategyView()
    {
        _updatingStrategyGroups = true;
        try
        {
            foreach (var group in _strategyGroups)
            {
                var focused = !_showAllStrategies && _strategyView is not null;
                group.Value.Visibility = !focused || group.Key == _strategyView ? Visibility.Visible : Visibility.Collapsed;
                group.Value.Style = (Style)FindResource(focused ? "PickerSingleStrategySection" : "PickerStrategySection");
                group.Value.IsExpanded = _expandedStrategyIntents.Contains(group.Key);
            }
            if (_usesHarmonyOrdering && !_manual && _candidates.Count > 0)
            {
                var count = !_showAllStrategies && _strategyView is { } intent
                    ? _filteredCandidates.Count(candidate => StrategyFor(candidate.Harmony) == intent) : _filteredCandidates.Count;
                ResultsText.Text = $"{count} {(count == 1 ? "prenda" : "prendas")} · por estilo y compatibilidad cromática" +
                    (count == 0 ? " · Prueba otra estrategia o cambia los filtros." : "");
            }
        }
        finally
        {
            _updatingStrategyGroups = false;
        }
        UpdateStrategyFilters();
    }

    private void UpdateStrategyFilters()
    {
        _updatingStrategyGroups = true;
        try
        {
            if (_allStrategyFilter is not null) _allStrategyFilter.IsChecked = _showAllStrategies;
            foreach (var filter in _strategyFilterButtons)
                filter.Value.IsChecked = !_showAllStrategies && _strategyView == filter.Key;
        }
        finally
        {
            _updatingStrategyGroups = false;
        }
    }

    private void StrategyGroup_ExpandedOrCollapsed(object sender, RoutedEventArgs e)
    {
        if (_updatingStrategyGroups) return;
        var expanded = _strategyGroups.Where(group => group.Value.IsExpanded).Select(group => group.Key).ToArray();
        _expandedStrategyIntents.Clear();
        _expandedStrategyIntents.UnionWith(expanded);
        _showAllStrategies = expanded.Length == _strategyGroups.Count && expanded.Length > 0;
        _strategyView = expanded.Length == 1 ? expanded[0] : null;
        if (_showAllStrategies) _strategyView = null;
        ApplyStrategyView();
    }

    private static PaletteIntent StrategyFor(OutfitHarmony harmony) => harmony switch
    {
        OutfitHarmony.Monochromatic or OutfitHarmony.Analogous => PaletteIntent.Related,
        OutfitHarmony.Accent or OutfitHarmony.Flexible => PaletteIntent.Accent,
        _ => PaletteIntent.Balanced
    };

    private static string StrategyTitle(PaletteIntent intent) => intent switch
    {
        PaletteIntent.Balanced => "Fácil y equilibrada",
        PaletteIntent.Related => "Tonal y análoga",
        _ => "Contraste medido"
    };

    private static string StrategyGuide(PaletteIntent intent) => intent switch
    {
        PaletteIntent.Balanced => "Neutros y combinaciones fáciles para dejar protagonismo a la prenda que ya has elegido.",
        PaletteIntent.Related => "Misma familia, Monocromática o tonos cercanos para una transición suave.",
        _ => "Acentos y contrastes con más personalidad; empieza por una pieza y equilibra el resto con neutros."
    };

    private static UIElement StrategyHeader(PaletteIntent intent, int count)
    {
        var header = new StackPanel();
        header.Children.Add(new TextBlock { Text = StrategyTitle(intent), FontSize = 16, FontWeight = FontWeights.SemiBold });
        header.Children.Add(new TextBlock { Text = count == 1 ? "1 prenda disponible" : $"{count} prendas disponibles", FontSize = 12 });
        return header;
    }
}
