using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Wardrobe.App;

internal static partial class Program
{
    private static void ChromeChecks(MainWindow main, string sandbox, string data)
    {
        Require(main.Icon is not null, "Mi Ropero identifies itself with its own window icon");

        var toggle = main.FindName("SidebarToggleButton") as Button;
        var sidebar = main.FindName("SidebarPanel") as FrameworkElement;
        var compactSidebar = main.FindName("CompactSidebarContent") as FrameworkElement;
        var home = main.FindName("GalleryPage") as FrameworkElement;
        Require(toggle is not null && sidebar is not null && compactSidebar is not null && home is not null,
            "Sidebar exposes an always reachable collapse control");

        var layout = main.FindName("CatalogLayout") as Grid;
        var splitter = main.FindName("SidebarResizeHandle") as GridSplitter;
        var sidebarColumn = main.FindName("SidebarColumn") as ColumnDefinition;
        Require(layout is not null && splitter is not null && sidebarColumn is not null &&
            ReferenceEquals(VisualTreeHelper.GetParent(splitter), layout),
            "Sidebar drag handle directly resizes the catalog columns");

        sidebarColumn!.Width = new GridLength(680);
        main.UpdateLayout();
        splitter!.RaiseEvent(new DragCompletedEventArgs(0, 0, false) { RoutedEvent = Thumb.DragCompletedEvent });
        Pump();
        Require(sidebarColumn.ActualWidth >= 675,
            "Sidebar preserves a deliberately wide personal layout");

        Click(main, "HomeButton");
        Pump();
        var expandedWidth = home!.ActualWidth;
        toggle!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Pump();
        Require(sidebar!.Visibility == Visibility.Visible && compactSidebar!.Visibility == Visibility.Visible && sidebarColumn.ActualWidth <= 65 && home.ActualWidth > expandedWidth,
            $"Collapsing sidebar retains a compact rail and gives its space to the garment area (sidebar {sidebar.Visibility}; {expandedWidth:F0}px to {home.ActualWidth:F0}px)");
        Render(main, Path.Combine(sandbox, "sidebar-collapsed.png"));

        var reopened = new MainWindow { Left = -10000, Top = -10000 };
        reopened.Show();
        Pump();
        Require((reopened.FindName("CompactSidebarContent") as FrameworkElement)?.Visibility == Visibility.Visible,
            "Compact sidebar preference survives reopening Mi Ropero");
        reopened.Close();

        toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Pump();
        Require(sidebar!.Visibility == Visibility.Visible && compactSidebar!.Visibility == Visibility.Collapsed && home!.ActualWidth < expandedWidth + 1,
            "Expanding sidebar restores navigation without losing the main view");

        var color = main.FindName("ColorFilter") as ComboBox;
        Require(color is not null, "Catalog keeps a color selector");
        Click(main, "CatalogFiltersButton");
        Descendants<Expander>(main).First().IsExpanded = true;
        Pump();
        Require(color!.SelectedItem is FeatureOption { Label: "Todos los colores" },
            "Closed dropdown keeps its selected color label");
        color!.IsDropDownOpen = true;
        Pump();
        var popup = color.Template.FindName("PART_Popup", color) as Popup;
        var trigger = color.Template.FindName("DropDownToggle", color) as ToggleButton;
        Require(popup?.PlacementTarget == trigger,
            "Dropdown opens directly below the selector the user chose");
        Require(color.MinHeight >= 38 && color.Padding.Left >= 8 && color.BorderThickness.Left <= 1,
            "Dropdown uses the same rounded minimal surface as the rest of the app");
        color.IsDropDownOpen = false;
        Render(main, Path.Combine(sandbox, "sidebar-expanded.png"));
    }
}
