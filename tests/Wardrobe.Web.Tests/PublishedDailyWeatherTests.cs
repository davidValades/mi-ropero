using System.Text.Json.Nodes;
using Microsoft.Playwright;
using Xunit;

namespace Wardrobe.Web.Tests;

public sealed partial class PublishedPwaOfflineTests
{
    private static Task OpenWeatherDetails(IPage page)=>page.Locator("[data-weather-summary]").ClickAsync();
    [Fact] public async Task PublishedDailyWeatherCompactSummaryAndPeriodsUseDailyCondition()
    {
        await WithHoyPage(async(page,context,host,requests)=>{
            var day=TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow,TimeZoneInfo.FindSystemTimeZoneById("Europe/Madrid")).ToString("yyyy-MM-dd");
            var json=JsonNode.Parse(DailyWeatherSummaryTests.Payload("Europe/Madrid",day,[day+"T06:00",day+"T12:00",day+"T20:00"]))!;
            json["current"]!["time"]=day+"T14:00"; json["current"]!["temperature_2m"]=8;
            await context.RouteAsync("https://api.open-meteo.com/**",route=>route.FulfillAsync(new(){ContentType="application/json",Body=json.ToJsonString(),Headers=new Dictionary<string,string>{{"Access-Control-Allow-Origin","*"}}}));
            var summary=page.Locator("[data-weather-summary]");
            await Assertions.Expect(summary).ToBeVisibleAsync(); Assert.Equal(0,await page.EvaluateAsync<int>("window.hoyPositionCalls || 0"));
            await OpenWeatherDetails(page);
            var detail=page.Locator("[data-weather-details]"); await detail.WaitForAsync();
            await detail.GetByRole(AriaRole.Button,new(){Name="Usar mi ubicación",Exact=true}).ClickAsync();
            await detail.GetByText("Previsión de hoy",new(){Exact=true}).WaitForAsync();
            await Assertions.Expect(detail.Locator("[data-weather-period]")).ToHaveCountAsync(3);
            await Assertions.Expect(detail.GetByText("Mañana",new(){Exact=true})).ToBeVisibleAsync();
            await Assertions.Expect(detail.GetByText("Tarde",new(){Exact=true})).ToBeVisibleAsync();
            await Assertions.Expect(detail.GetByText("Noche",new(){Exact=true})).ToBeVisibleAsync();
            await Assertions.Expect(detail.Locator("[data-weather-now]")).ToContainTextAsync("8°");
            await page.Keyboard.PressAsync("Escape");
            await Assertions.Expect(detail).ToHaveCountAsync(0); await Assertions.Expect(summary).ToBeFocusedAsync();
            await Assertions.Expect(summary).ToContainTextAsync("13°"); await Assertions.Expect(summary).ToContainTextAsync("25°");
            await Assertions.Expect(summary.Locator("svg")).ToHaveAttributeAsync("aria-label","Lluvia");
            Assert.DoesNotContain("8°",await summary.InnerTextAsync());
            foreach(var width in new[]{320,390,768,1280})
            {
                await page.SetViewportSizeAsync(width,844);
                Assert.True(await summary.EvaluateAsync<bool>("e=>e.getBoundingClientRect().height<=120"));
                Assert.True(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth<=document.documentElement.clientWidth"));
                await CaptureToday(page,$"daily-weather-{width}");
                await OpenWeatherDetails(page);
                await detail.GetByRole(AriaRole.Button,new(){Name="Elegir ciudad",Exact=true}).ScrollIntoViewIfNeededAsync();
                Assert.True(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth<=document.documentElement.clientWidth"));
                await CaptureToday(page,$"daily-weather-details-{width}");
                await page.Keyboard.PressAsync("Escape");
                await Assertions.Expect(summary).ToBeFocusedAsync();
            }
            await OpenWeatherDetails(page); await page.Keyboard.PressAsync("Tab");
            Assert.True(await detail.EvaluateAsync<bool>("e=>e.contains(document.activeElement)"));
            await detail.GetByRole(AriaRole.Button,new(){Name="Cerrar tiempo",Exact=true}).ClickAsync();
            Assert.Equal(1,await page.EvaluateAsync<int>("window.hoyPositionCalls || 0"));
        });
    }
    [Fact] public async Task PublishedDailyWeatherLegacyCacheOfflineDoesNotInventPeriods()
    {
        await WithHoyPage(async(page,context,host,requests)=>{
            await OpenWeatherDetails(page);
            await page.GetByRole(AriaRole.Button,new(){Name="Usar mi ubicación",Exact=true}).ClickAsync();
            await page.GetByText("Previsión de hoy",new(){Exact=true}).WaitForAsync();
            await Assertions.Expect(page.Locator("[data-weather-details]").GetByText("No hay previsión por franjas en estos datos.",new(){Exact=true})).ToBeVisibleAsync();
            var catalog=await ReadHoyCatalog(page);
            await context.SetOfflineAsync(true);
            await page.GetByRole(AriaRole.Button,new(){Name="Actualizar tiempo",Exact=true}).ClickAsync();
            await page.GetByText("Última previsión descargada",new(){Exact=true}).WaitForAsync();
            Assert.Equal(catalog,await ReadHoyCatalog(page));
            await page.Keyboard.PressAsync("Escape");
            await Assertions.Expect(page.Locator("[data-weather-summary]")).ToContainTextAsync("Guardado");
        });
    }
    [Fact] public async Task PublishedDailyWeatherDeniedLocationDoesNotBlockWardrobe()
    {
        await WithHoyPage(async(page,context,host,requests)=>{
            await page.EvaluateAsync("()=>{navigator.geolocation.getCurrentPosition=(success,error)=>error({code:1,message:'Denied'});}");
            await OpenWeatherDetails(page);
            await page.GetByRole(AriaRole.Button,new(){Name="Usar mi ubicación",Exact=true}).ClickAsync();
            await page.GetByText("No se pudo obtener tu ubicación. Puedes elegir una ciudad.",new(){Exact=true}).WaitForAsync();
            await page.Keyboard.PressAsync("Escape");
            await page.Locator("[data-today-outfit]").First.ClickAsync();
            await page.Locator("#today-outfit-dialog").WaitForAsync();
            Assert.Empty(requests);
        });
    }
    [Fact] public async Task PublishedDailyWeatherProviderFailurePreservesSavedForecastAndCatalog()
    {
        await WithHoyPage(async(page,context,host,requests)=>{
            await OpenWeatherDetails(page);
            await page.GetByRole(AriaRole.Button,new(){Name="Usar mi ubicación",Exact=true}).ClickAsync();
            await page.GetByText("Previsión de hoy",new(){Exact=true}).WaitForAsync();
            var catalog=await ReadHoyCatalog(page);
            var before=await page.EvaluateAsync<string>("async id=>JSON.stringify(JSON.parse(await (await import('/js/wardrobe-indexeddb.js')).readToday(id)).forecast)",host.DeviceId.ToString());
            await context.RouteAsync("https://api.open-meteo.com/**",route=>route.FulfillAsync(new(){Status=503,Body="Unavailable",Headers=new Dictionary<string,string>{{"Access-Control-Allow-Origin","*"}}}));
            await page.GetByRole(AriaRole.Button,new(){Name="Actualizar tiempo",Exact=true}).ClickAsync();
            await page.GetByText("No se pudo descargar la previsión. Puedes reintentar.",new(){Exact=true}).WaitForAsync();
            var after=await page.EvaluateAsync<string>("async id=>JSON.stringify(JSON.parse(await (await import('/js/wardrobe-indexeddb.js')).readToday(id)).forecast)",host.DeviceId.ToString());
            Assert.Equal(before,after); Assert.Equal(catalog,await ReadHoyCatalog(page));
        });
    }
}
