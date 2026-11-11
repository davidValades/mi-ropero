using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using Wardrobe.Web;
using Wardrobe.Web.Auth;
using Wardrobe.Web.Discover;
using Wardrobe.Web.Media;
using Wardrobe.Web.Offline;
using Wardrobe.Web.Security;
using Wardrobe.Web.State;
using Wardrobe.Web.Sync;
using Wardrobe.Web.Today;

var builder = WebAssemblyHostBuilder.CreateDefault(args);
builder.RootComponents.Add<App>("#app");
builder.RootComponents.Add<HeadOutlet>("head::after");
builder.Services.AddScoped(_ => new HttpClient { BaseAddress = new Uri(builder.HostEnvironment.BaseAddress) });
builder.Services.AddScoped<ILocalWardrobeStore, IndexedDbWardrobeStore>();
builder.Services.AddScoped<IIdentityApiClient, HttpIdentityApiClient>();
builder.Services.AddScoped<IPasskeyBrowser, WebAuthnPasskeyBrowser>();
builder.Services.AddScoped<WebAuthenticationState>();
builder.Services.AddScoped<IWardrobeApiClient, HttpWardrobeApiClient>();
builder.Services.AddScoped<IMediaCacheStorage, CacheStorageMediaStorage>();
builder.Services.AddScoped<IMediaCache, BrowserMediaCache>();
builder.Services.AddScoped<WebSyncClient>();
builder.Services.AddScoped<PwaWardrobeState>();
builder.Services.AddScoped<PwaUpdateState>();
builder.Services.AddScoped<IClientDateProvider, BrowserClientDateProvider>();
builder.Services.AddScoped<CatalogCoverSession>();
builder.Services.AddScoped<DiscoverDeckCache>();
builder.Services.AddScoped<ISecurityApiClient, HttpSecurityApiClient>();
builder.Services.AddScoped<PwaSecurityState>();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddScoped<ITodayWeatherStore, BrowserTodayWeatherStore>();
builder.Services.AddScoped<IWeatherBrowser, BrowserWeatherAdapter>();
builder.Services.AddScoped<IWeatherClient>(services => new OpenMeteoWeatherClient(
    new HttpClient { Timeout = TimeSpan.FromSeconds(10) }, services.GetRequiredService<TimeProvider>()));
builder.Services.AddScoped<TodayWeatherState>();
builder.Services.AddScoped<TodayOutfitService>();
builder.Services.AddScoped<Wardrobe.Today.IForecastWindowClient>(services =>
    (Wardrobe.Today.IForecastWindowClient)services.GetRequiredService<IWeatherClient>());
builder.Services.AddScoped<FourDayOutfitService>();
builder.Services.AddScoped<WardrobeGapState>();

await builder.Build().RunAsync();
