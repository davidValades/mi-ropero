using System.Diagnostics;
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
using Wardrobe.App.Today;
using Wardrobe.Domain;
using Wardrobe.Persistence;
using Wardrobe.Persistence.Today;
using Wardrobe.Persistence.Photos;
using Wardrobe.Today;

internal static partial class Program
{
    private static void RunGarmentDetailLoadingChecks(string scenario)
    {
        var root = Directory.CreateTempSubdirectory("wardrobe-detail-loading-").FullName;
        var data = Directory.CreateDirectory(Path.Combine(root, "data")).FullName;
        var photos = Directory.CreateDirectory(Path.Combine(data, "photos")).FullName;
        var secure = Directory.CreateDirectory(Path.Combine(root, "secure")).FullName;
        var clock = new TodaySmokeClock();
        var store = new WardrobeStore(Path.Combine(data, "wardrobe.db"), clock); store.Initialize();
        foreach (var seed in WardrobeSeedData.Items) { store.Save(ClothingItem.Create(seed.Id, seed.Category)); store.Trash(seed.Id); }
        foreach (var (id, color) in new[] { ("DETAIL-A", new Rgba32(230, 30, 30)), ("DETAIL-B", new Rgba32(30, 30, 230)) })
        {
            Directory.CreateDirectory(Path.Combine(photos, id));
            using var image = new SixLabors.ImageSharp.Image<Rgba32>(2048, 2560, color);
            image.SaveAsWebp(Path.Combine(photos, id, "front.webp"));
            image.SaveAsWebp(Path.Combine(photos, id, "label.webp"));
            var item = TodayItem(id, "Camisa", ColorFamily.White); item.Brand = id; item.Size = "L"; item.Materials = "Algodón";
            item.AddPhoto(new($"{id}/front.webp", PhotoRole.Front, "front.webp", "front.webp"));
            item.AddPhoto(new($"{id}/label.webp", PhotoRole.Label, "label.webp", "label.webp")); store.Save(item);
        }
        for (var i = 0; i < (scenario == "skeleton-batch" ? 48 : 24); i++)
        {
            var id = $"MATCH-{i:00}";
            Directory.CreateDirectory(Path.Combine(photos, id));
            File.Copy(Path.Combine(photos, "DETAIL-A", "front.webp"), Path.Combine(photos, id, "front.webp"));
            var item = TodayItem(id, i % 2 == 0 ? "Pantalón" : "Zapatillas", ColorFamily.Navy);
            item.AddPhoto(new($"{id}/front.webp", PhotoRole.Front, "front.webp", "front.webp")); store.Save(item);
        }
        if (scenario is "freshness" or "editor-freshness" or "editor-cancel-pending" or "editor-secondary")
        {
            Directory.CreateDirectory(Path.Combine(photos, "DETAIL-A", "studio"));
            File.Copy(Path.Combine(photos, "DETAIL-B", "front.webp"), Path.Combine(photos, "DETAIL-A", "studio", "front.webp"));
            if (scenario == "editor-secondary")
                File.Copy(Path.Combine(photos, "DETAIL-B", "front.webp"), Path.Combine(photos, "DETAIL-A", "studio", "label.webp"));
        }
        if (scenario == "primary-viewer")
            new PrimaryPhotoPreferencesStore(data).Save("DETAIL-A", new("DETAIL-A/label.webp", PhotoVariant.Original));
        var identity = new TodaySmokeIdentity();
        using var cache = new FileTodayWeatherStore(data);
        var weather = new TodayWeatherCoordinator(identity, cache, new TodaySmokeClient(), new TodaySmokeEnvironment { Online = false }, clock);
        TodayView Factory(WardrobeStore s, string p, TimeProvider c) => new(new(new(s, () => identity.Id), weather, c), weather,
            new(new FakeDesktopLocation(), c), s, p, c);
        var app = CreateSmokeApplication();
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        var main = new MainWindow(data, secure, clock, Factory) { Left = -20000, Top = -20000, ShowInTaskbar = false, ShowActivated = false };
        var photoGate = (SemaphoreSlim)typeof(ItemRow).GetField("PreparationSlot", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
        var held = false;
        try
        {
            main.Show(); Pump(); Click(main, "SideNavArmarioButton");
            var list = (ListBox)main.FindName("ItemsList");
            var a = list.Items.Cast<ItemRow>().Single(row => row.Item.Id == "DETAIL-A");
            var b = list.Items.Cast<ItemRow>().Single(row => row.Item.Id == "DETAIL-B");
            var pending = store.GetPendingSyncOperations().Count;
            var before = System.Text.Json.JsonSerializer.Serialize(store.GetAll());
            list.SelectedItem = a;
            void Open() => list.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(main), 0, Key.Enter)
                { RoutedEvent = Keyboard.PreviewKeyDownEvent });
            if (scenario == "editor-cancel-pending")
            {
                Open(); Pump();
                WaitDetail(() => ((System.Windows.Controls.Image)main.FindName("HeroImage")).Source is not null);
                new StudioApprovalStore(photos).MarkPending("DETAIL-A/front.webp");
                held = photoGate.Wait(TimeSpan.FromSeconds(20)); Require(held, "CancelEditorPhotoBarrierAcquired");
                Click(main, "EditItemButton"); Click(main, "EditorCloseButton");
                Require(((System.Windows.Controls.Image)main.FindName("HeroImage")).Source is null && ((ItemsControl)main.FindName("PhotoGallery")).Items.Count == 0,
                    "CancelledEditorDoesNotExposeUnvalidatedRetainedPhotos");
                photoGate.Release(); held = false;
                WaitDetail(() => ((System.Windows.Controls.Image)main.FindName("HeroImage")).Source is not null);
                Require(IsPrimaryRed(((System.Windows.Controls.Image)main.FindName("HeroImage")).Source as BitmapSource),
                    "DetailPhotoValidationCompletesAfterEditorCancellation");
            }
            else if (scenario == "editor-secondary")
            {
                Open(); Pump();
                WaitDetail(() => ((System.Windows.Controls.Image)main.FindName("HeroImage")).Source is not null);
                new StudioApprovalStore(photos).MarkPending("DETAIL-A/label.webp");
                Click(main, "EditItemButton");
                WaitDetail(() => ((ItemsControl)main.FindName("EditorPhotoGallery")).Items.Count == 2);
                Click(main, "EditorCloseButton");
                Require(((ItemsControl)main.FindName("PhotoGallery")).Items.Cast<PhotoCard>().Single(photo => photo.Photo.Role == PhotoRole.Label).DisplayPath ==
                    Path.Combine(photos, "DETAIL-A", "label.webp"), "EditorRefreshesSecondaryDetailPhotosWhenPrimaryPathIsUnchanged");
            }
            else if (scenario == "editor-before-apply")
            {
                a.ApplyPhotoPresentation(new(null, null, []));
                Open();
                var preparation = (Task<PreparedPhotoPresentation>)typeof(ItemRow).GetField("_preparation", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(a)!;
                preparation.GetAwaiter().GetResult(); // Hold this dispatcher: worker finished, UI has not applied its result.
                Require(a.Photos.Count == 0 && a.PreviewPath is null, "PhotoWorkerCanFinishBeforeItsUiContinuation");
                ((Button)main.FindName("EditItemButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
                WaitDetail(() => ((ItemsControl)main.FindName("EditorPhotoGallery")).Items.Count == 2);
                Click(main, "EditorCloseButton");
                WaitDetail(() => ((System.Windows.Controls.Image)main.FindName("HeroImage")).Source is not null);
                Require(IsPrimaryRed(((System.Windows.Controls.Image)main.FindName("HeroImage")).Source as BitmapSource),
                    "EditorEntryBeforeUiApplicationDoesNotStrandTheDetailPhoto");
            }
            else if (scenario is "freshness" or "editor-freshness")
            {
                Open(); Pump();
                WaitDetail(() => ((System.Windows.Controls.Image)main.FindName("HeroImage")).Source is not null);
                Require(!IsPrimaryRed(((System.Windows.Controls.Image)main.FindName("HeroImage")).Source as BitmapSource), "DetailInitiallyShowsTheApprovedStudioPhoto");
                if (scenario == "freshness") Click(main, "BackToGalleryButton");
                new StudioApprovalStore(photos).MarkPending("DETAIL-A/front.webp");
                if (scenario == "editor-freshness")
                {
                    Click(main, "EditItemButton");
                    WaitDetail(() => ((ItemsControl)main.FindName("EditorPhotoGallery")).Items.Count == 2);
                    Require(((ItemsControl)main.FindName("EditorPhotoGallery")).Items.Cast<PhotoCard>().Single(photo => photo.Photo.Role == PhotoRole.Front).DisplayPath ==
                        Path.Combine(photos, "DETAIL-A", "front.webp"), "EditorEntryRevalidatesCompletedStudioApproval");
                    Click(main, "EditorCloseButton");
                    WaitDetail(() => ((System.Windows.Controls.Image)main.FindName("HeroImage")).Source is not null);
                    Require(IsPrimaryRed(((System.Windows.Controls.Image)main.FindName("HeroImage")).Source as BitmapSource) &&
                        ((ItemsControl)main.FindName("PhotoGallery")).Items.Cast<PhotoCard>().Single(photo => photo.Photo.Role == PhotoRole.Front).DisplayPath ==
                            Path.Combine(photos, "DETAIL-A", "front.webp"),
                        "ClosingEditorDoesNotRestoreTheSupersededStudioPhoto");
                }
                else
                {
                    Open(); Pump();
                    WaitDetail(() => ((System.Windows.Controls.Image)main.FindName("HeroImage")).Source is not null);
                    Require(IsPrimaryRed(((System.Windows.Controls.Image)main.FindName("HeroImage")).Source as BitmapSource),
                        "ReopeningDetailRevalidatesStudioApprovalBeforeShowingCachedPhotos");
                }
            }
            else if (scenario == "reload")
            {
                Open(); Pump();
                WaitDetail(() => ((System.Windows.Controls.Image)main.FindName("HeroImage")).Source is not null);
                typeof(MainWindow).GetMethod("ReloadKeepingContext", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(main, null); Pump();
                Require(((ItemsControl)main.FindName("RecommendationsList")).Items.Count == 0,
                    "InformationReloadDoesNotPrepareHiddenRecommendations");
            }
            else if (scenario == "skeleton-batch")
            {
                // Exercise more than the old 36-photo cap without decoding full-size originals.
                var rows = list.Items.Cast<ItemRow>().ToArray();
                var scheduled = (System.Windows.Threading.DispatcherTimer)typeof(MainWindow).GetField("_realizedPhotoPresentationTimer", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(main)!;
                scheduled.Stop(); scheduled.Interval = TimeSpan.FromDays(1);
                typeof(MainWindow).GetMethod("QueuePhotoPresentation", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(main, [rows, null]);
                WaitDetail(() => rows.All(row => !row.IsThumbnailPresentationPending));
                Require(rows.Length == 50 && rows.All(row => row.PreviewPath is not null),
                    "WholeGalleryBatchPreparesEveryRequestedPhotoBeyondThirtySix");
            }
            else if (scenario == "benchmark")
            {
                var samples = new List<double>();
                for (var i = 0; i < 6; i++)
                {
                    list.SelectedItem = i % 2 == 0 ? a : b;
                    var timer = Stopwatch.StartNew(); Open(); var handler = timer.Elapsed.TotalMilliseconds; Pump();
                    Console.WriteLine($"DETAIL_SAMPLE {i}: handler={handler:0.0}ms rendered={timer.Elapsed.TotalMilliseconds:0.0}ms");
                    samples.Add(timer.Elapsed.TotalMilliseconds);
                    WaitDetail(() => ((System.Windows.Controls.Image)main.FindName("HeroImage")).Source is not null);
                    Click(main, "BackToGalleryButton");
                }
                Console.WriteLine($"DETAIL_BENCHMARK median={samples.Order().ElementAt(samples.Count / 2):0.0}ms; first={samples[0]:0.0}ms; garments=26; photos=28; source=2048x2560");
            }
            else
            {
                held = photoGate.Wait(TimeSpan.FromSeconds(20));
                Require(held, "GarmentDetailPhotoBarrierAcquired");
                Open(); Pump();
                Require(((FrameworkElement)main.FindName("DetailPanel")).IsVisible && ((TextBlock)main.FindName("ItemFacts")).Text.Contains("Algodón"),
                    "InformationIsUsableWhilePhotoPreparationIsBlocked");
                Require(((ItemsControl)main.FindName("RecommendationsList")).Items.Count == 0,
                    "InformationDoesNotPrepareHiddenOutfitRecommendations");
                Require(a.Photos.Count == 0, "InformationDoesNotSynchronouslyDecodeTheGarmentGallery");
                if (scenario == "primary-viewer")
                {
                    typeof(MainWindow).GetMethod("OpenPhotos", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(main, [a, null]);
                    photoGate.Release(); held = false;
                    WaitDetail(() => ((ContentControl)main.FindName("PhotoModalContent")).Content is PhotoViewer);
                    var viewer = (PhotoViewer)((ContentControl)main.FindName("PhotoModalContent")).Content;
                    Pump();
                    Require(((TextBlock)viewer.FindName("PhotoCaption")).Text.StartsWith("Etiqueta", StringComparison.Ordinal),
                        "PendingPhotoViewerUsesTheResolvedPrimaryPhoto");
                    ((Button)viewer.FindName("CloseButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
                }
                else if (scenario == "photo-click")
                {
                    Require(!((Button)main.FindName("HeroPhotoButton")).IsEnabled, "HeroPhotoStaysDisabledUntilCurrentPreparationCompletes");
                    ((RadioButton)main.FindName("GarmentActivityTab")).IsChecked = true;
                    ((RadioButton)main.FindName("GarmentInformationTab")).IsChecked = true; Pump();
                    Require(!((Button)main.FindName("HeroPhotoButton")).IsEnabled, "SwitchingTabsCannotEnableAnUnpreparedPhoto");
                    typeof(MainWindow).GetMethod("OpenPhotos", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(main, [a, null]);
                    list.SelectedItem = b; Pump();
                    photoGate.Release(); held = false;
                    AwaitToday(a.RefreshPhotoPresentationAsync()); Pump();
                    Require(((FrameworkElement)main.FindName("PhotoOverlay")).Visibility == Visibility.Collapsed,
                        "PendingPhotoClickCannotOpenThePreviousGarmentAfterSelectionChanges");
                }
                else if (scenario == "overlay")
                {
                    Click(main, "CreateOutfitButton");
                    var dashboard = (WardrobeDashboard)((ContentControl)main.FindName("PhotoModalContent")).Content;
                    ((Button)dashboard.FindName("CloseButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
                    Require(((FrameworkElement)main.FindName("PhotoOverlay")).Visibility == Visibility.Collapsed, "TemporaryOutfitOverlayClosesWithoutReplacingTheGarment");
                    photoGate.Release(); held = false;
                    WaitDetail(() => ((System.Windows.Controls.Image)main.FindName("HeroImage")).Source is not null);
                    Require(IsPrimaryRed(((System.Windows.Controls.Image)main.FindName("HeroImage")).Source as BitmapSource),
                        "TemporaryOutfitNavigationDoesNotStrandTheGarmentPhoto");
                }
                else if (scenario == "editor")
                {
                    Click(main, "EditItemButton");
                    var size = (TextBox)main.FindName("SizeBox"); size.Text = "XL";
                    Require(((FrameworkElement)main.FindName("EditorOverlay")).IsVisible && ((ItemsControl)main.FindName("EditorPhotoGallery")).Items.Count == 0,
                        "EditorOpensWithoutWaitingForPhotoPreparation");
                    photoGate.Release(); held = false;
                    WaitDetail(() => ((ItemsControl)main.FindName("EditorPhotoGallery")).Items.Count == 2);
                    Require(size.Text == "XL", "LateEditorPhotosDoNotOverwriteTypedGarmentFields");
                    Click(main, "EditorCloseButton"); Click(main, "DiscardEditorButton");
                }
                else if (scenario == "navigation")
                {
                    list.SelectedItem = b; Pump();
                    Require(((TextBlock)main.FindName("ItemIdentifier")).Text == "DETAIL-B" && ((System.Windows.Controls.Image)main.FindName("HeroImage")).Source is null,
                        "ChangingGarmentsClearsThePreviousPhotoImmediately");
                    Click(main, "BackToGalleryButton");
                    photoGate.Release(); held = false;
                    AwaitToday(a.RefreshPhotoPresentationAsync()); AwaitToday(b.RefreshPhotoPresentationAsync()); Pump();
                    Require(!((FrameworkElement)main.FindName("DetailPanel")).IsVisible && ((ItemsControl)main.FindName("PhotoGallery")).Items.Count == 0,
                        "LatePhotoPreparationCannotRestoreAnAbandonedGarmentDetail");
                    Open(); Pump();
                    WaitDetail(() => ((System.Windows.Controls.Image)main.FindName("HeroImage")).Source is not null);
                    Require(((ItemsControl)main.FindName("PhotoGallery")).Items.Cast<PhotoCard>().All(photo => photo.ItemId == "DETAIL-B") &&
                        !IsPrimaryRed(((System.Windows.Controls.Image)main.FindName("HeroImage")).Source as BitmapSource),
                        "ReopenedGarmentShowsOnlyItsOwnPhotosAfterOutOfOrderLoads");
                }
                else if (scenario == "information")
                {
                    var surface = (PhotoBatch)main.FindName("DetailLoadingSurface");
                    Require(surface.IsLoading && surface.Child.Opacity == 0,
                        "WholeDetailWaitsForPrimaryAndSecondaryPhotos");
                    photoGate.Release(); held = false;
                    WaitDetail(() => ((System.Windows.Controls.Image)main.FindName("HeroImage")).Source is not null && ((ItemsControl)main.FindName("PhotoGallery")).Items.Count == 2);
                    Require(IsPrimaryRed(((System.Windows.Controls.Image)main.FindName("HeroImage")).Source as BitmapSource), "InformationEventuallyDisplaysTheSelectedGarmentPhoto");
                    WaitDetail(() => !surface.IsLoading);
                    Require(surface.Child.Opacity == 1 && Descendants<AsyncPhoto>(surface).All(photo => photo.Source is not null),
                        "WholeDetailRevealsOnlyAfterEveryThumbnailIsReady");
                    ((RadioButton)main.FindName("GarmentOutfitTab")).IsChecked = true; Pump();
                    Require(((ItemsControl)main.FindName("RecommendationsList")).Items.Count > 0, "OutfitRecommendationsRemainAvailableOnDemand");
                }
                else throw new ArgumentException("Unknown garment detail scenario.", nameof(scenario));
            }
            Require(store.GetPendingSyncOperations().Count == pending && System.Text.Json.JsonSerializer.Serialize(store.GetAll()) == before,
                "ReadingGarmentDetailsDoesNotModifyInventoryOrSynchronization");
        }
        finally { if (held) photoGate.Release(); main.Close(); Pump(); app.Shutdown(); }
        Console.WriteLine("PASS: Garment detail loading " + scenario);
    }

    private static void WaitDetail(Func<bool> ready)
    {
        var timer = Stopwatch.StartNew();
        while (!ready() && timer.Elapsed < TimeSpan.FromSeconds(30)) { Pump(); Thread.Sleep(5); }
        Require(ready(), "GarmentDetailPhotoRequestCompletes");
    }
}
