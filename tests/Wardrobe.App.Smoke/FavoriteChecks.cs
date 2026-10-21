using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Wardrobe.App;
using Wardrobe.Domain;
using Wardrobe.Persistence;

internal static partial class Program
{
    private static void FavoriteChecks(MainWindow main, string sandbox, string data)
    {
        Click(main, "SideNavArmarioButton");
        Require(main.FindName("FavoriteItemsButton") is Button { IsVisible: true }, "Favorite garments are reachable in the gallery toolbar");
        Click(main,"AllGarmentsButton");
        var list=(ListBox)main.FindName("ItemsList");
        var row=(ItemRow)list.Items[0];
        var count=list.Items.Count;
        var card=Descendants<Button>(list).First(b=>Equals(b.Tag,row.Item.Id));
        card.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(main),0,Key.Enter){RoutedEvent=Keyboard.PreviewKeyDownEvent}); Pump();
        Require(list.IsVisible,"Enter on favorite action does not navigate into garment details");
        card.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice,0,MouseButton.Left){RoutedEvent=UIElement.PreviewMouseLeftButtonUpEvent}); Pump();
        Require(list.IsVisible,"Clicking a star does not activate the surrounding garment card");
        card.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
        Require(list.IsVisible && !((FrameworkElement)main.FindName("DetailPanel")).IsVisible,
            "Starring a gallery card does not open details");
        Click(main,"FavoriteItemsButton");
        Require(list.Items.Count==1 && ((ItemRow)list.Items[0]).Item.Id==row.Item.Id,"Favorites gallery shows the starred garment without duplicates");
        Render(main,Path.Combine(sandbox,"favorite-gallery.png"));
        list.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(main),0,Key.Enter){RoutedEvent=Keyboard.PreviewKeyDownEvent}); Pump();
        Click(main,"ItemFavoriteButton");
        Require(list.Items.Count==0 && ((FrameworkElement)main.FindName("EmptyGalleryMessage")).IsVisible,
            "Removing last favorite shows an honest empty gallery");
        Click(main,"AllGarmentsButton");
        Require(list.Items.Count==count,"Removing favorite never removes garment");
        list.SelectedIndex=0;
        list.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(main),0,Key.Enter){RoutedEvent=Keyboard.PreviewKeyDownEvent}); Pump();
        Click(main,"ItemFavoriteButton");
        Click(main,"OutfitsButton");
        var dashboard=(WardrobeDashboard)((ContentControl)main.FindName("PhotoModalContent")).Content;
        var group=OutfitSlots.Resolve(row.Item.Category);
        var pin=Descendants<CheckBox>((Panel)dashboard.FindName("BuilderSlots")).Single(c=>Equals(c.Tag,group) && c.Name != "ChangePieceChoice");
        pin.IsChecked=false; pin.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
        var picker=OpenPicker(dashboard,group);
        var filter=picker.FindName("FavoriteOnlyFilter") as CheckBox;
        Require(filter is not null,"Outfit picker exposes favorite garments filter");
        filter!.IsChecked=true; Pump();
        var choices=Descendants<Button>(picker).Where(b=>Equals(b.Content,"Elegir")).ToArray();
        Require(choices.Length==1 && Equals(choices[0].Tag,row.Item.Id),"Picker favorites filter only includes available favorites for its slot");
        Render(main,Path.Combine(sandbox,"favorite-picker.png"));
        ((Button)picker.FindName("CancelButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
        ((Button)dashboard.FindName("CloseButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
        if (((FrameworkElement)dashboard.FindName("OutfitDiscardBar")).IsVisible)
        { ((Button)dashboard.FindName("DiscardOutfitButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump(); }
        Click(main,"ItemFavoriteButton");
    }
}
