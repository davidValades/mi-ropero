using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Wardrobe.App;
using Wardrobe.Contracts;
using Wardrobe.Domain;
using Wardrobe.Persistence;
using Wardrobe.Persistence.Sync;

internal static partial class Program
{
    private static void RunStyleSandbox(string outputRoot, bool regression)
    {
        // Synthetic catalog only: never initialize or copy the installed database.
        var sandbox = Path.Combine(outputRoot, "style-smoke-" + Guid.NewGuid().ToString("N"));
        var data = Path.Combine(sandbox, "data", "wardrobe");
        var photos = Path.Combine(data, "photos");
        Directory.CreateDirectory(photos);
        var store = new WardrobeStore(Path.Combine(data, "wardrobe.db"));
        store.Initialize();
        foreach (var seed in WardrobeSeedData.Items)
        {
            var category = seed.Id switch { "W001" => "Camisa", "W002" => "Chino", "W003" or "W004" => "Zapatillas", _ => seed.Category };
            var item = ClothingItem.Create(seed.Id, category);
            item.Brand = "Fixture";
            item.Model = "Prenda de prueba " + seed.Id;
            item.PrimaryColor = seed.Id is "W001" or "W024" ? ColorFamily.Navy : ColorFamily.White;
            item.Colors = item.PrimaryColor == ColorFamily.Navy ? "Azul marino" : "Blanco";
            item.SetStyleProfile(seed.Id switch { "W001" => GarmentStyleProfile.Unknown, "W002" => GarmentStyleProfile.SmartCasual,
                "W003" => GarmentStyleProfile.Training, "W004" => GarmentStyleProfile.Dress, _ => GarmentStyleProfile.Casual });
            var relative = seed.Id + "/studio/front.png";
            Directory.CreateDirectory(Path.Combine(photos, seed.Id, "studio"));
            var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
            encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(
                System.Windows.Media.Imaging.BitmapSource.Create(2, 2, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null,
                    Enumerable.Repeat((byte)240, 16).ToArray(), 8)));
            using (var output = File.Create(Path.Combine(photos, relative))) encoder.Save(output);
            item.AddPhoto(new ClothingPhoto(relative, PhotoRole.Front, "front.png", relative));
            store.Save(item);
        }
        File.WriteAllText(Path.Combine(photos, ".studio-version"), Wardrobe.Media.StudioPhotoProcessor.CurrentVersion);
        Directory.SetCurrentDirectory(sandbox);
        var app = new Wardrobe.App.App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.InitializeComponent();
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        var main = new MainWindow { Left = -10000, Top = -10000 };
        try
        {
            main.Show(); Pump();
            WaitStyle(() => !(bool)typeof(MainWindow).GetField("_mediaBusy", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(main)!);
            Require(DataPaths.FindDataRoot() == data, "Style smoke uses only synthetic sandbox data");
            StyleChecks(main, store, photos, sandbox);
            PersonalizedProposalChecks(main, photos, sandbox);
            if (regression)
            {
                OutfitCreationChecks(main, sandbox, data);
                var dashboard = new WardrobeDashboard(store, photos, store.GetById("W024"), 0);
                ((ContentControl)main.FindName("PhotoModalContent")).Content = dashboard;
                ((Grid)main.FindName("PhotoOverlay")).Visibility = Visibility.Visible;
                dashboard.PhotoRequested += (_, row) => typeof(MainWindow).GetMethod("OpenPhotos", BindingFlags.NonPublic | BindingFlags.Instance)!
                    .Invoke(main, [row, row.PreviewPath]);
                Pump();
                var pin = Descendants<CheckBox>((Panel)dashboard.FindName("BuilderSlots")).Single(box => box.Name != "ChangePieceChoice" && Equals(box.Tag, OutfitSlot.Base));
                pin.IsChecked = false; pin.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
                PickerChoose(dashboard, OutfitSlot.Bottoms, store.GetAll().First(item => OutfitSlots.Resolve(item.Category) == OutfitSlot.Bottoms && item.StyleProfile == GarmentStyleProfile.Casual).Id);
                PickerChecks(main, dashboard, store, sandbox);
                dashboard.TryDismissGarmentPicker();
                ((ContentControl)main.FindName("PhotoModalContent")).Content = null;
                ((Grid)main.FindName("PhotoOverlay")).Visibility = Visibility.Collapsed;
            }
            Console.WriteLine("PASS: Desktop style checks. Renders: " + sandbox);
        }
        finally { main.Close(); app.Shutdown(); }
    }

