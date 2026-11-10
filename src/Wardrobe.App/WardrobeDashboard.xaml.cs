using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Wardrobe.Domain;
using Wardrobe.Persistence;

namespace Wardrobe.App;

public partial class WardrobeDashboard : UserControl
{
    private readonly WardrobeStore _store;
    private readonly string _photosRoot;
    private readonly List<WeakReference<ItemRow>> _photoRows = [];
    public void RefreshPhotoPresentation(string itemId)
    {
        _photoRows.RemoveAll(reference => !reference.TryGetTarget(out _));
        foreach (var reference in _photoRows)
            if (reference.TryGetTarget(out var row) && row.Item.Id == itemId) row.RefreshPhotoPresentation();
    }
    private ClothingItem? _anchor;
    private readonly string _backupRoot;
    private bool _ready;
    private readonly Dictionary<PaletteIntent, Expander> _proposalGroups = [];
    private readonly Dictionary<PaletteIntent, RadioButton> _proposalFilterButtons = [];
    private PaletteIntent? _proposalView = PaletteIntent.Balanced;
    private bool _showAllProposalGroups;
    private bool _updatingProposalGroups;
    private RadioButton? _allProposalFilter;
    private Button? _firstProposalPersonalizeButton;
    public bool CatalogChanged { get; private set; }
    public bool IsBusy { get; private set; }
    public event EventHandler? CloseRequested;
    public event EventHandler<ItemRow>? PhotoRequested;
    public event Action? UsageChanged;
    public event Action? CalendarRequested;
    private readonly TimeProvider _clock;

    public WardrobeDashboard(WardrobeStore store, string photosRoot, ClothingItem? anchor, int selectedTab, bool management = true, TimeProvider? clock = null)
    {
        _clock = clock ?? TimeProvider.System;
        _store = store;
        _photosRoot = photosRoot;
        _anchor = anchor;
        _backupRoot = Path.Combine(Path.GetDirectoryName(photosRoot)!, "backups");
        InitializeComponent();
        OccasionBox.ItemsSource = FeatureOptions.Occasions;
        MaintenanceTab.Visibility = management ? Visibility.Visible : Visibility.Collapsed;
        Sections.SelectedIndex = !management && selectedTab == 3 ? 1 : selectedTab;
        _ready = true;
        BackupLocation.Text = "Destino: " + _backupRoot;
        RefreshSelectedSection();
    }

