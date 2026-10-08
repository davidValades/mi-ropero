using System.Text.Json;
using Wardrobe.Persistence;
using Xunit;
namespace Wardrobe.Domain.Tests;
public sealed class DesktopPreferencesTests
{
    [Fact] public void PreferencesPersistResetAndNeverChangeInventory()
    {
        var root = Directory.CreateTempSubdirectory("wardrobe-preferences-").FullName;
        var wardrobe = new WardrobeStore(Path.Combine(root, "wardrobe.db")); wardrobe.Initialize(); wardrobe.Save(ClothingItem.Create("ONE", "Camisa"));
        var before = JsonSerializer.Serialize(wardrobe.GetAll()); var pending = wardrobe.GetPendingSyncOperations().Count;
        var store = new DesktopPreferencesStore(root); var events = 0; store.Changed += () => events++;
        Assert.Equal(new(OutfitOccasion.Daily, PaletteIntent.Balanced), store.Read());
        Assert.False(store.HasSavedPreferences);
        store.Save(new(OutfitOccasion.Smart, PaletteIntent.Related)); Assert.Equal(new(OutfitOccasion.Smart, PaletteIntent.Related), new DesktopPreferencesStore(root).Read());
        Assert.True(store.HasSavedPreferences);
        store.Reset(); Assert.Equal(new(OutfitOccasion.Daily, PaletteIntent.Balanced), store.Read()); Assert.Equal(2, events);
        Assert.Equal(before, JsonSerializer.Serialize(wardrobe.GetAll())); Assert.Equal(pending, wardrobe.GetPendingSyncOperations().Count);
        Assert.False(File.Exists(Path.Combine(root, "today-weather.json")));
    }
    [Fact] public void PreferenceWriteFailureKeepsPriorValue()
    {
        var root = Directory.CreateTempSubdirectory("wardrobe-preferences-lock-").FullName; var store = new DesktopPreferencesStore(root);
        store.Save(new(OutfitOccasion.Smart, PaletteIntent.Related)); var file = Path.Combine(root, "desktop-preferences.json"); var before = File.ReadAllBytes(file); var events = 0; store.Changed += () => events++;
        using (var locked = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None))
        { var error = Record.Exception(() => store.Save(new(OutfitOccasion.Sport, PaletteIntent.Accent))); Assert.True(error is IOException or UnauthorizedAccessException); }
        Assert.Equal(before, File.ReadAllBytes(file)); Assert.Equal(new(OutfitOccasion.Smart, PaletteIntent.Related), store.Read()); Assert.Equal(0, events);
    }
    [Fact] public void InvalidEnumsFallBackWithoutChangingItems()
    {
        var root = Directory.CreateTempSubdirectory("wardrobe-preferences-invalid-").FullName; var file = Path.Combine(root, "desktop-preferences.json");
        File.WriteAllText(file, "{\"occasion\":123456,\"palette\":-1}"); var bytes = File.ReadAllBytes(file); var store = new DesktopPreferencesStore(root);
        Assert.Equal(new(OutfitOccasion.Daily, PaletteIntent.Balanced), store.Read()); Assert.NotNull(store.ReadNotice); Assert.Equal(bytes, File.ReadAllBytes(file));
        Assert.False(store.HasSavedPreferences);
        Assert.Throws<ArgumentOutOfRangeException>(() => store.Save(new((OutfitOccasion)999, PaletteIntent.Balanced))); Assert.Equal(bytes, File.ReadAllBytes(file));
        File.WriteAllText(file, "{"); Assert.Equal(new(OutfitOccasion.Daily, PaletteIntent.Balanced), store.Read()); Assert.False(File.Exists(Path.Combine(root, "wardrobe.db")));
    }
}
