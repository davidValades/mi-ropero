using Wardrobe.Domain;
using Xunit;

namespace Wardrobe.Domain.Tests;

public sealed class ClothingItemTests
{
    [Fact]
    public void StyleProfileDefaultsToUnknownAndRejectsUndefinedValues()
    {
        var item = ClothingItem.Create("W1", "Camisa");
        // Reflect the new boundary so RED is an executed assertion, not a compilation error.
        var property = typeof(ClothingItem).GetProperty("StyleProfile");
        Assert.NotNull(property);
        Assert.Equal(0, Convert.ToInt32(property.GetValue(item)));
        var setter = typeof(ClothingItem).GetMethod("SetStyleProfile");
        Assert.NotNull(setter);
        setter.Invoke(item, [Enum.ToObject(property.PropertyType, 3)]);
        Assert.Equal(3, Convert.ToInt32(property.GetValue(item)));
        var rejected = Assert.Throws<System.Reflection.TargetInvocationException>(() =>
            setter.Invoke(item, [Enum.ToObject(property.PropertyType, 99)]));
        Assert.IsType<ArgumentOutOfRangeException>(rejected.InnerException);
        Assert.Equal(3, Convert.ToInt32(property.GetValue(item)));
    }

    [Fact]
    public void NewItemStartsWithUnknownConditionAndNoPurchaseYear()
    {
        var item = ClothingItem.Create("W001", "Camiseta");

        Assert.Equal(Condition.Unknown, item.Condition);
        Assert.Null(item.PurchaseYear);
    }

    [Fact]
    public void PurchaseYearAcceptsKnownYearAndRejectsImpossibleYear()
    {
        var item = ClothingItem.Create("W001", "Camiseta");

        item.SetPurchaseYear(DateTime.UtcNow.Year);

        Assert.Equal(DateTime.UtcNow.Year, item.PurchaseYear);
        Assert.Throws<ArgumentOutOfRangeException>(() => item.SetPurchaseYear(1899));
        Assert.Throws<ArgumentOutOfRangeException>(() => item.SetPurchaseYear(DateTime.UtcNow.Year + 2));
    }

    [Fact]
    public void ConditionCanBeChangedFromTheApplication()
    {
        var item = ClothingItem.Create("W001", "Camiseta");

        item.SetCondition(Condition.Good);

        Assert.Equal(Condition.Good, item.Condition);
    }

    [Fact]
    public void CategoryCanBeChangedFromTheApplication()
    {
        var item = ClothingItem.Create("W001", "Camiseta");

        item.SetCategory("Camisa");

        Assert.Equal("Camisa", item.Category);
        Assert.Throws<ArgumentException>(() => item.SetCategory(" "));
    }

    [Fact]
    public void PhotoRoleAndSourceNameAreKeptTogether()
    {
        var photo = new ClothingPhoto("front.jpg", PhotoRole.Front, "IMG_5750.HEIC", "202608_a/IMG_5750.HEIC");

        Assert.Equal(PhotoRole.Front, photo.Role);
        Assert.Equal("IMG_5750.HEIC", photo.SourceFileName);
        Assert.Equal("202608_a/IMG_5750.HEIC", photo.SourceRelativePath);
    }
}
