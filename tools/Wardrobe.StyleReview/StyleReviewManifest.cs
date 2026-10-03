using System.Text.Json;
using System.Text.Json.Serialization;
using Wardrobe.Domain;

namespace Wardrobe.StyleReview;

public sealed record StyleReviewEntry(
    [property: JsonRequired] string ItemId,
    [property: JsonRequired] string ExpectedFingerprint,
    [property: JsonRequired] GarmentStyleProfile Profile,
    [property: JsonRequired] string Evidence);

public static class StyleReviewManifest
{
    public static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web) { WriteIndented = true, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow };
    public static IReadOnlyList<StyleReviewEntry> Read(string path)
    {
        var json = File.ReadAllText(path);
        using var document = JsonDocument.Parse(json);
        if (document.RootElement.ValueKind != JsonValueKind.Array) throw new ArgumentException("El manifiesto debe ser una lista.");
        foreach (var row in document.RootElement.EnumerateArray())
        {
            if (row.ValueKind != JsonValueKind.Object || row.EnumerateObject().Select(property => property.Name)
                .GroupBy(name => name, StringComparer.OrdinalIgnoreCase).Any(group => group.Count() != 1))
                throw new ArgumentException("Fila o campos duplicados no válidos.");
        }
        var entries = JsonSerializer.Deserialize<StyleReviewEntry[]>(json, JsonOptions) ?? throw new ArgumentException("Manifiesto vacío.");
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in entries)
        {
            if (string.IsNullOrWhiteSpace(entry.ItemId) || !ids.Add(entry.ItemId)) throw new ArgumentException("Identificador vacío o duplicado.");
            if (!Enum.IsDefined(entry.Profile)) throw new ArgumentException("Perfil no válido.");
            if (entry.ExpectedFingerprint is null || entry.ExpectedFingerprint.Length != 64 || !entry.ExpectedFingerprint.All(character => character is >= '0' and <= '9' or >= 'a' and <= 'f'))
                throw new ArgumentException("Huella no válida.");
            if (entry.Evidence is null || entry.Profile != GarmentStyleProfile.Unknown && string.IsNullOrWhiteSpace(entry.Evidence))
                throw new ArgumentException("Toda clasificación conocida necesita evidencia.");
        }
        return entries;
    }
}
