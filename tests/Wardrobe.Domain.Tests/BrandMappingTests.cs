using Wardrobe.Domain;
using Wardrobe.Persistence.Sync;
using Xunit;

namespace Wardrobe.Domain.Tests;

public sealed class BrandMappingTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DesktopSnapshotRoundTripPreservesSelectionAndOtherMetadata(bool clear)
    {
        var item = ClothingItem.Create("W001", "Camisa");
        item.BrandId = clear ? null : Guid.Parse("ed901001-a714-4000-8000-000000000003");
        item.Brand = clear ? null : "Scalpers";
        item.BrandSelectionProtocol = 1;
        item.Size = "L"; item.Price = 29.95m;
        var snapshot = CatalogSnapshotMapper.ToGarment(item, false, null, 4);
        var restored = CatalogSnapshotMapper.ToClothingItem(snapshot);
        Assert.Equal(item.BrandId, snapshot.BrandId); Assert.Equal(1, snapshot.BrandSelectionProtocol);
        Assert.Equal(item.BrandId, restored.BrandId); Assert.Equal(item.Brand, restored.Brand);
        Assert.Equal(1, restored.BrandSelectionProtocol);
        Assert.Equal("L", restored.Size); Assert.Equal(29.95m, restored.Price);
    }
}
