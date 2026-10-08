using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Wardrobe.App;
using Wardrobe.Domain;
using Wardrobe.Persistence;
using Wardrobe.Persistence.Photos;

internal static partial class Program
{
    private static void RunPrimaryPhotoSandbox(string outputRoot)
    {
        var sandbox = Directory.CreateTempSubdirectory("wardrobe-primary-ui-").FullName;
        var data = Path.Combine(sandbox, "data", "wardrobe"); var photos = Path.Combine(data, "photos");
        var source = Path.Combine(photos, "W901", "front.webp");
        var studio = Path.Combine(photos, "W901", "studio", "front.webp");
        Directory.CreateDirectory(Path.GetDirectoryName(studio)!);
        using (var image = new Image<Rgba32>(40, 50, new Rgba32(230, 30, 30))) image.SaveAsWebp(source);
        using (var image = new Image<Rgba32>(40, 50, new Rgba32(30, 30, 230))) image.SaveAsWebp(studio);
        var store = new WardrobeStore(Path.Combine(data, "wardrobe.db")); store.Initialize();
        var item = ClothingItem.Create("W901", "Camisa"); item.PrimaryColor = ColorFamily.White;
        item.AddPhoto(new("W901/front.webp", PhotoRole.Front, "front.webp", "front.webp")); store.Save(item);
        var oldCwd = Directory.GetCurrentDirectory(); Directory.SetCurrentDirectory(sandbox);
        var app = new Wardrobe.App.App { ShutdownMode = ShutdownMode.OnExplicitShutdown }; app.InitializeComponent();
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        var main = new MainWindow { Left = -10000, Top = -10000 };
        var flags = BindingFlags.Instance | BindingFlags.NonPublic;
        try
        {
            main.Show(); Pump();
            var list = (ListBox)main.FindName("ItemsList"); list.SelectedItem = list.Items.Cast<ItemRow>().Single(r => r.Item.Id == "W901");
            var row = (ItemRow)list.SelectedItem;
            var outbox = store.GetPendingSyncOperations().Count;
            var dashboard = new WardrobeDashboard(store, photos, item, 0);
            var composer = typeof(WardrobeDashboard).GetField("_composer", flags)!.GetValue(dashboard)!;
            var host = (ContentControl)main.FindName("PhotoModalContent");
            host.Content = dashboard;
            ((Grid)main.FindName("PhotoOverlay")).Visibility = Visibility.Visible;
            ((OutfitComposer)composer).SetLocked(OutfitSlot.Base, false);
            typeof(WardrobeDashboard).GetMethod("RenderBuilder", flags)!.Invoke(dashboard, null); Pump();
            var builderButton = Descendants<Button>(dashboard).First(b => b.Tag is ItemRow r && r.Item.Id == item.Id);
            var builderImage = (System.Windows.Controls.Image)builderButton.Content;
            PickerButton(dashboard, OutfitSlot.Base).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
            var picker = (GarmentPicker)((ContentControl)dashboard.FindName("PickerHost")).Content!;
            ((RadioButton)picker.FindName("ManualCatalogButton")).IsChecked = true; Pump();
            var pickerImage = (System.Windows.Controls.Image)Descendants<Button>(picker).First(b => b.Tag is ItemRow r && r.Item.Id == item.Id).Content;
            var before = System.Text.Json.JsonSerializer.Serialize(((OutfitComposer)composer).Build().Items.Select(i => i.Id));
            typeof(MainWindow).GetMethod("OpenPhotos", flags)!.Invoke(main, [row, row.PreviewPath]); Pump();
            var viewer = (PhotoViewer)host.Content;
            var apply = viewer.FindName("UsePrimaryButton") as Button;
            Require(apply is not null, "Viewer exposes explicit persistent main-photo action, not just a temporary toggle");
            ((RadioButton)viewer.FindName("OriginalToggle")).IsChecked = true; Pump();
            apply!.Focus(); apply.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
            Require(new PrimaryPhotoPreferencesStore(data).Read("W901") == new PrimaryPhotoChoice("W901/front.webp", PhotoVariant.Original),
                "Original choice survives a fresh store");
            Require(row.PreviewPath == source && new ItemRow(item, photos).PreviewPath == source,
                "Original choice updates live list row and fresh rows");
            Require(IsPrimaryRed(((System.Windows.Controls.Image)main.FindName("HeroImage")).Source as BitmapSource), "Hero displays original pixels");
            Require(IsPrimaryRed(builderImage.Source as BitmapSource) && IsPrimaryRed(pickerImage.Source as BitmapSource),
                "Already-open builder and picker update actual original pixels without replacing the draft");
            Require(store.GetPendingSyncOperations().Count == outbox, "Local photo choice never queues original media or changes the outfit");
            Require(System.Text.Json.JsonSerializer.Serialize(((OutfitComposer)composer).Build().Items.Select(i => i.Id)) == before,
                "Photo refresh preserves chosen outfit pieces");
            var directory = Path.Combine(outputRoot, "artifacts", "primary-photo", "native"); Directory.CreateDirectory(directory);
            Render(main, Path.Combine(directory, "viewer-large.png"));
            main.Width = 1100; main.Height = 700; viewer.LayoutTransform = new System.Windows.Media.ScaleTransform(2, 2); Pump();
            Render(main, Path.Combine(directory, "viewer-small-200.png")); viewer.LayoutTransform = System.Windows.Media.Transform.Identity;
            Require(((ScrollViewer)viewer.FindName("PhotoScroll")).ActualHeight >= 100, "Small scaled viewer retains an accessible photo area");
            ((Button)viewer.FindName("CloseButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
            Require(host.Content == dashboard && ((ContentControl)dashboard.FindName("PickerHost")).Content == picker,
                "Close returns to the same picker and outfit draft");
            typeof(MainWindow).GetMethod("OpenPhotos", flags)!.Invoke(main, [row, source]); Pump(); viewer = (PhotoViewer)host.Content!;
            Require(((RadioButton)viewer.FindName("OriginalToggle")).IsChecked == true, "Reopened viewer remembers original variant");
            File.Delete(source);
            ((RadioButton)viewer.FindName("StudioToggle")).IsChecked = true; Pump();
            Require(!((RadioButton)viewer.FindName("OriginalToggle")).IsEnabled, "Missing original cannot be chosen");
            // Force real atomic-write failure; neither consent nor success status may change.
            var ledger = Path.Combine(data, "primary-photo-preferences.json");
            using (var locked = new FileStream(ledger, FileMode.Open, FileAccess.Read, FileShare.Read))
                ((Button)viewer.FindName("UsePrimaryButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Require(host.Content == viewer && ((TextBlock)viewer.FindName("PrimaryStatus")).Text.Contains("No se pudo"), "Failed save leaves viewer open with honest error");
            Require(new PrimaryPhotoPreferencesStore(data).Read("W901")!.Variant == PhotoVariant.Original, "Failed save preserves previous choice");
            using (var image = new Image<Rgba32>(40, 50, new Rgba32(230, 30, 30))) image.SaveAsWebp(source);
            ((Button)viewer.FindName("ResetPrimaryButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
            Require(new PrimaryPhotoPreferencesStore(data).Read("W901") is null && row.PreviewPath == studio, "Reset clears only the local preference and restores studio");
            File.WriteAllText(source, "not an image");
            ((RadioButton)viewer.FindName("OriginalToggle")).IsChecked = true; Pump();
            Require(!((Button)viewer.FindName("UsePrimaryButton")).IsEnabled, "Corrupt original is not selectable and does not crash the viewer");
            using (var image = new Image<Rgba32>(40, 50, new Rgba32(230, 30, 30))) image.SaveAsWebp(source);
            ((RadioButton)viewer.FindName("StudioToggle")).IsChecked = true;
            ((RadioButton)viewer.FindName("OriginalToggle")).IsChecked = true;
            ((Button)viewer.FindName("UsePrimaryButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            ((RadioButton)viewer.FindName("StudioToggle")).IsChecked = true;
            File.WriteAllText(source, "corrupt after choosing");
            var restartedRow = new ItemRow(item, photos);
            Require(restartedRow.PreviewPath == studio && restartedRow.PhotoNotice is not null,
                "Restart falls back from corrupt chosen bytes without erasing the original preference");
            store.Delete("W901");
            ((Button)viewer.FindName("UsePrimaryButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Require(new PrimaryPhotoPreferencesStore(data).Read("W901")!.Variant == PhotoVariant.Original, "Deleted item cannot receive a stale choice");
            Console.WriteLine("PASS: Persistent original selection, live refresh, reopen, missing source, failed Save and stale item checks.");
        }
        finally { main.Close(); app.Shutdown(); Directory.SetCurrentDirectory(oldCwd); }
    }
    private static bool IsPrimaryRed(BitmapSource? source)
    {
        if (source is null) return false;
        var converted = new FormatConvertedBitmap(source, System.Windows.Media.PixelFormats.Bgra32, null, 0);
        var bytes = new byte[4]; converted.CopyPixels(new Int32Rect(1, 1, 1, 1), bytes, 4, 0);
        return bytes[2] > 180 && bytes[0] < 80;
    }
}
