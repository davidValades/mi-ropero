using Microsoft.Playwright;
using Xunit;

namespace Wardrobe.Web.Tests;

public sealed partial class PublishedPwaOfflineTests
{
    [Fact] public async Task EditorAndSavedOutfitShowLiveFeedbackAndSurviveOffline()
    {
        await WithEditorPage(async(page,context,host)=>{
            await OpenStyleCreator(page,host);
            var feedback=page.Locator("[data-outfit-feedback]");
            await Assertions.Expect(feedback).ToBeVisibleAsync();
            await Assertions.Expect(feedback.Locator("progress")).ToHaveAttributeAsync("max","100");
            var details=feedback.Locator("details");
            await details.Locator("summary").ClickAsync();
            await Assertions.Expect(details).ToContainTextAsync("Colores");
            var before=await feedback.Locator("progress").GetAttributeAsync("value");
            await page.Locator("#creator-mode").ClickAsync();
            await page.Locator("#creator-mode-Related").ClickAsync();
            await Assertions.Expect(feedback).ToContainTextAsync("tonal");
            Assert.NotEqual(before,await feedback.Locator("progress").GetAttributeAsync("value"));
            foreach(var width in new[]{320,390,768})
            {
                await page.SetViewportSizeAsync(width,844);
                Assert.True(await feedback.EvaluateAsync<bool>("e=>e.getBoundingClientRect().width<=innerWidth && e.scrollWidth<=e.clientWidth"));
                await CaptureToday(page,$"outfit-feedback-{width}");
            }
            await page.Locator("#creator-mode").ClickAsync();
            await page.Locator("#creator-mode-Balanced").ClickAsync();
            await context.SetOfflineAsync(true);
            await page.Locator("#creator-outfit-name").FillAsync("Feedback offline");
            await page.GetByRole(AriaRole.Button,new(){Name="Guardar outfit",Exact=true}).ClickAsync();
            await page.GetByRole(AriaRole.Link,new(){Name="Ver mis outfits",Exact=true}).ClickAsync();
            await page.GetByRole(AriaRole.Button,new(){Name="Feedback offline",Exact=false}).ClickAsync();
            await Assertions.Expect(page.GetByRole(AriaRole.Dialog).Locator("[data-outfit-feedback]")).ToBeVisibleAsync();
        });
    }

    [Fact] public async Task SavedFeedbackDoesNotInventObjectivesOnEditAndRefreshesCatalogOnForeground()
    {
        await WithHoyPage(async(page,context,host,requests)=>{
            await page.EvaluateAsync("""
              async()=>{const m=await import('/js/wardrobe-indexeddb.js');const e=JSON.parse(await m.read());
              e.state.garments.W001.styleProfile=3;e.state.garments.W001.primaryColor=8;
              await m.saveSnapshot(JSON.stringify(e.state),JSON.stringify(e.outbox));}
              """);
            await page.Locator("a[href='/outfits']").First.ClickAsync();await page.Locator("#outfit-O001").ClickAsync();
            var dialog=page.GetByRole(AriaRole.Dialog);var feedback=dialog.Locator("[data-outfit-feedback]");
            await feedback.WaitForAsync();var before=await feedback.Locator("progress").GetAttributeAsync("value");
            await dialog.GetByRole(AriaRole.Button,new(){Name="Editar",Exact=true}).ClickAsync();
            await Assertions.Expect(feedback.Locator("progress")).ToHaveAttributeAsync("value",before!);
            await dialog.GetByRole(AriaRole.Button,new(){Name="Volver al conjunto",Exact=true}).ClickAsync();
            await page.EvaluateAsync("""
              async()=>{const m=await import('/js/wardrobe-indexeddb.js');const e=JSON.parse(await m.read());
              e.state.garments.W002.availability=1;
              await m.saveSnapshot(JSON.stringify(e.state),JSON.stringify(e.outbox));window.dispatchEvent(new Event('focus'));}
              """);
            await Assertions.Expect(feedback.Locator("[data-outfit-availability]")).ToBeVisibleAsync();
            Assert.Empty(requests);
        });
    }

    [Fact] public async Task OutfitFeedbackDropsForgottenWeatherAfterLeavingTodayWithoutGpsOrHttp()
    {
        await WithHoyPage(async(page,context,host,requests)=>{
            await OpenWeatherDetails(page);
            await page.GetByRole(AriaRole.Button,new(){Name="Elegir ciudad",Exact=true}).ClickAsync();
            await page.GetByLabel("Ciudad").FillAsync("Madrid");
            await page.GetByRole(AriaRole.Button,new(){Name="Buscar ciudad",Exact=true}).ClickAsync();
            await page.Locator("[data-city-choice]").First.ClickAsync();
            await page.GetByText("Previsión de hoy",new(){Exact=true}).WaitForAsync();await page.Keyboard.PressAsync("Escape");
            var count=requests.Count;
            await page.Locator("a[href='/outfits']").First.ClickAsync();await page.Locator("#outfit-O001").ClickAsync();
            var feedback=page.GetByRole(AriaRole.Dialog).Locator("[data-outfit-feedback]");
            await feedback.Locator("summary").ClickAsync();
            var weather=feedback.GetByText("Tiempo",new(){Exact=true}).Locator("..");
            await Assertions.Expect(weather).ToContainTextAsync("100/100");
            var other=await context.NewPageAsync();await other.GotoAsync(host.Url+"/outfits");
            await other.EvaluateAsync("""async id=>{const m=await import('/js/wardrobe-indexeddb.js');const r=JSON.parse(await m.readToday(id));await m.forgetToday(id,r.generation);} """,host.DeviceId.ToString());
            await Assertions.Expect(weather).ToContainTextAsync("Sin datos");
            Assert.Equal(count,requests.Count);Assert.Equal(0,await page.EvaluateAsync<int>("window.hoyPositionCalls || 0"));
        });
    }
}
