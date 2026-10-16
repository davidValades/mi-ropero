namespace Wardrobe.Api.Storage;

public sealed class OutfitPreferenceEntity
{
    public Guid OwnerId { get; set; }
    public string Key { get; set; } = "";
    public string PayloadJson { get; set; } = "";
    public long Version { get; set; }
}
