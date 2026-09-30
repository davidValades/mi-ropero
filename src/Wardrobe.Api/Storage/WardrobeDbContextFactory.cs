using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Wardrobe.Api.Storage;

public sealed class WardrobeDbContextFactory : IDesignTimeDbContextFactory<WardrobeDbContext>
{
    public WardrobeDbContext CreateDbContext(string[] args)
    {
        var connectionString = Environment.GetEnvironmentVariable("WARDROBE_DATABASE")
            ?? "Host=localhost;Database=wardrobe;Username=wardrobe";
        var options = new DbContextOptionsBuilder<WardrobeDbContext>()
            .UseNpgsql(connectionString)
            .Options;
        return new WardrobeDbContext(options);
    }
}
