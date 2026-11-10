using Microsoft.Playwright;
using Xunit;

namespace Wardrobe.Web.Tests;

public sealed partial class PublishedPwaOfflineTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PublishedThousandGarmentCoatSearchRemainsResponsive(bool learned)
    {
        await WithEditorPage(async (page, context, host) =>
        {
            page.SetDefaultTimeout(30_000);
            await page.GotoAsync(host.Url + "/armario");
            await page.GetByRole(AriaRole.Button, new() { Name = "Ver todo", Exact = true }).ClickAsync();
            await page.Locator("#garment-W004").WaitForAsync();
            await page.WaitForFunctionAsync("!!navigator.serviceWorker.controller");
            await context.SetOfflineAsync(true);
            await page.EvaluateAsync("""
                async useLearning => {
                    const m = await import('/js/wardrobe-indexeddb.js'); const e = JSON.parse(await m.read());
                    const template = e.state.garments.W001, coat = { ...e.state.garments.W004, category:'Chaqueta', model:'Chaqueta base de prueba', styleProfile:2, photos:[] };
                    e.state.garments = { W004:coat };
                    const categories = ['Camisa','Chino','Zapatos'];
                    for (let i=0;i<1000;i++) {
                        const id='G'+String(i).padStart(4,'0');
                        e.state.garments[id] = {...template,id,category:categories[i%3],model:id,photos:[],
                            styleProfile:1+Math.floor(i/3)%5,primaryColor:1+Math.floor(i/15)%19};
                    }
                    if(useLearning){
                        const date=new Date();date.setUTCDate(date.getUTCDate()-8);
                        e.state.wearLooks=Array.from({length:50},(_,n)=>{
                            const start=3+15*n;
                            return {id:'10000000-0000-4000-8000-'+String(n+1).padStart(12,'0'),date:date.toISOString().slice(0,10),
                                itemIds:[0,1,2].map(offset=>'G'+String(start+offset).padStart(4,'0')),
                                sourceOutfitId:null,sourceOutfitName:null,version:1,isDeleted:false};
                        });
                    }
                    await m.saveSnapshot(JSON.stringify(e.state), JSON.stringify(e.outbox));
                }
                """, learned);
            await page.GotoAsync(host.Url + "/crear-outfit");
            await page.GetByRole(AriaRole.Button, new() { Name = "Ver todo", Exact = true }).ClickAsync();
            await page.Locator("#base-W004").ClickAsync();
            await page.Locator("[data-outfit-preview]").WaitForAsync();
            await CompleteSlot(page, "creator", "Tops", "G0003", "Cambiar parte de arriba");
            await VariationBar(page).GetByRole(AriaRole.Button, new() { Name = "Seleccionar todas", Exact = true }).ClickAsync();
            async Task<double> Measure() => await page.EvaluateAsync<double>("""
                () => new Promise((resolve,reject) => {
                    const preview=document.querySelector('[data-outfit-preview]');
                    const signature=()=>[...preview.querySelectorAll('[data-slot]')].map(x=>x.dataset.garmentId).join('|');
                    const before=signature(), started=performance.now();
                    const timer=setTimeout(()=>{observer.disconnect();reject(new Error('Outfit did not vary'));},10000);
                    const observer=new MutationObserver(()=>{
                        if(signature()===before)return;
                        observer.disconnect();clearTimeout(timer);resolve(performance.now()-started);
                    });
                    observer.observe(preview,{subtree:true,attributes:true,childList:true});
                    document.querySelector('[data-change-selected]').click();
                })
                """);
            _ = await Measure();
            var times = new List<double>();
            for (var iteration = 0; iteration < 10; iteration++) times.Add(await Measure());
            times.Sort();
            var directory = Path.Combine(RepositoryRoot(), "artifacts"); Directory.CreateDirectory(directory);
            await File.WriteAllTextAsync(Path.Combine(directory, learned ? "style-search-browser-learning-timing.txt" : "style-search-browser-timing.txt"),
                $"Chromium WASM; 1000 garments + fixed coat; actual-look fixture count={(learned ? 50 : 0)}; 10 warmed joint variations; p95={times[^1]:F1} ms; samples={string.Join(",",times.Select(time=>time.ToString("F1",System.Globalization.CultureInfo.InvariantCulture)))}");
            Assert.True(times[^1] < 500, $"Browser p95: {times[^1]:F1} ms");
            await Assertions.Expect(page.Locator("[data-slot='Outerwear']")).ToHaveAttributeAsync("data-garment-id", "W004");
            await Capture(page, "style-1000-garments-coat");
        });
    }
}
