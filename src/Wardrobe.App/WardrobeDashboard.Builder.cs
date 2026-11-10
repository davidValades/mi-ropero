using System.Windows;
using System.Windows.Controls;
using Wardrobe.App.Today;
using Wardrobe.Domain;

namespace Wardrobe.App;

public partial class WardrobeDashboard
{
    private OutfitComposer? _composer;
    private bool _renderingOccasion;

    private RecommendationContext ReadDesktopRecommendationContext(IReadOnlyCollection<ClothingItem> wardrobe)
    {
        var now = _clock.GetUtcNow();
        var day = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, _clock.LocalTimeZone).DateTime);
        return DesktopTodayCatalog.ReadRecommendationContext(_store, wardrobe, day, now);
    }

    private void InitializeBuilder(ClothingItem? anchor)
    {
        var wardrobe = _store.GetAll();
        _composer = new OutfitComposer(wardrobe, null, clock: _clock, recommendationContext: ReadDesktopRecommendationContext(wardrobe));
        if (anchor is not null && anchor.Availability == Availability.Available && OutfitComposer.Slots.Contains(OutfitSlots.Resolve(anchor.Category)))
        {
            var group = OutfitSlots.Resolve(anchor.Category);
            _composer.Choose(group, anchor.Id);
            _composer.SetLocked(group, true);
        }
        BuilderNameBox.Text = "Mi conjunto";
        ApplyInitialBuilderPreferences();
        BuilderHint.Text = anchor is not null && anchor.Availability == Availability.Available &&
            OutfitComposer.Slots.Contains(OutfitSlots.Resolve(anchor.Category))
            ? "Tu prenda inicial está fijada. Al elegir otra pieza, el selector la ordena por armonía cromática. Fija lo que quieras conservar; la chaqueta es opcional."
            : "Elige las prendas de tu outfit. Después de elegir una, las siguientes se ordenarán por armonía cromática. Solo se guardarán las piezas que tú elijas; la chaqueta es opcional.";
        RenderBuilder();
        _cleanDraft = DraftSnapshot();
    }

    private void RenderBuilder()
    {
        if (_composer is null) return;
        _renderingOccasion = true;
        OccasionBox.SelectedValue = _composer.Occasion;
        _renderingOccasion = false;
        var assessment = _composer.StyleAssessment;
        StyleWarningText.Text = assessment.IsCompatible ? "" : assessment.Reason + " Puedes conservar tu selección manual.";
        StyleWarningText.Visibility = assessment.IsCompatible ? Visibility.Collapsed : Visibility.Visible;
        BuilderSlots.Children.Clear();
        foreach (var group in OutfitComposer.Slots)
        {
            var body = Card(BuilderSlots);
            ((FrameworkElement)body.Parent).Width = 215;
            ((FrameworkElement)body.Parent).Margin = new Thickness(0, 0, 10, 10);
            body.Children.Add(Label(GroupLabel(group) + (group == OutfitSlot.Outerwear ? " · opcional" : ""), 15, true));
            var selected = _composer.Selected(group);
            var candidates = _composer.Candidates(group);
            var picker = new Button { Tag = group, Content = "Elegir prenda", DataContext = selected,
                ToolTip = "Elegir " + GroupLabel(group), IsEnabled = !_composer.IsLocked(group) && _composer.EligibleCandidates(group).Count > 0 };
            System.Windows.Automation.AutomationProperties.SetName(picker,
                (selected is null ? "Elegir " : "Cambiar ") + GroupLabel(group) + (_composer.IsLocked(group) ? " · fijada" : ""));
            picker.Click += (_, _) => OpenGarmentPicker(group, picker);
            body.Children.Add(picker);
            var clear = ActionButton(group == OutfitSlot.Outerwear ? "Sin chaqueta" : "Quitar selección", () => BuilderAction(() =>
            {
                _composer.Choose(group, null);
                RenderBuilder();
                FocusBuilderPicker(group);
            }));
            clear.Tag = group;
            clear.IsEnabled = !_composer.IsLocked(group);
            body.Children.Add(clear);
            var pin = new CheckBox { Tag = group, Content = _composer.IsLocked(group) ? "Pieza fijada · desfijar" : "Fijar esta pieza", IsEnabled = selected is not null,
                IsChecked = _composer.IsLocked(group), Margin = new Thickness(0, 6, 0, 4) };
            pin.Click += (_, _) => BuilderAction(() => { _composer.SetLocked(group, pin.IsChecked == true); RenderBuilder(); });
            body.Children.Add(pin);
            AddChangeChoice(body, group);
            if (selected is not null) body.Children.Add(PhotoStrip([selected]));
            else body.Children.Add(Label(group == OutfitSlot.Outerwear ? "Conjunto sin chaqueta." : "Elige una prenda disponible.", 12));
            var change = ActionButton("Cambiar esta pieza", () =>
            {
                var changed = ChangeOnlyPieces([group]) > 0; RenderBuilder();
                PanelStatus.Text = changed ? "Pieza cambiada. Las demás se conservan." : "No hay otra prenda disponible para esta pieza.";
            });
            change.Tag = group;
            change.IsEnabled = !_composer.IsLocked(group) && candidates.Any(i => i.Id != selected?.Id);
            body.Children.Add(change);
        }
        var outfit = _composer.Build();
        BuilderSummary.Text = outfit.IsComplete ? "Outfit completo · listo para guardar." :
            "Conjunto parcial · falta: " + string.Join(", ", outfit.MissingGroups.Select(GroupLabel)) + ". Puedes guardar las piezas elegidas.";
        SaveBuiltOutfitButton.IsEnabled = outfit.Items.Count > 0;
        var reference = _composer.Reference;
        var alternative = reference is null ? null : OutfitProposalSearch.Find(reference, _store.GetAll(), _composer.Occasion, null,
            OutfitComposer.Slots.Where(_composer.IsLocked).Select(_composer.Selected).OfType<ClothingItem>().ToArray(),
            outfit.Items.Select(item => item.Id).ToHashSet(), _composer.Selected(OutfitSlot.Outerwear) is not null);
        ShufflePiecesButton.IsEnabled = alternative is not null && alternative.Outfit.MissingGroups.Count <= outfit.MissingGroups.Count &&
            OutfitStyleRules.Assess(_composer.Occasion, reference!, alternative.Outfit.Items).IsCompatible &&
            !alternative.Outfit.Items.Select(item => item.Id).ToHashSet().SetEquals(outfit.Items.Select(item => item.Id));
        RenderChangeControls();
    }

    private void Occasion_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_renderingOccasion || _composer is null || OccasionBox.SelectedValue is not OutfitOccasion occasion) return;
        _composer.SetOccasion(occasion);
        RefreshOutfits();
    }

    private Button? _pickerOpener;

    // The owning photo host can dismiss the innermost panel before closing the dashboard.
    public bool TryDismissGarmentPicker()
    {
        if (PickerHost.Content is not GarmentPicker) return false;
        CloseGarmentPicker();
        return true;
    }

    private void OpenGarmentPicker(OutfitSlot group, Button opener)
    {
        if (_composer is null || _composer.IsLocked(group) || PickerHost.Content is not null) return;
        // Read current availability without refreshing or mutating the outfit draft on preview/cancel.
        var current = _store.GetAll().ToDictionary(i => i.Id);
        var candidates = _composer.RecommendedCandidates(group).Where(candidate => current.TryGetValue(candidate.Item.Id, out var item) &&
            item.Availability == Availability.Available && OutfitSlots.Resolve(item.Category) == group)
            .Select(candidate => candidate with { Item = current[candidate.Item.Id] }).ToArray();
        var manual = _composer.EligibleCandidates(group).Where(item => current.TryGetValue(item.Id, out var latest) &&
            latest.Availability == Availability.Available && OutfitSlots.Resolve(latest.Category) == group).Select(item => current[item.Id]).ToArray();
        var picker = new GarmentPicker(candidates, _composer.Selected(group)?.Id, GroupLabel(group),
            PickerPhoto, _store.GetFavoriteItemIds(), PickerHarmonyContext(group), manual);
        picker.CancelRequested += (_, _) => TryDismissGarmentPicker();
        picker.ChooseRequested += (_, id) => BuilderAction(() =>
        {
            if (_composer.IsLocked(group)) return;
            var item = _store.GetById(id);
            if (item is null || item.Availability != Availability.Available || OutfitSlots.Resolve(item.Category) != group)
            {
                picker.ShowError("Esta prenda ya no está disponible. Cancela y vuelve a abrir el selector.");
                return;
            }
            _composer.Choose(group, id);
            CloseGarmentPicker();
            RenderBuilder();
            FocusBuilderPicker(group);
        });
        ShowGarmentPicker(picker, opener);
    }

    private string? PickerHarmonyContext(OutfitSlot targetGroup)
    {
        if (_composer is null) return null;
        var anchors = OutfitComposer.Slots.Where(group => group != targetGroup).Select(_composer.Selected)
            .Where(item => item is not null).Cast<ClothingItem>().ToArray();
        if (anchors.Length == 0) return null;
        return string.Join(" y ", anchors.Select(anchor =>
        {
            var color = ColorGuideOptions.All.FirstOrDefault(option => option.Family == GarmentColor.For(anchor))?.Label ?? "sin color definido";
            return $"{anchor.Category.ToLowerInvariant()} {color.ToLowerInvariant()}";
        }));
    }

    private void CloseGarmentPicker()
    {
        PickerOverlay.Visibility = Visibility.Collapsed;
        PickerHost.Content = null;
        PickerCompositionHost.Content = null;
        UpdatePickerLayout();
        DashboardContent.IsEnabled = true;
        _pickerOpener?.Focus();
        _pickerOpener = null;
    }

    private void FocusBuilderPicker(OutfitSlot group)
    {
        foreach (var card in BuilderSlots.Children.OfType<Border>())
            if (card.Child is Panel body)
                foreach (var button in body.Children.OfType<Button>())
                    if (Equals(button.Tag, group) && Equals(button.Content, "Elegir prenda"))
                    { button.Focus(); return; }
    }

    private void PickerBackdrop_Click(object sender, System.Windows.Input.MouseButtonEventArgs e)
    { TryDismissGarmentPicker(); e.Handled = true; }

    private void BuilderAction(Action action)
    {
        try { action(); }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
        { PanelStatus.Text = "No se pudo cambiar la pieza: " + exception.Message; }
    }

    private void ShufflePieces_Click(object sender, RoutedEventArgs e) => BuilderAction(() =>
    {
        if (_composer is null) return;
        var changed = ChangeOnlyPieces(_markedPieces); RenderBuilder();
        PanelStatus.Text = changed == 0 ? "No hay otra alternativa en este modo para las piezas marcadas." : $"{changed} pieza(s) marcadas cambiadas; el resto se conserva.";
    });

    private void SaveBuiltOutfit_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (_composer is null) return;
            var outfit = _composer.Build();
            foreach (var item in outfit.Items)
            {
                var current = _store.GetById(item.Id);
                if (current is null || current.Availability != Availability.Available ||
                    OutfitSlots.Resolve(current.Category) != OutfitSlots.Resolve(item.Category))
                    throw new InvalidOperationException($"{item.Id} ya no está disponible para esa pieza. Cierra y vuelve a abrir Conjuntos para actualizar las opciones.");
            }
            _store.SaveOutfit(BuilderNameBox.Text, outfit.Items.Select(i => i.Id));
            _cleanDraft = DraftSnapshot();
            RefreshFavorites();
            PanelStatus.Text = $"«{BuilderNameBox.Text.Trim()}» guardado en Mis outfits con {outfit.Items.Count} piezas.";
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException or Microsoft.Data.Sqlite.SqliteException)
        { PanelStatus.Text = "No se pudo guardar el conjunto: " + exception.Message; }
    }
}
