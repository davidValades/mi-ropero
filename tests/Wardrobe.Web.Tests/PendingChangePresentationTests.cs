using System.Text.Json;
using Wardrobe.Contracts;
using Wardrobe.Web.Offline;
using Wardrobe.Web.State;
using Xunit;

namespace Wardrobe.Web.Tests;

public sealed class PendingChangePresentationTests
{
    [Fact]
    public void NewGarmentChangeUsesItsStudioCoverAndHumanDescription()
    {
        var baseState = WithPublishedStudioPhotos(WebFixtures.OutfitReadyWardrobe());
        var source = baseState.Garments["W001"];
        var garment = source with
        {
            Brand = "Zara", Model = "Camisa verde",
            Photos = [source.Photos[0] with { RelativePath = "W001/front.webp", ContentType = "image/webp" }]
        };
        var operation = new SyncOperation(Guid.NewGuid(), Guid.NewGuid(), SyncEntityKind.Garment, garment.Id,
            SyncOperationKind.Upsert, 0, DateTimeOffset.UtcNow, JsonSerializer.Serialize(garment));
        var state = baseState with { Outbox = [operation] };

        var card = Assert.Single(PendingChangePresentation.Create(state));

        Assert.Equal("Nueva prenda", card.Action);
        Assert.Equal("Zara Camisa verde", card.Title);
        Assert.Equal("Camisa", card.Detail);
        Assert.Equal(garment.Photos[0], Assert.Single(card.Photos));
        Assert.False(card.NeedsReview);
    }

    [Fact]
    public void OutfitReviewUsesMultipleGarmentCoversAndKeepsTheReviewState()
    {
        var state = WithPublishedStudioPhotos(WebFixtures.EditingWardrobe());
        var outfit = state.Outfits["O001"];
        var attempted = new SyncOperation(Guid.NewGuid(), Guid.NewGuid(), SyncEntityKind.Outfit, outfit.Id,
            SyncOperationKind.Upsert, outfit.Version, DateTimeOffset.UtcNow, JsonSerializer.Serialize(outfit));
        state = state with { ChangeReviews = [new LocalChangeReview(attempted.OperationId, attempted, "remote_changed", null, null, 0)] };

        var card = Assert.Single(PendingChangePresentation.Create(state));

        Assert.Equal("Actualizar conjunto", card.Action);
        Assert.Equal("Mi conjunto", card.Title);
        Assert.Equal(3, card.Photos.Count);
        Assert.True(card.NeedsReview);
    }

    private static LocalWardrobeState WithPublishedStudioPhotos(LocalWardrobeState state) => state with
    {
        Garments = state.Garments.ToDictionary(pair => pair.Key, pair => pair.Value with
        {
            Photos = pair.Value.Photos.Select(photo => photo with
            {
                RelativePath = Path.ChangeExtension(photo.RelativePath, ".webp"),
                ContentType = "image/webp"
            }).ToArray()
        }, StringComparer.Ordinal)
    };
}
