using System.Windows;
using System.Windows.Controls;
using Wardrobe.Domain;

namespace Wardrobe.App;

public partial class WardrobeDashboard
{
    private string _cleanDraft = "";
    private Action? _afterDiscard;

    private string DraftSnapshot() => BuilderNameBox.Text + "\n" + string.Join("|", OutfitComposer.Slots.Select(g =>
        $"{_composer?.Selected(g)?.Id}:{_composer?.IsLocked(g)}"));

    public bool HasUnsavedOutfit => _composer is not null && DraftSnapshot() != _cleanDraft;

    public void BeginCreateOutfit()
    {
        if (TryConfirmDiscardDraft(ShowCreateChoice)) return;
        ShowCreateChoice();
    }

    private void ShowCreateChoice()
    {
        CloseGarmentPicker();
        _anchor = null;
        _proposalView = PaletteIntent.Balanced;
        _showAllProposalGroups = false;
        InitializeBuilder(null);
        RefreshOutfits();
        Sections.SelectedIndex = 0;
        CreateChoicePanel.Visibility = Visibility.Visible;
        OutfitEditor.Visibility = Visibility.Collapsed;
        PanelStatus.Text = "";
        CreateBlankButton.Focus();
    }

    private void ShowEditor()
    {
        CreateChoicePanel.Visibility = Visibility.Collapsed;
        OutfitEditor.Visibility = Visibility.Visible;
        Sections.SelectedIndex = 0;
    }

    private void ShowProposals()
    {
        CreateChoicePanel.Visibility = Visibility.Collapsed;
        OutfitEditor.Visibility = Visibility.Visible;
        Sections.SelectedIndex = 4;
        _firstProposalPersonalizeButton?.Focus();
    }

    private void CreateBlank_Click(object sender, RoutedEventArgs e)
    {
        _anchor = null;
        InitializeBuilder(null);
        ShowEditor();
        FocusBuilderPicker(CategoryGroup.Tops);
    }

    private void CreateFromGarment_Click(object sender, RoutedEventArgs e)
    {
        var candidates = _store.GetAll().Where(i => i.Availability == Availability.Available &&
            OutfitComposer.Slots.Contains(GarmentTaxonomy.GroupFor(i.Category))).ToArray();
        var picker = new GarmentPicker(candidates, null, "prenda base", item => PhotoStrip([item]), _store.GetFavoriteItemIds());
        picker.CancelRequested += (_, _) => CloseGarmentPicker();
        picker.ChooseRequested += (_, id) => BuilderAction(() =>
        {
            var item = _store.GetById(id);
            if (item is null || item.Availability != Availability.Available || !OutfitComposer.Slots.Contains(GarmentTaxonomy.GroupFor(item.Category)))
            { picker.ShowError("Esta prenda ya no está disponible. Elige otra prenda base."); return; }
            CloseGarmentPicker();
            _anchor = item;
            _proposalView = PaletteIntent.Balanced;
            _showAllProposalGroups = false;
            InitializeBuilder(item);
            _cleanDraft = ""; // An explicitly chosen base is an unsaved new outfit.
            RefreshOutfits();
            ShowProposals();
        });
        _pickerOpener = CreateFromGarmentButton;
        DashboardContent.IsEnabled = false;
        PickerHost.Content = picker;
        PickerOverlay.Visibility = Visibility.Visible;
    }

    // The caller owns closing the host/window. A pending continuation never survives Continue.
    public bool TryConfirmDiscardDraft(Action continuation)
    {
        if (!HasUnsavedOutfit) return false;
        // Closing the window may arrive while a picker or its photo preview is active.
        // Return to the draft before presenting the one discard decision.
        if (PickerHost.Content is GarmentPicker) CloseGarmentPicker();
        _afterDiscard = continuation;
        DashboardContent.IsEnabled = false;
        OutfitDiscardBar.Visibility = Visibility.Visible;
        ContinueOutfitButton.Focus();
        return true;
    }

    private void ContinueOutfit_Click(object sender, RoutedEventArgs e)
    {
        _afterDiscard = null;
        OutfitDiscardBar.Visibility = Visibility.Collapsed;
        DashboardContent.IsEnabled = true;
        ShowEditor();
        BuilderNameBox.Focus();
    }

    private void DiscardOutfit_Click(object sender, RoutedEventArgs e)
    {
        var continuation = _afterDiscard;
        _afterDiscard = null;
        _cleanDraft = DraftSnapshot();
        OutfitDiscardBar.Visibility = Visibility.Collapsed;
        DashboardContent.IsEnabled = true;
        continuation?.Invoke();
    }

    private void NewOutfit_Click(object sender, RoutedEventArgs e) => BeginCreateOutfit();
    private void ViewMyOutfits_Click(object sender, RoutedEventArgs e) => Sections.SelectedIndex = 1;
    private void ViewInspiration_Click(object sender, RoutedEventArgs e) => Sections.SelectedIndex = 4;
    private void BackToEditor_Click(object sender, RoutedEventArgs e) => Sections.SelectedIndex = 0;
}
