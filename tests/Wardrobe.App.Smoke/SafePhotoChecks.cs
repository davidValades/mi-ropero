using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Wardrobe.App;
using Wardrobe.Domain;
using Wardrobe.Persistence;
using Wardrobe.Persistence.Photos;
using Wardrobe.Media;

internal static partial class Program
{
    private static void RunSafePhotosSandbox(string outputRoot)
    {
        var sandbox = Directory.CreateTempSubdirectory("wardrobe-safe-review-").FullName;
        var data = Path.Combine(sandbox, "data", "wardrobe");
        var photos = Path.Combine(data, "photos");
        Directory.CreateDirectory(photos);
        var source = Path.Combine(sandbox, "front.png");
        using (var image = new Image<Rgba32>(100, 150, new Rgba32(180, 180, 180)))
        {
            for (var y = 20; y < 130; y++) for (var x = 20; x < 80; x++) image[x, y] = new Rgba32(40, 60, 80);
            image.SaveAsPng(source);
        }
        var store = new WardrobeStore(Path.Combine(data, "wardrobe.db"));
        store.Initialize();
        store.Save(ClothingItem.Create("W901", "Camisa"));
        var oldCwd = Directory.GetCurrentDirectory();
        Directory.SetCurrentDirectory(sandbox);
        var app = new Wardrobe.App.App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.InitializeComponent();
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        var main = new MainWindow { Left = -10000, Top = -10000 };
        try
        {
            main.Show(); Pump();
            var flags = BindingFlags.NonPublic | BindingFlags.Instance;
            typeof(MainWindow).GetMethod("OpenEditor", flags)!.Invoke(main, [store.GetById("W901"), false]);
            var pending = (List<string>)typeof(MainWindow).GetField("_pendingPhotoPaths", flags)!.GetValue(main)!;
            pending.Add(source);
            var beforeOutbox = store.GetPendingSyncOperations().Count;
            var beforeCatalog = System.Text.Json.JsonSerializer.Serialize(store.GetAll());
            ((Button)main.FindName("SaveButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            WaitStyle(() => ((ContentControl)main.FindName("PhotoModalContent")).Content?.GetType().Name == "PhotoPreparationReview" ||
                !(bool)typeof(MainWindow).GetField("_editorBusy", flags)!.GetValue(main)!);
            var review = ((ContentControl)main.FindName("PhotoModalContent")).Content as FrameworkElement;
            Require(review?.GetType().Name == "PhotoPreparationReview", "New photo Save requires an in-window comparison before publication");
            Require(store.GetPendingSyncOperations().Count == beforeOutbox, "Preview does not enqueue an Upsert");
            Require(System.Text.Json.JsonSerializer.Serialize(store.GetAll()) == beforeCatalog, "Preview does not change catalog");
            Require(!Directory.Exists(Path.Combine(photos, "W901")), "Preview does not publish photo files");
            var saveButton = (Button)main.FindName("SaveButton");
            Require(!saveButton.IsEnabled && !((Button)main.FindName("EditorCloseButton")).IsEnabled,
                "Busy preparation disables Save and editor Close");
            saveButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            main.Close(); Pump();
            Require(main.IsVisible && ((ContentControl)main.FindName("PhotoModalContent")).Content == review,
                "Busy handler blocks duplicate Save and window Close");
            var beforeSelected = (ClothingItem?)typeof(MainWindow).GetField("_selectedItem", flags)!.GetValue(main);
            var items = (ListBox)main.FindName("ItemsList");
            var other = items.Items.Cast<ItemRow>().FirstOrDefault(row => row.Item.Id != beforeSelected?.Id);
            if (other is not null) items.SelectedItem = other;
            Require(((ClothingItem?)typeof(MainWindow).GetField("_selectedItem", flags)!.GetValue(main))?.Id == beforeSelected?.Id,
                "Busy preparation cannot switch selected garment");
            var oldSource = File.ReadAllBytes(source);
            File.WriteAllText(source, "changed while reviewing");
            ((Button)review!.FindName("ApplyButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Require(((ContentControl)main.FindName("PhotoModalContent")).Content == review &&
                ((TextBlock)review.FindName("ReviewStatus")).Text.Contains("ha cambiado"), "Changed source rejects actual Apply");
            File.WriteAllBytes(source, oldSource);
            ((Button)review!.FindName("CancelButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            WaitStyle(() => !(bool)typeof(MainWindow).GetField("_editorBusy", flags)!.GetValue(main)!);
            Require(System.Text.Json.JsonSerializer.Serialize(store.GetAll()) == beforeCatalog && store.GetPendingSyncOperations().Count == beforeOutbox,
                "Cancel preserves catalog and outbox");
            Require((bool)typeof(MainWindow).GetField("_editorOpen", flags)!.GetValue(main)!, "Cancel returns to the unsaved garment editor");
            Require(((Grid)main.FindName("EditorOverlay")).IsKeyboardFocusWithin, "Cancellation restores keyboard focus to the editor");
            var label = Path.Combine(sandbox, "label.png");
            using (var image = new Image<Rgba32>(80, 100, new Rgba32(190, 170, 150))) image.SaveAsPng(label);
            pending.Add(label);
            ((Button)main.FindName("SaveButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            WaitStyle(() => ((ContentControl)main.FindName("PhotoModalContent")).Content is PhotoPreparationReview);
            var secondReview = (PhotoPreparationReview)((ContentControl)main.FindName("PhotoModalContent")).Content;
            var photoList = (ListBox)secondReview.FindName("PhotoList");
            var labelPhoto = photoList.Items.Cast<PreparedGarmentPhoto>().Single(photo => photo.Imported.Photo.Role == PhotoRole.Label);
            Require(labelPhoto.Mode == StudioProcessingMode.FrameOnly, "Labels retain full image rather than garment segmentation");
            photoList.SelectedIndex = 1;
            Require(!((Button)secondReview.FindName("SeparateButton")).IsEnabled, "Labels cannot enable garment background separation");
            photoList.SelectedIndex = 0;
            ((Button)secondReview.FindName("KeepCompleteButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            WaitStyle(() => !secondReview.IsBusy);
            Require(secondReview.ReviewedPhotos is null, "Keeping full image still presents its result before Apply");
            var rendered = Path.Combine(outputRoot, "artifacts", "safe-photos", "task3");
            Directory.CreateDirectory(rendered);
            Render(main, Path.Combine(rendered, "review-large.png"));
            main.Width = 1100; main.Height = 700;
            secondReview.LayoutTransform = new System.Windows.Media.ScaleTransform(2, 2); Pump();
            var reviewScroll = Descendants<ScrollViewer>(secondReview).First();
            reviewScroll.ScrollToBottom(); Pump();
            Require(((Button)secondReview.FindName("ApplyButton")).IsVisible && ((Button)secondReview.FindName("ApplyButton")).ActualWidth > 0,
                "Review actions remain accessible at 200 percent with scrolling");
            Render(main, Path.Combine(rendered, "review-small-200.png"));
            secondReview.LayoutTransform = System.Windows.Media.Transform.Identity;
            ((Button)secondReview.FindName("ApplyButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Require(store.GetPendingSyncOperations().Count == beforeOutbox, "First photo approval does not publish a partial session");
            ((Button)secondReview.FindName("ApplyButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            WaitStyle(() => !(bool)typeof(MainWindow).GetField("_editorBusy", flags)!.GetValue(main)!);
            Require(store.GetById("W901")!.Photos.Count == 2 && store.GetPendingSyncOperations().Count == beforeOutbox + 1,
                "Two explicitly reviewed photos publish in one durable garment Upsert");
            foreach (var photo in store.GetById("W901")!.Photos)
            {
                var studio = Path.Combine(photos, "W901", "studio", Path.GetFileName(photo.RelativePath));
                Require(new StudioApprovalStore(photos).GetStatus(photo.RelativePath, StudioPublicationService.Hash(studio)) == StudioApprovalStatus.Approved,
                    "Published studio is approved for its actual bytes");
            }
            Require(File.ReadAllBytes(source).SequenceEqual(oldSource) && File.Exists(label), "All external originals remain unchanged");
            var savedRow = new ItemRow(store.GetById("W901")!, photos);
            typeof(MainWindow).GetMethod("OpenPhotos", flags)!.Invoke(main, [savedRow, savedRow.PreviewPath]); Pump();
            var viewer = (PhotoViewer)((ContentControl)main.FindName("PhotoModalContent")).Content;
            var remake = viewer.FindName("RemakeButton") as Button;
            Require(remake is not null && remake.IsEnabled, "Existing approved photos have an explicit individual remake action");
            var oldCard = savedRow.Photos.Single(photo => photo.Photo.Role == PhotoRole.Front);
            var oldLocalHash = StudioPublicationService.Hash(oldCard.OriginalPath);
            var oldStudioHash = StudioPublicationService.Hash(oldCard.StudioPath);
            remake!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            WaitStyle(() => ((ContentControl)main.FindName("PhotoModalContent")).Content is PhotoPreparationReview);
            var remakeReview = (PhotoPreparationReview)((ContentControl)main.FindName("PhotoModalContent")).Content;
            ((Button)remakeReview.FindName("CancelButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            WaitStyle(() => !(bool)typeof(MainWindow).GetField("_mediaBusy", flags)!.GetValue(main)!);
            Require(store.GetPendingSyncOperations().Count == beforeOutbox + 1 &&
                StudioPublicationService.Hash(oldCard.OriginalPath) == oldLocalHash && StudioPublicationService.Hash(oldCard.StudioPath) == oldStudioHash,
                "Cancel individual remake keeps both previous versions and outbox");
            typeof(MainWindow).GetMethod("OpenPhotos", flags)!.Invoke(main, [savedRow, savedRow.PreviewPath]); Pump();
            viewer = (PhotoViewer)((ContentControl)main.FindName("PhotoModalContent")).Content;
            ((Button)viewer.FindName("RemakeButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            WaitStyle(() => ((ContentControl)main.FindName("PhotoModalContent")).Content is PhotoPreparationReview);
            remakeReview = (PhotoPreparationReview)((ContentControl)main.FindName("PhotoModalContent")).Content;
            ((Button)remakeReview.FindName("ApplyButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            WaitStyle(() => !(bool)typeof(MainWindow).GetField("_mediaBusy", flags)!.GetValue(main)!);
            var remade = store.GetById("W901")!;
            Require(remade.Photos.Count == 2 && remade.Photos.Single(photo => photo.Role == PhotoRole.Front).RelativePath != oldCard.Photo.RelativePath,
                "Reviewed remake replaces only the chosen photo record with new WebP");
            Require(store.GetPendingSyncOperations().Count == beforeOutbox + 2, "Individual remake queues exactly one additional Upsert");
            Require(StudioPublicationService.Hash(oldCard.OriginalPath) == oldLocalHash && StudioPublicationService.Hash(oldCard.StudioPath) == oldStudioHash,
                "Applied remake retains previous original and approved studio files");
            var manual = new ManualCropWindow(source) { Owner = main, Left = -10000, Top = -10000 };
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                File.AppendAllText(source, "changed during manual framing");
                ((Button)manual.FindName("ApplyButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                if (manual.IsVisible) ((Button)manual.FindName("CancelButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            };
            timer.Start();
            var framed = manual.ShowDialog();
            Require(framed != true && manual.PreparedOutputPath is null, "Manual framing cannot apply after its source changes");
            manual.CleanupTemporaryFiles();
            Console.WriteLine("PASS: Safe photo review, focus, stale-source rejection, labels and joint publication.");
        }
        finally { main.Close(); app.Shutdown(); Directory.SetCurrentDirectory(oldCwd); }
    }
}
