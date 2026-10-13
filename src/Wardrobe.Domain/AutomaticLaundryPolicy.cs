using System.Globalization;
using System.Text;

namespace Wardrobe.Domain;

public static class AutomaticLaundryPolicy
{
    public static bool RequiresTimedLaundryHold(string? category) =>
        Normalize(category) is "camiseta" or "camisa" or "polo" or "banador" or "ropa deportiva";

    private static string Normalize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return string.Empty;

        var normalized = value.Trim().Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder(normalized.Length);
        foreach (var character in normalized)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(character) != UnicodeCategory.NonSpacingMark)
                builder.Append(character);
        }

        return builder.ToString().Normalize(NormalizationForm.FormC).ToLowerInvariant();
    }
}
