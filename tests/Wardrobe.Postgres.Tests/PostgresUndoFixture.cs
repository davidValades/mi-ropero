using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Npgsql;
using Wardrobe.Api.Application;
using Wardrobe.Api.Storage;
using Wardrobe.Contracts;
using Wardrobe.Domain;

namespace Wardrobe.Postgres.Tests;

internal sealed class PostgresUndoFixture : IAsyncDisposable
{
    internal static readonly DateTimeOffset Now = new(2026, 10, 6, 12, 0, 0, TimeSpan.Zero);
    private readonly string _adminConnection;
    private readonly string _connection;
    private readonly string _database;
    private PostgresUndoFixture(string adminConnection, string connection, string database)
    { _adminConnection = adminConnection; _connection = connection; _database = database; }
    public Guid OwnerId { get; } = Guid.NewGuid();
    public Guid DeviceA { get; } = Guid.NewGuid();
    public Guid DeviceB { get; } = Guid.NewGuid();

    public static async Task<PostgresUndoFixture> CreateAsync()
    {
        var connection = Environment.GetEnvironmentVariable("WARDROBE_TEST_POSTGRES")
            ?? throw new InvalidOperationException("WARDROBE_TEST_POSTGRES es obligatorio: estas pruebas requieren PostgreSQL desechable real.");
        var builder = new NpgsqlConnectionStringBuilder(connection);
        // Never create or drop a database using a hosted/production connection.
        if (builder.Host is not ("localhost" or "127.0.0.1" or "::1"))
            throw new InvalidOperationException("Las pruebas PostgreSQL solo admiten un servidor loopback desechable.");
        builder.Pooling = false;
        builder.IncludeErrorDetail = false;
        var admin = builder.ConnectionString;
        var database = "wardrobe_undo_test_" + Guid.NewGuid().ToString("N");
        ValidateDatabase(database);
        await using (var db = new NpgsqlConnection(admin))
        {
            await db.OpenAsync();
            await using var create = new NpgsqlCommand($"CREATE DATABASE \"{database}\"", db);
            await create.ExecuteNonQueryAsync();
        }
        builder.Database = database;
        var fixture = new PostgresUndoFixture(admin, builder.ConnectionString, database);
        try
        {
            await using var context = fixture.CreateContext();
            await context.Database.EnsureCreatedAsync();
            context.Owners.Add(new() { Id = fixture.OwnerId, CreatedAtUtc = Now });
            context.Devices.AddRange(new DeviceEntity { Id = fixture.DeviceA, OwnerId = fixture.OwnerId, Name = "A", CreatedAtUtc = Now },
                new DeviceEntity { Id = fixture.DeviceB, OwnerId = fixture.OwnerId, Name = "B", CreatedAtUtc = Now });
            await context.SaveChangesAsync();
            var service = fixture.CreateService(context);
            await service.PushAsync(fixture.OwnerId, fixture.DeviceA, new([fixture.Garment("W001"), fixture.Garment("W002")]), default);
            return fixture;
        }
        catch { await fixture.DisposeAsync(); throw; }
    }

    public WardrobeDbContext CreateContext() => CreateContext([]);
    internal WardrobeDbContext CreateContext(params IInterceptor[] interceptors) => new(
        new DbContextOptionsBuilder<WardrobeDbContext>().UseNpgsql(_connection).AddInterceptors(interceptors).Options);
    public SyncApplicationService CreateService(WardrobeDbContext db) => new(db, new FixedClock(), new UnusedBlobs());
    public SyncOperation Wear(Guid device, string item = "W001", SyncOperationKind kind = SyncOperationKind.Upsert, long version = 0, int minute = 0) =>
        new(Guid.NewGuid(), device, SyncEntityKind.Wear, item + "|2026-10-06", kind, version, Now.AddMinutes(minute),
            JsonSerializer.Serialize(new WearSnapshot(item, new(2026, 10, 6), kind == SyncOperationKind.Delete, version)));
    public SyncOperation Undo(SyncOperation source) => new(Guid.NewGuid(), DeviceA, SyncEntityKind.Wear, source.EntityId,
        SyncOperationKind.UndoWear, 1, Now.AddMinutes(10),
        JsonSerializer.Serialize(new WearUndoSnapshot(source.EntityId.Split('|')[0], new(2026, 10, 6), source.OperationId)));
    private SyncOperation Garment(string id) => new(Guid.NewGuid(), DeviceA, SyncEntityKind.Garment, id, SyncOperationKind.Upsert, 0, Now,
        JsonSerializer.Serialize(new GarmentSnapshot(id, "Camisa", null, "Prueba", null, "L", null, null, "Blanco", ColorFamily.White,
            null, null, null, 20, 2026, Condition.New, Availability.Available, SleeveLength.Long, null, false, null, 0, [])));
    public async ValueTask DisposeAsync()
    {
        ValidateDatabase(_database);
        await using var admin = new NpgsqlConnection(_adminConnection);
        await admin.OpenAsync();
        await using var drop = new NpgsqlCommand($"DROP DATABASE \"{_database}\" WITH (FORCE)", admin);
        await drop.ExecuteNonQueryAsync();
    }
    private static void ValidateDatabase(string database)
    {
        if (!Regex.IsMatch(database, "^wardrobe_undo_test_[a-f0-9]{32}$", RegexOptions.CultureInvariant))
            throw new InvalidOperationException("Nombre de base desechable no válido.");
    }
    private sealed class FixedClock : IClock { public DateTimeOffset UtcNow => Now; }
    private sealed class UnusedBlobs : IBlobStore
    {
        public Task<bool> ExistsAsync(Guid ownerId, string sha256, CancellationToken ct) => Task.FromResult(false);
        public Task PutIfAbsentAsync(Guid ownerId, string sha256, string contentType, Stream content, CancellationToken ct) => throw new NotSupportedException();
        public Task<Stream?> OpenReadAsync(Guid ownerId, string sha256, CancellationToken ct) => throw new NotSupportedException();
    }
}
