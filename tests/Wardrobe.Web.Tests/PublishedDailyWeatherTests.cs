using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Playwright;
using Xunit;

namespace Wardrobe.Web.Tests;

public sealed partial class PublishedPwaOfflineTests
{
    [Fact] public async Task PublishedDailyWeatherAllWarningsStayOnOneSecondaryLine()
    {
        await using var host=await PublishedPwaHost.StartAsync();
        await using var services=new ServiceCollection().AddLogging().BuildServiceProvider();
        await using var renderer=new HtmlRenderer(services,services.GetRequiredService<ILoggerFactory>());
        var area=new WeatherArea(new(40.4,-3.7),"Madrid");
        var display=new WeatherDisplay(new(WeatherLocationMode.Manual,area),new(area,new(2026,10,5),"UTC",DateTimeOffset.UtcNow,24,24,13,25,0,40,80),
            new(ThermalBand.Mild,true,true,true,true),"Última previsión descargada",null,false);
        var html=await renderer.Dispatcher.InvokeAsync(async()=>
            (await renderer.RenderComponentAsync<Wardrobe.Web.Components.WeatherCard>(ParameterView.FromDictionary(new Dictionary<string,object?>{{"Display",display}}))).ToHtmlString());
        using var playwright=await Playwright.CreateAsync();await using var browser=await playwright.Chromium.LaunchAsync(new(){Headless=true});
        var page=await browser.NewPageAsync(new(){ViewportSize=new(){Width=320,Height=844}});
        await page.SetContentAsync($"<html><head><link rel='stylesheet' href='{host.Url}/css/app.css'></head><body><main style='padding:16px'><section class='today-dashboard'>{html}</section></main></body></html>");
        Assert.True(await page.Locator(".daily-weather-second-line").EvaluateAsync<bool>("e=>e.getBoundingClientRect().height<=22"),"The compact status/warnings wrap onto multiple lines.");
        Assert.True(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth<=document.documentElement.clientWidth"));
        await CaptureToday(page,"daily-weather-all-warnings-320");
    }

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
            var tomorrow=DateOnly.FromDateTime(DateTime.UtcNow).AddDays(1).ToString("yyyy-MM-dd");
            await page.EvaluateAsync("""day=>{const original=Intl.DateTimeFormat.prototype.formatToParts;Intl.DateTimeFormat.prototype.formatToParts=function(value){return original.call(this,value).map(p=>({...p,value:p.type==='year'?day.slice(0,4):p.type==='month'?day.slice(5,7):p.type==='day'?day.slice(8,10):p.value}));};window.dispatchEvent(new Event('focus'));}""",tomorrow);
            await page.GetByText("Previsión antigua · no usada para el clima actual",new(){Exact=true}).WaitForAsync();
            await context.RouteAsync("https://api.open-meteo.com/**",route=>route.FulfillAsync(new(){Status=503,Body="Unavailable",Headers=new Dictionary<string,string>{{"Access-Control-Allow-Origin","*"}}}));
            await page.GetByRole(AriaRole.Button,new(){Name="Actualizar tiempo",Exact=true}).ClickAsync();
            await page.GetByText("No se pudo descargar la previsión. Puedes reintentar.",new(){Exact=true}).WaitForAsync();
            var after=await page.EvaluateAsync<string>("async id=>JSON.stringify(JSON.parse(await (await import('/js/wardrobe-indexeddb.js')).readToday(id)).forecast)",host.DeviceId.ToString());
            Assert.Equal(before,after); Assert.Equal(catalog,await ReadHoyCatalog(page));
            await page.Keyboard.PressAsync("Escape");
            await Assertions.Expect(page.Locator("[data-weather-summary]")).ToContainTextAsync("Desactualizado");
        });
    }
    [Theory] [InlineData(true)] [InlineData(false)]
    public async Task PublishedDailyWeatherCorruptOptionalCacheKeepsSummaryWithoutWritingIt(bool nullPoint)
    {
        await WithHoyPage(async(page,context,host,requests)=>{
            var now=DateTimeOffset.UtcNow;var area=new WeatherArea(new(40.4,-3.7),"Madrid");
            var forecast=new ForecastSnapshot(area,DateOnly.FromDateTime(now.UtcDateTime),"UTC",now,21,20,13,25,0,5,20)
                {DailyWeatherCode=61,DailyWindMaxKmh=40,Hourly=[new(now,24,24,0,20,5)]};
            var json=System.Text.Json.JsonSerializer.Serialize(forecast,new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
            await page.EvaluateAsync("""async({id,json,nullPoint})=>{const m=await import('/js/wardrobe-indexeddb.js');const r=JSON.parse(await m.readToday(id));const f=JSON.parse(json);if(nullPoint)f.hourly=[null];else f.hourly[0].temperatureC=999;const selection={mode:2,area:f.area};const lease=JSON.parse(await m.changeTodaySelection(id,r.generation,JSON.stringify(selection)));await m.saveTodayForecast(id,lease.generation,JSON.stringify(selection),JSON.stringify(f));}""",new{id=host.DeviceId.ToString(),json,nullPoint});
            var original=await page.EvaluateAsync<string>("async id=>JSON.stringify(JSON.parse(await (await import('/js/wardrobe-indexeddb.js')).readToday(id)).forecast)",host.DeviceId.ToString());
            await page.ReloadAsync();
            await Assertions.Expect(page.Locator("[data-weather-summary]")).ToContainTextAsync("13°");
            await OpenWeatherDetails(page);
            await Assertions.Expect(page.Locator("[data-weather-period]")).ToHaveCountAsync(0);
            await Assertions.Expect(page.GetByText("No hay previsión por franjas en estos datos.",new(){Exact=true})).ToBeVisibleAsync();
            var current=await page.EvaluateAsync<string>("async id=>JSON.stringify(JSON.parse(await (await import('/js/wardrobe-indexeddb.js')).readToday(id)).forecast)",host.DeviceId.ToString());
            Assert.Equal(original,current);
            // The daily cache is still reused; the new upcoming-days widget may request its own forecast window.
            Assert.All(requests, request => Assert.Contains("forecast_days=4", request.Url));
        });
    }
}
