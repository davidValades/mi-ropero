using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Npgsql;
using Wardrobe.Api.Application;
using Wardrobe.Api.Storage;

namespace Wardrobe.Postgres.Tests;

internal sealed class PostgresLaundryFixture : IAsyncDisposable
{
    private readonly string _admin;
    private readonly string _database = "wardrobe_laundry_" + Guid.NewGuid().ToString("N");
    private string ConnectionString { get; }
    public Guid OwnerId { get; } = Guid.NewGuid();
    public Guid DeviceId { get; } = Guid.NewGuid();
    public static readonly DateTimeOffset Now = new(2026, 10, 8, 12, 0, 0, TimeSpan.Zero);

    private PostgresLaundryFixture(string connection)
    {
        var options = new NpgsqlConnectionStringBuilder(connection);
        if (options.Host is not ("127.0.0.1" or "localhost" or "::1") || options.Database != "postgres")
            throw new InvalidOperationException("PostgreSQL tests require a loopback-only ephemeral admin database.");
        options.Timeout = 10; options.CommandTimeout = 30; options.Pooling = false;
        _admin = options.ConnectionString;
        options.Database = _database;
        ConnectionString = options.ConnectionString;
    }

    public static async Task<PostgresLaundryFixture> CreateAsync(bool useMigrations = false)
    {
        var connection = Environment.GetEnvironmentVariable("WARDROBE_TEST_POSTGRES")
            ?? throw new InvalidOperationException("WARDROBE_TEST_POSTGRES must point to local ephemeral PostgreSQL; no production fallback.");
        var fixture = new PostgresLaundryFixture(connection);
        await fixture.ExecuteAdminAsync("CREATE DATABASE");
        try
        {
            await using var db = fixture.CreateContext();
            if (useMigrations) await db.Database.MigrateAsync();
            else await db.Database.EnsureCreatedAsync();
            db.Owners.Add(new() { Id = fixture.OwnerId, CreatedAtUtc = Now });
            db.Devices.Add(new() { Id = fixture.DeviceId, OwnerId = fixture.OwnerId, Name = "Synthetic test", CreatedAtUtc = Now });
            await db.SaveChangesAsync();
            return fixture;
        }
        catch { await fixture.DisposeAsync(); throw; }
    }

    public WardrobeDbContext CreateContext(params IInterceptor[] interceptors)
    {
        var builder = new DbContextOptionsBuilder<WardrobeDbContext>().UseNpgsql(ConnectionString);
        if (interceptors.Length > 0) builder.AddInterceptors(interceptors);
        return new(builder.Options);
    }

    private async Task ExecuteAdminAsync(string verb)
    {
        if (!Regex.IsMatch(_database, "^wardrobe_laundry_[a-f0-9]{32}$") || verb is not ("CREATE DATABASE" or "DROP DATABASE"))
            throw new InvalidOperationException("Unsafe temporary database target.");
        await using var db = new NpgsqlConnection(_admin);
        await db.OpenAsync();
        await using var command = db.CreateCommand();
        command.CommandText = $"{verb} \"{_database}\"";
        await command.ExecuteNonQueryAsync();
    }

    public async ValueTask DisposeAsync() => await ExecuteAdminAsync("DROP DATABASE");
}

internal sealed class FixedLaundryClock : IClock
{
    public DateTimeOffset UtcNow { get; set; } = PostgresLaundryFixture.Now;
}
