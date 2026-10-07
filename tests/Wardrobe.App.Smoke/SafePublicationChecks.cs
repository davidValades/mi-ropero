using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Threading;
using System.Windows.Controls;
using Microsoft.Data.Sqlite;
using Wardrobe.Media;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Wardrobe.App;
using Wardrobe.Domain;
using Wardrobe.Persistence;
using Wardrobe.Persistence.Photos;

internal static partial class Program
{
    private static void RunSafePublicationSandbox(string outputRoot)
    {
        var sandbox = Directory.CreateTempSubdirectory("wardrobe-safe-startup-").FullName;
        var data = Path.Combine(sandbox, "data", "wardrobe");
        var photos = Path.Combine(data, "photos");
        var studio = Path.Combine(photos, "W901", "studio", "front.webp");
        var source = Path.Combine(photos, "W901", "front.webp");
        Directory.CreateDirectory(Path.GetDirectoryName(studio)!);
        using (var image = new Image<Rgba32>(40, 50, new Rgba32(240, 220, 200))) image.SaveAsWebp(source);
        using (var image = new Image<Rgba32>(40, 50, new Rgba32(20, 80, 100))) image.SaveAsWebp(studio);
        File.Copy(source, Path.Combine(photos, "W901", "back.webp"));
        File.WriteAllText(Path.Combine(photos, ".studio-version"), "old-approved-ai-studio");
        File.WriteAllText(Path.Combine(photos, "studio-review.md"), "- `W901/front.webp` — Revisar");
        var store = new WardrobeStore(Path.Combine(data, "wardrobe.db"));
        store.Initialize();
        var item = ClothingItem.Create("W901", "Camisa");
        item.AddPhoto(new("W901/front.webp", PhotoRole.Front, "front.webp", "W901/front.webp"));
        store.Save(item);
        var originalHash = StudioPublicationService.Hash(source);
        var studioHash = StudioPublicationService.Hash(studio);
        var oldCwd = Directory.GetCurrentDirectory();
        Directory.SetCurrentDirectory(sandbox);
        var app = new Wardrobe.App.App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.InitializeComponent();
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        var main = new MainWindow { Left = -10000, Top = -10000 };
        var pending = store.GetPendingSyncOperations().Count;
        try
        {
            main.Show(); Pump();
            WaitStyle(() => !(bool)typeof(MainWindow).GetField("_mediaBusy", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(main)!);
            Require(DataPaths.FindDataRoot() == data, "Startup uses only synthetic data");
            Require(StudioPublicationService.Hash(source) == originalHash, "Startup keeps source bytes");
            Require(StudioPublicationService.Hash(studio) == studioHash, "Startup never regenerates an existing studio photo");
            Require(!File.Exists(Path.Combine(photos, "W901", "studio", "back.webp")), "Startup never silently creates a missing studio photo");
            Require(File.ReadAllText(Path.Combine(photos, ".studio-version")) == "old-approved-ai-studio", "Startup does not claim new generation");
            Require(store.GetPendingSyncOperations().Count == pending, "Startup never queues silent photo changes");
            Require(new StudioApprovalStore(photos).GetStatus("W901/front.webp", studioHash) == StudioApprovalStatus.Pending,
                "Startup cannot silently approve a review");
            var review = new ReviewWindow(photos, store) { Owner = main, Left = -10000, Top = -10000 };
            review.Show(); Pump();
            try
            {
                ((Button)review.FindName("ApproveButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Console.WriteLine("Review action: " + ((TextBlock)review.FindName("ActionStatus")).Text);
                Require(new StudioApprovalStore(photos).GetStatus("W901/front.webp", studioHash) == StudioApprovalStatus.Approved,
                    "Actual approve action binds consent to displayed bytes");
                Require(store.GetPendingSyncOperations().Count == pending + 1, "Actual approve queues garment Upsert");
                Require(StudioPublicationService.Hash(source) == originalHash, "Approval retains original bytes");
            }
            finally { review.Close(); }
            new StudioReviewStore().Replace(photos, new[] { new StudioReviewEntry("W901/front.webp", "Synthetic pending review") });
            new StudioApprovalStore(photos).MarkPending("W901/front.webp");
            using var connection = new SqliteConnection("Data Source=" + Path.Combine(data, "wardrobe.db") + ";Pooling=False");
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "CREATE TRIGGER fail_photo_save BEFORE UPDATE ON clothing_items BEGIN SELECT RAISE(ABORT, 'synthetic save failure'); END;";
            command.ExecuteNonQuery();
            var failedReview = new ReviewWindow(photos, store) { Owner = main, Left = -10000, Top = -10000 };
            failedReview.Show(); Pump();
            try
            {
                Exception? thrown = null;
                try { ((Button)failedReview.FindName("ApproveButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); }
                catch (Exception exception) { thrown = exception; }
                Require(thrown is null, "Database Save failure remains an honest UI error, not a crash");
                Require(((TextBlock)failedReview.FindName("ActionStatus")).Text.Contains("No se pudo"), "Failed review does not report success");
                Require(store.GetPendingSyncOperations().Count == pending + 1, "Failed review leaves outbox unchanged");
                Require(new StudioApprovalStore(photos).GetStatus("W901/front.webp", studioHash) == StudioApprovalStatus.Pending,
                    "Failed review restores pending consent");
            }
            finally { failedReview.Close(); }
            command.CommandText = "DROP TRIGGER fail_photo_save"; command.ExecuteNonQuery();
            var staleReview = new ReviewWindow(photos, store) { Owner = main, Left = -10000, Top = -10000 };
            staleReview.Show(); Pump();
            string? newerHash = null;
            var cropTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
            cropTimer.Tick += (_, _) =>
            {
                var crop = app.Windows.OfType<ManualCropWindow>().FirstOrDefault(window => window.IsVisible);
                if (crop is null) return;
                cropTimer.Stop();
                using (var image = new Image<Rgba32>(40, 50, new Rgba32(22, 130, 200))) image.SaveAsWebp(studio);
                newerHash = StudioPublicationService.Hash(studio);
                var approvals = new StudioApprovalStore(photos);
                var next = approvals.MarkPending("W901/front.webp");
                approvals.TryApprove("W901/front.webp", next.Generation, newerHash);
                ((Button)crop.FindName("ApplyButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            };
            cropTimer.Start();
            try
            {
                ((Button)staleReview.FindName("AdjustCropButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Require(newerHash is not null && StudioPublicationService.Hash(studio) == newerHash,
                    "Legacy crop rejects stale studio destination and preserves later writer bytes");
                Require(((TextBlock)staleReview.FindName("ActionStatus")).Text.Contains("ha cambiado"), "Stale framing reports re-review required");
                Require(store.GetPendingSyncOperations().Count == pending + 1, "Stale framing leaves outbox unchanged");
            }
            finally { cropTimer.Stop(); staleReview.Close(); }
            new StudioReviewStore().Replace(photos, new[] { new StudioReviewEntry("W901/front.webp", "Synthetic crop Save failure") });
            new StudioApprovalStore(photos).MarkPending("W901/front.webp");
            command.CommandText = "CREATE TRIGGER fail_photo_save BEFORE UPDATE ON clothing_items BEGIN SELECT RAISE(ABORT, 'synthetic crop failure'); END;";
            command.ExecuteNonQuery();
            var cropFailureReview = new ReviewWindow(photos, store) { Owner = main, Left = -10000, Top = -10000 };
            cropFailureReview.Show(); Pump();
            var failureTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
            failureTimer.Tick += (_, _) =>
            {
                var crop = app.Windows.OfType<ManualCropWindow>().FirstOrDefault(window => window.IsVisible);
                if (crop is null) return;
                failureTimer.Stop();
                ((Button)crop.FindName("ApplyButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            };
            failureTimer.Start();
            try
            {
                Exception? cropError = null;
                try { ((Button)cropFailureReview.FindName("AdjustCropButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); }
                catch (Exception exception) { cropError = exception; }
                Require(cropError is null, "Actual legacy crop SQLite failure stays recoverable without WPF crash");
                Require(((TextBlock)cropFailureReview.FindName("ActionStatus")).Text.Contains("No se pudo"), "Failed crop does not report success");
                Require(StudioPublicationService.Hash(studio) == newerHash && store.GetPendingSyncOperations().Count == pending + 1,
                    "Failed legacy crop restores later studio bytes and leaves outbox unchanged");
            }
            finally { failureTimer.Stop(); cropFailureReview.Close(); }
            Console.WriteLine("PASS: Safe startup keeps original, studio and pending consent unchanged.");
        }
        finally { main.Close(); app.Shutdown(); Directory.SetCurrentDirectory(oldCwd); }
    }
}
