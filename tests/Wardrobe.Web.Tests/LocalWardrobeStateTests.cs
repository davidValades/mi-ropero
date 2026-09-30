using Wardrobe.Web.Tests.Fakes;
using Xunit;

namespace Wardrobe.Web.Tests;

public sealed class LocalWardrobeStateTests
{
    [Fact]
    public async Task EnqueueThenReloadKeepsExactlyOneOperation()
    {
        var store = new FakeLocalWardrobeStore();
        var operation = WebFixtures.SavedOutfitOperation();

        await store.EnqueueAsync(operation, CancellationToken.None);
        await store.EnqueueAsync(operation, CancellationToken.None);

        Assert.Equal([operation], await store.GetOutboxAsync(CancellationToken.None));
    }

    [Fact]
    public async Task AppliedCursorNeverMovesBackward()
    {
        var store = new FakeLocalWardrobeStore();

        await store.MarkAppliedAsync([], 12, CancellationToken.None);
        await store.MarkAppliedAsync([], 5, CancellationToken.None);

        Assert.Equal(12, (await store.ReadAsync(CancellationToken.None)).Cursor);
    }
}
