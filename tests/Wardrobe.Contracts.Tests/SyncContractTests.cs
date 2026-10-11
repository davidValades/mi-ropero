using System.Text.Json;
using System.Text.Json.Nodes;
using Wardrobe.Contracts;
using Wardrobe.Domain;
using Xunit;

namespace Wardrobe.Contracts.Tests;

public sealed class SyncContractTests
{
    private static readonly JsonSerializerOptions WebJson = new(JsonSerializerDefaults.Web);
    private static GarmentSnapshot StyleSnapshot() => new("W1", "Camisa", null, "Prueba", null,
        "L", "Algodón", null, "Azul", ColorFamily.Navy, null, null, null, 29.95m, null,
        Condition.New, Availability.Available, SleeveLength.Long, null, false, null, 0,
        [new("W1/front.webp", PhotoRole.Front, "front.jpeg", "W1/originals/front.jpeg", null, null, null)]);

    [Theory]
    [InlineData(SyncEntityKind.Garment, 0)]
    [InlineData(SyncEntityKind.Favorite, 1)]
    [InlineData(SyncEntityKind.Outfit, 2)]
    [InlineData(SyncEntityKind.Wear, 3)]
    [InlineData(SyncEntityKind.WearLook, 4)]
    public void WireEntityKindsKeepTheirNumericCompatibility(SyncEntityKind kind, int number)
    {
        var operation = SyncFixtures.GarmentOperation() with { EntityKind = kind };
        var wire = JsonSerializer.SerializeToNode(operation, WebJson)!;

        Assert.Equal(number, wire["entityKind"]!.GetValue<int>());
        Assert.Equal(kind, JsonSerializer.Deserialize<SyncOperation>(wire.ToJsonString(), WebJson)!.EntityKind);
        Assert.Equal(SyncEntityKind.WearLook, Enum.Parse<SyncEntityKind>("WearLook"));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void WearLookSnapshotRoundTripsOrderedIdsAndMetadata(bool webDefaults, bool deleted)
    {
        var options = webDefaults ? WebJson : new JsonSerializerOptions();
        var snapshot = new WearLookSnapshot(
            Guid.Parse("22222222-2222-2222-2222-222222222222"), new DateOnly(2026, 10, 11),
            ["W001", "W002"], deleted ? null : "O001", deleted ? null : "Look de otoño", 7, deleted);

        var json = JsonSerializer.Serialize(snapshot, options);
        var wire = JsonNode.Parse(json)!;
        Assert.Equal("2026-10-11", wire[webDefaults ? "date" : "Date"]!.GetValue<string>());
        Assert.Equal(new[] { "W001", "W002" }, wire[webDefaults ? "itemIds" : "ItemIds"]!
            .AsArray().Select(id => id!.GetValue<string>()));
        var restored = JsonSerializer.Deserialize<WearLookSnapshot>(json, options)!;

        Assert.Equal(Guid.Parse("22222222-2222-2222-2222-222222222222"), restored.Id);
        Assert.Equal(new DateOnly(2026, 10, 11), restored.Date);
        Assert.Equal(new[] { "W001", "W002" }, restored.ItemIds);
        Assert.Equal(deleted ? null : "O001", restored.SourceOutfitId);
        Assert.Equal(deleted ? null : "Look de otoño", restored.SourceOutfitName);
        Assert.Equal(7, restored.Version);
        Assert.Equal(deleted, restored.IsDeleted);
        Assert.Throws<NotSupportedException>(() => ((IList<string>)restored.ItemIds)[0] = "W003");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WearLookSnapshotDefensivelyCopiesItemIds(bool arrayInput)
    {
        IList<string> input = arrayInput ? new[] { "W001", "W002" } : new List<string> { "W001", "W002" };
        var snapshot = new WearLookSnapshot(Guid.NewGuid(), new DateOnly(2026, 10, 11),
            (IReadOnlyList<string>)input, null, null, 1, false);

        input[0] = "W003";

        Assert.Equal(new[] { "W001", "W002" }, snapshot.ItemIds);
        Assert.Throws<NotSupportedException>(() => ((IList<string>)snapshot.ItemIds)[0] = "W004");
        Assert.Equal(new[] { "W001", "W002" }, snapshot.ItemIds);
    }

    [Fact]
    public void WearLookSnapshotRejectsNullItemIds()
    {
        var exception = Assert.Throws<ArgumentNullException>(() => new WearLookSnapshot(
            Guid.NewGuid(), new DateOnly(2026, 10, 11), null!, null, null, 1, false));

        Assert.Equal("ItemIds", exception.ParamName);
    }

    [Fact]
    public void LegacyGarmentWithoutStyleDeserializesAsUnknown()
    {
        var legacy = JsonSerializer.SerializeToNode(StyleSnapshot(), WebJson)!.AsObject();
        legacy.Remove("styleProfile");
        var result = JsonSerializer.Deserialize<GarmentSnapshot>(legacy.ToJsonString(), WebJson)!;
        var payload = JsonSerializer.SerializeToNode(result, WebJson)!;
        Assert.Equal(0, payload["styleProfile"]?.GetValue<int>());
        Assert.Equal("W1", result.Id);
        Assert.Equal("W1/front.webp", Assert.Single(result.Photos).RelativePath);
    }

    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)] [InlineData(3)] [InlineData(4)] [InlineData(5)]
    public void StyleProfileRoundTripsWithStableNumericValues(int style)
    {
        var incoming = JsonSerializer.SerializeToNode(StyleSnapshot(), WebJson)!.AsObject();
        incoming["styleProfile"] = style;
        var garment = JsonSerializer.Deserialize<GarmentSnapshot>(incoming.ToJsonString(), WebJson)!;
        var outgoing = JsonSerializer.SerializeToNode(garment, WebJson)!;
        Assert.Equal(style, outgoing["styleProfile"]?.GetValue<int>());
        Assert.Equal("L", garment.Size);
        Assert.Equal(29.95m, garment.Price);
        Assert.Equal("front.jpeg", Assert.Single(garment.Photos).SourceFileName);
    }

