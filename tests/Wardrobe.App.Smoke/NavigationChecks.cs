using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Wardrobe.App;
using Wardrobe.Domain;
using Wardrobe.Persistence;

internal static partial class Program
{
    private static void NavigationChecks(MainWindow main, string sandbox, string data)
    {
        // La aplicación abre Hoy por defecto; esta batería comprueba el flujo específico del armario.
        Click(main, "HomeButton");
        var home = main.FindName("GalleryPage") as FrameworkElement;
        Require(home?.IsVisible == true && !((FrameworkElement)main.FindName("DetailPanel")).IsVisible,
            "Wardrobe starts directly with its full gallery without an automatic detail");
        var cards = main.FindName("FamilyNav") as ItemsControl;
        Require(cards is not null && cards.Items.Count >= 4, "Main wardrobe offers its four broad garment families");
        Render(main, Path.Combine(sandbox, "families-home.png"));
        Descendants<Button>(cards!).Single(b => Equals(b.Tag, CategoryGroup.Footwear)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
        var list = (ListBox)main.FindName("ItemsList");
        var categories = (Selector)main.FindName("CategoryFilter");
        Require(list.IsVisible && list.ActualWidth > 700 && !((FrameworkElement)main.FindName("DetailPanel")).IsVisible,
            "Family selection shows a wide central photo gallery");
        Require(list.Items.Count > 0 && list.Items.Cast<ItemRow>().All(i => GarmentTaxonomy.GroupFor(i.Item.Category) == CategoryGroup.Footwear),
            "Footwear family includes shoes and sneakers without unrelated clothes");
        list.SelectedIndex = 1; Pump();
        Require(list.IsVisible && !((FrameworkElement)main.FindName("DetailPanel")).IsVisible,
            "Moving gallery selection waits for explicit activation before opening details");
        var store = new WardrobeStore(Path.Combine(data, "wardrobe.db"));
        var actualTypes = store.GetAll().Where(i => GarmentTaxonomy.GroupFor(i.Category) == CategoryGroup.Footwear).Select(i => i.Category).Distinct().Count();
        Require(categories.Items.Count == actualTypes + 1, "Subtype chips contain only owned types plus All");
        categories.SelectedValue = "Zapatos"; Pump();
        Require(list.Items.Count > 0 && list.Items.Cast<ItemRow>().All(i => i.Item.Category == "Zapatos"), "Subtype chip narrows gallery to shoes");
        Render(main, Path.Combine(sandbox, "footwear-gallery.png"));
        list.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(main), 0, Key.Enter) { RoutedEvent = Keyboard.PreviewKeyDownEvent }); Pump();
        Require(((FrameworkElement)main.FindName("DetailPanel")).IsVisible && list.IsVisible, "Choosing a garment opens internal details while retaining gallery context");
        var selectedId = ((ItemRow)list.SelectedItem).Item.Id;
        Click(main, "BackToGalleryButton");
        Require(list.IsVisible && Equals(categories.SelectedValue, "Zapatos") && ((ItemRow)list.SelectedItem).Item.Id == selectedId,
            "Back to gallery retains subtype and garment selection");
        Click(main, "FamilyHomeButton");
        Require(home!.IsVisible && categories.SelectedValue is null, "Clear returns to all garments");
        ((TextBox)main.FindName("SearchBox")).Text = "zzzz-no-result"; Pump();
        Require(list.IsVisible && list.Items.Count == 0 && ((FrameworkElement)main.FindName("EmptyGalleryMessage")).IsVisible,
            "Search from home displays honest empty state in gallery");
        Click(main, "ClearFiltersButton");
        Click(main, "AllGarmentsButton");
        list.SelectedIndex = 0;
        list.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(main), 0, Key.Enter) { RoutedEvent = Keyboard.PreviewKeyDownEvent }); Pump();
        Require(((FrameworkElement)main.FindName("DetailPanel")).IsVisible, "All garments remains accessible with explicit detail selection");
        Require(main.FindName("HomeButton") is Button { IsVisible: true }, "Home shortcut is visible from garment details");
        Click(main, "HomeButton");
        Require(home.IsVisible && !((FrameworkElement)main.FindName("DetailPanel")).IsVisible, "Home shortcut returns directly to gallery");
        Click(main, "AllGarmentsButton");
        Click(main, "EditItemButton");
        var brand = (TextBox)main.FindName("BrandBox");
        var originalBrand = brand.Text;
        brand.Text = "Unsaved home test";
        Click(main, "EditorHomeButton");
        Require(((FrameworkElement)main.FindName("EditorDiscardBar")).IsVisible && ((FrameworkElement)main.FindName("EditorOverlay")).IsVisible,
            "Home asks before leaving a dirty editor");
        Click(main, "ContinueEditingButton");
        Click(main, "EditorCloseButton"); Click(main, "DiscardEditorButton");
        Require(!((FrameworkElement)main.FindName("EditorOverlay")).IsVisible, "Continue then explicit discard closes the editor without carrying pending navigation");
        Click(main, "EditItemButton"); brand.Text = "Discard home test";
        Click(main, "EditorHomeButton"); Click(main, "DiscardEditorButton");
        Require(home.IsVisible && store.GetById(((ItemRow)list.SelectedItem).Item.Id)!.Brand == originalBrand,
            "Discard then home keeps stored garment unchanged");
        Click(main, "AllGarmentsButton"); Click(main, "EditItemButton");
        brand.Text = "Saved home test";
        Click(main, "EditorHomeButton"); Click(main, "SaveButton");
        Require(home.IsVisible && store.GetById(((ItemRow)list.SelectedItem).Item.Id)!.Brand == "Saved home test",
            "Save then home persists changes before navigating");
        Click(main, "AllGarmentsButton"); Click(main, "EditItemButton");
        brand.Text = originalBrand; Click(main, "SaveButton");
    }
}
