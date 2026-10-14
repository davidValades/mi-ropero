using System.Text.Json;
using System.Text.Json.Nodes;
using Wardrobe.Contracts;

namespace Wardrobe.Api.Application;

internal static class BrandPayload
{
    // Preserve legacy property casing and every unrelated field rather than
    // reserializing an entire garment through a different JSON convention.
    internal static string Replace(string json, BrandSelectionSnapshot selection, long? version = null, int? protocol = null)
    {
        var obj = JsonNode.Parse(json)!.AsObject();
        var camel = obj.ContainsKey("id");
        void Set(string name, JsonNode? value)
        {
            var key = obj.Select(p => p.Key).FirstOrDefault(k => string.Equals(k, name, StringComparison.OrdinalIgnoreCase))
                ?? (camel ? char.ToLowerInvariant(name[0]) + name[1..] : name);
            obj[key] = value;
        }
        Set("Brand", JsonValue.Create(selection.DisplayName));
        Set("BrandId", JsonValue.Create(selection.BrandId));
        if (version is { } v) Set("Version", JsonValue.Create(v));
        if (protocol is { } p) Set("BrandSelectionProtocol", JsonValue.Create(p));
        return obj.ToJsonString(JsonSerializerOptions.Web);
    }
}
