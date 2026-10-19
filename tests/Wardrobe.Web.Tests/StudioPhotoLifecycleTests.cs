using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.RenderTree;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Wardrobe.Contracts;
using Wardrobe.Web.Components;
using Wardrobe.Web.Media;
using Xunit;

namespace Wardrobe.Web.Tests;

// This test-only renderer drives the real component's disposal and async render lifecycle.
#pragma warning disable BL0006

public sealed class StudioPhotoLifecycleTests
{
    [Fact]
    public async Task LeavingPhotoReleasesItsObjectUrl()
    {
        var media = new ControlledMedia();
        await using var services = Services(media);
        await using var renderer = new PhotoRenderer(services);
        var id = await renderer.Dispatcher.InvokeAsync(renderer.Attach);
        await renderer.Dispatcher.InvokeAsync(() => renderer.Show(id, Photo("first")));
        await media.Acquired.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await renderer.Dispatcher.InvokeAsync(() => renderer.Remove(id));
        Assert.Equal("blob:first", await media.Released.Task.WaitAsync(TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public async Task DisposedPhotoReleasesAnAcquisitionThatFinishesLater()
    {
        var pending = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var media = new ControlledMedia { Acquire = _ => pending.Task };
        await using var services = Services(media);
        await using var renderer = new PhotoRenderer(services);
        var id = await renderer.Dispatcher.InvokeAsync(renderer.Attach);
        var rendering = renderer.Dispatcher.InvokeAsync(() => renderer.Show(id, Photo("late")));
        await media.Acquired.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await renderer.Dispatcher.InvokeAsync(() => renderer.Remove(id));
        pending.SetResult("blob:late");
        Assert.Equal("blob:late", await media.Released.Task.WaitAsync(TimeSpan.FromSeconds(5)));
        await rendering;
        Assert.Equal(1, media.ReleaseCount);
    }

    [Fact]
    public async Task ReplacingPhotoCannotPublishOrLeakThePreviousPendingUrl()
    {
        var pending = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var media = new ControlledMedia { Acquire = photo => photo.Sha256 == "old" ? pending.Task : Task.FromResult<string?>("blob:new") };
        await using var services = Services(media);
        await using var renderer = new PhotoRenderer(services);
        var id = await renderer.Dispatcher.InvokeAsync(renderer.Attach);
        var rendering = renderer.Dispatcher.InvokeAsync(() => renderer.Show(id, Photo("old")));
        await media.Acquired.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var replacing = renderer.Dispatcher.InvokeAsync(() => renderer.Show(id, Photo("new")));
        pending.SetResult("blob:old");
        Assert.Equal("blob:old", await media.Released.Task.WaitAsync(TimeSpan.FromSeconds(5)));
        await Task.WhenAll(rendering, replacing);
        await renderer.Dispatcher.InvokeAsync(() => renderer.Remove(id));
        Assert.Equal(2, media.ReleaseCount);
        Assert.Contains("blob:new", media.ReleasedUrls);
    }

    [Fact]
    public async Task FailedPhotoCanRetryWhenTheSamePhotoIsRequestedAgain()
    {
        var media = new ControlledMedia { FailFirstEnsure = true };
        await using var services = Services(media);
        await using var renderer = new PhotoRenderer(services);
        var id = await renderer.Dispatcher.InvokeAsync(renderer.Attach);
        var photo = Photo("retry");
        await renderer.Dispatcher.InvokeAsync(() => renderer.Show(id, photo));
        await renderer.Dispatcher.InvokeAsync(() => renderer.Show(id, photo));
        await media.Acquired.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(2, media.EnsureCount);
        await renderer.Dispatcher.InvokeAsync(() => renderer.Remove(id));
        Assert.Equal("blob:retry", await media.Released.Task.WaitAsync(TimeSpan.FromSeconds(5)));
    }

    private static PhotoSnapshot Photo(string hash) => WebFixtures.FrontStudioPhoto() with { Sha256 = hash };
    private static ServiceProvider Services(IMediaCache media) => new ServiceCollection().AddLogging().AddSingleton(media).BuildServiceProvider();

    // Test-only renderer: exercises real component lifecycle without a new test dependency.
#pragma warning disable BL0006
    private sealed class PhotoRenderer(IServiceProvider services) : Renderer(services, services.GetRequiredService<ILoggerFactory>())
    {
        public override Dispatcher Dispatcher { get; } = Dispatcher.CreateDefault();
        public int Attach() => AssignRootComponentId(InstantiateComponent(typeof(StudioPhoto)));
        public Task Show(int id, PhotoSnapshot photo) => RenderRootComponentAsync(id,
            ParameterView.FromDictionary(new Dictionary<string, object?> { [nameof(StudioPhoto.Photo)] = photo }));
        public void Remove(int id) => RemoveRootComponent(id);
        protected override Task UpdateDisplayAsync(in RenderBatch renderBatch) => Task.CompletedTask;
        protected override void HandleException(Exception exception) => throw exception;
    }
#pragma warning restore BL0006

    private sealed class ControlledMedia : IMediaCache
    {
        public Func<PhotoSnapshot, Task<string?>> Acquire { get; init; } = photo => Task.FromResult<string?>("blob:" + photo.Sha256);
        public TaskCompletionSource<bool> Acquired { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<string> Released { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public List<string> ReleasedUrls { get; } = [];
        public bool FailFirstEnsure { get; init; }
        public int EnsureCount { get; private set; }
        public int ReleaseCount => ReleasedUrls.Count;
        public Task<MediaAvailability> EnsureAsync(PhotoSnapshot photo, MediaDemand demand, CancellationToken ct)
        {
            EnsureCount++;
            return Task.FromResult(new MediaAvailability(!(FailFirstEnsure && EnsureCount == 1), false, null));
        }
        public Task<string?> GetCachedObjectUrlAsync(PhotoSnapshot photo, MediaDemand demand, CancellationToken ct)
        {
            Acquired.TrySetResult(true);
            return Acquire(photo);
        }
        public Task ReleaseObjectUrlAsync(string url, CancellationToken ct)
        {
            ReleasedUrls.Add(url); Released.TrySetResult(url); return Task.CompletedTask;
        }
        public Task<DownloadAllResult> DownloadFullLibraryAsync(IProgress<DownloadProgress> progress, CancellationToken ct) => throw new NotSupportedException();
        public Task ClearOnDemandMediaAsync(CancellationToken ct) => Task.CompletedTask;
        public Task<bool> ContainsAsync(string hash, CancellationToken ct) => Task.FromResult(false);
    }
}
