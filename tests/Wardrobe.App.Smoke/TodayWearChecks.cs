using System.IO;
using System.Windows;
using System.Windows.Controls;
using Wardrobe.App;
using Wardrobe.App.Today;
using Wardrobe.Domain;
using Wardrobe.Persistence;
using Wardrobe.Persistence.Today;
using Wardrobe.Today;

internal static partial class Program
{
    private static void RunTodayWearChecks()
    {
        var root = Directory.CreateTempSubdirectory("wardrobe-today-wear-").FullName;
        var photos = Directory.CreateDirectory(Path.Combine(root, "photos")).FullName;
        var clock = new TodaySmokeClock();
        var store = new WardrobeStore(Path.Combine(root, "wardrobe.db"), clock); store.Initialize();
        foreach (var item in new[] { TodayItem("TOP", "Camisa", ColorFamily.Navy),
            TodayItem("BOTTOM", "Chino", ColorFamily.Beige), TodayItem("SHOES", "Zapatos", ColorFamily.White) }) store.Save(item);
        var identity = new TodaySmokeIdentity(); using var cache = new FileTodayWeatherStore(root);
        var weather = new TodayWeatherCoordinator(identity, cache, new TodaySmokeClient(), new TodaySmokeEnvironment { Online = false }, clock);
        using var controller = new DesktopTodayController(new(store, () => identity.Id), weather, clock);
        var app = CreateSmokeApplication();
        using var today = new TodayView(controller, weather, new(new FakeDesktopLocation(), clock), store, photos, clock);
        var window = new Window { Content = today, Width = 1200, Height = 900, Left = -20000, Top = -20000, ShowInTaskbar = false };
        try
        {
            window.Show(); AwaitToday(today.EnterAsync());
            Require(controller.Proposals.Count > 0 && store.GetOutfits().Count == 0, "TodayWearFixtureHasAnUnsavedProposal");
            var key = controller.Proposals[0].Key;
            var before = store.GetPendingSyncOperations().Count;
            var wear = Descendants<Button>(today).FirstOrDefault(button => Equals(button.Content, "Me lo pongo hoy") && Equals(button.Tag, key));
            Require(wear is not null, "TodayOffersWearWithoutSavingTheSuggestedOutfit");
            wear!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
            Require(store.GetWearHistory().Count == 0 && store.GetPendingSyncOperations().Count == before,
                "TodayWearWaitsForExplicitConfirmation");
            Descendants<Button>(today).Single(button => Equals(button.Content, "Cancelar uso") && button.IsVisible)
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
            Require(store.GetWearHistory().Count == 0 && store.GetPendingSyncOperations().Count == before,
                "CancellingTodayWearChangesNeitherInventoryNorOutbox");
            wear.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
            today.Suspend();
            Descendants<Button>(today).Single(button => Equals(button.Content, "Confirmar uso") && button.IsVisible)
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
            Require(store.GetWearHistory().Count == 0 && store.GetPendingSyncOperations().Count == before,
                "SuspendedTodayCannotRecordUsageFromAnOldConfirmation");
            AwaitToday(today.EnterAsync());
            Descendants<Button>(today).FirstOrDefault(button => Equals(button.Content, "Cancelar uso") && button.IsVisible)
                ?.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
            wear = Descendants<Button>(today).First(button => Equals(button.Content, "Me lo pongo hoy") && Equals(button.Tag, key));
            wear.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
            Descendants<Button>(today).Single(button => Equals(button.Content, "Confirmar uso") && button.IsVisible)
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
            WaitDetail(() => store.GetWearHistory().Count == 3);
            var day = DateOnly.FromDateTime(clock.GetLocalNow().DateTime);
            Require(store.GetWearHistory().Select(entry => entry.ItemId).Order().SequenceEqual(new[] { "BOTTOM", "SHOES", "TOP" }) &&
                store.GetWearLooks(day, day).Count == 1 && store.GetOutfits().Count == 0,
                "TodayWearRecordsTheExactLookWithoutCreatingASavedOutfit");
            Require(store.GetById("TOP")!.Availability == Availability.Laundry &&
                store.GetById("SHOES")!.Availability == Availability.Available &&
                store.GetById("SHOES")!.Laundry is null,
                "TodayWearKeepsExistingFrequentWashPolicyAndDoesNotWashShoes");
            var afterUsage = store.GetPendingSyncOperations().Count;
            Require(store.RecordLookWear(["TOP", "BOTTOM", "SHOES"], day) == 0 &&
                store.GetWearHistory().Count == 3 && store.GetWearLooks(day, day).Count == 1 &&
                store.GetPendingSyncOperations().Count == afterUsage,
                "RepeatingAnUnsavedLookDoesNotDuplicateUsageOrSyncOperations");
            var rejected = false;
            try { store.RecordLookWear(["SHOES", "TOP"], day.AddDays(-1)); }
            catch (InvalidOperationException) { rejected = true; }
            Require(rejected && store.GetWearHistory().Count == 3 && store.GetPendingSyncOperations().Count == afterUsage,
                "UnsavedLookWithAnUnavailableGarmentRollsBackEveryPiece");
        }
        finally { window.Close(); app.Shutdown(); }
        Console.WriteLine("PASS: Native Today wear confirmation without saving outfits.");
    }
}