    [Fact]
    public void SyncOperationRoundTripsWithoutChangingItsIdempotencyKey()
    {
        var operation = SyncFixtures.GarmentOperation();

        var json = JsonSerializer.Serialize(operation);
        var roundTripped = JsonSerializer.Deserialize<SyncOperation>(json);

        Assert.Equal(operation, roundTripped);
        Assert.Equal(Guid.Parse("11111111-1111-1111-1111-111111111111"), roundTripped!.OperationId);
    }

    [Fact]
    public void PushRequestRejectsDuplicateOperationIds()
    {
        var operation = SyncFixtures.GarmentOperation();

        Assert.Throws<ArgumentException>(() => new SyncPushRequest([operation, operation]));
    }

    [Theory]
    [InlineData(SyncOperationKind.Upsert, 0)]
    [InlineData(SyncOperationKind.Delete, 1)]
    [InlineData(SyncOperationKind.Restore, 2)]
    [InlineData(SyncOperationKind.UndoWear, 3)]
    public void WireOperationKindsKeepTheirNumericCompatibility(SyncOperationKind kind, int number)
    {
        var operation = SyncFixtures.GarmentOperation() with { Kind = kind };
        var wire = JsonSerializer.SerializeToNode(operation, WebJson)!;
        Assert.Equal(number, wire["kind"]!.GetValue<int>());
        Assert.Equal(kind, JsonSerializer.Deserialize<SyncOperation>(wire.ToJsonString(), WebJson)!.Kind);
    }

    [Fact]
    public void UndoReferenceSurvivesSerialization()
    {
        const string payload = "{\"itemId\":\"W002\",\"date\":\"2026-10-06\",\"originalOperationId\":\"11111111-1111-1111-1111-111111111111\"}";
        var undo = JsonSerializer.Deserialize<WearUndoSnapshot>(payload, WebJson)!;
        Assert.Equal("W002", undo.ItemId);
        Assert.Equal(new DateOnly(2026, 10, 6), undo.Date);
        Assert.Equal(Guid.Parse("11111111-1111-1111-1111-111111111111"), undo.OriginalOperationId);
        Assert.Equal(undo, JsonSerializer.Deserialize<WearUndoSnapshot>(JsonSerializer.Serialize(undo, WebJson), WebJson));
    }

    [Fact]
    public void PhotoSnapshotKeepsSeparateStudioAndOriginalChecksumMetadata()
    {
        var photo = new PhotoSnapshot(
            "W001/front.jpg",
            Wardrobe.Domain.PhotoRole.Front,
            "front.jpg",
            "original/W001/front.jpg",
            "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa",
            1200,
            "image/jpeg",
            "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb",
            2400,
            "image/jpeg");

        var roundTripped = JsonSerializer.Deserialize<PhotoSnapshot>(JsonSerializer.Serialize(photo));

        Assert.Equal("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", roundTripped!.Sha256);
        Assert.Equal("bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb", roundTripped.SourceSha256);
        Assert.Equal(2400, roundTripped.SourceBytes);
    }
}
