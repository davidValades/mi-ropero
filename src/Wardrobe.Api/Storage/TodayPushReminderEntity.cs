namespace Wardrobe.Api.Storage;

public sealed class TodayPushReminderEntity
{
    public Guid DeviceId { get; set; }
    public DeviceEntity Device { get; set; } = null!;
    public Guid Revision { get; set; }
    public string SubscriptionId { get; set; } = string.Empty;
    public string Endpoint { get; set; } = string.Empty;
    public string P256dh { get; set; } = string.Empty;
    public string Auth { get; set; } = string.Empty;
    public int MinuteOfDay { get; set; }
    public string TimeZone { get; set; } = string.Empty;
    public long NextDueUnixSeconds { get; set; }
    public DateOnly? LastHandledDay { get; set; }
    public long? LastTestUnixSeconds { get; set; }
}
