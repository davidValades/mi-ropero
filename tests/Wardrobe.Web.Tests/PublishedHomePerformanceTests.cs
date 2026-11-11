using System.Diagnostics;
using System.Text.Json;
using Microsoft.Playwright;
using Wardrobe.Domain;
using Xunit;

namespace Wardrobe.Web.Tests;

public sealed partial class PublishedPwaOfflineTests
{
    [Fact]
    public async Task HomeIdeasWithEightyGarmentsAppearPromptlyOnInitialLoadAndSpaReturnWhileSyncWaits()
    {
        await WithHoyPage(async(page,context,host,_)=>
        {
            page.SetDefaultTimeout(90_000);
            await page.Locator("[data-today-outfit]").First.WaitForAsync();
            await page.EvaluateAsync("""
                async options=>{
                    const m=await import('/js/wardrobe-indexeddb.js');const e=JSON.parse(await m.read());
                    const templates={top:e.state.garments.W001,bottom:e.state.garments.W002,shoe:e.state.garments.W003};
                    const garments={};
                    for(const [prefix,category,count,template] of [
                        ['T','Camisa',28,templates.top],['P','Chino',18,templates.bottom],
                        ['F','Zapatos',14,templates.shoe],['M','Jersey',12,templates.top],['O','Chaqueta',8,templates.top]])
                        for(let i=0;i<count;i++){
                            const id=prefix+String(i).padStart(3,'0');
                            garments[id]={...template,id,category,styleProfile:options.profile,model:id,photos:[],
                                primaryColor:prefix==='T'?options.navy:options.white};
                        }
                    e.state.garments=garments;e.state.outfits={};e.state.wearHistory=[];e.state.wearLooks=[];
                    e.state.wearSources={};e.state.wearLookProjections={};e.state.outfitPreferences={};
                    await m.saveSnapshot(JSON.stringify(e.state),'[]');
                }
                """,new{profile=(int)GarmentStyleProfile.SmartCasual,navy=(int)ColorFamily.Navy,white=(int)ColorFamily.White});
            var cdp=await context.NewCDPSessionAsync(page);
            await cdp.SendAsync("Emulation.setCPUThrottlingRate",new Dictionary<string,object>{{"rate",4}});
            await page.AddInitScriptAsync("""
                window.homeGapBeforeIdeas=false;
                let ideasSeen=false;
                const observeHome=()=>new MutationObserver(()=>{
                    if(!document.querySelector('[data-today-dashboard]')) ideasSeen=false;
                    else if(document.querySelector('[data-today-outfit]')) ideasSeen=true;
                    if(!ideasSeen&&document.querySelector('[data-gap-running="true"]'))
                        window.homeGapBeforeIdeas=true;
                }).observe(document.documentElement,{subtree:true,childList:true,attributes:true,attributeFilter:['data-gap-running']});
                if(document.documentElement)observeHome();else document.addEventListener('DOMContentLoaded',observeHome,{once:true});
                """);
            var initial=Stopwatch.StartNew();
            await page.ReloadAsync();
            await page.Locator("[data-today-dashboard]").WaitForAsync();
            var shellMs=initial.Elapsed.TotalMilliseconds;
            var generatedIdeas=page.Locator("[data-today-outfit][data-item-ids*='T0']");
            await generatedIdeas.First.WaitForAsync();
            var firstMs=initial.Elapsed.TotalMilliseconds;
            var documentStart=await page.EvaluateAsync<double>("performance.timeOrigin");
            await page.GetByRole(AriaRole.Navigation,new(){Name="Navegación principal"})
                .GetByRole(AriaRole.Link,new(){Name="Armario",Exact=true}).ClickAsync();
            await page.WaitForURLAsync("**/armario");
            await page.GetByRole(AriaRole.Heading,new(){Name="Elige con calma.",Exact=true}).WaitForAsync();
            await Assertions.Expect(page.Locator("[data-today-outfit]")).ToHaveCountAsync(0);
            var returning=Stopwatch.StartNew();
            await page.GetByRole(AriaRole.Navigation,new(){Name="Navegación principal"})
                .GetByRole(AriaRole.Link,new(){Name="Inicio",Exact=true}).ClickAsync();
            await generatedIdeas.First.WaitForAsync();
            var returnMs=returning.Elapsed.TotalMilliseconds;
            Assert.Equal(documentStart,await page.EvaluateAsync<double>("performance.timeOrigin"));
            var report=new{fixture="80 garments; Chromium mobile viewport; CPU4x; sync held pending",shellMs,firstMs,returnMs,
                visibleIdeas=await generatedIdeas.CountAsync()};
            var directory=Path.Combine(RepositoryRoot(),"artifacts","today-loading");Directory.CreateDirectory(directory);
            await File.WriteAllTextAsync(Path.Combine(directory,"home-browser-timing.json"),JsonSerializer.Serialize(report));
            // Cold reload includes starting WebAssembly on the throttled browser.
            // Returning within the running app has a separate, tighter limit.
            Assert.InRange(firstMs,0,12000);
            Assert.InRange(returnMs,0,3000);
            Assert.Equal(3, report.visibleIdeas);
            Assert.False(await page.EvaluateAsync<bool>("window.homeGapBeforeIdeas"));
        },slowSync:true,touch:true);
    }
}
