using Wardrobe.Domain;
using Xunit;

namespace Wardrobe.Domain.Tests;

public sealed class OutfitPreferenceTests
{
    [Fact]
    public void PreferenceKeyIgnoresOrderButNotBoundaries()
    {
        Assert.Equal(OutfitPreferenceKey.Create(["a", "b"]), OutfitPreferenceKey.Create(["b", "a", "a"]));
        Assert.NotEqual(OutfitPreferenceKey.Create(["a|b", "c"]), OutfitPreferenceKey.Create(["a", "b|c"]));
        Assert.NotEqual(OutfitPreferenceKey.Create(["A", "b"]), OutfitPreferenceKey.Create(["a", "b"]));
        Assert.Equal(64, OutfitPreferenceKey.Create(["árbol", "🙂"]).Length);
        Assert.Throws<ArgumentException>(() => OutfitPreferenceKey.Create([]));
        Assert.Throws<ArgumentException>(() => OutfitPreferenceKey.Create([" "]));
    }
}
