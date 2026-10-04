using System.Text.Json;
using Wardrobe.Domain;
using Wardrobe.Web.State;
using Xunit;

namespace Wardrobe.Web.Tests;

public sealed class CatalogCoverRotationTests
{
    private static readonly DateOnly Day = new(2026, 10, 4);

    [Fact]
    public void SameDayAndReloadKeepCoverWhileRenewalVisitsEveryCandidate()
    {
        var rotation = new CatalogCoverRotation();
        var ids = new[] { "A", "B", "C" };
        Assert.Equal("A", rotation.Select(WardrobeFamily.Tops, ids, Day, false));
        var restored = JsonSerializer.Deserialize<CatalogCoverRotation>(JsonSerializer.Serialize(rotation))!;
        Assert.Equal("A", restored.Select(WardrobeFamily.Tops, ids, Day, false));
        Assert.Equal("B", restored.Select(WardrobeFamily.Tops, ids, Day, true));
        Assert.Equal("C", restored.Select(WardrobeFamily.Tops, ids, Day, true));
        Assert.Equal("A", restored.Select(WardrobeFamily.Tops, ids, Day, true));
    }

    [Fact]
    public void NextOpeningDayAdvancesOnceAndDeletedCandidateFallsBack()
    {
        var rotation = new CatalogCoverRotation();
        Assert.Equal("A", rotation.Select(WardrobeFamily.Tops, ["A", "B", "C"], Day, false));
        Assert.Equal("B", rotation.Select(WardrobeFamily.Tops, ["A", "B", "C"], Day.AddDays(1), false));
        Assert.Equal("B", rotation.Select(WardrobeFamily.Tops, ["A", "B", "C"], Day.AddDays(1), false));
        Assert.Equal("C", rotation.Select(WardrobeFamily.Tops, ["A", "C"], Day.AddDays(1), false));
    }

    [Fact]
    public void ZeroOrOneCandidateNeverFabricatesAlternative()
    {
        var rotation = new CatalogCoverRotation();
        Assert.Null(rotation.Select(WardrobeFamily.Footwear, [], Day, false));
        Assert.Equal("F", rotation.Select(WardrobeFamily.Footwear, ["F"], Day, false));
        Assert.Equal("F", rotation.Select(WardrobeFamily.Footwear, ["F"], Day, true));
    }

    [Fact]
    public void CoverEligibilityRejectsUnavailableDeletedAndOriginalPhotos()
    {
        var item = WebFixtures.EditingWardrobe().Garments["W001"];
        var studio = item.Photos[0] with { ContentType = "image/webp", RelativePath = "W001/front.webp" };
        item = item with { Photos = [studio] };
        Assert.True(CatalogCoverRotation.IsCoverCandidate(item));
        Assert.False(CatalogCoverRotation.IsCoverCandidate(item with { Availability = Availability.Laundry }));
        Assert.False(CatalogCoverRotation.IsCoverCandidate(item with { IsDeleted = true }));
        Assert.False(CatalogCoverRotation.IsCoverCandidate(item with { Photos = [studio with { SourceSha256 = studio.Sha256 }] }));
        Assert.False(CatalogCoverRotation.IsCoverCandidate(item with { Photos = [studio with { ContentType = "image/jpeg" }] }));
    }
}
