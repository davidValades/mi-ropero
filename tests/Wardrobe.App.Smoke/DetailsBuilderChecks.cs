using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using Wardrobe.App;
using Wardrobe.Persistence;
using Wardrobe.Domain;

internal static partial class Program
{
    private static void DetailsChecks(MainWindow main, string sandbox, string data)
    {
        var list = (ListBox)main.FindName("ItemsList");
        var id = ((ItemRow)list.SelectedItem).Item.Id;
        var store = new WardrobeStore(Path.Combine(data, "wardrobe.db"));
        var initial = JsonSerializer.Serialize(store.GetById(id));
        Click(main, "EditItemButton");
        var size = main.FindName("SizeBox") as TextBox;
        var materials = main.FindName("MaterialsBox") as TextBox;
        var fit = main.FindName("FitBox") as TextBox;
        Require(size is not null && materials is not null && fit is not null, "Garment editor exposes size, fabric and fit");
        Require(size!.Text == (store.GetById(id)!.Size ?? ""), "Editor loads existing stored size");
        size.Text = "42 EU"; materials!.Text = "Algodón"; fit!.Text = "Recto";
        Click(main, "EditorCloseButton");
        Require(((FrameworkElement)main.FindName("EditorDiscardBar")).IsVisible, "New detail fields participate in unsaved-change warning");
        Click(main, "DiscardEditorButton");
        Require(JsonSerializer.Serialize(store.GetById(id)) == initial, "Discarding garment details leaves database unchanged");
        Click(main, "EditItemButton");
        size.Text = "42 EU"; materials.Text = "Algodón"; fit.Text = "Recto";
        Click(main, "SaveButton");
        var saved = store.GetById(id)!;
        Require(saved.Size == "42 EU" && saved.Materials == "Algodón", "Size and fabric persist after saving");
        var facts = ((TextBlock)main.FindName("ItemFacts")).Text;
        Require(facts.Contains("42 EU") && facts.Contains("Algodón") && facts.Contains("Recto"), "Daily garment summary displays saved size, fabric and fit");
        Click(main, "EditItemButton");
        Require(fit.Text == "Recto", "Fit survives reopening the garment editor");
        size.BringIntoView(); Pump(); Render(main, Path.Combine(sandbox, "complete-details.png"));
        size.Text = " "; materials.Text = " "; fit.Text = " "; Click(main, "SaveButton");
        Require(store.GetById(id)!.Size is null && store.GetById(id)!.Materials is null, "Clearing optional details persists unknown instead of invented values");
        Click(main, "EditItemButton"); Require(fit.Text == "", "Cleared fit reopens blank"); Click(main, "EditorCloseButton");
    }

