using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Formats.Webp;
using Wardrobe.App;
using Wardrobe.Domain;
using Wardrobe.Persistence;
using Wardrobe.Persistence.Photos;

internal static partial class Program
{
    private static void RunPrimaryPhotoReviewSandbox(int finding)
    {
        var sandbox = Directory.CreateTempSubdirectory("wardrobe-primary-final-").FullName;
        var data = Path.Combine(sandbox, "data", "wardrobe"); var photos = Path.Combine(data, "photos");
        var source = Path.Combine(photos, "W901", "front.webp"); var studio = Path.Combine(photos, "W901", "studio", "front.webp");
        Directory.CreateDirectory(Path.GetDirectoryName(studio)!);
        using (var image = new Image<Rgba32>(160, 200))
        {
            for (var y = 0; y < 200; y++) for (var x = 0; x < 160; x++) image[x, y] = new((byte)(x * 7), (byte)(y * 13), (byte)(x * y));
            image.SaveAsWebp(source, new WebpEncoder { FileFormat = WebpFileFormatType.Lossless });
        }
        using (var image = new Image<Rgba32>(40, 50, new Rgba32(30, 30, 230))) image.SaveAsWebp(studio);
        var store = new WardrobeStore(Path.Combine(data, "wardrobe.db")); store.Initialize();
        var item = ClothingItem.Create("W901", "Camisa"); item.PrimaryColor = ColorFamily.White;
        item.AddPhoto(new("W901/front.webp", PhotoRole.Front, "front.webp", "front.webp")); store.Save(item);
        var choice = new PrimaryPhotoChoice("W901/front.webp", PhotoVariant.Original);
        if (finding != 2) new PrimaryPhotoPreferencesStore(data).Save(item.Id, choice);
        var oldCwd = Directory.GetCurrentDirectory(); Directory.SetCurrentDirectory(sandbox);
        var app = new Wardrobe.App.App { ShutdownMode = ShutdownMode.OnExplicitShutdown }; app.InitializeComponent();
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        MainWindow? main = null; var flags = BindingFlags.NonPublic | BindingFlags.Instance;
        try
        {
            if (finding == 1)
            {
                var valid = File.ReadAllBytes(source);
                foreach (var length in new[] { valid.Length / 4, valid.Length / 2, 3 * valid.Length / 4, valid.Length - 10 })
                {
                    File.WriteAllBytes(source, valid[..length]);
                    var result = new ItemRow(item, photos);
                    Require(result.PreviewPath == studio,
                        "Recognizable truncated WebP falls back without crashing catalogue construction (" + length + ")");
                }
                var brokenHuffman = valid.ToArray();
                Array.Clear(brokenHuffman, 25, 32); // Keep RIFF size and VP8L dimensions recognizable; damage the encoded tables.
                File.WriteAllBytes(source, brokenHuffman);
                Require(new ItemRow(item, photos).PreviewPath == studio, "Malformed WebP tables also fall back without escaping a decoder exception");
                Console.WriteLine("PASS: Truncated WebP never escapes presentation decoding."); return;
            }
            if (finding == 3) File.Delete(source);
            if (finding == 4) File.WriteAllText(source, "corrupt selected original");
            main = new MainWindow { Left = -10000, Top = -10000 }; main.Show(); Pump();
            var list = (ListBox)main.FindName("ItemsList"); list.SelectedItem = list.Items.Cast<ItemRow>().Single(row => row.Item.Id == item.Id);
            typeof(MainWindow).GetMethod("ShowSelectedDetail", flags)!.Invoke(main, null); Pump();
            var row = (ItemRow)list.SelectedItem;
            if (finding == 5)
            {
                var otherStudio = Path.Combine(photos, "W902", "studio", "front.webp");
                Directory.CreateDirectory(Path.GetDirectoryName(otherStudio)!);
                File.Copy(studio, otherStudio); File.Copy(source, Path.Combine(photos, "W902", "front.webp"));
                var foreignCard = new PhotoCard(new("W902/front.webp", PhotoRole.Front, "front.webp", "front.webp"), photos, "W901");
                Require(!foreignCard.OriginalAvailable && !foreignCard.StudioAvailable, "Card rejects a photo owned by a different garment");
                var viewer = new PhotoViewer("W901", new[] { foreignCard }, otherStudio, true);
                ((ContentControl)main.FindName("PhotoModalContent")).Content = viewer;
                ((Grid)main.FindName("PhotoOverlay")).Visibility = Visibility.Visible; Pump();
                Require(((System.Windows.Controls.Image)viewer.FindName("DetailImage")).Source is null &&
                    !((Button)viewer.FindName("UsePrimaryButton")).IsEnabled && !((Button)viewer.FindName("RemakeButton")).IsEnabled,
                    "Viewer retains the actual garment owner during availability rechecks");
            }
            else if (finding == 3)
            {
                Require(((TextBlock)main.FindName("PhotoSummary")).Text.Contains("elección se conserva"),
                    "Normal detail selection explains restart fallback to studio");
                var ledger = Path.Combine(data, "primary-photo-preferences.json"); File.WriteAllText(ledger, "{bad");
                typeof(MainWindow).GetMethod("LoadCatalog", flags)!.Invoke(main, null);
                list.SelectedItem = list.Items.Cast<ItemRow>().Single(r => r.Item.Id == item.Id); Pump();
                Require(((TextBlock)main.FindName("PhotoSummary")).Text.Contains("No se pudo leer"), "Normal selection explains corrupt preference fallback");
            }
            else if (finding == 4)
            {
                Require(row.PreviewPath == studio && row.Photos.Single().DisplayPath == studio && !row.Photos.Single().OriginalAvailable,
                    "Hero and gallery resolve the same readable fallback");
                typeof(MainWindow).GetMethod("OpenPhotos", flags)!.Invoke(main, [row, row.PreviewPath]); Pump();
                var viewer = (PhotoViewer)((ContentControl)main.FindName("PhotoModalContent")).Content!;
                Require(((RadioButton)viewer.FindName("StudioToggle")).IsChecked == true &&
                    ((System.Windows.Controls.Image)viewer.FindName("DetailImage")).Source is not null,
                    "Reopened viewer shows the resolved fallback instead of corrupt stored original");
                Require(!string.IsNullOrWhiteSpace(((TextBlock)viewer.FindName("PrimaryStatus")).Text), "Viewer explains unavailable stored choice");
                Require(new PrimaryPhotoPreferencesStore(data).Read(item.Id) == choice, "Fallback never erases stored choice");
                ((Button)viewer.FindName("CloseButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var remadeStudio = Path.Combine(photos, "W901", "studio", "remade.webp"); File.Copy(studio, remadeStudio);
                item.Photos.Clear(); item.AddPhoto(new("W901/remade.webp", PhotoRole.Front, "remade.webp", "remade.webp")); store.Save(item);
                typeof(MainWindow).GetMethod("LoadCatalog", flags)!.Invoke(main, null);
                list.SelectedItem = list.Items.Cast<ItemRow>().Single(r => r.Item.Id == item.Id); Pump();
                var remadeRow = (ItemRow)list.SelectedItem;
                Require(remadeRow.PreviewPath == remadeStudio && remadeRow.PhotoNotice is not null,
                    "Replacing a photo record keeps a visible fallback instead of leaving the hero blank");
                typeof(MainWindow).GetMethod("OpenPhotos", flags)!.Invoke(main, [remadeRow, remadeRow.PreviewPath]); Pump();
                viewer = (PhotoViewer)((ContentControl)main.FindName("PhotoModalContent")).Content!;
                Require(!string.IsNullOrWhiteSpace(((TextBlock)viewer.FindName("PrimaryStatus")).Text), "Viewer explains a replaced stored photo without erasing its preference");
            }
            else if (finding == 2)
            {
                var recommendations = (ItemsControl)main.FindName("RecommendationsList");
                var suggestion = new SuggestionRow(new(item, 10, "Prueba sintética"), photos);
                recommendations.ItemsSource = new[] { suggestion }; Pump();
                var recommendationImage = Descendants<System.Windows.Controls.Image>(recommendations).Single();
                var beforeSource = recommendations.ItemsSource;
                using (var image = new Image<Rgba32>(40, 50, new Rgba32(230, 30, 30))) image.SaveAsWebp(source);
                typeof(MainWindow).GetMethod("OpenPhotos", flags)!.Invoke(main, [suggestion.Row, suggestion.PreviewPath]); Pump();
                var viewer = (PhotoViewer)((ContentControl)main.FindName("PhotoModalContent")).Content!;
                ((RadioButton)viewer.FindName("OriginalToggle")).IsChecked = true;
                ((Button)viewer.FindName("UsePrimaryButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
                Require(IsPrimaryRed(recommendationImage.Source as BitmapSource), "Existing recommendation image updates its actual bitmap");
                Require(ReferenceEquals(beforeSource, recommendations.ItemsSource), "Photo refresh never regenerates recommendations");
                File.Delete(source); File.Delete(studio);
                ((Button)viewer.FindName("ResetPrimaryButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
                ((Button)viewer.FindName("CloseButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
                Require(!Descendants<Button>(recommendations).Single().IsEnabled, "Recommendation photo action also refreshes when no image remains");
            }
            Console.WriteLine("PASS: Primary-photo final finding " + finding);
        }
        finally { main?.Close(); app.Shutdown(); Directory.SetCurrentDirectory(oldCwd); }
    }
}
