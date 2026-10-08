using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Wardrobe.Today;
using Wardrobe.Web.Components;
using Xunit;

namespace Wardrobe.Web.Tests;

public sealed class OutfitFeedbackPresentationTests
{
    private static async Task<string> Render(OutfitFeedback feedback)
    {
        await using var services=new ServiceCollection().AddLogging().BuildServiceProvider();
        await using var renderer=new HtmlRenderer(services,services.GetRequiredService<ILoggerFactory>());
        return await renderer.Dispatcher.InvokeAsync(async()=>
            (await renderer.RenderComponentAsync<OutfitFeedbackCard>(ParameterView.FromDictionary(new Dictionary<string,object?>{{"Feedback",feedback}}))).ToHtmlString());
    }
    [Fact] public async Task RatingShowsAccessibleProgressAndPartialLabelWithReasonsOnDemand()
    {
        var html=await Render(new(82,true,[new(OutfitFeedbackArea.Color,"Colores",100,null),new(OutfitFeedbackArea.Weather,"Tiempo",null,"Sin previsión válida")],
            ["Añade una camiseta"],[]));
        Assert.Contains("value=\"82\"",html);Assert.Contains("max=\"100\"",html);
        Assert.Contains("Valoraci",html);Assert.Contains("parcial",html);Assert.Contains("<details",html);
        Assert.Contains("Colores",html);Assert.Contains("Sin previsi",html);
    }
    [Fact] public async Task MissingRatingDoesNotShowFakeZeroAndAvailabilityIsSeparate()
    {
        var html=await Render(new(null,true,[],[],["Pantalón · P: no disponible ahora."]));
        Assert.DoesNotContain("<progress",html);Assert.Contains("Sin valoraci",html);Assert.Contains("data-outfit-availability",html);
    }
}
