using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Wardrobe.App;
using Wardrobe.Domain;
using Wardrobe.Persistence;

internal static partial class Program
{
    private static void OutfitCreationChecks(MainWindow main, string sandbox, string data)
    {
        var store = new WardrobeStore(Path.Combine(data, "wardrobe.db"));
        var host = (ContentControl)main.FindName("PhotoModalContent");
        Click(main, "CreateOutfitButton");
        var dashboard = (WardrobeDashboard)host.Content;
        Require(dashboard.FindName("CreateChoicePanel") is FrameworkElement { IsVisible: true },
            "Create outfit asks blank or chosen base before inferring any selected catalog garment");
        void Press(string name) { ((Button)dashboard.FindName(name)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump(); }
        Press("CreateBlankButton");
        Require(OutfitComposer.Slots.All(g => PickerSelection(dashboard, g) is null) &&
            !((Button)dashboard.FindName("SaveBuiltOutfitButton")).IsEnabled,
            "Blank creation has four empty slots and cannot save");
        var tabs = (TabControl)dashboard.FindName("Sections");
        var name = (TextBox)dashboard.FindName("BuilderNameBox");
        name.Text = "Borrador creación";
        var top = store.GetAll().First(i => i.Availability == Availability.Available && OutfitSlots.Resolve(i.Category) == OutfitSlot.Base && i.Photos.Count > 0);
        PickerChoose(dashboard, OutfitSlot.Base, top.Id);
        tabs.SelectedIndex = 1; Pump(); tabs.SelectedIndex = 0; Pump();
        Require(name.Text == "Borrador creación" && PickerSelection(dashboard, OutfitSlot.Base) == top.Id,
            "Switching saved outfits and editor preserves draft name and selections");
        var photo = Descendants<Button>((Panel)dashboard.FindName("BuilderSlots")).First(b => b.Tag is ItemRow && b.IsEnabled);
        photo.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
        WaitForPhoto(host);
        ((Button)((PhotoViewer)host.Content).FindName("CloseButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
        Require(ReferenceEquals(host.Content, dashboard) && name.Text == "Borrador creación" && PickerSelection(dashboard, OutfitSlot.Base) == top.Id,
            "Nested photo back preserves unsaved outfit");
        Press("NewOutfitButton");
        Require(((FrameworkElement)dashboard.FindName("OutfitDiscardBar")).IsVisible, "New outfit protects dirty draft");
        Press("ContinueOutfitButton");
        Require(name.Text == "Borrador creación" && PickerSelection(dashboard, OutfitSlot.Base) == top.Id, "Continue keeps draft");
        Press("CloseButton");
        Require(ReferenceEquals(host.Content, dashboard) && ((FrameworkElement)dashboard.FindName("OutfitDiscardBar")).IsVisible,
            "Closing dirty outfit asks before discarding");
        Press("ContinueOutfitButton");
        void Escape() { dashboard.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(main), 0, Key.Escape) { RoutedEvent = Keyboard.PreviewKeyDownEvent }); Pump(); }
        Escape();
        Require(((FrameworkElement)dashboard.FindName("OutfitDiscardBar")).IsVisible && ReferenceEquals(host.Content, dashboard), "Escape protects dirty outfit");
        Escape();
        Require(!((FrameworkElement)dashboard.FindName("OutfitDiscardBar")).IsVisible && name.Text == "Borrador creación", "Escape from discard continues editing");
        ((Border)main.FindName("PhotoBackdrop")).RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = UIElement.MouseLeftButtonDownEvent }); Pump();
        Require(((FrameworkElement)dashboard.FindName("OutfitDiscardBar")).IsVisible && ReferenceEquals(host.Content, dashboard), "Backdrop protects dirty outfit");
        Press("ContinueOutfitButton");
        OpenPicker(dashboard, OutfitSlot.Bottoms);
        main.Close(); Pump();
        Require(main.IsVisible && ((FrameworkElement)dashboard.FindName("OutfitDiscardBar")).IsVisible, "Window close from picker asks before discarding draft");
        Press("ContinueOutfitButton");
        Require(((ContentControl)dashboard.FindName("PickerHost")).Content is null && ((Grid)dashboard.FindName("DashboardContent")).IsEnabled,
            "Continue after window close returns to an enabled editor without orphaned picker");
        var oldWidth = main.Width; var oldHeight = main.Height;
        main.Width = 1100; main.Height = 700; Pump();
        var save = (Button)dashboard.FindName("SaveBuiltOutfitButton");
        var saveBottom = save.TranslatePoint(new Point(0, save.ActualHeight), dashboard).Y;
        Require(save.IsVisible && save.ActualHeight >= 30 && saveBottom <= dashboard.ActualHeight &&
            name.TranslatePoint(new Point(0, name.ActualHeight), dashboard).Y <= dashboard.ActualHeight,
            "Name and save footer fit inside dashboard at 1100x700");
        ((ScrollViewer)dashboard.FindName("BuilderScroll")).ScrollToEnd(); Pump();
        Require(Math.Abs(save.TranslatePoint(new Point(0, save.ActualHeight), dashboard).Y - saveBottom) < 1,
            "Scrolling outfit pieces does not move the save footer");
        Render(main, Path.Combine(sandbox, "outfit-create-1100x700.png"));
        ((ScrollViewer)dashboard.FindName("BuilderScroll")).ScrollToTop(); Pump();
        Render(main, Path.Combine(sandbox, "outfit-create-top-1100x700.png"));
        main.Width = oldWidth; main.Height = oldHeight; Pump();
        name.Text = "Creación explícita smoke"; Press("SaveBuiltOutfitButton");
        var saved = new WardrobeStore(Path.Combine(data, "wardrobe.db")).GetOutfits().Single(o => o.Name == name.Text);
        Require(saved.ItemIds.SequenceEqual(new[] { top.Id }), "Saving partial outfit persists exactly chosen garment without silent fills");
        Press("ViewMyOutfitsButton");
        Require(tabs.SelectedIndex == 1 && Descendants<TextBlock>((Panel)dashboard.FindName("FavoriteCards")).Any(t => t.Text == saved.Name),
            "Saved outfit is reachable in separate Mis outfits list");
        Press("CreateSavedOutfitButton"); Press("CreateFromGarmentButton");
        var picker = (UserControl)((ContentControl)dashboard.FindName("PickerHost")).Content;
        var expected = store.GetAll().Where(i => i.Availability == Availability.Available && OutfitComposer.Slots.Contains(OutfitSlots.Resolve(i.Category))).Select(i => i.Id).ToHashSet();
        Require(Descendants<Button>(picker).Where(b => Equals(b.Content, "Elegir")).Select(b => (string)b.Tag).ToHashSet().SetEquals(expected),
            "Base picker offers every available supported category");
        Descendants<Button>(picker).Single(b => Equals(b.Content, "Elegir") && Equals(b.Tag, top.Id)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
        var proposals = (Panel)dashboard.FindName("OutfitCards");
        var quickFilters = dashboard.FindName("ProposalQuickFilters") as Panel;
        Require(quickFilters is not null, "Proposal page exposes quick strategy filters");
        var proposalGroups = Descendants<Expander>(proposals).ToArray();
        Require(tabs.SelectedIndex == 4 && PickerSelection(dashboard, OutfitSlot.Base) == top.Id && !PickerButton(dashboard, OutfitSlot.Base).IsEnabled &&
            OutfitComposer.Slots.Where(g => g != OutfitSlot.Base).All(g => PickerSelection(dashboard, g) is null) &&
            proposalGroups.Length == 3 && Descendants<Button>(proposals).Any(b => Equals(b.Content, "Personalizar por piezas")),
            "Chosen base opens three guided outfit proposals while keeping only the base fixed");
        Require(proposalGroups.Single(group => Equals(group.Tag, PaletteIntent.Balanced)).IsExpanded &&
            proposalGroups.Where(group => !Equals(group.Tag, PaletteIntent.Balanced)).All(group => !group.IsExpanded),
            "Proposal browsing starts with the easy color strategy open and the other groups compact");
        var related = quickFilters!.Children.OfType<RadioButton>().Single(button => Equals(button.Tag, PaletteIntent.Related));
        related.IsChecked = true; Pump();
        Require(proposalGroups.Single(group => Equals(group.Tag, PaletteIntent.Related)).IsExpanded &&
            proposalGroups.Where(group => !Equals(group.Tag, PaletteIntent.Related)).All(group => !group.IsExpanded),
            "Quick color strategy selector focuses exactly one proposal group");
        var all = quickFilters.Children.OfType<RadioButton>().Single(button => Equals(button.Tag, "all"));
        all.IsChecked = true; Pump();
        Require(proposalGroups.All(group => group.IsExpanded), "All quick selector expands every proposal group for comparison");
        tabs.SelectedIndex = 0; Pump();
        photo = Descendants<Button>((Panel)dashboard.FindName("BuilderSlots")).First(b => b.Tag is ItemRow && b.IsEnabled);
        photo.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
        WaitForPhoto(host);
        main.Close(); Pump();
        Require(main.IsVisible && ReferenceEquals(host.Content, dashboard) && ((FrameworkElement)dashboard.FindName("OutfitDiscardBar")).IsVisible,
            "Window close from nested photo protects unsaved outfit");
        Press("ContinueOutfitButton");
        Press("NewOutfitButton"); Press("DiscardOutfitButton");
        Require(main.IsVisible && ((FrameworkElement)dashboard.FindName("CreateChoicePanel")).IsVisible,
            "Continue cancels pending window close; explicit new and discard opens fresh choice");
        Press("CreateBlankButton");
        Require(OutfitComposer.Slots.All(g => PickerSelection(dashboard, g) is null), "Reset then blank never reuses previous base");
        Press("CloseButton");
        if (((FrameworkElement)dashboard.FindName("OutfitDiscardBar")).IsVisible) Press("DiscardOutfitButton");
        Click(main, "DashboardButton");
        dashboard = (WardrobeDashboard)host.Content;
        Require(Descendants<TextBlock>((Panel)dashboard.FindName("FavoriteCards")).Any(t => t.Text == saved.Name), "Saved outfit survives closing and reopening list");
        Press("CloseButton"); store.DeleteOutfit(saved.Id);
    }

    private static void WaitForPhoto(ContentControl host)
    {
        var deadline = System.Diagnostics.Stopwatch.StartNew();
        while (host.Content is not PhotoViewer && deadline.Elapsed < TimeSpan.FromSeconds(15)) { Pump(); Thread.Sleep(10); }
        Require(host.Content is PhotoViewer, "Explicit early photo click prepares the photo and opens the nested viewer");
    }
}
