using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using Wardrobe.Web;
using Wardrobe.Web.Auth;
using Wardrobe.Web.Media;
using Wardrobe.Web.Offline;
using Wardrobe.Web.Security;
using Wardrobe.Web.State;
using Wardrobe.Web.Sync;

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
builder.Services.AddScoped<IClientDateProvider, BrowserClientDateProvider>();
builder.Services.AddScoped<CatalogCoverSession>();
builder.Services.AddScoped<ISecurityApiClient, HttpSecurityApiClient>();
builder.Services.AddScoped<PwaSecurityState>();

await builder.Build().RunAsync();
