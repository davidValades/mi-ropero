using Wardrobe.Web.State;

namespace Wardrobe.Web.Discover;

public sealed class DiscoverSession
{
    public Guid? DeviceId { get; private set; }
    public HashSet<string> Shown { get; } = new(StringComparer.Ordinal);
    public PreferenceEditReceipt? LastVote { get; set; }
    public DiscoverCard? LastCard { get; set; }
    public int Turn { get; private set; }

    public void Bind(Guid? device)
    {
        if (DeviceId == device) return;
        DeviceId = device; Shown.Clear(); LastVote = null; LastCard = null; Turn = 0;
    }
    public void Advance(DiscoverCard card) { Shown.Add(card.Key); Turn++; }
    public void Reset() { Shown.Clear(); LastVote = null; LastCard = null; Turn = 0; }
}
