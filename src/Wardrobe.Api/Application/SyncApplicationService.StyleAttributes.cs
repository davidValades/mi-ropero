using System.Text.Json;
using System.Text.Json.Nodes;
using Wardrobe.Contracts;

namespace Wardrobe.Api.Application;

public sealed partial class SyncApplicationService
{
    private static string PreserveStyleAttributes(string incoming, string? current, int protocol)
    {
        var node = JsonNode.Parse(incoming) as JsonObject ?? throw new JsonException();
        var keys = node.Select(p => p.Key).Where(k => k.Equals("styleAttributes", StringComparison.OrdinalIgnoreCase)).ToArray();
        if (keys.Length > 1) throw new JsonException("Duplicate style attributes.");
        if (protocol == 1)
        {
            var value = JsonSerializer.Deserialize<GarmentSnapshot>(incoming, Json)?.StyleAttributes;
            try { value?.Validate(); }
            catch (ArgumentException) { throw new JsonException("Invalid style attributes."); }
        }
        else
        {
            foreach (var key in keys) node.Remove(key);
            var canonical = current is null ? null : JsonSerializer.Deserialize<GarmentSnapshot>(current, Json)?.StyleAttributes;
            var name = keys.FirstOrDefault() ?? nameof(GarmentSnapshot.StyleAttributes);
            node[name] = canonical is null ? null : JsonSerializer.SerializeToNode(canonical,
                name == nameof(GarmentSnapshot.StyleAttributes) ? new JsonSerializerOptions() : Json);
        }
        return node.ToJsonString(Json);
    }
}
