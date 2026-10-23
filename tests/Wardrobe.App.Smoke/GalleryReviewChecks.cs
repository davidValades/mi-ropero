using System.IO;
using System.Windows;
using System.Windows.Controls;
using Wardrobe.App;

internal static partial class Program
{
    private static void GalleryReviewChecks(MainWindow main, string output)
    {
        Console.WriteLine($"Initial detail tabs: {((RadioButton)main.FindName("GarmentInformationTab")).IsChecked}/{((RadioButton)main.FindName("GarmentOutfitTab")).IsChecked}/{((RadioButton)main.FindName("GarmentActivityTab")).IsChecked}");
        Click(main, "SideNavArmarioButton");
        var list = (ListBox)main.FindName("ItemsList");
        Require(list.IsVisible && !((FrameworkElement)main.FindName("FamilyHome")).IsVisible, "Armario opens all garments without an intermediate family screen");
        foreach (var width in new[] { 1024, 1280, 1440 })
        {
            main.MinWidth = width; main.Width = width; main.MinHeight = 800; main.Height = 800; Pump();
            var deadline = System.Diagnostics.Stopwatch.StartNew();
            var target = width == 1024 ? 8 : width == 1280 ? 10 : 12;
            while (deadline.ElapsedMilliseconds < 20000 && Descendants<AsyncPhoto>(list).Count(p => p.Source is not null) < target) { Pump(); Thread.Sleep(10); }
            var panel = Descendants<VirtualizingGalleryPanel>(list).Single();
            Console.WriteLine($"Actual {width}: {main.ActualWidth} window / {panel.ViewportWidth} viewport / {panel.Columns} columns / {Descendants<AsyncPhoto>(list).Count(p => p.Source is not null)} loaded photos in {deadline.ElapsedMilliseconds}ms");
            Require(panel.Columns >= (width == 1024 ? 4 : width == 1280 ? 5 : 6), $"Real gallery has enough columns at {width}");
            Require(Descendants<AsyncPhoto>(list).Any(p => p.Source is not null), "Real existing garment photos load asynchronously");
            Render(main, Path.Combine(output, $"gallery-native-{width}.png"));
        }
        var selected = (ItemRow)list.SelectedItem;
        var offset = Descendants<VirtualizingGalleryPanel>(list).Single().VerticalOffset;
        list.RaiseEvent(new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice,
            PresentationSource.FromVisual(main), 0, System.Windows.Input.Key.Enter) { RoutedEvent = System.Windows.Input.Keyboard.PreviewKeyDownEvent }); Pump();
        Require(list.IsVisible && ((FrameworkElement)main.FindName("DetailPanel")).IsVisible, "Detail opens internally with the gallery retained behind it");
        Console.WriteLine($"Detail info checked {((RadioButton)main.FindName("GarmentInformationTab")).IsChecked}; info visible {((FrameworkElement)main.FindName("GarmentInformationContent")).IsVisible}");
        Require(((FrameworkElement)main.FindName("GarmentInformationContent")).IsVisible &&
            ((FrameworkElement)main.FindName("DetailFactsGrid")).ActualHeight > 0 &&
            !string.IsNullOrWhiteSpace(((TextBlock)main.FindName("DetailAvailabilityValue")).Text),
            "Opening a garment immediately displays its information, not an empty tab");
        ((Expander)main.FindName("DetailMoreInfo")).IsExpanded = true; Pump();
        Require(((TextBlock)main.FindName("ItemFacts")).IsVisible && ((TextBlock)main.FindName("ItemFacts")).ActualHeight > 0 &&
            ((TextBlock)main.FindName("ItemFacts")).Text.Contains("Talla: " + (selected.Item.Size ?? "sin indicar"), StringComparison.Ordinal) &&
            ((TextBlock)main.FindName("ItemFacts")).Text.Contains("Tejido / composición: " + (selected.Item.Materials ?? "sin indicar"), StringComparison.Ordinal),
            "ExpandedGarmentInformationRetainsTheSelectedGarmentsCompleteFacts");
        Render(main, Path.Combine(output, "gallery-native-detail.png"));
        Click(main, "BackToGalleryButton");
        Require(ReferenceEquals(list.SelectedItem, selected) && Math.Abs(Descendants<VirtualizingGalleryPanel>(list).Single().VerticalOffset - offset) < 1,
            "Closing detail preserves garment selection and exact gallery scroll");
        var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
        var photosRoot = (string)typeof(MainWindow).GetField("_photosRoot", flags)!.GetValue(main)!;
        var queuedRow = new ItemRow(selected.Item, photosRoot, false);
        var photoGate = (SemaphoreSlim)typeof(ItemRow).GetField("PreparationSlot", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.GetValue(null)!;
        Require(photoGate.Wait(TimeSpan.FromSeconds(5)), "Photo-open navigation race barrier acquired");
        try
        {
            typeof(MainWindow).GetMethod("OpenPhotos", flags)!.Invoke(main, [queuedRow, null]);
            Click(main, "SideNavArmarioButton");
        }
        finally { photoGate.Release(); }
        AwaitToday(queuedRow.RefreshPhotoPresentationAsync()); Pump();
        Require(((FrameworkElement)main.FindName("PhotoOverlay")).Visibility == Visibility.Collapsed,
            "A photo clicked before preparation does not open after its section has been abandoned");
        ((TextBox)main.FindName("SearchBox")).Text = "zzzz-no-result"; Pump();
        Require(list.Items.Count == 0 && ((FrameworkElement)main.FindName("EmptyGalleryMessage")).IsVisible, "Visible search gives a clear empty state");
        Click(main, "ClearFiltersButton");
        list.SelectedIndex = 0; list.ScrollIntoView(list.SelectedItem); list.UpdateLayout();
        var oldContainer = (ListBoxItem)list.ItemContainerGenerator.ContainerFromIndex(0); oldContainer.Focus();
        oldContainer.RaiseEvent(new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice,
            PresentationSource.FromVisual(main), 0, System.Windows.Input.Key.Right) { RoutedEvent = System.Windows.Input.Keyboard.PreviewKeyDownEvent }); Pump();
        Require(list.SelectedIndex == 1 && list.ItemContainerGenerator.ContainerFromIndex(1) is ListBoxItem { IsKeyboardFocusWithin: true },
            "Arrow navigation moves keyboard focus together with selected garment");
        ((ComboBox)main.FindName("GalleryDensityBox")).SelectedIndex = 2; Pump();
        Require(Descendants<VirtualizingGalleryPanel>(list).Single().Columns < 6, "Photo size control reflows the real gallery");
        CaptureDailyScreens(main, output);
        Console.WriteLine("PASS: Native gallery review. Renders: " + output);
    }

    private static void CaptureDailyScreens(MainWindow main, string output)
    {
        main.Width = 1440; main.Height = 900;
        Click(main, "TodayButton");
        var today = (TodayView)((ContentControl)main.FindName("TodayHost")).Content;
        var controller = (Wardrobe.App.Today.DesktopTodayController)typeof(TodayView).GetField("_controller", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(today)!;
        var timer = System.Diagnostics.Stopwatch.StartNew();
        while ((controller.IsBusy || controller.Status is null && controller.Proposals.Count == 0) && timer.Elapsed < TimeSpan.FromSeconds(30)) { Pump(); Thread.Sleep(10); }
        WaitForVisiblePhotos(today); Render(main, Path.Combine(output, "today-native.png"));
        Click(main, "SettingsNavigationButton"); Render(main, Path.Combine(output, "settings-native.png"));
        ((TabControl)main.FindName("SettingsSections")).SelectedIndex = 2; Pump();
        WaitForVisiblePhotos((FrameworkElement)main.FindName("StartupSettings")); Render(main, Path.Combine(output, "settings-pending-native.png"));
        Click(main, "SideNavArmarioButton"); Click(main, "DashboardButton");
        var dashboard = (WardrobeDashboard)((ContentControl)main.FindName("PhotoModalContent")).Content;
        WaitForVisiblePhotos(dashboard); Render(main, Path.Combine(output, "outfits-native.png"));
        ((Button)dashboard.FindName("CreateSavedOutfitButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
        ((Button)dashboard.FindName("CreateBlankButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
        var store = (Wardrobe.Persistence.WardrobeStore)typeof(MainWindow).GetField("_store", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(main)!;
        var available = store.GetAll().Where(item => item.Availability == Wardrobe.Domain.Availability.Available).ToArray();
        foreach (var slot in new[] { Wardrobe.Domain.OutfitSlot.Base, Wardrobe.Domain.OutfitSlot.Bottoms, Wardrobe.Domain.OutfitSlot.Footwear })
        {
            var item = available.FirstOrDefault(item => Wardrobe.Domain.OutfitSlots.Resolve(item.Category) == slot);
            if (item is not null) PickerChoose(dashboard, slot, item.Id);
        }
        ((TextBox)dashboard.FindName("BuilderNameBox")).Text = "Mi outfit de hoy";
        var picker = OpenPicker(dashboard, Wardrobe.Domain.OutfitSlot.Bottoms);
        Require(((FrameworkElement)dashboard.FindName("PickerCompositionPanel")).IsVisible, "RealDesktopHostShowsTheSplitComposer");
        WaitForVisiblePhotos(dashboard); Render(main, Path.Combine(output, "composer-native.png"));
        var before = Wardrobe.Domain.OutfitComposer.Slots.ToDictionary(slot => slot, slot => PickerSelection(dashboard, slot));
        Descendants<Button>((FrameworkElement)dashboard.FindName("PickerCompositionPanel")).First(b => b.Tag is ItemRow && b.IsEnabled).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
        WaitForPhoto((ContentControl)main.FindName("PhotoModalContent"));
        var viewer = (PhotoViewer)((ContentControl)main.FindName("PhotoModalContent")).Content;
        main.MinWidth = 780; main.Width = 820; Pump();
        ((Button)viewer.FindName("CloseButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
        Require(ReferenceEquals(((ContentControl)dashboard.FindName("PickerHost")).Content, picker) && picker.IsKeyboardFocusWithin &&
            !((FrameworkElement)dashboard.FindName("PickerCompositionPanel")).IsVisible && before.All(pair => PickerSelection(dashboard, pair.Key) == pair.Value),
            "CompositionPhotoReturnsToTheSameDraftAndNarrowPickerAfterResizing");
        main.Width = 1440; Pump();
        ((Button)picker.FindName("CancelButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
        ((Button)dashboard.FindName("CloseButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
        if (((FrameworkElement)dashboard.FindName("OutfitDiscardBar")).IsVisible)
        { ((Button)dashboard.FindName("DiscardOutfitButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump(); }
    }

    private static void WaitForVisiblePhotos(FrameworkElement view)
    {
        var timer = System.Diagnostics.Stopwatch.StartNew();
        while (timer.Elapsed < TimeSpan.FromSeconds(5))
        {
            Pump();
            var viewport = new Rect(0, 0, view.ActualWidth, view.ActualHeight);
            var visible = Descendants<AsyncPhoto>(view).Where(p => p.IsVisible && p.Tag is ItemRow { Item.Photos.Count: > 0 } &&
                p.TransformToAncestor(view).TransformBounds(new Rect(p.RenderSize)).IntersectsWith(viewport)).ToArray();
            if (visible.Length > 0 && visible.All(p => p.Source is not null)) return;
            Thread.Sleep(10);
        }
    }
}
