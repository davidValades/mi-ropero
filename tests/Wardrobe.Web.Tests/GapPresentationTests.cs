using System.Net;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;
using Wardrobe.Domain;
using Wardrobe.Web.Components;
using Wardrobe.Web.Media;
using Wardrobe.Web.Tests.Fakes;
using Wardrobe.Web.Today;
using Xunit;

namespace Wardrobe.Web.Tests;

public sealed class GapPresentationTests
{
    [Fact]
    public async Task PresentationIsExplicitAndReadonly()
    {
        var local = new FakeLocalWardrobeStore(); var catalog = WardrobeGapStateTests.UsefulCatalog();
        await local.SaveSnapshotAsync(catalog, default);
        using var state = new WardrobeGapState(local);
        await state.AnalyzeAsync(catalog, OutfitOccasion.Daily, default);
        var idea = state.Result!.Ideas[0]; var original = local.RawJson;
        var services = new ServiceCollection().AddLogging().AddSingleton(state)
            .AddSingleton<IJSRuntime, UnusedJavascript>()
            .AddSingleton<IMediaCache>(new BrowserMediaCache(local, new FakeMediaCache())).BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        var html = await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var component = await renderer.RenderComponentAsync<GapIdeaModal>(ParameterView.FromDictionary(new Dictionary<string, object?>
            { ["Idea"] = idea, ["Garments"] = catalog.Garments }));
            return WebUtility.HtmlDecode(component.ToHtmlString());
        });
        Assert.Contains("Idea de compra · no está en tu armario", html);
        Assert.Contains("Qué buscar", html);
        Assert.Contains("Podría encajar con estas prendas", html);
        Assert.DoesNotContain("Silueta ilustrativa", html);
        Assert.Contains("Foto de estudio no disponible", html);
        Assert.DoesNotContain("Guardar", html); Assert.DoesNotContain("__wardrobe-gap__", html);
        foreach (var id in idea.Examples.SelectMany(e => e.ItemIds).Distinct())
            Assert.Contains($"data-real-garment-id=\"{id}\"", html);
        Assert.Equal(original, local.RawJson);
    }

    private sealed class UnusedJavascript : IJSRuntime
    {
        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args) => ValueTask.FromResult(default(TValue)!);
        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args) => ValueTask.FromResult(default(TValue)!);
    }
}
