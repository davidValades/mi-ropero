using System.Text.Json;
using Wardrobe.Domain;
using Xunit;

namespace Wardrobe.Contracts.Tests;

public sealed class LaundryContractTests
{
    [Fact]
    public void SnapshotWithoutLaundryStillLoads()
    {
        var json = """{"id":"W900","category":"Camisa","photos":[],"availability":1,"version":2}""";
        var snapshot = JsonSerializer.Deserialize<GarmentSnapshot>(json, JsonSerializerOptions.Web)!;
        Assert.Equal(Availability.Laundry, snapshot.Availability);
        var property = typeof(GarmentSnapshot).GetProperty("Laundry");
        Assert.NotNull(property);
        Assert.Null(property.GetValue(snapshot));
        Assert.Equal("W900", snapshot.Id);
    }
}