    private static void StyleChecks(MainWindow main, WardrobeStore store, string photos, string sandbox)
    {
        var list = (ListBox)main.FindName("ItemsList");
        list.SelectedItem = list.Items.Cast<ItemRow>().Single(row => row.Item.Id == "W001"); Pump();
        Click(main, "EditItemButton");
        var style = main.FindName("StyleProfileBox") as ComboBox;
        Require(style is not null, "Style profile can be edited visually");
        Require(Equals(style!.SelectedValue, GarmentStyleProfile.Unknown), "Legacy profile opens as unreviewed");
        style.SelectedValue = GarmentStyleProfile.SmartCasual;
        Click(main, "EditorCloseButton");
        Require(((FrameworkElement)main.FindName("EditorDiscardBar")).IsVisible, "Unsaved style selection is protected");
        Click(main, "DiscardEditorButton");
        Require(store.GetById("W001")!.StyleProfile == GarmentStyleProfile.Unknown, "Cancel preserves previous style");
        Click(main, "EditItemButton"); style.SelectedValue = GarmentStyleProfile.SmartCasual;
        typeof(MainWindow).GetMethod("RefreshPreservingDraft", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(main, null); Pump();
        Require(Equals(style.SelectedValue, GarmentStyleProfile.SmartCasual), "Refreshing preserves unsaved style selection");
        var before = store.GetPendingSyncOperations().Count;
        Click(main, "SaveButton");
        WaitStyle(() => !((FrameworkElement)main.FindName("EditorOverlay")).IsVisible);
        var saved = store.GetById("W001")!;
        Require(saved.StyleProfile == GarmentStyleProfile.SmartCasual, "Style selection persists");
        var pending = store.GetPendingSyncOperations().Skip(before).Single();
        Require(CatalogSnapshotMapper.Deserialize<GarmentSnapshot>(pending.Operation.PayloadJson).StyleProfile == GarmentStyleProfile.SmartCasual,
            "Style selection queues sync");
        var dashboard = new WardrobeDashboard(store, photos, store.GetById("W002"), 0);
        ((ContentControl)main.FindName("PhotoModalContent")).Content = dashboard;
        ((Grid)main.FindName("PhotoOverlay")).Visibility = Visibility.Visible;
        Pump();
        var occasion = dashboard.FindName("OccasionBox") as ComboBox;
        Require(occasion is not null && Equals(occasion.SelectedValue, OutfitOccasion.Smart), "Chinos default to smart occasion");
        var picker = OpenPicker(dashboard, OutfitSlot.Footwear);
        Require(!Descendants<Button>(picker).Any(b => Equals(b.Content, "Elegir") && Equals(b.Tag, "W003")), "Training shoes are not recommended with chinos");
        Require(Descendants<Button>(picker).Any(b => Equals(b.Content, "Elegir") && Equals(b.Tag, "W004")), "Reviewed dress footwear is recommended");
        var manual = picker.FindName("ManualCatalogButton") as RadioButton;
        Require(manual is not null, "Manual catalog is always reachable");
        manual!.IsChecked = true; Pump();
        Descendants<Button>(picker).Single(b => Equals(b.Content, "Elegir") && Equals(b.Tag, "W003")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
        Require(PickerSelection(dashboard, OutfitSlot.Footwear) == "W003", "Manual training selection is preserved");
        Require(((TextBlock)dashboard.FindName("StyleWarningText")).Visibility == Visibility.Visible &&
            ((Button)dashboard.FindName("SaveBuiltOutfitButton")).IsEnabled, "Incompatible manual mixture has a nonblocking warning");
        occasion!.SelectedValue = OutfitOccasion.Daily; Pump();
        Require(PickerSelection(dashboard, OutfitSlot.Footwear) == "W003", "Occasion changes do not replace manual selections");
        Render(main, Path.Combine(sandbox, "style-warning.png"));
        ((ContentControl)main.FindName("PhotoModalContent")).Content = null;
        ((Grid)main.FindName("PhotoOverlay")).Visibility = Visibility.Collapsed;
        ((Grid)main.FindName("CatalogContent")).IsEnabled = true;
    }

    private static void PersonalizedProposalChecks(MainWindow main, string photos, string sandbox)
    {
        var store = new WardrobeStore(Path.Combine(sandbox, "personalized.db"));
        store.Initialize();
        foreach (var (id, category) in new[] { ("T1", "Camisa"), ("T2", "Camisa"), ("P", "Chino"), ("S", "Zapatos"), ("J", "Chaqueta") })
        {
            var item = ClothingItem.Create(id, category);
            item.PrimaryColor = ColorFamily.White;
            item.SetStyleProfile(GarmentStyleProfile.SmartCasual);
            store.Save(item);
        }
        foreach (var anchorId in new[] { "P", "S", "J" })
        {
            foreach (var item in store.GetAll())
            {
                item.PrimaryColor = item.Id == anchorId ? ColorFamily.Navy : ColorFamily.White;
                store.Save(item);
            }
            var anchor = store.GetById(anchorId)!;
            var dashboard = new WardrobeDashboard(store, photos, anchor, 0);
            ((ContentControl)main.FindName("PhotoModalContent")).Content = dashboard;
            ((Grid)main.FindName("PhotoOverlay")).Visibility = Visibility.Visible;
            Pump();
            ((ComboBox)dashboard.FindName("OccasionBox")).SelectedValue = OutfitOccasion.Daily;
            ((TabControl)dashboard.FindName("Sections")).SelectedIndex = 4;
            Pump();
            var expected = StyledOutfitEngine.GetFor(anchor, store.GetAll(), occasion: OutfitOccasion.Daily).First().Outfit;
            var personalize = Descendants<Button>((Panel)dashboard.FindName("OutfitCards"))
                .First(button => Equals(button.Content, "Personalizar por piezas"));
            personalize.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
            var draft = (OutfitComposer)typeof(WardrobeDashboard).GetField("_composer", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(dashboard)!;
            Require(draft.Reference?.Id == anchorId && draft.AnchorId == anchorId, "Personalization retains the actual " + anchorId + " base, not the first top");
            Require(draft.Occasion == OutfitOccasion.Daily, "Personalization preserves explicitly selected occasion");
            Require(draft.Build().Items.Select(item => item.Id).Order().SequenceEqual(expected.Items.Select(item => item.Id).Order()),
                "Personalization restores exactly the pictured proposal without constructor additions");
            var before = draft.Build();
            var shuffle = (Button)dashboard.FindName("ShufflePiecesButton");
            Require(!shuffle.IsEnabled, "Automatic changes wait for an explicit marked piece");
            var mark = Descendants<CheckBox>((Panel)dashboard.FindName("BuilderSlots"))
                .Single(box => box.Name == "ChangePieceChoice" && Equals(box.Tag, OutfitSlot.Base));
            mark.IsChecked = true; Pump();
            Require(shuffle.IsEnabled, "An unlocked alternative top is offered with " + anchorId + " base");
            shuffle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
            Require(draft.Selected(OutfitSlot.Base)?.Id != before.Items.Single(item => OutfitSlots.Resolve(item.Category) == OutfitSlot.Base).Id,
                "Shuffle changes the only alternative, the unlocked top");
            Require(draft.Build().Items.Where(item => OutfitSlots.Resolve(item.Category) != OutfitSlot.Base).Select(item => item.Id).Order()
                .SequenceEqual(before.Items.Where(item => OutfitSlots.Resolve(item.Category) != OutfitSlot.Base).Select(item => item.Id).Order()),
                "Shuffle preserves actual base and all other pieces");
            Require(draft.Build().IsComplete && draft.Occasion == OutfitOccasion.Daily, "Shuffle preserves completeness and occasion");
            ((ContentControl)main.FindName("PhotoModalContent")).Content = null;
            ((Grid)main.FindName("PhotoOverlay")).Visibility = Visibility.Collapsed;
        }
    }

    private static void WaitStyle(Func<bool> completed)
    {
        var timeout = DateTime.UtcNow.AddSeconds(20);
        while (!completed() && DateTime.UtcNow < timeout) { Pump(); Thread.Sleep(20); }
        Require(completed(), "Desktop asynchronous action completed");
    }
}
