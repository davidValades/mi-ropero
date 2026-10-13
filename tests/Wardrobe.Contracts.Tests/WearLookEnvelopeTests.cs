using System.Text.Json;
using Wardrobe.Contracts;
using Xunit;

namespace Wardrobe.Contracts.Tests;

public sealed class WearLookEnvelopeTests
{
    [Fact]
    public void LegacyWireWithoutCompanionOrCapabilityRemainsReadable()
    {
        var capabilities = JsonSerializer.Deserialize<SyncCapabilities>("{\"wearUndoProtocol\":1,\"outfitLaundryProtocol\":1}", JsonSerializerOptions.Web)!;
        Assert.Equal(0, capabilities.WearLookProtocol);
        var envelope = JsonSerializer.Deserialize<WearWithLaundrySnapshot>("{\"wear\":{\"itemId\":\"W001\",\"date\":\"2026-10-11\",\"isDeleted\":false,\"version\":0},\"groupId\":\"11111111-1111-1111-1111-111111111111\",\"groupOperationIds\":[],\"garmentBaseVersion\":0,\"startedAtUtc\":\"2026-10-11T12:00:00Z\",\"availableAtUtc\":\"2026-10-15T12:00:00Z\"}", JsonSerializerOptions.Web)!;
        Assert.Null(envelope.Look);
        Assert.True(envelope.HasTimedLaundryHold);
        Assert.Equal("W001", envelope.Wear.ItemId);
    }

    [Fact]
    public void CompanionEnvelopeRoundTripsOrderedSelectionSeparatelyFromNewWearManifest()
    {
        var group = Guid.Parse("11111111-1111-1111-1111-111111111111");
        var operation = Guid.Parse("22222222-2222-2222-2222-222222222222");
        var start = new DateTimeOffset(2026, 10, 11, 12, 0, 0, TimeSpan.Zero);
        var envelope = new WearWithLaundrySnapshot(new("W002", new(2026, 10, 11), false, 0), group, [operation], 0, start, start.AddHours(96))
            { Look = new(group, new(2026, 10, 11), ["W002", "W001"], "O001", "Captured", 0, false) };
        var restored = JsonSerializer.Deserialize<WearWithLaundrySnapshot>(JsonSerializer.Serialize(envelope, JsonSerializerOptions.Web), JsonSerializerOptions.Web)!;
        Assert.Equal(group, restored.Look!.Id);
        Assert.Equal(new[] { "W002", "W001" }, restored.Look.ItemIds);
        Assert.Equal(operation, Assert.Single(restored.GroupOperationIds));
        Assert.Equal("Captured", restored.Look.SourceOutfitName);
        var capability = JsonSerializer.Deserialize<SyncCapabilities>(JsonSerializer.Serialize(new SyncCapabilities(1, 1) { WearLookProtocol = 1 }, JsonSerializerOptions.Web), JsonSerializerOptions.Web)!;
        Assert.Equal(1, capability.WearLookProtocol);
    }

    [Fact]
    public void ExplicitNoHoldMarkerRoundTripsWithoutSerializingTheComputedCompatibilityProperty()
    {
        var start = new DateTimeOffset(2026, 10, 11, 12, 0, 0, TimeSpan.Zero);
        var envelope = new WearWithLaundrySnapshot(new("W003", new(2026, 10, 11), false, 0), Guid.NewGuid(), [], 0, start, start.AddHours(96))
        {
            AppliesTimedLaundryHold = false
        };

        var json = JsonSerializer.Serialize(envelope, JsonSerializerOptions.Web);
        var restored = JsonSerializer.Deserialize<WearWithLaundrySnapshot>(json, JsonSerializerOptions.Web)!;

        Assert.Contains("\"appliesTimedLaundryHold\":false", json, StringComparison.Ordinal);
        Assert.DoesNotContain("hasTimedLaundryHold", json, StringComparison.OrdinalIgnoreCase);
        Assert.False(restored.HasTimedLaundryHold);
    }
}
