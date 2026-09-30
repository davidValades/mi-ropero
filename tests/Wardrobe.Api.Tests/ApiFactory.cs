using Microsoft.AspNetCore.Mvc.Testing;

using Microsoft.AspNetCore.Hosting;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Wardrobe.Api.Storage;
using Wardrobe.Api.Tests.Fakes;

namespace Wardrobe.Api.Tests;

public sealed class ApiFactory : WebApplicationFactory<Program>
{
    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private readonly InMemoryBlobStore _blobs = new();

    public ApiFactory()
    {
        _connection.Open();
    }

    public async Task ResetDatabaseAsync()
    {
        await using var scope = Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<WardrobeDbContext>();
        await db.Database.EnsureDeletedAsync();
        await db.Database.EnsureCreatedAsync();
        _blobs.Clear();
    }

    public async Task SeedDeviceSessionAsync(Guid ownerId, Guid deviceId, string token, int singletonKey = 1)
    {
        await using var scope = Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<WardrobeDbContext>();
        if (!await db.Owners.AnyAsync(owner => owner.Id == ownerId))
        {
            db.Owners.Add(new OwnerEntity
            {
                Id = ownerId,
                SingletonKey = singletonKey,
                CreatedAtUtc = DateTimeOffset.UtcNow
            });
        }

        db.Devices.Add(new DeviceEntity
        {
            Id = deviceId,
            OwnerId = ownerId,
            Name = "Dispositivo de prueba",
            CreatedAtUtc = DateTimeOffset.UtcNow
        });
        db.Sessions.Add(new SessionEntity
        {
            Id = Guid.NewGuid(),
            OwnerId = ownerId,
            DeviceId = deviceId,
            TokenHash = HashToken(token),
            ExpiresAtUtc = DateTimeOffset.UtcNow.AddDays(1)
        });
        await db.SaveChangesAsync();
    }

    public async Task SeedMediaAsync(Guid ownerId, string sha256, byte[] bytes)
    {
        await using var scope = Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<WardrobeDbContext>();
        db.MediaObjects.Add(new MediaObjectEntity
        {
            OwnerId = ownerId,
            Sha256 = sha256,
            ContentType = "image/jpeg",
            Bytes = bytes.Length,
            CreatedAtUtc = DateTimeOffset.UtcNow
        });
        await db.SaveChangesAsync();
        _blobs.Add(ownerId, sha256, bytes);
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.ConfigureAppConfiguration(configuration => configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:Wardrobe"] = "Host=tests;Database=wardrobe;Username=wardrobe",
            ["Passkeys:Domain"] = "localhost",
            ["Passkeys:Origin"] = "https://localhost",
            ["Security:BootstrapTokenHash"] = "v1$1000$MDEyMzQ1Njc4OUFCQ0RFRg==$x5cSGOQ2bUZmNNz6MEQTAzYPiO4EIDxM8kYq7mRDImA=",
            ["Storage:Provider"] = "FileSystem",
            ["Storage:RootPath"] = "test-blobs"
        }));
        builder.ConfigureServices(services =>
        {
            services.RemoveAll<DbContextOptions<WardrobeDbContext>>();
            services.RemoveAll<IDbContextOptionsConfiguration<WardrobeDbContext>>();
            services.RemoveAll<WardrobeDbContext>();
            services.AddDbContext<WardrobeDbContext>(options => options.UseSqlite(_connection));
            services.RemoveAll<IBlobStore>();
            services.AddSingleton<IBlobStore>(_blobs);
        });
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            _connection.Dispose();
        base.Dispose(disposing);
    }

    private static string HashToken(string token) =>
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(token))).ToLowerInvariant();
}
