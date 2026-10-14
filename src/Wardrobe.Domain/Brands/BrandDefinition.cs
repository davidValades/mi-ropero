namespace Wardrobe.Domain.Brands;

public sealed record BrandDefinition(Guid Id, string DisplayName, IReadOnlyList<string> Aliases);
