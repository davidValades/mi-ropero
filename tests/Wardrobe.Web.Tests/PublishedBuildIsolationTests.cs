using Xunit;

namespace Wardrobe.Web.Tests;

public sealed class PublishedBuildIsolationTests
{
    [Fact]
    public async Task HostsReuseOneBuildButNeverShareWritableFiles()
    {
        var before = PublishedPwaHost.PublishInvocationCount;
        await using var first = await PublishedPwaHost.StartAsync();
        await using var second = await PublishedPwaHost.StartAsync();
        Assert.InRange(PublishedPwaHost.PublishInvocationCount - before, 0, 1);
        Assert.NotEqual(first.PublishedDirectory, second.PublishedDirectory);
        var sentinel = Path.Combine(first.PublishedDirectory, "host-isolation-only.txt");
        await File.WriteAllTextAsync(sentinel, "Only the first temporary host owns this file.");
        Assert.False(File.Exists(Path.Combine(second.PublishedDirectory, "host-isolation-only.txt")));
        Assert.True(File.Exists(Path.Combine(second.PublishedDirectory, "Wardrobe.Api.dll")));
        using var client = new HttpClient();
        Assert.True((await client.GetAsync(first.Url + "/health")).IsSuccessStatusCode);
        Assert.True((await client.GetAsync(second.Url + "/health")).IsSuccessStatusCode);
    }
}
