namespace Wardrobe.Domain;

public enum CategoryGroup
{
    Unknown,
    Tops,
    Bottoms,
    Outerwear,
    Footwear,
    Accessories,
    Swimwear
}

public static class GarmentTaxonomy
{
    public static IReadOnlyList<string> Categories { get; } =
    [
        "Camiseta", "Camisa", "Polo", "Sudadera", "Jersey", "Chaqueta",
        "Pantalón", "Pantalón cargo", "Pantalón deportivo", "Vaquero", "Chino",
        "Short", "Short cargo", "Short vaquero", "Short deportivo",
        "Zapatillas", "Botas", "Zapatos", "Sandalias", "Accesorio", "Bañador"
    ];

    public static CategoryGroup GroupFor(string? category)
    {
        if (string.IsNullOrWhiteSpace(category)) return CategoryGroup.Unknown;
        var value = category.Trim();
        if (value.Equals("Camiseta", StringComparison.OrdinalIgnoreCase) ||
            value.Equals("Camisa", StringComparison.OrdinalIgnoreCase) ||
            value.Equals("Polo", StringComparison.OrdinalIgnoreCase) ||
            value.Equals("Sudadera", StringComparison.OrdinalIgnoreCase) ||
            value.Equals("Jersey", StringComparison.OrdinalIgnoreCase)) return CategoryGroup.Tops;
        if (value.Equals("Pantalón", StringComparison.OrdinalIgnoreCase) ||
            value.Equals("Pantalón cargo", StringComparison.OrdinalIgnoreCase) ||
            value.Equals("Pantalón deportivo", StringComparison.OrdinalIgnoreCase) ||
            value.Equals("Vaquero", StringComparison.OrdinalIgnoreCase) ||
            value.Equals("Chino", StringComparison.OrdinalIgnoreCase) ||
            value.StartsWith("Short", StringComparison.OrdinalIgnoreCase)) return CategoryGroup.Bottoms;
        if (value.Equals("Chaqueta", StringComparison.OrdinalIgnoreCase)) return CategoryGroup.Outerwear;
        if (value.Equals("Zapatillas", StringComparison.OrdinalIgnoreCase) ||
            value.Equals("Botas", StringComparison.OrdinalIgnoreCase) ||
            value.Equals("Zapatos", StringComparison.OrdinalIgnoreCase) ||
            value.Equals("Sandalias", StringComparison.OrdinalIgnoreCase)) return CategoryGroup.Footwear;
        if (value.Equals("Bañador", StringComparison.OrdinalIgnoreCase)) return CategoryGroup.Swimwear;
        if (value.Equals("Accesorio", StringComparison.OrdinalIgnoreCase)) return CategoryGroup.Accessories;
        return CategoryGroup.Unknown;
    }
}
