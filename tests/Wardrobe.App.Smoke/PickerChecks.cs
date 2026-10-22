using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Wardrobe.App;
using Wardrobe.Domain;
using Wardrobe.Persistence;

internal static partial class Program
{
    private static Button PickerButton(WardrobeDashboard dashboard, OutfitSlot group) =>
        Descendants<Button>((Panel)dashboard.FindName("BuilderSlots")).Single(b => Equals(b.Tag, group) && Equals(b.Content, "Elegir prenda"));

    private static string? PickerSelection(WardrobeDashboard dashboard, OutfitSlot group) =>
        (PickerButton(dashboard, group).DataContext as ClothingItem)?.Id;

    private static UserControl OpenPicker(WardrobeDashboard dashboard, OutfitSlot group)
    {
        PickerButton(dashboard, group).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
        return (UserControl)((ContentControl)dashboard.FindName("PickerHost")).Content;
    }

    private static void PickerChoose(WardrobeDashboard dashboard, OutfitSlot group, string id)
    {
        var picker = OpenPicker(dashboard, group);
        if (picker.FindName("ManualCatalogButton") is RadioButton manual) { manual.IsChecked = true; Pump(); }
        Descendants<Button>(picker).Single(b => Equals(b.Content, "Elegir") && Equals(b.Tag, id)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
    }

    private static void PickerChecks(MainWindow main, WardrobeDashboard dashboard, WardrobeStore store, string sandbox)
    {
        var before = OutfitComposer.Slots.ToDictionary(g => g, g => PickerSelection(dashboard, g));
        var windowCount = Application.Current.Windows.Count;
        var opener = PickerButton(dashboard, OutfitSlot.Base);
        var picker = OpenPicker(dashboard, OutfitSlot.Base);
        var content = (Grid)dashboard.FindName("DashboardContent");
        Require(!content.IsEnabled && Application.Current.Windows.Count == windowCount && picker.IsKeyboardFocusWithin,
            "Visual picker blocks dashboard and receives keyboard focus without opening a window");
        var harmonyGuide = picker.FindName("HarmonyGuideText") as TextBlock;
        Require(harmonyGuide is not null && harmonyGuide.Text.Contains("Monocromática") && harmonyGuide.Text.Contains("Análoga") &&
            ((TextBlock)picker.FindName("ResultsText")).Text.Contains("compatibilidad cromática"),
            "Picker explains its chromatic ordering before the user chooses a garment");
        var strategyFilters = picker.FindName("PickerStrategyFilters") as Panel;
        var strategyGroupsHost = picker.FindName("PickerStrategyGroups") as Panel;
        var strategyGroups = strategyGroupsHost?.Children.OfType<Expander>().ToArray() ?? [];
        Require(strategyFilters is not null && strategyGroupsHost is not null &&
            strategyFilters.Children.OfType<RadioButton>().Select(button => button.Content).OfType<string>().ToHashSet().SetEquals(
                new[] { "Todas", "Fácil", "Tonal", "Contraste" }) &&
            strategyGroups.Select(group => group.Tag).OfType<PaletteIntent>().Order().SequenceEqual(
                new[] { PaletteIntent.Balanced, PaletteIntent.Related, PaletteIntent.Accent }.Order()),
            "Picker divides chromatic recommendations into the same three strategies as proposals");
        Require(strategyGroups.Single(group => Equals(group.Tag, PaletteIntent.Balanced)).IsExpanded &&
            strategyGroups.Where(group => !Equals(group.Tag, PaletteIntent.Balanced)).All(group => !group.IsExpanded),
            "Picker starts with the easy strategy open and the other color strategies compact");
        var relatedStrategy = strategyFilters!.Children.OfType<RadioButton>().Single(button => Equals(button.Tag, PaletteIntent.Related));
        relatedStrategy.IsChecked = true; Pump();
        Require(strategyGroups.Single(group => Equals(group.Tag, PaletteIntent.Related)).IsExpanded &&
            strategyGroups.Where(group => !Equals(group.Tag, PaletteIntent.Related)).All(group => !group.IsExpanded),
            "Picker quick strategy filter focuses one color combination at a time");
        var allStrategies = strategyFilters.Children.OfType<RadioButton>().Single(button => Equals(button.Tag, "all"));
        allStrategies.IsChecked = true; Pump();
        Require(strategyGroups.All(group => group.IsExpanded), "Picker can expand every color strategy for comparison");
        var balancedStrategy = strategyFilters.Children.OfType<RadioButton>().Single(button => Equals(button.Tag, PaletteIntent.Balanced));
        balancedStrategy.IsChecked = true; Pump();
        var balancedGroup = strategyGroups.Single(group => Equals(group.Tag, PaletteIntent.Balanced));
        var relatedGroup = strategyGroups.Single(group => Equals(group.Tag, PaletteIntent.Related));
        relatedGroup.IsExpanded = true; Pump();
        Require(balancedGroup.IsExpanded && relatedGroup.IsExpanded &&
            !strategyGroups.Single(group => Equals(group.Tag, PaletteIntent.Accent)).IsExpanded,
            "Manually expanding a second strategy preserves the groups being compared");
        var expected = store.GetAll().Where(i => i.Availability == Availability.Available && OutfitSlots.Resolve(i.Category) == OutfitSlot.Base).ToArray();
        var chips = (Panel)picker.FindName("SubtypeChips");
        var category = expected[0].Category;
        chips.Children.OfType<RadioButton>().Single(button => Equals(button.Content, category)).IsChecked = true; Pump();
        var groupsAfterSubtypeFilter = strategyGroupsHost!.Children.OfType<Expander>().ToArray();
        Require(groupsAfterSubtypeFilter.Single(group => Equals(group.Tag, PaletteIntent.Balanced)).IsExpanded &&
            groupsAfterSubtypeFilter.Single(group => Equals(group.Tag, PaletteIntent.Related)).IsExpanded,
            "Garment filters preserve the manually expanded color strategies");
        allStrategies.IsChecked = true; Pump();
        chips.Children.OfType<RadioButton>().Single(button => Equals(button.Content, "Todos")).IsChecked = true; Pump();
        ((RadioButton)picker.FindName("ManualCatalogButton")).IsChecked = true; Pump();
        var cancel = (Button)picker.FindName("CancelButton");
        cancel.Focus(); cancel.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next)); Pump();
        var composition = (FrameworkElement)dashboard.FindName("PickerCompositionPanel");
        Console.WriteLine($"Picker focus diagnostic: picker={picker.IsKeyboardFocusWithin}; composition={composition.IsKeyboardFocusWithin}; split={composition.IsVisible}; dashboard={dashboard.ActualWidth:F0}x{dashboard.ActualHeight:F0}; target={(Keyboard.FocusedElement as FrameworkElement)?.GetType().Name}/{(Keyboard.FocusedElement as FrameworkElement)?.Name}");
        Require((picker.IsKeyboardFocusWithin || composition.IsVisible && composition.IsKeyboardFocusWithin) &&
            dashboard.IsKeyboardFocusWithin && !content.IsEnabled && !content.IsKeyboardFocusWithin,
            "PickerTabStaysWithinTheSelectorOrItsVisibleSplitCompositionNotTheUnderlyingEditor");
        string[] VisibleIds() => Descendants<Button>(picker).Where(b => Equals(b.Content, "Elegir")).Select(b => (string)b.Tag).ToArray();
        Require(VisibleIds().ToHashSet().SetEquals(expected.Select(i => i.Id)), "Picker only offers available garments in this slot group");
        Require(chips.Children.OfType<RadioButton>().Select(b => (string)b.Content).ToHashSet().SetEquals(expected.Select(i => i.Category).Append("Todos")),
            "Subtype chips contain only existing candidate types and All");
        chips.Children.OfType<RadioButton>().Single(b => Equals(b.Content, category)).IsChecked = true; Pump();
        Require(VisibleIds().ToHashSet().SetEquals(expected.Where(i => i.Category == category).Select(i => i.Id)), "Subtype chip filters actual tiles");
        chips.Children.OfType<RadioButton>().Single(b => Equals(b.Content, "Todos")).IsChecked = true; Pump();
        var colors = (ComboBox)picker.FindName("ColorFilter");
        Require(colors.Items.Count == expected.Select(GarmentColor.For).Distinct().Count() + 1, "Color filter only includes candidate colors plus All");
        colors.SelectedIndex = 1; Pump();
        var color = (ColorFamily)((ComboBoxItem)colors.SelectedItem).Tag;
        Require(VisibleIds().ToHashSet().SetEquals(expected.Where(i => GarmentColor.For(i) == color).Select(i => i.Id)), "Color filter narrows the garment tiles");
        colors.SelectedIndex = 0; Pump();
        var search = (TextBox)picker.FindName("SearchBox");
        foreach (var term in new[] { expected.FirstOrDefault(i => !string.IsNullOrWhiteSpace(i.Brand))?.Brand,
                     expected.FirstOrDefault(i => !string.IsNullOrWhiteSpace(i.Model))?.Model,
                     expected.FirstOrDefault(i => !string.IsNullOrWhiteSpace(i.Colors))?.Colors }.OfType<string>())
        {
            search.Text = term.ToUpperInvariant(); Pump();
            Require(VisibleIds().ToHashSet().SetEquals(expected.Where(i => $"{i.Brand} {i.Model} {i.Colors}".Contains(term, StringComparison.OrdinalIgnoreCase)).Select(i => i.Id)),
                "Search filters by brand, model and color ignoring case");
        }
        search.Text = "no-such-garment-xyz"; Pump();
        Require(VisibleIds().Length == 0 && ((TextBlock)picker.FindName("ResultsText")).Text.Contains("0"), "Empty search reports no matches");
        search.Text = ""; Pump();
        Require(Descendants<TextBlock>(picker).Any(t => t.Text == "Elegida en este conjunto"), "Picker identifies the currently chosen garment");
        Render(main, System.IO.Path.Combine(sandbox, "visual-picker.png"));
        var photo = Descendants<Button>(picker).First(b => b.Tag is ItemRow && b.IsEnabled);
        photo.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
        WaitForPhoto((ContentControl)main.FindName("PhotoModalContent"));
        var viewer = (PhotoViewer)((ContentControl)main.FindName("PhotoModalContent")).Content;
        ((Button)viewer.FindName("CloseButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
        Require(ReferenceEquals(((ContentControl)dashboard.FindName("PickerHost")).Content, picker) && picker.IsKeyboardFocusWithin &&
            OutfitComposer.Slots.All(g => PickerSelection(dashboard, g) == before[g]), "Photo preview returns to picker with choices unchanged and focus inside");
        ((Button)picker.FindName("CancelButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
        Require(content.IsEnabled && opener.IsKeyboardFocused && OutfitComposer.Slots.All(g => PickerSelection(dashboard, g) == before[g]),
            "Cancel preserves all choices and returns focus to opener");
        picker = OpenPicker(dashboard, OutfitSlot.Base);
        ((Border)dashboard.FindName("PickerBackdrop")).RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = UIElement.MouseLeftButtonDownEvent }); Pump();
        Require(((ContentControl)dashboard.FindName("PickerHost")).Content is null && OutfitComposer.Slots.All(g => PickerSelection(dashboard, g) == before[g]),
            "Backdrop cancels picker without mutating selection");
        OpenPicker(dashboard, OutfitSlot.Base);
        ((Border)main.FindName("PhotoBackdrop")).RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = UIElement.MouseLeftButtonDownEvent }); Pump();
        Require(ReferenceEquals(((ContentControl)main.FindName("PhotoModalContent")).Content, dashboard) &&
            ((ContentControl)dashboard.FindName("PickerHost")).Content is null && OutfitComposer.Slots.All(g => PickerSelection(dashboard, g) == before[g]),
            "Outer backdrop dismisses only picker and preserves outfit draft");
        OpenPicker(dashboard, OutfitSlot.Base);
        Require(dashboard.TryDismissGarmentPicker() && !dashboard.TryDismissGarmentPicker() && OutfitComposer.Slots.All(g => PickerSelection(dashboard, g) == before[g]),
            "Outer host can dismiss only an active picker and preserve all choices");
        var alternative = expected.First(i => i.Id != before[OutfitSlot.Base]);
        picker = OpenPicker(dashboard, OutfitSlot.Base);
        alternative.Availability = Availability.Laundry; store.Save(alternative);
        ((RadioButton)picker.FindName("ManualCatalogButton")).IsChecked = true; Pump();
        Descendants<Button>(picker).Single(b => Equals(b.Content, "Elegir") && Equals(b.Tag, alternative.Id)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
        Require(OutfitComposer.Slots.All(g => PickerSelection(dashboard, g) == before[g]) && ((TextBlock)picker.FindName("ResultsText")).Text.Contains("ya no"),
            "Choosing rechecks local availability and leaves draft unchanged when the garment became unavailable");
        ((Button)picker.FindName("CancelButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
        picker = OpenPicker(dashboard, OutfitSlot.Base);
        Require(!Descendants<Button>(picker).Any(b => Equals(b.Content, "Elegir") && Equals(b.Tag, alternative.Id)),
            "Reopening picker excludes newly unavailable candidate without refreshing the draft");
        ((Button)picker.FindName("CancelButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
        alternative.Availability = Availability.Available; store.Save(alternative);
        PickerChoose(dashboard, OutfitSlot.Base, alternative.Id);
        Require(PickerSelection(dashboard, OutfitSlot.Base) == alternative.Id && OutfitComposer.Slots.Where(g => g != OutfitSlot.Base).All(g => PickerSelection(dashboard, g) == before[g]),
            "Explicit choose changes only the requested slot");
        PickerChoose(dashboard, OutfitSlot.Base, before[OutfitSlot.Base]!);
    }
}
