namespace Wardrobe.Web.State;

/// <summary>Retains private preferences across navigation if disk storage is unavailable.</summary>
public sealed class CatalogCoverSession
{
    public CatalogCoverRotation Rotation { get; set; } = new();
    public bool Loaded { get; set; }
    internal string? SavedJson { get; set; }
    public void Clear() { Rotation = new(); Loaded = false; SavedJson = null; }
}
