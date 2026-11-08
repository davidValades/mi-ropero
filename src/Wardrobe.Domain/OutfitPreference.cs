using System.Security.Cryptography;
using System.Text;

namespace Wardrobe.Domain;

public enum OutfitPreferenceValue { Like = 1, Dislike = 2 }

public sealed record OutfitPreference(string Key, IReadOnlyList<string> ItemIds, OutfitPreferenceValue Value)
{
    public bool IsSuperLike { get; init; }
}

public static class OutfitPreferenceKey
{
    public static string Create(IReadOnlyCollection<string> ids)
    {
        ArgumentNullException.ThrowIfNull(ids);
        if (ids.Count == 0 || ids.Any(string.IsNullOrWhiteSpace)) throw new ArgumentException("Elige prendas válidas.", nameof(ids));
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true))
            foreach (var id in ids.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal))
            {
                var bytes = Encoding.UTF8.GetBytes(id);
                writer.Write(bytes.Length); writer.Write(bytes);
            }
        return Convert.ToHexStringLower(SHA256.HashData(stream.ToArray()));
    }
}
