using System.Text.Json;
using Xunit;

namespace Wardrobe.Web.Tests;

public sealed class PwaAssetTests
{
    [Fact]
    public void ManifestDeclaresMiRoperoAndStandaloneDisplay()
    {
        using var manifest = JsonDocument.Parse(File.ReadAllText(WebPath("wwwroot", "manifest.webmanifest")));

        Assert.Equal("Mi Ropero", manifest.RootElement.GetProperty("name").GetString());
        Assert.Equal("standalone", manifest.RootElement.GetProperty("display").GetString());
    }

    [Fact]
    public void PublishedWorkerDoesNotPrecacheApiOrUserPhotoResponses()
    {
        var worker = File.ReadAllText(WebPath("wwwroot", "service-worker.published.js"));

        Assert.DoesNotContain("/api/media/", worker, StringComparison.Ordinal);
        Assert.DoesNotContain("/api/sync/", worker, StringComparison.Ordinal);
        Assert.Contains("event.request.mode === 'navigate'", worker, StringComparison.Ordinal);
        Assert.Contains("caches.match('index.html')", worker, StringComparison.Ordinal);
    }

    [Fact]
    public void PwaProjectReplacesTheDevelopmentWorkerWhenPublished()
    {
        var project = File.ReadAllText(WebPath("Wardrobe.Web.csproj"));

        Assert.Contains("<ServiceWorkerAssetsManifest>service-worker-assets.js</ServiceWorkerAssetsManifest>", project, StringComparison.Ordinal);
        Assert.Contains("<ServiceWorker Include=\"wwwroot\\service-worker.js\" PublishedContent=\"wwwroot\\service-worker.published.js\" />", project, StringComparison.Ordinal);
    }

    private static string WebPath(params string[] relativePath) =>
        Path.Combine([RepositoryRoot(), "src", "Wardrobe.Web", .. relativePath]);

    private static string RepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Wardrobe.sln")))
                return directory.FullName;
        }

        throw new DirectoryNotFoundException("No se encontró la raíz del repositorio del ropero.");
    }
}
