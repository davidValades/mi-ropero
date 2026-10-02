using System.Text.Json;
using System.Text.Json.Nodes;
using Wardrobe.Domain;

namespace Wardrobe.Api.Application;

internal static class GarmentStylePayload
{
    public static void Validate(string json)
    {
        using var document = JsonDocument.Parse(json);
        _ = ReadProfile(document.RootElement);
    }

    public static string PreserveWhenAbsent(string incomingJson, string? currentJson)
    {
        using var incoming = JsonDocument.Parse(incomingJson);
        if (ReadProfile(incoming.RootElement) is not null) return incomingJson;

        var profile = GarmentStyleProfile.Unknown;
        if (currentJson is not null)
        {
            using var current = JsonDocument.Parse(currentJson);
            profile = ReadProfile(current.RootElement) ?? GarmentStyleProfile.Unknown;
        }

        var effective = JsonNode.Parse(incomingJson)!.AsObject();
        effective["styleProfile"] = (int)profile;
        return effective.ToJsonString();
    }

    private static GarmentStyleProfile? ReadProfile(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object) throw new JsonException("Expected a garment object.");
        GarmentStyleProfile? result = null;
        var found = false;
        foreach (var property in root.EnumerateObject())
        {
            if (!property.Name.Equals("styleProfile", StringComparison.OrdinalIgnoreCase)) continue;
            if (found || property.Value.ValueKind != JsonValueKind.Number ||
                !property.Value.TryGetInt32(out var value) || !Enum.IsDefined((GarmentStyleProfile)value))
                throw new JsonException("Invalid garment style profile.");
            found = true;
            result = (GarmentStyleProfile)value;
        }
        return result;
    }
}
