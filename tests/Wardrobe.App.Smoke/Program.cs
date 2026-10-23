using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Wardrobe.App;
using Wardrobe.Domain;
using Wardrobe.Persistence;

internal static partial class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        ReleaseProcessJob.JoinInherited();
        if (args.Length == 1 && args[0] == "--photo-batch-check") { RunPhotoBatchChecks(); return; }
        if (args.Length == 2 && args[0] == "--garment-detail-check") { RunGarmentDetailLoadingChecks(args[1]); return; }
        if (args.Length == 2 && args[0] == "--visual-polish-check") { RunDesktopVisualPolishChecks(args[1]); return; }
        if (args.Length == 1 && args[0] == "--today-wear-check") { RunTodayWearChecks(); return; }
        if (args.Length == 2 && args[0] == "--sidebar-shell-check") { RunSidebarShellChecks(Path.GetFullPath(args[1])); return; }
        if (args.Length == 2 && args[0] == "--integration-review-check") { RunIntegrationReviewChecks(args[1]); return; }
        if (args.Length == 2 && args[1] == "--composer-layout-check") { RunComposerLayoutChecks(Path.GetFullPath(args[0])); return; }
        if (args.Length == 1 && args[0] == "--today-entry-owner-check") { RunTodayEntryChecks(ownership: true); return; }
        if (args.Length == 1 && args[0] == "--today-local-first-check") { RunTodayEntryChecks(ownership: false); return; }
        if (args.Length == 1 && args[0] == "--async-photo-check") { RunAsyncPhotoChecks(); return; }
        if (args.Length == 1 && args[0] == "--deferred-photo-check") { RunDeferredPhotoChecks(); return; }
        if (args.Length == 1 && args[0] == "--startup-window-check") { RunStartupWindowChecks(); return; }
        if (args.Length == 1 && args[0] == "--startup-check")
        {
            RunStartupChecks().GetAwaiter().GetResult();
            return;
        }
        if (args.Length == 1 && args[0] == "--thumbnail-check")
        {
            RunThumbnailChecks().GetAwaiter().GetResult();
            return;
        }
        if (args.Length == 1 && args[0] == "--gallery-layout-check")
        {
            RunGalleryLayoutChecks();
            return;
        }
        if (args.Length > 0 && args[0] == "--release-process-fixture")
        {
            ReleaseProcessFixture(args);
            return;
        }
        if (args.Length == 1 && args[0] == "--release-process-check")
        {
            RunReleaseProcessChecksAsync().GetAwaiter().GetResult();
            return;
        }
        if (args.Contains("--icon-motion-check", StringComparer.Ordinal))
        {
            if (args.Length != 1) throw new ArgumentException("Uso aislado: --icon-motion-check");
            RunIconMotionChecks();
            return;
        }
        if (args.Length == 1 && args[0] == "--motion-check")
        {
            RunUiMotionChecks();
            return;
        }
        if (args.Length == 1 && args[0] == "--sidebar-layout-check")
        {
            RunSidebarLayoutChecks();
            return;
        }
        if (args.Contains("--wear-insights-check", StringComparer.Ordinal))
        {
            if (args.Length != 2 || args[1] != "--wear-insights-check" || string.IsNullOrWhiteSpace(args[0]))
                throw new ArgumentException("Uso aislado: <outputRoot> --wear-insights-check");
            RunWearInsightsChecks(Path.GetFullPath(args[0]));
            return;
        }
        var workspace = Path.GetFullPath(args[0]);
        if (args.Length == 2 && args[1] == "--usage-insights-check")
        {
            RunUsageInsightsSynthetic(workspace);
            return;
        }
        if (args.Length > 1 && args[1] == "--photo-startup-check")
        {
            RunPhotoStartupChecks();
            return;
        }
        if (args.Length > 1 && args[1] == "--desktop-performance-baseline")
        {
            RunDesktopPerformanceBaseline();
            return;
        }
        if (args.Length > 1 && args[1] == "--desktop-release-gate")
        {
            RunDesktopReleaseGate(workspace);
            return;
        }
        if (args.Length > 1 && args[1] == "--today-weather-review-check")
        {
            RunTodayWeatherReviewSandbox(int.Parse(args[2]));
            return;
        }
        if (args.Length > 1 && args[1] == "--today-navigation-check")
        {
            RunTodayNavigationSandbox(workspace);
            return;
        }
        if (args.Length > 1 && args[1] == "--today-check")
        {
            RunTodaySandbox(workspace);
            return;
        }
        if (args.Length > 1 && args[1] == "--desktop-weather-check")
        {
            RunDesktopWeatherChecks();
            return;
        }
        if (args.Length > 1 && args[1] == "--primary-photo-review-check")
        {
            RunPrimaryPhotoReviewSandbox(int.Parse(args[2]));
            return;
        }
        if (args.Length > 1 && args[1] == "--primary-photo-check")
        {
            RunPrimaryPhotoSandbox(workspace);
            return;
        }
        if (args.Length > 1 && args[1] == "--safe-photos-check")
        {
            RunSafePhotosSandbox(workspace);
            return;
        }
        if (args.Length > 1 && args[1] == "--safe-publication-check")
        {
            RunSafePublicationSandbox(workspace);
            return;
        }
        if (args.Length > 1 && args[1] is "--style-check" or "--style-regression-check")
        {
            RunStyleSandbox(workspace, args[1] == "--style-regression-check");
            return;
        }
        if (args.Length > 1 && args[1] == "--backup-live")
        {
            var liveData = Path.Combine(workspace, "data", "wardrobe");
            var liveStore = new WardrobeStore(Path.Combine(liveData, "wardrobe.db"));
            var all = liveStore.GetAll();
            if (args.Length > 2)
            {
                var legacyCopy = Path.Combine(Path.GetTempPath(), "wardrobe-migration-check-" + Guid.NewGuid().ToString("N") + ".db");
                File.Copy(Path.GetFullPath(args[2]), legacyCopy);
                var legacyStore = new WardrobeStore(legacyCopy);
                legacyStore.Initialize();
                Require(System.Text.Json.JsonSerializer.Serialize(legacyStore.GetAll()) == System.Text.Json.JsonSerializer.Serialize(all), "Migration preserves every existing garment field and photo record");
            }
            Require(all.Count > 0 && all.Select(i => i.Id).Distinct().Count() == all.Count, "Live catalog has unique garment records");
            var file = WardrobeBackup.Create(liveStore, Path.Combine(liveData, "photos"), Path.Combine(liveData, "backups"));
            using var zip = System.IO.Compression.ZipFile.OpenRead(file);
            var photoCount = Directory.EnumerateFiles(Path.Combine(liveData, "photos"), "*.jpg", SearchOption.AllDirectories).Count();
            Require(zip.GetEntry("wardrobe.db") is not null && zip.Entries.Count(e => e.FullName.EndsWith(".jpg")) == photoCount, "Full backup contains database and every original/studio JPG");
            foreach (var entry in zip.Entries.Where(e => e.FullName.StartsWith("photos/")))
            {
                using var packed = entry.Open();
                using var local = File.OpenRead(Path.Combine(liveData, entry.FullName.Replace('/', Path.DirectorySeparatorChar)));
                Require(System.Security.Cryptography.SHA256.HashData(packed).SequenceEqual(System.Security.Cryptography.SHA256.HashData(local)), "Backup bytes match " + entry.FullName);
            }
            var dbCopy = Path.Combine(Path.GetTempPath(), "wardrobe-backup-check-" + Guid.NewGuid().ToString("N") + ".db");
            using (var fromZip = zip.GetEntry("wardrobe.db")!.Open())
            using (var target = File.Create(dbCopy)) fromZip.CopyTo(target);
            Require(System.Text.Json.JsonSerializer.Serialize(new WardrobeStore(dbCopy).GetAll()) == System.Text.Json.JsonSerializer.Serialize(all), "Backup catalog reopens independently with every garment field and photo");
            Console.WriteLine("BACKUP: " + file);
            return;
        }
        var sandbox = Path.Combine(Path.GetTempPath(), "wardrobe-ui-" + Guid.NewGuid().ToString("N"));
        var data = Path.Combine(sandbox, "data", "wardrobe");
        var photos = Path.Combine(data, "photos");
        Directory.CreateDirectory(photos);
        // All writes, seed imports and startup processing happen against disposable copies.
        File.Copy(Path.Combine(workspace, "data", "wardrobe", "wardrobe.db"), Path.Combine(data, "wardrobe.db"));
        foreach (var folder in Directory.GetDirectories(Path.Combine(workspace, "data", "wardrobe", "photos")))
        {
            var id = Path.GetFileName(folder);
            var source = Path.Combine(workspace, "data", "wardrobe", "photos", id);
            foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
            {
                var destination = Path.Combine(photos, id, Path.GetRelativePath(source, file));
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                File.Copy(file, destination);
            }
        }
        File.WriteAllText(Path.Combine(photos, ".studio-version"), Wardrobe.Media.StudioPhotoProcessor.CurrentVersion);
        Directory.SetCurrentDirectory(sandbox);
        if (args.Length < 2 || args[1] is not ("--preview-search" or "--details-builder-check" or "--navigation-check" or "--chrome-check" or "--sync-check" or "--gallery-review-check" or "--editor-check")) SaveServiceChecks();
        var app = CreateSmokeApplication();
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        var main = new MainWindow { Left = -10000, Top = -10000 };
        main.Show();
        Pump();
        if (args.Length > 1 && args[1] == "--gallery-review-check")
        { GalleryReviewChecks(main, sandbox); main.Close(); app.Shutdown(); return; }
        if (args.Length > 1 && args[1] == "--editor-check")
        {
            Click(main, "AllGarmentsButton");
            ((ListBox)main.FindName("ItemsList")).RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(main), 0, Key.Enter) { RoutedEvent = Keyboard.PreviewKeyDownEvent }); Pump();
            EditorChecks(main, sandbox, data); main.Close(); app.Shutdown(); Console.WriteLine("PASS: Contextual garment editor checks."); return;
        }
        if (args.Length > 1 && args[1] == "--manual-crop-check")
        { ManualCropReviewChecks(app, sandbox, photos); main.Close(); app.Shutdown(); Console.WriteLine("PASS: Manual crop review checks. Renders: " + sandbox); return; }
        if (args.Length > 1 && args[1] == "--sync-check")
        { SyncChecks(main, sandbox); main.Close(); app.Shutdown(); Console.WriteLine("PASS: Sync checks. Renders: " + sandbox); return; }
        if (args.Length < 2 || args[1] is not ("--details-builder-check" or "--chrome-check")) NavigationChecks(main, sandbox, data);
        if (args.Length > 1 && args[1] == "--favorites-check")
        { FavoriteChecks(main, sandbox, data); main.Close(); app.Shutdown(); Console.WriteLine("PASS: Favorites checks. Renders: " + sandbox); return; }
        if (args.Length > 1 && args[1] == "--navigation-check")
        { main.Close(); app.Shutdown(); Console.WriteLine("PASS: Navigation checks. Renders: " + sandbox); return; }
        if (args.Length > 1 && args[1] == "--chrome-check")
        { ChromeChecks(main, sandbox, data); main.Close(); app.Shutdown(); Console.WriteLine("PASS: Chrome checks. Renders: " + sandbox); return; }
        if (args.Length > 2 && args[1] == "--preview-search")
        {
            ((TextBox)main.FindName("SearchBox")).Text = args[2]; Pump();
            var results = (ListBox)main.FindName("ItemsList");
            Require(results.Items.Count > 0, "Preview search returns garments");
            foreach (var row in results.Items.Cast<ItemRow>().ToArray())
            {
                results.SelectedItem = row; results.ScrollIntoView(row); Pump();
                Require(((Image)main.FindName("HeroImage")).Source is BitmapSource, "Imported photo decodes: " + row.Item.Id);
                Render(main, Path.Combine(sandbox, "catalog-" + row.Item.Id + ".png"));
            }
            main.Close(); app.Shutdown();
            Console.WriteLine("PREVIEWS: " + sandbox); return;
        }
        FavoriteChecks(main, sandbox, data);
        OutfitCreationChecks(main, sandbox, data);
        DetailsChecks(main, sandbox, data);
        BuilderChecks(main, sandbox, data);
        if (args.Length > 1 && args[1] == "--details-builder-check")
        { main.Close(); app.Shutdown(); Console.WriteLine("PASS: Details and builder checks. Renders: " + sandbox); return; }
        EditorChecks(main, sandbox, data);
        var recommendations = (ItemsControl)main.FindName("RecommendationsList");
        var recommendation = recommendations.Items.Cast<SuggestionRow>().First();
        Require(recommendation.HasPhoto && recommendation.PreviewPath!.Contains("studio"), "Recommendation uses studio photo");
        var thumbnail = Descendants<Image>(recommendations).First(image => image.Source is not null);
        Require(thumbnail.Source.Width > 0, "Recommendation thumbnail decodes");
        thumbnail.BringIntoView();
        Pump();
        var detailsScroll = Descendants<ScrollViewer>(main).First(scroll => Descendants<ItemsControl>(scroll).Contains(recommendations));
        detailsScroll.ScrollToVerticalOffset(detailsScroll.VerticalOffset + 380);
        Pump();
        Render(main, Path.Combine(sandbox, "recommendations.png"));

        // Invoke the actual recommendation button and inspect its modal viewer.
        var recommendationButton = Descendants<Button>(recommendations).First();
        var windowCount = app.Windows.Count;
        var notes = (TextBox)main.FindName("NotesBox");
        var originalNotes = notes.Text;
        var scrollOffset = detailsScroll.VerticalOffset;
        recommendationButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Pump();
        var host = (ContentControl)main.FindName("PhotoModalContent");
        var overlay = (Grid)main.FindName("PhotoOverlay");
        var catalog = (Grid)main.FindName("CatalogContent");
        var viewer = (PhotoViewer)host.Content;
        Require(app.Windows.Count == windowCount && Window.GetWindow(viewer) == main, "Viewer stays inside the existing window");
        Require(overlay.Visibility == Visibility.Visible && !catalog.IsEnabled, "Modal blocks background interaction");
        Require(((TextBlock)viewer.FindName("GarmentTitle")).Text == recommendation.Title, "Recommendation opens its own garment");
        Require(((Image)viewer.FindName("DetailImage")).Source is BitmapSource, "Viewer decodes photo");
        var originalToggle = viewer.FindName("OriginalToggle") as RadioButton;
        Require(originalToggle is not null, "Original/studio comparison is available inside modal");
        originalToggle!.IsChecked = true;
        Pump();
        Require(((TextBlock)viewer.FindName("PhotoCaption")).Text.Contains("Original"), "Original photo selected");
        ((RadioButton)viewer.FindName("StudioToggle")).IsChecked = true;
        Pump();
        Require(KeyboardNavigation.GetTabNavigation(viewer) == KeyboardNavigationMode.Cycle, "Keyboard focus stays in modal");
        ((Button)viewer.FindName("ZoomInButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Require(((TextBlock)viewer.FindName("ZoomLabel")).Text == "125%", "Zoom increases");
        Render(main, Path.Combine(sandbox, "viewer-modal.png"));
        ((Button)viewer.FindName("CloseButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Require(overlay.Visibility == Visibility.Collapsed && catalog.IsEnabled && host.Content is null, "Close restores catalog and releases viewer");
        Require(notes.Text == originalNotes && detailsScroll.VerticalOffset == scrollOffset, "Selection details and scroll position preserved");

        var gallery = (ItemsControl)main.FindName("PhotoGallery");
        Descendants<Button>(gallery).First().RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Pump();
        var galleryViewer = host.Content as PhotoViewer ?? throw new InvalidOperationException("Gallery did not open modal");
        ((Button)galleryViewer.FindName("ZoomInButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        ((Button)galleryViewer.FindName("NextButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Require(((TextBlock)galleryViewer.FindName("PhotoCaption")).Text.Contains("2 de"), "Next photo selected");
        Require(((TextBlock)galleryViewer.FindName("ZoomLabel")).Text == "100%", "New photo resets zoom");
        galleryViewer.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(main), 0, Key.Escape) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
        Require(host.Content is null && catalog.IsEnabled, "Escape closes gallery modal");

        ((Button)main.FindName("HeroPhotoButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Pump();
        Require(host.Content is PhotoViewer && app.Windows.Count == windowCount, "Hero photo opens inline modal");
        ((Border)main.FindName("PhotoBackdrop")).RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = UIElement.MouseLeftButtonDownEvent });
        Require(host.Content is null && catalog.IsEnabled, "Backdrop click closes modal");

        // Missing photo must be a visible, recoverable state, not a crash.
        var missingItem = ClothingItem.Create("W999", "Camisa");
        missingItem.AddPhoto(new ClothingPhoto("W999/front.jpg", PhotoRole.Front, "front.jpg", "W999/front.jpg"));
        var missing = new ItemRow(missingItem, photos);
        var missingViewer = new PhotoViewer("Sin archivo", missing.Photos, null);
        host.Content = missingViewer;
        overlay.Visibility = Visibility.Visible;
        Pump();
        Require(((TextBlock)missingViewer.FindName("PhotoError")).Visibility == Visibility.Visible, "Missing file shows message");
        Require(!((Button)missingViewer.FindName("ZoomInButton")).IsEnabled, "Missing file disables zoom");
        host.Content = null;
        var originalOnlyFolder = Path.Combine(photos, "original-only");
        Directory.CreateDirectory(originalOnlyFolder);
        var realOriginal = Directory.EnumerateFiles(Path.Combine(photos, "W024"), "*.jpg").First();
        File.Copy(realOriginal, Path.Combine(originalOnlyFolder, "front.jpg"));
        var originalOnly = ClothingItem.Create("original-only", "Camisa");
        originalOnly.AddPhoto(new ClothingPhoto("original-only/front.jpg", PhotoRole.Front, "front.jpg", "front.jpg"));
        var originalViewer = new PhotoViewer("Solo original", new ItemRow(originalOnly, photos).Photos, null);
        host.Content = originalViewer;
        Pump();
        Require(((RadioButton)originalViewer.FindName("OriginalToggle")).IsChecked == true && ((Image)originalViewer.FindName("DetailImage")).Source is BitmapSource,
            "Viewer automatically opens original when no studio exists");
        host.Content = null;
        overlay.Visibility = Visibility.Collapsed;
        PaletteChecks(main, sandbox, data);
        FeatureChecks(main, sandbox, data, host, app, windowCount);
        main.Close();
        app.Shutdown();
        Console.WriteLine("PASS: UI smoke checks. Renders: " + sandbox);
    }

    private static void ManualCropReviewChecks(Application app, string sandbox, string sourcePhotos)
    {
        var photos = Path.Combine(sandbox, "review-photos");
        var item = Path.Combine(photos, "R001");
        var studio = Path.Combine(item, "studio");
        Directory.CreateDirectory(studio);
        var fixture = Directory.EnumerateFiles(Path.Combine(sourcePhotos, "W024"), "*.jpg").First();
        File.Copy(fixture, Path.Combine(item, "front.jpg"));
        File.Copy(fixture, Path.Combine(studio, "front.jpg"));
        File.WriteAllLines(Path.Combine(photos, "studio-review.md"),
        ["# Revisión manual de fotos", "", "- `R001/front.jpg` — El recorte necesita confirmación."]);

        var review = new ReviewWindow(photos) { Left = -10000, Top = -10000 };
        review.Show();
        Pump();
        var adjust = Descendants<Button>(review).SingleOrDefault(button => Equals(button.Content, "Ajustar encuadre"));
        Require(adjust is { IsEnabled: true }, "A pending review offers a manual crop adjustment");

        Window? cropEditor = null;
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
        {
            cropEditor = app.Windows.Cast<Window>().FirstOrDefault(window => window.Title.StartsWith("Ajustar encuadre", StringComparison.Ordinal));
            if (cropEditor is null) return;
            var captureTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(6) };
            captureTimer.Tick += (_, _) =>
            {
                captureTimer.Stop();
                Render(cropEditor, Path.Combine(sandbox, "manual-crop-modal.png"));
                cropEditor.Close();
            };
            captureTimer.Start();
        }));
        adjust!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Pump();
        Require(cropEditor is not null, "Manual crop adjustment opens as a focused modal");
        review.Close();
    }

    private static void FeatureChecks(MainWindow main, string sandbox, string data, ContentControl host, Application app, int windowCount)
    {
        var store = new WardrobeStore(Path.Combine(data, "wardrobe.db"));
        var list = (ListBox)main.FindName("ItemsList");
        list.SelectedItem = list.Items.Cast<ItemRow>().Single(r => r.Item.Id == "W024");
        var savedNotes = ((TextBox)main.FindName("NotesBox")).Text;
        ((Button)main.FindName("WearTodayButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        ((Button)main.FindName("WearTodayButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Require(store.GetWearStats(store.GetById("W024")!).Count == 1, "Wear today is persisted only once");
        ((Button)main.FindName("UndoWearButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Require(store.GetWearStats(store.GetById("W024")!).Count == 0, "Wear today undo is persisted");
        ((Button)main.FindName("OutfitsButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Pump();
        var dashboard = (UserControl)host.Content;
        Require(app.Windows.Count == windowCount, "Dashboard remains inside existing window");
        ((TabControl)dashboard.FindName("Sections")).SelectedIndex = 4;
        Pump();
        var suggestions = (StackPanel)dashboard.FindName("OutfitCards");
        Require(Descendants<Image>(suggestions).Count() >= 3, "Complete outfits show all garment thumbnails");
        var name = Descendants<TextBox>(suggestions).First();
        name.Text = "Favorito de prueba";
        Descendants<Button>(suggestions).First(b => Equals(b.Content, "Guardar outfit")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Require(store.GetOutfits().Any(o => o.Name == "Favorito de prueba" && o.ItemIds.Contains("W024")), "Named outfit persists selected anchor");
        Render(main, Path.Combine(sandbox, "outfits-modal.png"));
        var photoButton = Descendants<Button>(suggestions).First(b => b.Tag is ItemRow);
        photoButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Pump();
        Require(host.Content is PhotoViewer, "Outfit photo opens existing inline viewer");
        ((Button)((UserControl)host.Content).FindName("CloseButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Pump();
        Require(ReferenceEquals(host.Content, dashboard), "Closing outfit photo returns to dashboard");
        ((Button)dashboard.FindName("CloseButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Pump();
        Require(((TextBox)main.FindName("NotesBox")).Text == savedNotes, "Dashboard preserves selected garment details");
        Click(main, "EditItemButton");
        ((ComboBox)main.FindName("AvailabilityBox")).SelectedValue = Availability.Laundry;
        ((ComboBox)main.FindName("SleeveBox")).SelectedValue = SleeveLength.Short;
        ((ComboBox)main.FindName("SeasonBox")).Text = "Verano";
        ((Button)main.FindName("SaveButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Require(store.GetById("W024")!.Availability == Availability.Laundry, "Availability saved to catalog");
        Require(((ItemRow)list.SelectedItem).Item.Id == "W024", "Saving preserves selected garment");
        Click(main, "EditItemButton");
        ((TextBox)main.FindName("PurchaseYearBox")).Text = "1800";
        ((ComboBox)main.FindName("AvailabilityBox")).SelectedValue = Availability.Available;
        ((Button)main.FindName("SaveButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Require(((ItemRow)list.SelectedItem).Item.Availability == Availability.Laundry && store.GetById("W024")!.Availability == Availability.Laundry,
            "Rejected save leaves both catalog object and database unchanged");
        ((TextBox)main.FindName("PurchaseYearBox")).Text = "";
        ((ComboBox)main.FindName("AvailabilityBox")).SelectedValue = Availability.Laundry;
        Click(main, "EditorCloseButton");
        if (((FrameworkElement)main.FindName("EditorDiscardBar")).IsVisible) Click(main, "DiscardEditorButton");
        var color = (ComboBox)main.FindName("ColorFilter");
        var availability = (ComboBox)main.FindName("AvailabilityFilter");
        color.SelectedValue = ColorFamily.White;
        availability.SelectedValue = Availability.Laundry;
        Pump();
        Require(list.Items.Count == 1 && ((ItemRow)list.Items[0]).Item.Id == "W024", "Combined color and availability filters narrow catalog");
        ((Button)main.FindName("ClearFiltersButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        list.SelectedItem = list.Items.Cast<ItemRow>().Single(r => r.Item.Id == "W024");
        ((RadioButton)main.FindName("ManageModeButton")).IsChecked = true;
        ((Button)main.FindName("TrashButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Require(store.GetById("W024") is null && store.GetTrash().Any(i => i.Id == "W024"), "Garment moved to recoverable trash");
        ((Button)main.FindName("MaintenanceButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Pump();
        dashboard = (UserControl)host.Content;
        ((TabControl)dashboard.FindName("Sections")).SelectedIndex = 3;
        Pump();
        var trash = (StackPanel)dashboard.FindName("TrashCards");
        Descendants<Button>(trash).First(b => Equals(b.Content, "Restaurar")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Require(store.GetById("W024") is not null, "Trash restore retains garment");
        Render(main, Path.Combine(sandbox, "management-modal.png"));
        ((Button)dashboard.FindName("BackupButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var deadline = DateTime.UtcNow.AddSeconds(45);
        while (((WardrobeDashboard)dashboard).IsBusy && DateTime.UtcNow < deadline) { Pump(); Thread.Sleep(30); }
        Require(!((WardrobeDashboard)dashboard).IsBusy && Directory.EnumerateFiles(Path.Combine(data, "backups"), "*.zip").Any(), "Backup button creates completed local ZIP");
        ((Button)dashboard.FindName("CloseButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Pump();
        Require(list.Items.Cast<ItemRow>().Any(r => r.Item.Id == "W024"), "Restored garment reappears in catalog");
        ((RadioButton)main.FindName("WardrobeModeButton")).IsChecked = true;
        var missingItem = ClothingItem.Create("W990", "Camisa");
        missingItem.AddPhoto(new ClothingPhoto("W990/missing.jpg", PhotoRole.Front, "missing.jpg", "missing.jpg"));
        list.ItemsSource = new[] { new ItemRow(missingItem, Path.Combine(data, "photos")) };
        list.SelectedIndex = 0;
        Require(((Image)main.FindName("HeroImage")).Source is null, "Missing catalog hero does not crash selection");
    }

    private static void PaletteChecks(MainWindow main, string sandbox, string data)
    {
        var primary = main.FindName("PrimaryColorBox") as ComboBox;
        Require(primary is not null, "Editable primary color is present");
        var list = (ListBox)main.FindName("ItemsList");
        list.SelectedItem = list.Items.Cast<ItemRow>().First(r => r.Item.Id == "W024");
        Click(main, "EditItemButton");
        primary!.SelectedValue = ColorFamily.Navy;
        ((TextBox)main.FindName("SecondaryColorsBox")).Text = "Blanco";
        ((Button)main.FindName("SaveButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var store = new WardrobeStore(Path.Combine(data, "wardrobe.db"));
        Require(store.GetById("W024")!.PrimaryColor == ColorFamily.Navy && store.GetById("W024")!.SecondaryColors == "Blanco", "Primary and secondary colors persist without changing garment description");
        var groups = (ItemsControl)main.FindName("PaletteGroups");
        Require(groups.Items.Count == 3 && ((TextBlock)main.FindName("PaletteBaseText")).Text.Contains("Marino"), "Palette responds to saved primary color");
        var originalNotes = ((TextBox)main.FindName("NotesBox")).Text;
        groups.BringIntoView(); Pump();
        var beige = Descendants<System.Windows.Controls.Primitives.ToggleButton>(groups).Single(b => b.Tag is ColorFamily.Beige);
        beige.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
        Require(((ItemRow)list.SelectedItem).Item.Id == "W024" && ((TextBox)main.FindName("NotesBox")).Text == originalNotes, "Color chip keeps anchor and saved details");
        var matches = (ItemsControl)main.FindName("RecommendationsList");
        Require(matches.Items.Count > 0 && matches.Items.Cast<SuggestionRow>().All(s => GarmentColor.For(s.Row.Item) == ColorFamily.Beige), "Color chip filters compatible garments by their primary color");
        ((FrameworkElement)main.FindName("ContextualPalettePanel")).BringIntoView(new Rect(0, 0, 500, 100)); Pump();
        Render(main, Path.Combine(sandbox, "contextual-palette.png"));
        var mustard = Descendants<System.Windows.Controls.Primitives.ToggleButton>(groups).Single(b => b.Tag is ColorFamily.Mustard);
        mustard.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
        Require(matches.Items.Count == 0 && ((TextBlock)main.FindName("PaletteResultText")).Text.Contains("No tienes"), "Empty color stays selectable with honest availability message");
        ((Button)main.FindName("ClearPaletteButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
        Require(matches.Items.Count > 6, "Clear palette filter exposes all suggestions, including those beyond the first six");
        Click(main, "EditItemButton");
        primary.SelectedValue = ColorFamily.Unknown;
        ((Button)main.FindName("SaveButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
        Require(groups.Items.Count == 0 && ((TextBlock)main.FindName("PaletteBaseText")).Text.Contains("Indica"), "Unknown color does not invent a palette");
        Click(main, "EditItemButton");
        primary.SelectedValue = ColorFamily.White;
        ((Button)main.FindName("SaveButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
        Require(((TextBlock)main.FindName("PaletteBaseText")).Text.Contains("Blanco"), "Palette refreshes for a different base color");
    }

    private static void Require(bool value, string label)
    {
        if (!value) throw new InvalidOperationException(label);
        Console.WriteLine("PASS: " + label);
    }

    private static void Click(MainWindow window, string name)
    { ((Button)window.FindName(name)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump(); }

    private static void SaveServiceChecks()
    {
        var root = Directory.CreateTempSubdirectory("wardrobe-save-check-").FullName;
        var photos = Path.Combine(root, "photos"); Directory.CreateDirectory(photos);
        var store = new WardrobeStore(Path.Combine(root, "wardrobe.db")); store.Initialize();
        var source = Path.Combine(root, "source.jpg");
        using (var fixture = new SixLabors.ImageSharp.Image<SixLabors.ImageSharp.PixelFormats.Rgba32>(240, 320, new(120, 120, 120)))
            SixLabors.ImageSharp.ImageExtensions.SaveAsJpeg(fixture, source);
        var hash = System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(source));
        var failed = ClothingItem.Create("R001", "Camisa");
        try { GarmentSaveService.Save(store, failed, photos, [source, Path.Combine(root, "missing.jpg")]); throw new Exception("Expected missing-file error"); }
        catch (FileNotFoundException) { }
        Require(store.GetAll().Count == 0 && !Directory.EnumerateFiles(photos, "*", SearchOption.AllDirectories).Any(), "Failed photo batch publishes neither garment nor partial images");
        Directory.CreateDirectory(Path.Combine(photos, "R002"));
        var occupied = Path.Combine(photos, "R002", "front.webp"); File.WriteAllText(occupied, "Existing user file");
        try { GarmentSaveService.Save(store, ClothingItem.Create("R002", "Camisa"), photos, [source]); throw new Exception("Expected collision"); }
        catch (IOException) { }
        Require(File.ReadAllText(occupied) == "Existing user file" && store.GetById("R002") is null, "Photo save never overwrites an existing local file");
        var saved = ClothingItem.Create("R003", "Camisa");
        Require(GarmentSaveService.Save(store, saved, photos, [source]) == 1 && store.GetById("R003")!.Photos.Count == 1 && File.Exists(Path.Combine(photos, "R003", "studio", "front.webp")),
            "Saving photos publishes original, studio and database reference together");
        var conflict = ClothingItem.Create("R004", "Camisa");
        conflict.AddPhoto(saved.Photos.Single());
        try { GarmentSaveService.Save(store, conflict, photos, [source]); throw new Exception("Expected database conflict"); }
        catch (Microsoft.Data.Sqlite.SqliteException) { }
        Require(store.GetById("R004") is null && !Directory.EnumerateFiles(Path.Combine(photos, "R004"), "*", SearchOption.AllDirectories).Any(),
            "Database failure rolls back newly published images");
        Require(hash.SequenceEqual(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(source))), "Photo registration preserves the supplied original");
        var flat = source;
        GarmentSaveService.Save(store, ClothingItem.Create("R005", "Camisa"), photos, [flat]);
        Require(new Wardrobe.Media.StudioReviewStore().Load(photos).Any(r => r.RelativeSourcePath == "R005/front.webp"),
            "Photo import retains manual review warnings for questionable crops");
        var previousReviews = File.ReadAllText(Path.Combine(photos, "studio-review.md"));
        var reviewConflict = ClothingItem.Create("R006", "Camisa"); reviewConflict.AddPhoto(saved.Photos.Single());
        try { GarmentSaveService.Save(store, reviewConflict, photos, [flat]); throw new Exception("Expected database conflict"); }
        catch (Microsoft.Data.Sqlite.SqliteException) { }
        Require(File.ReadAllText(Path.Combine(photos, "studio-review.md")) == previousReviews && store.GetById("R006") is null,
            "Database failure restores preexisting review warnings without retaining failed photo entries");
    }

    private static void EditorChecks(MainWindow main, string sandbox, string data)
    {
        var browse = main.FindName("WardrobeModeButton") as RadioButton;
        Require(browse?.IsVisible == false && ((RadioButton)main.FindName("ManageModeButton")).IsVisible == false,
            "Local browsing and editing no longer require a separate global management mode");
        var list = (ListBox)main.FindName("ItemsList");
        var id = ((ItemRow)list.SelectedItem).Item.Id;
        var store = new WardrobeStore(Path.Combine(data, "wardrobe.db"));
        var originalBrand = store.GetById(id)!.Brand;
        Require(!((TextBox)main.FindName("BrandBox")).IsVisible && ((Button)main.FindName("NewItemButton")).IsVisible,
            "Gallery keeps the contextual editor closed and exposes its Add garment action");
        Require(((FrameworkElement)main.FindName("DetailFactsGrid")).IsVisible &&
            !string.IsNullOrWhiteSpace(((TextBlock)main.FindName("DetailAvailabilityValue")).Text),
            "Daily wardrobe shows readable garment summary");
        Render(main, Path.Combine(sandbox, "wardrobe-mode.png"));
        Click(main, "EditItemButton");
        var overlay = (Grid)main.FindName("EditorOverlay");
        Require(overlay.IsVisible && ((TextBox)main.FindName("BrandBox")).IsVisible && !((Grid)main.FindName("CatalogContent")).IsEnabled,
            "Edit opens an inline modal and blocks the catalog");
        WaitDetail(() => Descendants<Button>((ItemsControl)main.FindName("EditorPhotoGallery")).Any());
        var editorPhoto = Descendants<Button>((ItemsControl)main.FindName("EditorPhotoGallery")).First();
        editorPhoto.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
        var nestedViewer = (PhotoViewer)((ContentControl)main.FindName("PhotoModalContent")).Content;
        Require(!overlay.IsEnabled, "Nested photo viewer blocks the editor");
        nestedViewer.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(main), 0, Key.Escape) { RoutedEvent = Keyboard.PreviewKeyDownEvent }); Pump();
        Require(overlay.IsVisible && overlay.IsEnabled && !((Grid)main.FindName("CatalogContent")).IsEnabled,
            "Escape from editor photo returns to editor, not catalog");
        ((TextBox)main.FindName("BrandBox")).Text = "Borrador de marca";
        Click(main, "EditorCloseButton");
        Require(((FrameworkElement)main.FindName("EditorDiscardBar")).IsVisible && store.GetById(id)!.Brand == originalBrand,
            "Closing dirty editor asks before discarding and does not persist draft");
        Click(main, "ContinueEditingButton");
        Require(((TextBox)main.FindName("BrandBox")).Text == "Borrador de marca", "Continue editing keeps pending changes");
        Render(main, Path.Combine(sandbox, "editor-modal.png"));
        main.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(main), 0, Key.Escape) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
        Require(((FrameworkElement)main.FindName("EditorDiscardBar")).IsVisible, "Escape also protects unsaved changes");
        Click(main, "DiscardEditorButton");
        Require(!overlay.IsVisible && store.GetById(id)!.Brand == originalBrand && ((ItemRow)list.SelectedItem).Item.Id == id,
            "Discard returns to original garment without modifying it");
        Click(main, "EditItemButton");
        ((TextBox)main.FindName("ModelBox")).Text = "Modelo guardado en prueba";
        Click(main, "SaveButton");
        Require(!overlay.IsVisible && store.GetById(id)!.Model == "Modelo guardado en prueba" && ((ItemRow)list.SelectedItem).Item.Id == id,
            "Save persists then closes editor preserving anchor");
        var categoryFilter = (System.Windows.Controls.Primitives.Selector)main.FindName("CategoryFilter");
        var originalCategory = store.GetById(id)!.Category;
        categoryFilter.SelectedValue = originalCategory; Pump();
        Click(main, "EditItemButton");
        ((ComboBox)main.FindName("CategoryBox")).SelectedValue = "Zapatos";
        Click(main, "SaveButton");
        Require((string?)categoryFilter.SelectedValue == originalCategory && ((ItemRow)list.SelectedItem).Item.Id == id,
            "Changing category preserves filter and keeps edited garment visible");
        Require(((TextBlock)main.FindName("FilterSummary")).Text.Contains("fuera"), "Retained edited garment is identified as outside active filters");
        Click(main, "EditItemButton"); ((ComboBox)main.FindName("CategoryBox")).SelectedValue = originalCategory; Click(main, "SaveButton");
        Click(main, "ClearFiltersButton");
        ((Expander)main.FindName("DetailMoreInfo")).IsExpanded = true; Pump();
        Require(((Button)main.FindName("NewItemButton")).IsVisible && ((Button)main.FindName("TrashButton")).IsVisible &&
            !((FrameworkElement)main.FindName("ContextualPalettePanel")).IsVisible, "Information tab exposes contextual add/trash actions without opening outfit recommendations");
        Render(main, Path.Combine(sandbox, "manage-mode.png"));
        var count = store.GetAll().Count;
        ((TextBox)main.FindName("SearchBox")).Text = "Scalpers"; Pump();
        Click(main, "NewItemButton");
        Require(store.GetAll().Count == count, "Opening new garment does not create an empty record");
        ((TextBox)main.FindName("BrandBox")).Text = "Alta cancelada";
        Click(main, "EditorCloseButton"); Click(main, "DiscardEditorButton");
        Require(store.GetAll().Count == count, "Cancelling new garment leaves catalog unchanged");
        Click(main, "NewItemButton");
        ((TextBox)main.FindName("PurchaseYearBox")).Text = "1800";
        Click(main, "SaveButton");
        Require(overlay.IsVisible && store.GetAll().Count == count && !string.IsNullOrEmpty(((TextBlock)main.FindName("EditorStatus")).Text),
            "Invalid new garment stays editable and is not persisted");
        ((TextBox)main.FindName("PurchaseYearBox")).Text = "2025";
        ((TextBox)main.FindName("BrandBox")).Text = "Alta de prueba";
        Click(main, "SaveButton");
        Require(store.GetAll().Count == count + 1 && !overlay.IsVisible, "Valid new garment is created only on Save");
        Require(((TextBox)main.FindName("SearchBox")).Text == "Scalpers" && ((ItemRow)list.SelectedItem).Item.Brand == "Alta de prueba",
            "Creating garment preserves active search while showing saved item");
        Click(main, "ClearFiltersButton");
        list.SelectedItem = list.Items.Cast<ItemRow>().First(r => r.Item.Id == id);
        ((Expander)main.FindName("DetailSecondaryActions")).IsExpanded = true; Pump();
        Require(((Button)main.FindName("LaundryButton")).IsVisible, "SecondaryGarmentActionsExposeTheLaundryShortcut");
        Click(main, "LaundryButton");
        Require(store.GetById(id)!.Availability == Availability.Laundry, "Daily laundry shortcut persists without opening editor");
        Click(main, "LaundryButton");
        Require(store.GetById(id)!.Availability == Availability.Available, "Daily laundry shortcut can return garment to wardrobe");
        Click(main, "EditItemButton");
        ((TextBox)main.FindName("NotesBox")).Text += " cambio pendiente";
        WaitDetail(() => Descendants<Button>((ItemsControl)main.FindName("EditorPhotoGallery")).Any());
        Descendants<Button>((ItemsControl)main.FindName("EditorPhotoGallery")).First().RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
        main.Close(); Pump();
        Require(main.IsVisible && ((FrameworkElement)main.FindName("EditorDiscardBar")).IsVisible && ((Grid)main.FindName("PhotoOverlay")).Visibility == Visibility.Collapsed,
            "Window close from nested photo returns to dirty-editor confirmation");
        Click(main, "ContinueEditingButton"); Click(main, "EditorCloseButton"); Click(main, "DiscardEditorButton");
    }

    private static void Pump()
    {
        Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(() => { }));
        var windows = Application.Current?.Windows.OfType<MainWindow>().ToArray() ?? [];
        foreach (var window in windows)
        {
            var timer = System.Diagnostics.Stopwatch.StartNew();
            while (!window.Initialization.IsCompleted && timer.Elapsed < TimeSpan.FromSeconds(30))
            {
                Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(() => { }));
                Thread.Sleep(1);
            }
            if (!window.Initialization.IsCompleted) throw new TimeoutException("Desktop initialization timed out");
            window.Initialization.GetAwaiter().GetResult();
        }
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject parent) where T : DependencyObject
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
        {
            var child = VisualTreeHelper.GetChild(parent, index);
            if (child is T match) yield return match;
            foreach (var descendant in Descendants<T>(child)) yield return descendant;
        }
    }

    private static void Render(Window window, string path)
    {
        window.UpdateLayout();
        var target = new RenderTargetBitmap((int)window.ActualWidth, (int)window.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        target.Render(window);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(target));
        using var stream = File.Create(path);
        encoder.Save(stream);
    }
}
