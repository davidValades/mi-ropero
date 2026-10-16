namespace Wardrobe.Domain;

public sealed class ClothingItem
{
    private ClothingItem(string id, string category)
    {
        Id = id;
        Category = category;
        Condition = Condition.Unknown;
    }

    public string Id { get; }
    public string Category { get; private set; }
    public string? Subcategory { get; set; }
    public string? Brand { get; set; }
    public Guid? BrandId { get; set; }
    public int BrandSelectionProtocol { get; set; }
    public string? Model { get; set; }
    public string? Size { get; set; }
    public string? Materials { get; set; }
    public string? Fit { get; set; }
    public string? Colors { get; set; }
    public ColorFamily? PrimaryColor { get; set; }
    public string? SecondaryColors { get; set; }
    public string? Season { get; set; }
    public string? Uses { get; set; }
    public decimal? Price { get; set; }
    public int? PurchaseYear { get; private set; }
    public Condition Condition { get; private set; }
    public string? Notes { get; set; }
    public Availability Availability { get; set; } = Availability.Available;
    public LaundryHold? Laundry { get; set; }
    internal ClothingItem ForAvailabilityEvaluation(DateTimeOffset now)
    {
        if (Laundry is null) return this;
        var copy = (ClothingItem)MemberwiseClone();
        copy.Availability = LaundryPolicy.EffectiveAvailability(Availability, Laundry, now);
        // Read-only search snapshot: nested searches must use the same evaluation instant.
        copy.Laundry = null;
        return copy;
    }
    public SleeveLength SleeveLength { get; set; } = SleeveLength.Unknown;
    public GarmentStyleProfile StyleProfile { get; private set; } = GarmentStyleProfile.Unknown;
    public OutfitStyleAttributes StyleAttributes { get; set; } = OutfitStyleAttributes.Unknown;
    public List<ClothingPhoto> Photos { get; } = [];

    public static ClothingItem Create(string id, string category)
    {
        if (string.IsNullOrWhiteSpace(id))
            throw new ArgumentException("El identificador es obligatorio.", nameof(id));
        if (string.IsNullOrWhiteSpace(category))
            throw new ArgumentException("La categoría es obligatoria.", nameof(category));

        return new ClothingItem(id.Trim(), category.Trim());
    }

    public void SetCategory(string category)
    {
        if (string.IsNullOrWhiteSpace(category))
            throw new ArgumentException("La categoría es obligatoria.", nameof(category));

        Category = category.Trim();
    }

    public void SetCondition(Condition condition)
    {
        if (!Enum.IsDefined(condition))
            throw new ArgumentOutOfRangeException(nameof(condition));

        Condition = condition;
    }

    public void SetStyleProfile(GarmentStyleProfile value)
    {
        if (!Enum.IsDefined(value)) throw new ArgumentOutOfRangeException(nameof(value));
        StyleProfile = value;
    }

    public void SetPurchaseYear(int? year)
    {
        if (year is not null && (year < 1900 || year > DateTime.UtcNow.Year + 1))
            throw new ArgumentOutOfRangeException(nameof(year), "El año debe estar entre 1900 y el año próximo.");

        PurchaseYear = year;
    }

    public void AddPhoto(ClothingPhoto photo)
    {
        ArgumentNullException.ThrowIfNull(photo);
        if (Photos.Any(existing => string.Equals(existing.RelativePath, photo.RelativePath, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException($"Ya existe la foto local '{photo.RelativePath}'.");

        Photos.Add(photo);
    }
}
