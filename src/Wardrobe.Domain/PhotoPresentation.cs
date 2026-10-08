namespace Wardrobe.Domain;

public enum PhotoVariant { Original, Studio }
public sealed record PrimaryPhotoChoice(string RelativePath, PhotoVariant Variant);
public sealed record ResolvedPhoto(string? DisplayPath, bool IsFallback, string? Notice);
