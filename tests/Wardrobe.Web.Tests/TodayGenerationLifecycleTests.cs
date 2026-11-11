using System.Reflection;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;
using Wardrobe.Contracts;
using Wardrobe.Domain;
using Wardrobe.Web.Components;
using Wardrobe.Web.Media;
using Wardrobe.Web.Offline;
using Wardrobe.Web.State;
using Wardrobe.Web.Sync;
using Wardrobe.Web.Tests.Fakes;
using Wardrobe.Web.Today;
using Xunit;

namespace Wardrobe.Web.Tests;

public sealed class TodayGenerationLifecycleTests
{
    [Fact]
    public async Task LaundryExpiryDuringGenerationSchedulesTheCurrentIdeasInsteadOfLeavingHomeEmpty()
        => await ChangeContextDuringGenerationAsync(switchOwner: false);

    [Fact]
    public async Task SwitchingOwnerDuringGenerationCannotPublishThePreviousOwnersIdeas()
        => await ChangeContextDuringGenerationAsync(switchOwner: true);

    private static async Task ChangeContextDuringGenerationAsync(bool switchOwner)
    {
        var clock=new TodayClock();var until=clock.Now.AddHours(1);var hold=Guid.NewGuid();
        var seed=TodayOutfitRotationTests.Catalog(1);
        var catalog=seed with {Garments=new Dictionary<string,GarmentSnapshot>(seed.Garments){
            ["B"]=seed.Garments["B"] with {Availability=Availability.Laundry,Laundry=new(hold,hold,until.AddHours(-96),until),Photos=[]},
            ["Z"]=seed.Garments["B"] with {Id="Z",Photos=[]}}};
        var local=new FakeLocalWardrobeStore();await local.SaveSnapshotAsync(catalog,default);
        var browser=new TodayBrowser();var weatherStore=new TodayStore();
        var state=new PwaWardrobeState(local,new WebSyncClient(new FakeWardrobeApiClient(),local),clock);
        var weather=new TodayWeatherState(local,weatherStore,new TodayClient(),browser,clock);
        var activator=new CaptureDashboard();
        await using var services=new ServiceCollection().AddLogging()
            .AddSingleton<ILocalWardrobeStore>(local).AddSingleton(state).AddSingleton<TimeProvider>(clock)
            .AddSingleton<IWeatherBrowser>(browser).AddSingleton<ITodayWeatherStore>(weatherStore).AddSingleton(weather)
            .AddSingleton(new TodayOutfitService(clock)).AddSingleton(new WardrobeGapState(local,clock))
            .AddSingleton(new FourDayOutfitService(new UnusedForecastClient(),browser,clock))
            .AddSingleton<IComponentActivator>(activator).AddSingleton<IJSRuntime,UnusedJavascript>()
            .AddSingleton<IMediaCache>(new BrowserMediaCache(local,new FakeMediaCache())).BuildServiceProvider();
        await using var renderer=new HtmlRenderer(services,services.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(async()=>
        {
            var rendered=await renderer.RenderComponentAsync<TodayDashboard>();
            var component=Assert.IsType<TodayDashboard>(activator.Dashboard);
            var recompute=typeof(TodayDashboard).GetMethod("Recompute",BindingFlags.Instance|BindingFlags.NonPublic)!;
            await EventCallback.Factory.Create(component,async()=>
            {
                var pending=(Task)recompute.Invoke(component,null)!;
                Assert.False(pending.IsCompleted);
                // The renderer's synchronization context cannot resume the search's
                // yielded continuation until this event callback yields control.
                clock.Now=until;
                if(switchOwner)
                {
                    await local.SaveSnapshotAsync(catalog with {DeviceId=Guid.NewGuid()},default);
                    await state.LoadAsync(default);
                }
                await pending;
            }).InvokeAsync();

            var html=rendered.ToHtmlString();
            if(switchOwner)
            {
                Assert.DoesNotContain("data-today-outfit",html);
                return;
            }
            Assert.Contains("data-today-outfit",html);
            Assert.Contains("data-item-ids=\"B|F|T00\"",html);
            Assert.DoesNotContain("No encontramos un conjunto completo",html);
        });
    }
    private sealed class CaptureDashboard:IComponentActivator
    {
        public TodayDashboard? Dashboard{get;private set;}
        public IComponent CreateInstance(Type type){var instance=(IComponent)Activator.CreateInstance(type)!;if(instance is TodayDashboard dashboard)Dashboard=dashboard;return instance;}
    }
    private sealed class UnusedJavascript:IJSRuntime
    {
        public ValueTask<T> InvokeAsync<T>(string identifier,object?[]? args)=>ValueTask.FromResult(default(T)!);
        public ValueTask<T> InvokeAsync<T>(string identifier,CancellationToken ct,object?[]? args)=>ValueTask.FromResult(default(T)!);
    }
    private sealed class UnusedForecastClient:Wardrobe.Today.IForecastWindowClient
    {
        public Task<IReadOnlyList<ForecastSnapshot>> GetFourDayForecastAsync(WeatherArea area,CancellationToken ct)
            =>throw new InvalidOperationException("Static rendering must not download forecasts.");
    }
}
