using System.Net;
using System.Reflection;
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
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ModalRevalidatesLocalCatalogBeforeShowingImpact(bool changed)
    {
        var local = new FakeLocalWardrobeStore(); var catalog = WardrobeGapStateTests.UsefulCatalog();
        await local.SaveSnapshotAsync(catalog, default);
        using var state = new WardrobeGapState(local);
        await state.AnalyzeAsync(catalog, OutfitOccasion.Daily, default);
        var idea = state.Result!.Ideas[0]; Assert.NotNull(idea.Impact);
        var example = idea.Examples[0]; var id = example.ItemIds[0];
        var opened = new List<string>(); var closed = 0;
        var activator = new CapturingActivator();
        await using var services = new ServiceCollection().AddLogging().AddSingleton(state)
            .AddSingleton<IComponentActivator>(activator).AddSingleton<IJSRuntime, UnusedJavascript>()
            .AddSingleton<IMediaCache>(new BrowserMediaCache(local, new FakeMediaCache())).BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var rendered = await renderer.RenderComponentAsync<GapIdeaModal>(ParameterView.FromDictionary(new Dictionary<string, object?>
            {
                ["Idea"] = idea, ["Garments"] = catalog.Garments,
                ["OnOpenGarment"] = EventCallback.Factory.Create<string>(new object(), garmentId => opened.Add(garmentId)),
                ["OnClosed"] = EventCallback.Factory.Create(new object(), () => closed++)
            }));
            Assert.Contains("combinaciones comprobadas", WebUtility.HtmlDecode(rendered.ToHtmlString()));
            if (changed)
            {
                var garments = catalog.Garments.ToDictionary();
                // A real local semantic change with no remote version increment invalidates the witness.
                garments[id] = garments[id] with { Availability = Availability.Retired };
                await local.SaveSnapshotAsync(catalog with { Garments = garments }, default);
            }
            var saved = local.RawJson;
            // HtmlRenderer has no DOM click API. Invoke the actual click handler through Blazor's
            // event pipeline so validation AND the resulting re-render run; never assign _stale.
            var modal = activator.Modal!;
            var handler = typeof(GapIdeaModal).GetMethod("OpenAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
            await EventCallback.Factory.Create(modal, () => (Task)handler.Invoke(modal, [id, example])!).InvokeAsync();
            var html = WebUtility.HtmlDecode(rendered.ToHtmlString());
            if (changed)
            {
                Assert.Null(state.Result);
                Assert.Contains("Tu armario ha cambiado. Cierra esta idea para volver a revisarla.", html);
                Assert.DoesNotContain("class=\"gap-impact\"", html);
                Assert.DoesNotContain("combinaciones comprobadas", html);
                Assert.DoesNotContain("prendas propias", html);
                Assert.DoesNotContain("data-real-garment-id=", html);
                Assert.Empty(opened); Assert.Equal(0, closed);
            }
            else
            {
                Assert.NotNull(state.Result);
                Assert.DoesNotContain("Tu armario ha cambiado", html);
                Assert.Contains($"{idea.Impact.VerifiedCombinationCount} combinaciones comprobadas", html);
                Assert.Contains($"{idea.Impact.CoveredGarmentCount} prendas propias", html);
                Assert.Equal(id, Assert.Single(opened)); Assert.Equal(1, closed);
            }
            Assert.Equal(saved, local.RawJson);
        });
    }

    [Fact]
    public async Task LegacyNullImpactModalPreservesOwnedExamplesWithoutMetrics()
    {
        var local = new FakeLocalWardrobeStore(); var catalog = WardrobeGapStateTests.UsefulCatalog();
        await local.SaveSnapshotAsync(catalog, default);
        using var state = new WardrobeGapState(local);
        await state.AnalyzeAsync(catalog, OutfitOccasion.Daily, default);
        var idea = state.Result!.Ideas[0] with { Impact = null };
        await using var services = new ServiceCollection().AddLogging().AddSingleton(state)
            .AddSingleton<IJSRuntime, UnusedJavascript>()
            .AddSingleton<IMediaCache>(new BrowserMediaCache(local, new FakeMediaCache())).BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        var html = await renderer.Dispatcher.InvokeAsync(async () => WebUtility.HtmlDecode((await renderer.RenderComponentAsync<GapIdeaModal>(
            ParameterView.FromDictionary(new Dictionary<string, object?> { ["Idea"] = idea, ["Garments"] = catalog.Garments }))).ToHtmlString()));
        Assert.DoesNotContain("combinaciones comprobadas", html);
        Assert.DoesNotContain("class=\"gap-impact\"", html);
        Assert.Contains("Podría encajar con estas prendas", html);
        foreach (var id in idea.Examples.SelectMany(e => e.ItemIds).Distinct()) Assert.Contains($"data-real-garment-id=\"{id}\"", html);
    }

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

    private sealed class CapturingActivator : IComponentActivator
    {
        public GapIdeaModal? Modal { get; private set; }
        public IComponent CreateInstance(Type componentType)
        {
            var component = (IComponent)Activator.CreateInstance(componentType)!;
            if (component is GapIdeaModal modal) Modal = modal;
            return component;
        }
    }

    private sealed class UnusedJavascript : IJSRuntime
    {
        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args) => ValueTask.FromResult(default(TValue)!);
        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args) => ValueTask.FromResult(default(TValue)!);
    }
}
