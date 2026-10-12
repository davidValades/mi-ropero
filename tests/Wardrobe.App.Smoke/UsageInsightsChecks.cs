using System.IO;
using System.Text.Json;
using Wardrobe.Contracts;
using Wardrobe.Domain;
using Wardrobe.Persistence;
using Wardrobe.Persistence.Sync;

internal static partial class Program
{
    private static void RunUsageInsightsSynthetic(string outputRoot)
    {
        // This entry point never resolves a live catalog or opens a WPF window.
        var sandbox = Directory.CreateTempSubdirectory("wardrobe-task5-synthetic-");
        var passed = new List<string>();
        void Check(bool condition, string label)
        {
            if (!condition) throw new InvalidOperationException(label);
            passed.Add(label);
            Console.WriteLine("PASS: " + label);
        }
        try
        {
            var clock = new UsageInsightsClock();
            var path = Path.Combine(sandbox.FullName, "wardrobe.db");
            var store = new WardrobeStore(path, clock);
            store.Initialize();
            store.Save(ClothingItem.Create("W001", "Camisa"));
            store.Save(ClothingItem.Create("W002", "Pantalón"));
            var outfit = store.SaveOutfit("Sintético", ["W002", "W001"]);
            var day = new DateOnly(2026, 1, 1);
            Check(store.RecordOutfitWear(outfit, day) == 2, "atomic outfit usage");
            Check(store.RecordOutfitWear(outfit, day) == 0, "idempotent repeat");
            var look = store.GetWearLooks(day, day).Single();
            Check(look.ItemIds.SequenceEqual(["W002", "W001"]), "historical selection order");
            Check(store.GetAll().All(i => i.Availability == Availability.Laundry && i.Laundry!.AvailableAtUtc - i.Laundry.StartedAtUtc == TimeSpan.FromHours(96)), "exact timed holds");
            store.DeleteOutfit(outfit);
            store = new WardrobeStore(path, clock);
            store.Initialize();
            Check(store.GetWearLooks(day, day).Single().SourceOutfitName == "Sintético", "captured source after deletion and reopen");
            clock.Now += TimeSpan.FromHours(96);
            Check(store.GetAll().All(i => i.Availability == Availability.Available) && store.GetById("W001")!.Availability == Availability.Available, "offline expiry on central reads");
            Check(store.RecordWear("W001", day.AddDays(1)), "new use after expiry");
            var newer = store.GetById("W001")!.Laundry;
            Check(store.RemoveWear("W001", day), "protected source undo");
            Check(store.GetById("W001")!.Laundry == newer, "later laundry preserved");
            Check(store.RemoveWear("W002", day) && store.GetWearLooks(day, day).Count == 0, "full original group hidden");
            var other = new WardrobeStore(Path.Combine(sandbox.FullName, "second.db"), clock);
            other.Initialize();
            var accepted = look with { Version = 1 };
            other.ApplyRemoteSnapshot(new(1, [new(1, SyncEntityKind.WearLook, look.Id.ToString("D"), SyncOperationKind.Upsert, 1,
                clock.Now, CatalogSnapshotMapper.Serialize(accepted))]));
            Check(other.GetWearLooks(day, day).Single().Version == 1 && other.GetPendingSyncOperations().Count == 0, "direct remote look revision without outbox");
            Directory.CreateDirectory(outputRoot);
            var report = Path.Combine(outputRoot, "task-5-smoke.json");
            File.WriteAllText(report, JsonSerializer.Serialize(new { Synthetic = true, Passed = passed.Count, Checks = passed }, new JsonSerializerOptions { WriteIndented = true }));
            Console.WriteLine($"Synthetic usage smoke: {passed.Count} passed. Report: {report}");
        }
        finally { sandbox.Delete(true); }
    }

    private sealed class UsageInsightsClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 10, 1, 12, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }
}
