using Amazon.S3;
using Fido2NetLib;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using System.Threading.RateLimiting;
using Wardrobe.Api.Application;
using Wardrobe.Api.Endpoints;
using Wardrobe.Api.Identity;
using Wardrobe.Api.Storage;

var builder = WebApplication.CreateBuilder(args);
builder.WebHost.UseStaticWebAssets();
builder.Services.AddDbContext<WardrobeDbContext>(options =>
{
    var connectionString = builder.Configuration.GetConnectionString("Wardrobe");
    if (string.IsNullOrWhiteSpace(connectionString))
        throw new InvalidOperationException("Configura ConnectionStrings:Wardrobe antes de usar la API.");

    var provider = builder.Configuration["Database:Provider"] ?? "PostgreSql";
    if (string.Equals(provider, "Sqlite", StringComparison.OrdinalIgnoreCase))
        options.UseSqlite(connectionString);
    else if (string.Equals(provider, "PostgreSql", StringComparison.OrdinalIgnoreCase))
        options.UseNpgsql(connectionString);
    else
        throw new InvalidOperationException("Database:Provider debe ser PostgreSql o Sqlite.");
});
builder.Services.AddSingleton<IClock, SystemClock>();
builder.Services.AddSingleton<ITokenGenerator, CryptographicTokenGenerator>();
builder.Services.AddSingleton<RecoveryCodeHasher>();
builder.Services.AddSingleton(sp => new SessionSettings
{
    LifetimeDays = Math.Clamp(builder.Configuration.GetValue<int?>("Sessions:LifetimeDays") ?? 30, 1, 90)
});
builder.Services.AddSingleton<IFido2>(_ =>
{
    var domain = RequireConfiguration(builder.Configuration, "Passkeys:Domain");
    var origin = RequireConfiguration(builder.Configuration, "Passkeys:Origin");
    return new Fido2(new Fido2Configuration
    {
        ServerDomain = domain,
        ServerName = "Mi Ropero",
        Origins = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { origin }
    });
});
builder.Services.AddScoped<IPasskeyRelyingParty, Fido2PasskeyRelyingParty>();
builder.Services.AddScoped<IdentityApplicationService>(sp => new IdentityApplicationService(
    sp.GetRequiredService<WardrobeDbContext>(),
    sp.GetRequiredService<IPasskeyRelyingParty>(),
    sp.GetRequiredService<IClock>(),
    sp.GetRequiredService<RecoveryCodeHasher>(),
    sp.GetRequiredService<ITokenGenerator>(),
    RequireConfiguration(builder.Configuration, "Security:BootstrapTokenHash")));
builder.Services.AddScoped<SyncApplicationService>();
builder.Services.AddScoped<IOutfitPreferenceCatalog>(sp => sp.GetRequiredService<SyncApplicationService>());
builder.Services.AddScoped<IBrandCatalogService, BrandCatalogService>();
builder.Services.AddScoped<IBrandMigrationService, BrandMigrationService>();
builder.Services.AddSingleton(new WardrobeCalendarSettings(builder.Configuration["Wardrobe:TimeZoneId"] ?? "Europe/Madrid"));
builder.Services.AddScoped<DeviceSessionService>();
builder.Services.AddScoped<IDeviceSessionReader>(sp => sp.GetRequiredService<DeviceSessionService>());
builder.Services.AddScoped<IDeviceSessionIssuer>(sp => sp.GetRequiredService<DeviceSessionService>());
builder.Services.AddScoped<PasswordAccessService>();
builder.Services.AddSingleton<TodayPushSettings>();
builder.Services.AddSingleton<ITodayPushSender, WebPushTodaySender>();
builder.Services.AddScoped<TodayPushReminderService>();
builder.Services.AddRateLimiter(options =>
{
    options.AddFixedWindowLimiter("password-access", limiter =>
    {
        limiter.PermitLimit = 20;
        limiter.Window = TimeSpan.FromMinutes(1);
        limiter.QueueLimit = 0;
        limiter.AutoReplenishment = true;
        limiter.QueueProcessingOrder = QueueProcessingOrder.OldestFirst;
    });
    options.OnRejected = async (context, ct) =>
    {
        context.HttpContext.Response.StatusCode = 429;
        context.HttpContext.Response.Headers.CacheControl = "no-store";
        context.HttpContext.Response.Headers.RetryAfter = "60";
        await context.HttpContext.Response.WriteAsJsonAsync(new ApiError("password_rate_limited",
            "Hay demasiadas solicitudes de entrada. Espera un minuto y vuelve a intentarlo."), ct);
    };
});
RegisterBlobStore(builder.Services, builder.Configuration, builder.Environment.ContentRootPath);

var app = builder.Build();
await TodayPushVaultConfiguration.LoadAsync(app.Services, app.Configuration);
if (builder.Configuration.GetValue<bool>("Database:ApplyMigrationsOnStart"))
{
    await using var migrationScope = app.Services.CreateAsyncScope();
    var database = migrationScope.ServiceProvider.GetRequiredService<WardrobeDbContext>();
    await database.Database.MigrateAsync();
}

app.UseApiExceptionResponses();
app.UseStaticFiles();
app.UseRouting();
app.UseRateLimiter();
app.MapStaticAssets();
app.MapGet("/health", () => Results.Ok(new { status = "ok", wearUndoProtocol = 1, outfitLaundryProtocol = 2, wearLookProtocol = 1, brandCatalogProtocol = 1, recommendationProtocol = 2, superLikeProtocol = 1 }));
app.MapIdentityEndpoints();
app.MapPasswordAccessEndpoints();
app.MapSyncEndpoints();
app.MapBrandEndpoints();
app.MapOutfitPreferenceEndpoints();
app.MapTodayPushEndpoints();
app.MapMediaEndpoints();
app.MapFallback("/api/{**path}", () => ApiResults.NotFound("endpoint_not_found", "El endpoint solicitado no existe."));
app.MapFallbackToFile("index.html");
app.Run();

static void RegisterBlobStore(IServiceCollection services, IConfiguration configuration, string contentRootPath)
{
    var provider = configuration["Storage:Provider"] ?? "FileSystem";
    if (string.Equals(provider, "S3", StringComparison.OrdinalIgnoreCase))
    {
        var bucket = RequireConfiguration(configuration, "Storage:S3:Bucket");
        services.AddSingleton<IAmazonS3>(_ =>
        {
            return new AmazonS3Client(S3ClientConfigurationFactory.Create(configuration));
        });
        services.AddScoped<IS3ObjectClient, AwsS3ObjectClient>();
        services.AddScoped<IBlobStore>(sp => new S3BlobStore(sp.GetRequiredService<IS3ObjectClient>(), bucket));
        return;
    }

    if (!string.Equals(provider, "FileSystem", StringComparison.OrdinalIgnoreCase))
        throw new InvalidOperationException("Storage:Provider debe ser FileSystem o S3.");

    var root = RequireConfiguration(configuration, "Storage:RootPath");
    var resolvedRoot = Path.IsPathRooted(root) ? root : Path.Combine(contentRootPath, root);
    services.AddScoped<IBlobStore>(_ => new FileSystemBlobStore(resolvedRoot));
}

static string RequireConfiguration(IConfiguration configuration, string key)
{
    var value = configuration[key];
    return string.IsNullOrWhiteSpace(value)
        ? throw new InvalidOperationException($"Configura {key} antes de usar la API.")
        : value;
}

public partial class Program;
