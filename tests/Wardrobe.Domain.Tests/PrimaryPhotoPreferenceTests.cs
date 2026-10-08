using Wardrobe.Domain;
using Wardrobe.Persistence.Photos;
using Xunit;

namespace Wardrobe.Domain.Tests;

public sealed class PrimaryPhotoPreferenceTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("wardrobe-primary-").FullName;
    private string Photos => Path.Combine(_root, "photos");
    private PrimaryPhotoPreferencesStore Store => new(_root);
    private ClothingItem Item()
    {
        var item = ClothingItem.Create("W901", "Camiseta");
        item.AddPhoto(new("W901/front.webp", PhotoRole.Front, "front.webp", "front.webp"));
        item.AddPhoto(new("W901/back.webp", PhotoRole.Back, "back.webp", "back.webp"));
        item.AddPhoto(new("W901/label.webp", PhotoRole.Label, "label.webp", "label.webp"));
        return item;
    }
    private string Image(string name, bool studio = false)
    {
        var file = Path.Combine(Photos, "W901", studio ? "studio" : "", name + ".webp");
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllBytes(file, [1, 2, 3]);
        return file;
    }
    private ResolvedPhoto Resolve(PrimaryPhotoChoice? choice) => new PrimaryPhotoResolver(new(Photos)).Resolve(Item(), Photos, choice);

    [Fact]
    public void ChoiceSurvivesNewStoreInstance()
    {
        var events = new List<string>();
        var store = Store; store.Changed += events.Add;
        var choice = new PrimaryPhotoChoice("W901/front.webp", PhotoVariant.Original);
        store.Save("W901", choice);
        Assert.Equal(choice, Store.Read("W901"));
        Assert.Equal(new[] { "W901" }, events);
        store.Reset("W901");
        Assert.Null(Store.Read("W901"));
        Assert.Equal(2, events.Count);
    }

    [Fact]
    public void MissingChosenFileDoesNotEraseChoice()
    {
        var choice = new PrimaryPhotoChoice("W901/front.webp", PhotoVariant.Original);
        Store.Save("W901", choice);
        var alternative = Image("back", true);
        var result = Resolve(Store.Read("W901"));
        Assert.Equal(alternative, result.DisplayPath);
        Assert.True(result.IsFallback);
        Assert.False(string.IsNullOrWhiteSpace(result.Notice));
        Assert.Equal(choice, Store.Read("W901"));
        var original = Image("front");
        Assert.Equal(original, Resolve(Store.Read("W901")).DisplayPath);
    }

    [Theory]
    [InlineData("W902/front.webp")]
    [InlineData("W901/../front.webp")]
    [InlineData("../front.webp")]
    [InlineData("C:/front.webp")]
    public void ForeignItemAndTraversalAreRejected(string path)
    {
        Assert.Throws<IOException>(() => Store.Save("W901", new(path, PhotoVariant.Original)));
        Assert.Throws<IOException>(() => Resolve(new(path, PhotoVariant.Original)));
        Assert.Null(Store.Read("W901"));
    }

    [Fact]
    public void PhotoAbsentFromCatalogIsRejected()
    {
        Image("foreign");
        Assert.Throws<IOException>(() => Resolve(new("W901/foreign.webp", PhotoVariant.Original)));
    }

    [Fact]
    public void ParentReparsePointCannotEscapeRoot()
    {
        var external = Directory.CreateTempSubdirectory("wardrobe-external-");
        try
        {
            Directory.CreateDirectory(Photos);
            Directory.CreateSymbolicLink(Path.Combine(Photos, "W901"), external.FullName);
            Assert.Throws<IOException>(() => Resolve(new("W901/front.webp", PhotoVariant.Original)));
            Directory.Delete(Path.Combine(Photos, "W901"));
            Directory.CreateSymbolicLink(Path.Combine(_root, "alias"), Photos);
            var viaParent = Path.Combine(_root, "alias", "nested");
            Assert.Throws<IOException>(() => new PrimaryPhotoResolver(new(viaParent)).Resolve(Item(), viaParent, null));
            Directory.Delete(Path.Combine(_root, "alias"));
        }
        finally { external.Delete(true); }
    }

    [Fact]
    public void CorruptJsonAndWriteFailureDoNotClaimSave()
    {
        var ledger = Path.Combine(_root, "primary-photo-preferences.json");
        File.WriteAllText(ledger, "{broken");
        var events = new List<string>(); var store = Store; store.Changed += events.Add;
        Assert.Null(store.Read("W901"));
        Assert.Throws<IOException>(() => store.Save("W901", new("W901/front.webp", PhotoVariant.Original)));
        Assert.Equal("{broken", File.ReadAllText(ledger));
        Assert.Empty(events);
        File.Delete(ledger);
        store.Save("W901", new("W901/front.webp", PhotoVariant.Original));
        var prior = File.ReadAllText(ledger);
        using (var locked = new FileStream(ledger, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            var failure = Record.Exception(() => store.Save("W901", new("W901/back.webp", PhotoVariant.Studio)));
            Assert.True(failure is IOException or UnauthorizedAccessException);
        }
        Assert.Equal(prior, File.ReadAllText(ledger));
        Assert.Single(events);
    }

    [Fact]
    public void DefaultNeverUsesLabelOrPendingStudio()
    {
        Image("label", true);
        Image("front", true);
        new StudioApprovalStore(Photos).MarkPending("W901/front.webp");
        var original = Image("front");
        Assert.Equal(original, Resolve(null).DisplayPath);
        File.Delete(original);
        Assert.Null(Resolve(null).DisplayPath);
        Assert.True(Resolve(new("W901/front.webp", PhotoVariant.Studio)).IsFallback);
        var back = Image("back", true);
        Assert.Equal(back, Resolve(null).DisplayPath);
    }

    public void Dispose() => Directory.Delete(_root, true);
}
