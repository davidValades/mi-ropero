using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace Wardrobe.App;

public partial class WardrobeDashboard
{
    private void ShowGarmentPicker(GarmentPicker picker, Button opener)
    {
        _pickerOpener = opener;
        PickerDraftName.Text = BuilderNameBox.Text;
        var items = _composer?.Build().Items;
        PickerCompositionHost.Content = items is { Count: > 0 }
            ? PickerComposition(items)
            : Label("Elige una primera prenda para empezar.", 16);
        DashboardContent.IsEnabled = false;
        PickerHost.Content = picker;
        PickerOverlay.Visibility = Visibility.Visible;
        UpdatePickerLayout();
    }

    private Panel PickerComposition(IReadOnlyList<Wardrobe.Domain.ClothingItem> items)
    {
        var grid = new UniformGrid { Columns = items.Count > 4 ? 3 : items.Count == 1 ? 1 : 2, VerticalAlignment = VerticalAlignment.Top };
        foreach (var item in items)
        {
            var body = Card(grid);
            ((FrameworkElement)body.Parent).Margin = new Thickness(4);
            ((FrameworkElement)body.Parent).MaxWidth = 220;
            ((FrameworkElement)body.Parent).VerticalAlignment = VerticalAlignment.Top;
            body.Children.Add(Label(item.Category, 14, true));
            var strip = (UniformGrid)PhotoStrip([item], compact: true);
            strip.Columns = 1;
            foreach (var button in DescendantPhotoButtons(strip)) button.Height = 140;
            body.Children.Add(strip);
            body.Children.Add(Label(string.IsNullOrWhiteSpace(item.Brand) ? item.Id : item.Brand, 12));
        }
        return grid;
    }

    private Panel PickerPhoto(Wardrobe.Domain.ClothingItem item)
    {
        var strip = (UniformGrid)PhotoStrip([item], compact: true);
        strip.Columns = 1;
        foreach (var button in DescendantPhotoButtons(strip)) button.Height = 140;
        return strip;
    }

    private static IEnumerable<Button> DescendantPhotoButtons(Panel strip) =>
        strip.Children.OfType<Panel>().SelectMany(column => column.Children.OfType<Button>());

    private void PickerLayout_SizeChanged(object sender, SizeChangedEventArgs e) => UpdatePickerLayout();

    private void UpdatePickerLayout()
    {
        // Resize the existing selector: replacing it would lose filters, focus and scroll.
        if (PickerOverlay is null) return;
        var picker = PickerHost.Content as GarmentPicker;
        var split = picker is not null && ActualWidth >= 1000 && ActualHeight >= 650;
        // Transfer focus before collapsing the composition. In split mode both panes
        // belong to the dashboard's keyboard cycle; in overlay mode only the picker does.
        if (!split && PickerCompositionPanel.IsKeyboardFocusWithin) picker?.FocusSearch();
        var navigation = split ? KeyboardNavigationMode.Continue : KeyboardNavigationMode.Cycle;
        KeyboardNavigation.SetTabNavigation(PickerOverlay, navigation);
        KeyboardNavigation.SetControlTabNavigation(PickerOverlay, navigation);
        if (picker is not null)
        {
            KeyboardNavigation.SetTabNavigation(picker, navigation);
            KeyboardNavigation.SetControlTabNavigation(picker, navigation);
        }
        PickerColumn.Width = new GridLength(split ? Math.Clamp(ActualWidth * .5, 500, 620) : 0);
        Grid.SetColumn(PickerOverlay, split ? 1 : 0);
        Grid.SetColumnSpan(PickerOverlay, split ? 1 : 2);
        PickerCompositionPanel.Visibility = split ? Visibility.Visible : Visibility.Collapsed;
        DashboardContent.Visibility = split ? Visibility.Hidden : Visibility.Visible;
        PickerBackdrop.Visibility = split ? Visibility.Collapsed : Visibility.Visible;
        PickerSurface.Margin = split ? new Thickness(0, 22, 22, 22) : new Thickness(28);
    }
}