    private void Sections_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready || e.OriginalSource != Sections) return;
        RefreshSelectedSection();
    }

    private void RefreshSelectedSection()
    {
        switch (Sections.SelectedIndex)
        {
            case 0: RefreshOutfits(); break;
            case 1: RefreshFavorites(); break;
            case 2: RefreshActivity(); break;
            case 3: RefreshTrash(); break;
        }
    }

    private void RefreshAll()
    {
        RefreshOutfits();
        RefreshFavorites();
        RefreshActivity();
        RefreshTrash();
    }

    private void RefreshOutfits()
    {
        OutfitCards.Children.Clear();
        ProposalQuickFilters.Children.Clear();
        ProposalQuickFilters.Visibility = Visibility.Collapsed;
        ProposalFilterHeading.Visibility = Visibility.Collapsed;
        _proposalGroups.Clear();
        _proposalFilterButtons.Clear();
        _allProposalFilter = null;
        _firstProposalPersonalizeButton = null;
        var anchor = _anchor is null ? null : _store.GetById(_anchor.Id);
        if (_composer is null) InitializeBuilder(anchor);
        else
        {
            var wardrobe = _store.GetAll();
            var removed = _composer.RefreshWardrobe(wardrobe);
            _composer.RefreshRecommendationContext(ReadDesktopRecommendationContext(wardrobe));
            if (removed > 0) BuilderHint.Text = $"{removed} pieza(s) ya no están disponibles. El resto del conjunto y su nombre se conservan; elige las piezas que faltan.";
            RenderBuilder();
        }
        if (anchor is null)
        {
            AnchorText.Text = "Crea un outfit a partir de una prenda para ver propuestas.";
            return;
        }
        AnchorText.Text = "Propuestas a partir de " + new ItemRow(anchor, _photosRoot).Title;
        var proposalWardrobe = _store.GetAll();
        var recommendationContext = ReadDesktopRecommendationContext(proposalWardrobe);
        var outfits = StyledOutfitEngine.GetFor(anchor, proposalWardrobe, occasion: _composer!.Occasion,
            now: recommendationContext.Now, recommendationContext: recommendationContext);
        if (outfits.Count == 0)
        {
            OutfitCards.Children.Add(Label("Para proponer estilos, la prenda base debe estar disponible, tener un color principal conocido y ser una pieza de conjunto. Puedes volver al editor y elegir las piezas manualmente."));
            return;
        }
        var number = 0;
        foreach (var proposal in outfits)
        {
            var outfit = proposal.Outfit;
            number++;
            var sectionContent = new StackPanel();
            var section = new Expander
            {
                Header = ProposalHeader(proposal),
                Content = sectionContent,
                Tag = proposal.Intent,
                Style = (Style)FindResource("ProposalSectionExpander")
            };
            section.Expanded += ProposalGroup_ExpandedOrCollapsed;
            section.Collapsed += ProposalGroup_ExpandedOrCollapsed;
            _proposalGroups.Add(proposal.Intent, section);
            OutfitCards.Children.Add(section);

            var body = Card(sectionContent);
            body.Children.Add(Label(proposal.Explanation));
            if (!outfit.IsComplete) body.Children.Add(Label("Falta ropa disponible de: " + string.Join(", ", outfit.MissingGroups.Select(GroupLabel))));
            body.Children.Add(PhotoStrip(outfit.Items));
            var form = new WrapPanel();
            var name = new TextBox { Text = $"Conjunto {anchor.Id} · {number}", Width = 260, MaxLength = 100, ToolTip = "Nombre del conjunto favorito" };
            form.Children.Add(name);
            var personalize = ActionButton("Personalizar por piezas", () =>
            {
                void LoadProposal() => BuilderAction(() =>
                {
                var wardrobe = _store.GetAll();
                if (outfit.Items.Any(i => !wardrobe.Any(c => c.Id == i.Id && c.Availability == Availability.Available && c.Category == i.Category)))
                    throw new InvalidOperationException("Alguna pieza ya no está disponible. Vuelve a abrir las propuestas.");
                var draft = new OutfitComposer(wardrobe, anchor.Id, _composer!.Occasion, _clock, ReadDesktopRecommendationContext(wardrobe));
                // Keep the actual base, but restore the pictured proposal, not constructor autofill.
                foreach (var slot in draft.ActiveSlots.Where(slot => !draft.IsLocked(slot))) draft.Choose(slot, null);
                foreach (var item in outfit.Items)
                {
                    var slot = OutfitSlots.Resolve(item.Category);
                    if (!draft.IsLocked(slot)) draft.Choose(slot, item.Id);
                }
                _composer = draft;
                _builderIntent = proposal.Intent;
                _markedPieces.Clear();
                BuilderNameBox.Text = name.Text;
                BuilderHint.Text = proposal.Name + ": cambia una pieza con Elegir prenda; las demás se conservan. La prenda base está fijada.";
                RenderBuilder(); ShowEditor(); BuilderScroll.ScrollToTop();
                });
                if (!TryConfirmDiscardDraft(LoadProposal)) LoadProposal();
            });
            _firstProposalPersonalizeButton ??= personalize;
            form.Children.Add(personalize);
            form.Children.Add(ActionButton("Guardar outfit", () =>
            {
                var current = _store.GetAll();
                if (outfit.Items.Any(i => !current.Any(c => c.Id == i.Id && c.Availability == Availability.Available && c.Category == i.Category)))
                { PanelStatus.Text = "No se ha guardado: alguna pieza ya no está disponible. Vuelve a abrir las propuestas."; return; }
                _store.SaveOutfit(name.Text, outfit.Items.Select(i => i.Id));
                RefreshFavorites();
                PanelStatus.Text = $"«{name.Text.Trim()}» guardado en Mis outfits.";
            }));
            body.Children.Add(form);
        }
        RenderProposalQuickFilters(outfits);
        ApplyProposalView();
    }

    private void RenderProposalQuickFilters(IReadOnlyList<StyledOutfit> outfits)
    {
        ProposalQuickFilters.Visibility = Visibility.Visible;
        ProposalFilterHeading.Visibility = Visibility.Visible;
        _allProposalFilter = ProposalFilterChip("Todas", "all", "Abrir las tres estrategias para compararlas");
        foreach (var proposal in outfits)
        {
            var chip = ProposalFilterChip(proposal.Name, proposal.Intent, "Mostrar " + proposal.Name);
            _proposalFilterButtons.Add(proposal.Intent, chip);
        }
    }

    private RadioButton ProposalFilterChip(string label, object tag, string toolTip)
    {
        var chip = new RadioButton
        {
            Content = label,
            Tag = tag,
            ToolTip = toolTip,
            GroupName = "proposal-strategy-view",
            Style = (Style)FindResource("ProposalFilterChip")
        };
        chip.Checked += ProposalQuickFilter_Checked;
        ProposalQuickFilters.Children.Add(chip);
        return chip;
    }

    private void ProposalQuickFilter_Checked(object sender, RoutedEventArgs e)
    {
        if (_updatingProposalGroups || sender is not RadioButton chip || chip.IsChecked != true) return;
        SelectProposalView(chip.Tag is PaletteIntent intent ? intent : null);
    }

    private void SelectProposalView(PaletteIntent? intent)
    {
        _proposalView = intent;
        _showAllProposalGroups = intent is null;
        ApplyProposalView();
    }

    private void ApplyProposalView()
    {
        _updatingProposalGroups = true;
        try
        {
            foreach (var group in _proposalGroups)
                group.Value.IsExpanded = _showAllProposalGroups || group.Key == _proposalView;
        }
        finally
        {
            _updatingProposalGroups = false;
        }
        UpdateProposalQuickFilters();
    }

    private void ProposalGroup_ExpandedOrCollapsed(object sender, RoutedEventArgs e)
    {
        if (_updatingProposalGroups) return;
        var expanded = _proposalGroups.Where(group => group.Value.IsExpanded).Select(group => group.Key).ToArray();
        _showAllProposalGroups = expanded.Length == _proposalGroups.Count && expanded.Length > 0;
        _proposalView = expanded.Length == 1 ? expanded[0] : null;
        if (_showAllProposalGroups) _proposalView = null;
        UpdateProposalQuickFilters();
    }

    private void UpdateProposalQuickFilters()
    {
        _updatingProposalGroups = true;
        try
        {
            if (_allProposalFilter is not null) _allProposalFilter.IsChecked = _showAllProposalGroups;
            foreach (var filter in _proposalFilterButtons)
                filter.Value.IsChecked = !_showAllProposalGroups && _proposalView == filter.Key;
        }
        finally
        {
            _updatingProposalGroups = false;
        }
    }

    private UIElement ProposalHeader(StyledOutfit proposal)
    {
        var header = new StackPanel { Margin = new Thickness(0, 0, 2, 0) };
        var titleLine = new DockPanel();
        var status = new TextBlock
        {
            Text = ProposalStatus(proposal),
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            Foreground = (Brush)FindResource("AccentBrush"),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(12, 0, 0, 0)
        };
        DockPanel.SetDock(status, Dock.Right);
        titleLine.Children.Add(status);
        titleLine.Children.Add(Label(proposal.Name, 16, true));
        header.Children.Add(titleLine);
        var guide = Label(ProposalGuide(proposal.Intent), 12);
        guide.Foreground = (Brush)FindResource("MutedBrush");
        guide.Margin = new Thickness(0, 2, 0, 0);
        header.Children.Add(guide);
        return header;
    }

    private static string ProposalGuide(PaletteIntent intent) => intent switch
    {
        PaletteIntent.Balanced => "Neutros seguros para dejar protagonismo a la prenda base.",
        PaletteIntent.Related => "Tonos de la misma familia o cercanos para una transición suave.",
        _ => "Un acento de color equilibrado por el resto del conjunto."
    };

    private static string ProposalStatus(StyledOutfit proposal) => !proposal.StyleAvailable
        ? "Sin alternativa"
        : proposal.Outfit.IsComplete ? "Conjunto completo" : "Conjunto parcial";

    private void RefreshFavorites()
    {
        FavoriteCards.Children.Clear();
        var favorites = _store.GetOutfits();
        if (favorites.Count == 0) FavoriteCards.Children.Add(Label("Aún no tienes outfits guardados. Pulsa Crear outfit para empezar."));
        var active = _store.GetAll().Select(i => i.Id).ToHashSet();
        foreach (var favorite in favorites)
        {
            var body = Card(FavoriteCards);
            ((FrameworkElement)body.Parent).Tag = favorite.Name;
            var items = favorite.ItemIds.Select(id => _store.GetById(id, includeDeleted: true)).OfType<ClothingItem>().ToList();
            body.Children.Add(PhotoStrip(items, active, compact: true));
            body.Children.Add(Label(favorite.Name, 17, true));
            body.Children.Add(Label($"{items.Count} prendas", 12));
            if (items.Count < favorite.ItemIds.Count) body.Children.Add(Label("Alguna prenda ya no existe en este catálogo."));
            var actions = new WrapPanel();
            var usable = items.Count == favorite.ItemIds.Count && items.Count > 0 && items.All(i => active.Contains(i.Id) && i.Availability == Availability.Available);
            var wear = ActionButton("Ponérmelo hoy", () =>
            {
                var count = _store.RecordOutfitWear(favorite.Id, DateOnly.FromDateTime(_clock.GetLocalNow().DateTime));
                CatalogChanged = count > 0 || CatalogChanged; RefreshAll(); UsageChanged?.Invoke();
                PanelStatus.Text = count == 0 ? "No se añadió otro uso: ya estaba registrado o hay prendas no disponibles." : $"Registrado el uso de {count} prenda(s). Para lavar durante 4 días (96 horas).";
            });
            wear.IsEnabled = usable;
            wear.ToolTip = usable ? "Un uso por prenda y día. Las prendas pasan a lavar durante 4 días (96 horas)." : "Hay prendas no disponibles o en la papelera.";
            actions.Children.Add(wear);
            var remove = ActionButton("Eliminar", () =>
            {
                _store.DeleteOutfit(favorite.Id);
                RefreshFavorites();
                var undo = ActionButton("Deshacer", () =>
                {
                    _store.RestoreOutfit(favorite);
                    RefreshFavorites();
                    PanelStatus.Text = "Favorito recuperado.";
                });
                var recovery = Card(FavoriteCards);
                recovery.Children.Add(Label($"«{favorite.Name}» quitado de favoritos."));
                recovery.Children.Add(undo);
                PanelStatus.Text = "Favorito quitado. Puedes deshacerlo antes de cerrar este panel.";
            });
            actions.Children.Add(remove);
            body.Children.Add(actions);
        }
        FilterSavedOutfits();
    }

    private void OutfitCalendar_Click(object sender, RoutedEventArgs e) => CalendarRequested?.Invoke();
    private void OutfitSearch_Changed(object sender, TextChangedEventArgs e) { if (_ready) FilterSavedOutfits(); }
    private void FilterSavedOutfits()
    {
        var query = OutfitSearchBox.Text.Trim(); var count = 0;
        foreach (var card in FavoriteCards.Children.OfType<FrameworkElement>())
        {
            var matches = card.Tag is not string name || name.Contains(query, StringComparison.CurrentCultureIgnoreCase);
            card.Visibility = matches ? Visibility.Visible : Visibility.Collapsed;
            if (matches && card.Tag is string) count++;
        }
        OutfitSearchStatus.Text = count == 0 && query.Length > 0 ? "No hay conjuntos con ese nombre." : count == 1 ? "1 outfit" : $"{count} outfits";
    }

    private void RefreshActivity()
    {
        ActivityCards.Children.Clear();
        HistoryCards.Children.Clear();
        var history = _store.GetWearHistory();
        var items = _store.GetAll().Where(i => i.Availability != Availability.Retired).ToArray();
        var counts = history.GroupBy(h => h.ItemId).ToDictionary(g => g.Key, g => g.Count());
        var used = items.Count(i => counts.ContainsKey(i.Id));
        ActivitySummary.Text = $"{history.Count(h => items.Any(i => i.Id == h.ItemId))} usos registrados · {used} prendas activas utilizadas · {items.Length - used} sin usos registrados. El coste por uso se calcula solo con tus registros.";
        var ordered = ActivitySort.SelectedIndex == 1
            ? items.OrderByDescending(i => counts.GetValueOrDefault(i.Id)).ThenBy(i => i.Id)
            : items.OrderBy(i => counts.GetValueOrDefault(i.Id)).ThenBy(i => i.Id);
        foreach (var item in ordered)
        {
            var count = counts.GetValueOrDefault(item.Id);
            var body = Card(ActivityCards);
            var title = ItemRow.TitleFor(item);
            var last = history.FirstOrDefault(h => h.ItemId == item.Id)?.Date.ToString("dd/MM/yyyy") ?? "nunca registrado";
            body.Children.Add(Label($"{item.Id} · {title}", 14, true));
            body.Children.Add(Label($"{count} usos · Último: {last} · " +
                (count > 0 && item.Price is decimal price ? $"{price / count:0.00} €/uso" : "Coste/uso sin datos")));
        }
        if (history.Count == 0) HistoryCards.Children.Add(Label("Todavía no hay usos. Registra el primero desde la ficha de una prenda."));
        foreach (var entry in history.Take(100))
        {
            var item = _store.GetById(entry.ItemId, includeDeleted: true);
            var body = Card(HistoryCards);
            body.Children.Add(Label($"{entry.Date:dd/MM/yyyy} · {entry.ItemId} · {item?.Brand} {item?.Category}"));
            var undo = ActionButton("Deshacer este uso", () =>
            {
                var removed = _store.RemoveWear(entry.ItemId, entry.Date);
                CatalogChanged = removed || CatalogChanged; RefreshAll(); UsageChanged?.Invoke();
                PanelStatus.Text = removed ? "Registro de uso deshecho; disponibilidad y estadísticas actualizadas." : "No se pudo deshacer este uso: necesita revisión o pertenece a otro dispositivo. Se conserva el registro.";
            });
            undo.IsEnabled = _store.CanUndoWear(entry.ItemId, entry.Date);
            if (!undo.IsEnabled) { undo.ToolTip = "Revisa el uso en su dispositivo de origen."; body.Children.Add(Label("Este uso no puede deshacerse aquí: revisa su origen y sincronización.")); }
            body.Children.Add(undo);
        }
    }

    private void RefreshTrash()
    {
        TrashCards.Children.Clear();
        var items = _store.GetTrash();
        if (items.Count == 0) TrashCards.Children.Add(Label("La papelera está vacía."));
        foreach (var item in items)
        {
            var body = Card(TrashCards);
            body.Children.Add(PhotoStrip([item]));
            body.Children.Add(ActionButton("Restaurar", () =>
            {
                _store.Restore(item.Id);
                CatalogChanged = true;
                RefreshAll();
                PanelStatus.Text = $"{item.Id} restaurada con sus fotos e historial.";
            }));
        }
    }

    private Panel PhotoStrip(IEnumerable<ClothingItem> items, HashSet<string>? active = null, bool compact = false)
    {
        Panel strip = compact ? new System.Windows.Controls.Primitives.UniformGrid { Columns = 2 } : new WrapPanel { Margin = new Thickness(0, 10, 0, 8) };
        foreach (var item in items)
        {
            var row = new ItemRow(item, _photosRoot, preparePhotoPresentation: false);
            _photoRows.Add(new(row));
            var column = new StackPanel { Width = compact ? double.NaN : 155, Margin = compact ? new Thickness(3) : new Thickness(0, 0, 12, 8) };
            var button = new Button { Width = compact ? double.NaN : 150, Height = compact ? 105 : 187.5, Padding = new Thickness(0), Tag = row,
                Background = (Brush)FindResource("CanvasBrush"), ToolTip = "Ampliar " + row.Title };
            System.Windows.Automation.AutomationProperties.SetName(button, "Ampliar " + row.Title);
            var image = new AsyncPhoto();
            image.SetBinding(AsyncPhoto.PhotoPathProperty, new System.Windows.Data.Binding(nameof(ItemRow.PreviewPath)) { Source = row });
            button.Content = image;
            button.IsEnabled = item.Photos.Count > 0;
            button.Click += (_, _) => PhotoRequested?.Invoke(this, row);
            column.Children.Add(button);
            if (!compact) { column.Children.Add(Label($"{item.Id} · {row.Title}", 12, true)); column.Children.Add(Label(row.Subtitle, 12)); }
            if (active is not null && !active.Contains(item.Id)) column.Children.Add(Label("En la papelera", 12, true));
            else if (item.Availability != Availability.Available) column.Children.Add(Label(FeatureOptions.AvailabilityLabel(item.Availability), 12, true));
            strip.Children.Add(column);
            DeferredPhotos.Attach(column, row);
        }
        return strip;
    }

    private static string GroupLabel(OutfitSlot group) => group switch
    {
        OutfitSlot.Base => "parte superior", OutfitSlot.MidLayer => "jersey / sudadera", OutfitSlot.Bottoms => "pantalón / short", OutfitSlot.Footwear => "calzado", _ => "chaqueta"
    };

    private static TextBlock Label(string text, double size = 13, bool bold = false) => new()
    { Text = text, FontSize = size, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal, Margin = new Thickness(0, 3, 0, 3), TextWrapping = TextWrapping.Wrap };

    private StackPanel Card(Panel parent)
    {
        var body = new StackPanel();
        parent.Children.Add(new Border { Child = body, Background = Brushes.White, BorderBrush = (Brush)FindResource("LineBrush"),
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Padding = new Thickness(14), Margin = new Thickness(0, 0, 0, 12) });
        return body;
    }

    private Button ActionButton(string text, Action action)
    {
        var button = new Button { Content = text, HorizontalAlignment = HorizontalAlignment.Left };
        button.Click += (_, _) =>
        {
            try { action(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or Microsoft.Data.Sqlite.SqliteException)
            { PanelStatus.Text = "No se pudo completar la operación: " + ex.Message; }
        };
        return button;
    }

    private async void Backup_Click(object sender, RoutedEventArgs e)
    {
        if (IsBusy) return;
        IsBusy = true;
        Sections.IsEnabled = CloseButton.IsEnabled = false;
        PanelStatus.Text = "Guardando catálogo y todas las fotos… Espera a que termine la copia.";
        try
        {
            var file = await Task.Run(() => WardrobeBackup.Create(_store, _photosRoot, _backupRoot));
            BackupLocation.Text = "Última copia: " + file;
            PanelStatus.Text = $"Copia completa guardada ({new FileInfo(file).Length / 1024d / 1024d:0.0} MB).";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or Microsoft.Data.Sqlite.SqliteException)
        { PanelStatus.Text = "No se pudo crear la copia. No se ha publicado un ZIP incompleto: " + ex.Message; }
        finally { IsBusy = false; Sections.IsEnabled = CloseButton.IsEnabled = true; }
    }

    private void ActivitySort_Changed(object sender, SelectionChangedEventArgs e) { if (_ready) RefreshActivity(); }
    private void Close_Click(object sender, RoutedEventArgs e)
    {
        if (IsBusy) return;
        void Close() => CloseRequested?.Invoke(this, EventArgs.Empty);
        if (!TryConfirmDiscardDraft(Close)) Close();
    }
    private void Panel_Loaded(object sender, RoutedEventArgs e)
    {
        if (PickerHost.Content is GarmentPicker picker) picker.FocusSearch();
        else CloseButton.Focus();
    }
    private void Panel_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        if (OutfitDiscardBar.Visibility == Visibility.Visible)
        { ContinueOutfit_Click(sender, e); e.Handled = true; return; }
        if (PickerHost.Content is GarmentPicker)
        {
            var openColor = FindOpenPicker(PickerHost);
            if (openColor is not null) { openColor.IsDropDownOpen = false; openColor.Focus(); }
            else TryDismissGarmentPicker();
            e.Handled = true;
            return;
        }
        var picker = FindOpenPicker(this);
        if (picker is not null)
        {
            picker.IsDropDownOpen = false;
            picker.Focus();
            e.Handled = true;
            return;
        }
        Close_Click(sender, e);
        e.Handled = true;
    }

    private static ComboBox? FindOpenPicker(DependencyObject parent)
    {
        if (parent is ComboBox { IsDropDownOpen: true } picker) return picker;
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
        {
            var found = FindOpenPicker(VisualTreeHelper.GetChild(parent, index));
            if (found is not null) return found;
        }
        return null;
    }
}
