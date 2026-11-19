namespace Wardrobe.Contracts;

public sealed record TodayReminderStatus(bool Available, string? PublicKey, string? SubscriptionId, string? Time, string? TimeZone);

public sealed record TodayReminderRequest(Guid DeviceId, string Endpoint, string P256dh, string Auth, string Time, string TimeZone);

public sealed record TodayReminderAction(Guid DeviceId, string SubscriptionId);
