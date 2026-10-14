using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Wardrobe.Api.Storage;

namespace Wardrobe.Api.Tests;

internal sealed class ApiDbFixture : IAsyncDisposable
{
    private readonly SqliteConnection _connection;

    private ApiDbFixture(SqliteConnection connection, WardrobeDbContext db)
    {
        _connection = connection;
        Db = db;
    }

    public WardrobeDbContext Db { get; }

    public static async Task<ApiDbFixture> CreateAsync(params IInterceptor[] interceptors)
    {
        var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<WardrobeDbContext>().UseSqlite(connection).AddInterceptors(interceptors).Options;
        var db = new WardrobeDbContext(options);
        await db.Database.EnsureCreatedAsync();
        return new ApiDbFixture(connection, db);
    }

    public async ValueTask DisposeAsync()
    {
        await Db.DisposeAsync();
        await _connection.DisposeAsync();
    }
}
