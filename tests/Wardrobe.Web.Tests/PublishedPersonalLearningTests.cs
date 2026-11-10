using System.Text.Json;
using Microsoft.Playwright;
using Wardrobe.Domain;
using Xunit;

namespace Wardrobe.Web.Tests;

public sealed partial class PublishedPwaOfflineTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ConfirmedLookLearningReachesTodayCreatorAndDiscoverWithoutWritingVotes(bool webkit)
    {
        await WithHoyPage(async(page,context,host,_)=>{
            await page.EvaluateAsync("""
                async colors=>{
                    const module=await import('/js/wardrobe-indexeddb.js');
                    const saved=JSON.parse(await module.read());
                    saved.state.garments.W001.primaryColor=colors.navy;
                    saved.state.garments.W001.colors='Azul marino';
                    saved.state.garments.W003.primaryColor=colors.white;
                    saved.state.garments.W003.colors='Blanco';
                    saved.state.garments.W099={...saved.state.garments.W002,id:'W099',model:'Alternativa aprendida'};
                    for(const garment of Object.values(saved.state.garments))garment.photos=[];
                    const date=new Date();date.setUTCDate(date.getUTCDate()-8);
                    saved.state.wearLooks=[{id:'11111111-2222-4333-8444-555555555555',date:date.toISOString().slice(0,10),
                        itemIds:['W001','W099','W003'],sourceOutfitId:null,sourceOutfitName:null,version:1,isDeleted:false}];
                    await module.saveSnapshot(JSON.stringify(saved.state),JSON.stringify(saved.outbox));
                }
                """,new{navy=(int)ColorFamily.Navy,white=(int)ColorFamily.White});

            await page.GotoAsync(host.Url);
            await Assertions.Expect(page.Locator("[data-today-outfit]").First).ToHaveAttributeAsync("data-item-ids",new System.Text.RegularExpressions.Regex("(^|\\|)W099(\\||$)"),new(){Timeout=20000});

            async Task OpenCreator(string expected)
            {
                await page.GotoAsync(host.Url+"/crear-outfit");
                await page.GetByRole(AriaRole.Button,new(){Name="Ver todo",Exact=true}).ClickAsync(new(){Timeout=20000});
                await page.Locator("#base-W001").ClickAsync();
                await Assertions.Expect(page.Locator("[data-outfit-preview] [data-slot='Bottoms']")).ToHaveAttributeAsync("data-garment-id",expected,new(){Timeout=20000});
                await Assertions.Expect(page.Locator("[data-outfit-preview] [data-slot='Tops']")).ToHaveAttributeAsync("data-garment-id","W001");
                await Assertions.Expect(page.Locator("[data-outfit-preview] [data-slot='Footwear']")).ToHaveAttributeAsync("data-garment-id","W003");
            }
            await OpenCreator("W099");
            await page.GotoAsync(host.Url+"/descubrir");
            await Assertions.Expect(page.Locator("[data-discover-card]")).ToHaveAttributeAsync("data-discover-card",
                OutfitPreferenceKey.Create(["W001","W099","W003"]),new(){Timeout=20000});
            using(var saved=JsonDocument.Parse(await ReadHoyCatalog(page)))
            {
                Assert.Empty(saved.RootElement.GetProperty("outbox").EnumerateArray());
                Assert.Empty(saved.RootElement.GetProperty("state").GetProperty("outfitPreferences").EnumerateObject());
                Assert.Empty(saved.RootElement.GetProperty("state").GetProperty("wearHistory").EnumerateArray());
                Assert.Single(saved.RootElement.GetProperty("state").GetProperty("wearLooks").EnumerateArray());
            }
            await page.EvaluateAsync("async()=>{const m=await import('/js/wardrobe-indexeddb.js');const s=JSON.parse(await m.read());s.state.wearLooks=[];await m.saveSnapshot(JSON.stringify(s.state),JSON.stringify(s.outbox));}");
            await OpenCreator("W002");
            using var cleared=JsonDocument.Parse(await ReadHoyCatalog(page));
            Assert.Empty(cleared.RootElement.GetProperty("outbox").EnumerateArray());
            Assert.Empty(cleared.RootElement.GetProperty("state").GetProperty("outfitPreferences").EnumerateObject());
        },touch:true,webkit:webkit);
    }
}
