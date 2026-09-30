using Wardrobe.Web.Media;
using Wardrobe.Web.Tests.Fakes;
using Xunit;

namespace Wardrobe.Web.Tests;

public sealed class BrowserMediaCacheTests
{
    [Fact]
    public async Task StudioOnlyDoesNotDownloadDetailPhoto()
    {
        var cache = new BrowserMediaCache(new FakeLocalWardrobeStore(), new FakeMediaCache());
        var detail = WebFixtures.DetailPhoto();

        var availability = await cache.EnsureAsync(detail, MediaDemand.StudioOnly, CancellationToken.None);

        Assert.False(availability.IsAvailableOffline);
        Assert.False(await cache.ContainsAsync(detail.Sha256!, CancellationToken.None));
    }

    [Fact]
    public async Task CancellingFullLibraryDownloadKeepsCompletedFilesAndLeavesTheRestOnDemand()
    {
        var store = new FakeLocalWardrobeStore();
        var first = WebFixtures.FirstDetailPhoto();
        var second = WebFixtures.SecondDetailPhoto();
        await store.SaveSnapshotAsync(WebFixtures.LocalWardrobeWithPhotos(first, second), CancellationToken.None);
        var cache = new BrowserMediaCache(store, new FakeMediaCache());
        using var cancellation = new CancellationTokenSource();

        var result = await cache.DownloadFullLibraryAsync(new InlineProgress<DownloadProgress>(step =>
        {
            if (step.Completed == 1)
                cancellation.Cancel();
        }), cancellation.Token);

        Assert.True(result.IsCancelled);
        Assert.True(await cache.ContainsAsync(first.Sha256!, CancellationToken.None));
        Assert.False(await cache.ContainsAsync(second.Sha256!, CancellationToken.None));
    }

    [Fact]
    public async Task ClearingOnDemandMediaKeepsEssentialStudioPhoto()
    {
        var cache = new BrowserMediaCache(new FakeLocalWardrobeStore(), new FakeMediaCache());
        var studio = WebFixtures.FrontStudioPhoto();
        var detail = WebFixtures.DetailPhoto();

        await cache.EnsureAsync(studio, MediaDemand.StudioOnly, CancellationToken.None);
        await cache.EnsureAsync(detail, MediaDemand.OpenDetail, CancellationToken.None);
        await cache.ClearOnDemandMediaAsync(CancellationToken.None);

        Assert.True(await cache.ContainsAsync(studio.Sha256!, CancellationToken.None));
        Assert.False(await cache.ContainsAsync(detail.Sha256!, CancellationToken.None));
    }

    private sealed class InlineProgress<T>(Action<T> report) : IProgress<T>
    {
        public void Report(T value) => report(value);
    }
}