    private static void BuilderChecks(MainWindow main, string sandbox, string data)
    {
        var store = new WardrobeStore(Path.Combine(data, "wardrobe.db"));
        var searchFixture = ClothingItem.Create("TP001", "Camisa");
        searchFixture.Brand = "Marca del selector"; searchFixture.Model = "Modelo exclusivo selector"; searchFixture.Colors = "Azul";
        store.Save(searchFixture);
        var unavailableFixture = ClothingItem.Create("TP002", "Camisa");
        unavailableFixture.Availability = Availability.Laundry; store.Save(unavailableFixture);
        var selected = ((ItemRow)((ListBox)main.FindName("ItemsList")).SelectedItem).Item;
        Click(main, "OutfitsButton");
        var dashboard = (WardrobeDashboard)((ContentControl)main.FindName("PhotoModalContent")).Content;
        var slots = dashboard.FindName("BuilderSlots") as Panel;
        ((TabControl)dashboard.FindName("Sections")).SelectedIndex = 4; Pump();
        var proposals = (Panel)dashboard.FindName("OutfitCards");
        Require(Descendants<Button>(proposals).Any(b => Equals(b.Content, "Personalizar por piezas")),
            "Color proposals can be loaded into the piece builder");
        Require(new[] { "Fácil y equilibrada", "Tonal y análoga", "Contraste medido" }.All(name => Descendants<TextBlock>(proposals).Any(t => t.Text.StartsWith(name))),
            "Three visual color styles are explained in the proposals");
        var firstProposal = Descendants<Border>(proposals).First(border =>
            Descendants<Button>(border).Any(button => Equals(button.Content, "Personalizar por piezas")));
        Render(main, Path.Combine(sandbox, "styled-proposals.png"));
        var expectedIds = Descendants<Button>(firstProposal).Where(b => b.Tag is ItemRow).Select(b => ((ItemRow)b.Tag).Item.Id).ToHashSet();
        Descendants<Button>(firstProposal).Single(b => Equals(b.Content, "Personalizar por piezas")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
        Require(OutfitComposer.Slots.Select(g => PickerSelection(dashboard,g)).OfType<string>().ToHashSet().SetEquals(expectedIds),
            "Personalize loads exactly the pictured proposal without adding clothes");
        Require(slots is not null, "Outfit dashboard exposes a piece-by-piece builder");
        Require(Descendants<Button>(slots!).Any(b => Equals(b.Content, "Elegir prenda")),
            "Builder opens a visual garment picker instead of long garment lists");
        Button Pick(OutfitSlot group) => PickerButton(dashboard, group);
        CheckBox Pin(OutfitSlot group) => Descendants<CheckBox>(slots!).Single(c => Equals(c.Tag, group) && c.Name != "ChangePieceChoice");
        void SetPin(OutfitSlot group, bool value)
        { var pin = Pin(group); pin.IsChecked = value; pin.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump(); }
        Require(PickerSelection(dashboard, OutfitSlot.Base) == selected.Id && Pin(OutfitSlot.Base).IsChecked == true,
            "Builder keeps the selected garment as its initially fixed piece");
        var firstPhoto = Descendants<AsyncPhoto>(slots!).FirstOrDefault();
        firstPhoto?.BringIntoView(); Pump();
        var photoTimer = System.Diagnostics.Stopwatch.StartNew();
        while (!Descendants<System.Windows.Controls.Image>(slots!).Any(i => i.Source is not null) && photoTimer.Elapsed < TimeSpan.FromSeconds(15)) { Pump(); Thread.Sleep(10); }
        Require(Descendants<System.Windows.Controls.Image>(slots!).Any(i => i.Source is not null), "Builder displays garment photos");
        ((TextBox)dashboard.FindName("BuilderNameBox")).Text = "Borrador sin perder";
        Pick(OutfitSlot.Bottoms).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
        var visualPicker = (ContentControl)dashboard.FindName("PickerHost");
        ((UIElement)visualPicker.Content).RaiseEvent(new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice,
            PresentationSource.FromVisual(main), 0, System.Windows.Input.Key.Escape) { RoutedEvent = System.Windows.Input.Keyboard.PreviewKeyDownEvent }); Pump();
        Require(ReferenceEquals(((ContentControl)main.FindName("PhotoModalContent")).Content, dashboard) && visualPicker.Content is null &&
            ((TextBox)dashboard.FindName("BuilderNameBox")).Text == "Borrador sin perder", "Escape dismisses open picker without losing outfit draft");
        var pants = store.GetAll().First(i => OutfitSlots.Resolve(i.Category) == OutfitSlot.Bottoms && i.Availability == Availability.Available);
        var shoes = store.GetAll().First(i => OutfitSlots.Resolve(i.Category) == OutfitSlot.Footwear && i.Availability == Availability.Available);
        PickerChoose(dashboard, OutfitSlot.Bottoms, pants.Id); SetPin(OutfitSlot.Bottoms, true);
        PickerChoose(dashboard, OutfitSlot.Footwear, shoes.Id); SetPin(OutfitSlot.Footwear, true);
        Require(!Pick(OutfitSlot.Bottoms).IsEnabled && !Descendants<Button>(slots!).Single(b => Equals(b.Tag, OutfitSlot.Bottoms) && Equals(b.Content, "Cambiar esta pieza")).IsEnabled,
            "Locked slot disables visual choosing and changing");
        SetPin(OutfitSlot.Base, false);
        var changeTop = Descendants<CheckBox>(slots!).Single(c => c.Name == "ChangePieceChoice" && Equals(c.Tag, OutfitSlot.Base));
        changeTop.IsChecked = true; changeTop.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
        ((Button)dashboard.FindName("ShufflePiecesButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
        Require(PickerSelection(dashboard, OutfitSlot.Bottoms) == pants.Id && PickerSelection(dashboard, OutfitSlot.Footwear) == shoes.Id,
            "Changing unlocked pieces preserves fixed trousers and footwear");
        Require(!changeTop.IsEnabled && PickerSelection(dashboard, OutfitSlot.Base) == selected.Id,
            "Garment-context shuffle preserves its reference garment even when a legacy pin is cleared");
        Descendants<Button>(slots!).Single(b => Equals(b.Tag, OutfitSlot.Outerwear) && Equals(b.Content, "Sin chaqueta")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
        var chosenTop = PickerSelection(dashboard, OutfitSlot.Base)!;
        PickerChecks(main, dashboard, store, sandbox);
        ((TextBox)dashboard.FindName("BuilderNameBox")).Text = "Conjunto manual de prueba";
        ((Button)dashboard.FindName("SaveBuiltOutfitButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
        var favorite = store.GetOutfits().Single(f => f.Name == "Conjunto manual de prueba");
        Require(favorite.ItemIds.ToHashSet().SetEquals(new[] { chosenTop, pants.Id, shoes.Id }), "Favorite saves exactly the chosen pieces, without optional jacket");
        Render(main, Path.Combine(sandbox, "outfit-builder.png"));
        var photo = Descendants<Button>(slots!).First(b => b.Tag is ItemRow);
        photo.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
        WaitForPhoto((ContentControl)main.FindName("PhotoModalContent"));
        var viewer = (PhotoViewer)((ContentControl)main.FindName("PhotoModalContent")).Content;
        ((Button)viewer.FindName("CloseButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
        Require(ReferenceEquals(((ContentControl)main.FindName("PhotoModalContent")).Content, dashboard) && Pin(OutfitSlot.Bottoms).IsChecked == true,
            "Closing builder photo preserves piece choices and fixed state");
        var before = store.GetOutfits().Count;
        var stale = store.GetById(shoes.Id)!; stale.Availability = Availability.Laundry; store.Save(stale);
        ((TextBox)dashboard.FindName("BuilderNameBox")).Text = "No guardar obsoleto";
        ((Button)dashboard.FindName("SaveBuiltOutfitButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
        Require(store.GetOutfits().Count == before && ((TextBlock)dashboard.FindName("PanelStatus")).Text.Contains("no"),
            "Saving rechecks availability and rejects a stale unavailable piece");
        stale.Availability = Availability.Available; store.Save(stale); store.DeleteOutfit(favorite.Id);
        ((Button)dashboard.FindName("CloseButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
        ((Button)dashboard.FindName("DiscardOutfitButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
        BuilderRestoreChecks(main, store);
        store.Delete("TP001"); store.Delete("TP002");
    }

    private static void BuilderRestoreChecks(MainWindow main, WardrobeStore store)
    {
        var restore = ClothingItem.Create("TB001", "Chaqueta"); store.Save(restore); store.Trash(restore.Id);
        ((RadioButton)main.FindName("ManageModeButton")).IsChecked = true; Pump(); Click(main, "MaintenanceButton");
        var dashboard = (WardrobeDashboard)((ContentControl)main.FindName("PhotoModalContent")).Content;
        var sections = (TabControl)dashboard.FindName("Sections"); sections.SelectedIndex = 0; Pump();
        ((TextBox)dashboard.FindName("BuilderNameBox")).Text = "Conservar al restaurar";
        var slots = (Panel)dashboard.FindName("BuilderSlots");
        PickerChoose(dashboard, OutfitSlot.Footwear, store.GetAll().First(i => OutfitSlots.Resolve(i.Category) == OutfitSlot.Footwear && i.Availability == Availability.Available).Id);
        var selected = OutfitComposer.Slots.ToDictionary(g => g, g => PickerSelection(dashboard, g));
        var pin = Descendants<CheckBox>(slots).Single(c => Equals(c.Tag, OutfitSlot.Footwear) && c.Name != "ChangePieceChoice");
        pin.IsChecked = true; pin.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
        sections.SelectedIndex = 3; Pump();
        var card = ((Panel)dashboard.FindName("TrashCards")).Children.OfType<Border>().Single(b => Descendants<TextBlock>(b).Any(t => t.Text.Contains("TB001")));
        Descendants<Button>(card).Single(b => Equals(b.Content, "Restaurar")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
        sections.SelectedIndex = 0; Pump();
        Require(((TextBox)dashboard.FindName("BuilderNameBox")).Text == "Conservar al restaurar" &&
            OutfitComposer.Slots.All(g => PickerSelection(dashboard, g) == selected[g]) &&
            Descendants<CheckBox>(slots).Single(c => Equals(c.Tag, OutfitSlot.Footwear) && c.Name != "ChangePieceChoice").IsChecked == true,
            "Restoring a garment preserves builder name, selected pieces and locks");
        PickerButton(dashboard, OutfitSlot.Outerwear).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
        var jackets = (UserControl)((ContentControl)dashboard.FindName("PickerHost")).Content;
        ((RadioButton)jackets.FindName("ManualCatalogButton")).IsChecked = true; Pump();
        Require(Descendants<Button>(jackets).Any(c => Equals(c.Tag, "TB001")), "Restored garment is available in the manual catalogue without requiring invented color or style");
        ((Button)jackets.FindName("CancelButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
        store.Delete("TB001");
        ((Button)dashboard.FindName("CloseButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
        ((Button)dashboard.FindName("DiscardOutfitButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
        ((RadioButton)main.FindName("WardrobeModeButton")).IsChecked = true; Pump();
    }
}
