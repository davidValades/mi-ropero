using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Wardrobe.Api.Endpoints;
using Wardrobe.Api.Storage;
using Wardrobe.Contracts;

namespace Wardrobe.Api.Application;

public enum TodayPushTestResult { Sent, Inactive, TooSoon, Expired, Unavailable }

public sealed class TodayPushReminderService(WardrobeDbContext db, IClock clock, TodayPushSettings settings, ITodayPushSender sender)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private const int DeliveryWindowMinutes = 15;

    public async Task<TodayReminderStatus> GetAsync(DevicePrincipal device, CancellationToken ct)
    {
        if (!settings.IsConfigured) return new(false, null, null, null, null);
        var reminder = await Active().AsNoTracking().SingleOrDefaultAsync(r => r.DeviceId == device.DeviceId, ct);
        return Status(reminder);
    }

    public async Task<TodayReminderStatus> SaveAsync(DevicePrincipal device, TodayReminderRequest request, CancellationToken ct)
    {
        if (request.DeviceId != device.DeviceId || !TodayPushAddress.IsAllowed(request.Endpoint) ||
            !TodayPushAddress.IsKey(request.P256dh, 65) || !TodayPushAddress.IsKey(request.Auth, 16) ||
            !TimeOnly.TryParseExact(request.Time, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var time))
            throw new ArgumentException("La suscripción o la hora no es válida.");
        var zone = TodayReminderSchedule.ResolveZone(request.TimeZone);
        var id = TodayPushAddress.Id(request.Endpoint);

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var reminder = await db.TodayPushReminders.SingleOrDefaultAsync(r => r.DeviceId == device.DeviceId, ct);
        var previous = await db.TodayPushReminders.Include(r => r.Device)
            .SingleOrDefaultAsync(r => r.SubscriptionId == id && r.DeviceId != device.DeviceId, ct);
        if (previous is not null)
        {
            if (previous.Device.OwnerId != device.OwnerId) throw new UnauthorizedAccessException();
            db.TodayPushReminders.Remove(previous);
            await db.SaveChangesAsync(ct);
        }
        if (reminder is null)
        {
            reminder = new() { DeviceId = device.DeviceId };
            db.TodayPushReminders.Add(reminder);
        }
        reminder.LastHandledDay ??= previous?.LastHandledDay;
        reminder.LastTestUnixSeconds ??= previous?.LastTestUnixSeconds;
        reminder.Revision = Guid.NewGuid();
        reminder.SubscriptionId = id;
        reminder.Endpoint = request.Endpoint;
        reminder.P256dh = request.P256dh;
        reminder.Auth = request.Auth;
        reminder.MinuteOfDay = time.Hour * 60 + time.Minute;
        reminder.TimeZone = zone.Id;
        reminder.NextDueUnixSeconds = TodayReminderSchedule.Next(clock.UtcNow, reminder.MinuteOfDay, zone, reminder.LastHandledDay).ToUnixTimeSeconds();
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return Status(reminder);
    }

    public Task DisableAsync(DevicePrincipal device, string id, CancellationToken ct) =>
        ClearDeliveryAsync(Active().Where(r => r.DeviceId == device.DeviceId && r.SubscriptionId == id), ct);

    public async Task<TodayPushTestResult> SendTestAsync(DevicePrincipal device, string id, CancellationToken ct)
    {
        var subscription = Active().AsNoTracking().Where(r => r.DeviceId == device.DeviceId && r.SubscriptionId == id);
        var reminder = await subscription.SingleOrDefaultAsync(ct);
        if (reminder is null) return TodayPushTestResult.Inactive;
        var now = clock.UtcNow.ToUnixTimeSeconds();
        var reserved = await Current(reminder)
            .Where(r => r.LastTestUnixSeconds == null || r.LastTestUnixSeconds <= now - 60)
            .ExecuteUpdateAsync(update => update.SetProperty(r => r.LastTestUnixSeconds, now), ct);
        if (reserved == 0) return TodayPushTestResult.TooSoon;
        reminder = await subscription.SingleOrDefaultAsync(ct);
        if (reminder is null) return TodayPushTestResult.Inactive;
        return await sender.SendAsync(reminder, true, ct) switch
        {
            TodayPushDelivery.Accepted => TodayPushTestResult.Sent,
            TodayPushDelivery.Expired => await ClearExpiredAsync(reminder.DeviceId, reminder.Revision, ct),
            _ => TodayPushTestResult.Unavailable
        };
    }

    public async Task DispatchAsync(CancellationToken ct)
    {
        var now = clock.UtcNow;
        var unixNow = now.ToUnixTimeSeconds();
        var reminders = await Active().AsNoTracking().Include(r => r.Device)
            .Where(r => r.NextDueUnixSeconds <= unixNow)
            .OrderBy(r => r.NextDueUnixSeconds).Take(20).ToArrayAsync(ct);

        foreach (var reminder in reminders)
        {
            var zone = TodayReminderSchedule.ResolveZone(reminder.TimeZone);
            var due = DateTimeOffset.FromUnixTimeSeconds(reminder.NextDueUnixSeconds);
            var day = TodayReminderSchedule.LocalDate(now, zone);
            var dueToday = TodayReminderSchedule.LocalDate(due, zone) == day;
            var eligible = dueToday && now - due <= TimeSpan.FromMinutes(DeliveryWindowMinutes) && reminder.LastHandledDay != day;
            var handled = dueToday ? day : reminder.LastHandledDay;
            var next = TodayReminderSchedule.Next(now, reminder.MinuteOfDay, zone, handled).ToUnixTimeSeconds();
            var revision = Guid.NewGuid();
            // Claim before delivery so concurrent or retried ticks cannot send the same day twice.
            var reserved = await Current(reminder).Where(r => r.NextDueUnixSeconds == reminder.NextDueUnixSeconds)
                .ExecuteUpdateAsync(update => update.SetProperty(r => r.NextDueUnixSeconds, next)
                    .SetProperty(r => r.LastHandledDay, handled).SetProperty(r => r.Revision, revision), ct);
            if (reserved == 0 || !eligible || await HasOutfitWearAsync(reminder.Device.OwnerId, day, ct)) continue;
            if (!await Active().AnyAsync(r => r.DeviceId == reminder.DeviceId && r.Revision == revision, ct)) continue;
            if (await sender.SendAsync(reminder, false, ct) == TodayPushDelivery.Expired)
                await ClearExpiredAsync(reminder.DeviceId, revision, ct);
        }
    }

    private async Task<bool> HasOutfitWearAsync(Guid owner, DateOnly day, CancellationToken ct)
    {
        var looks = db.EntityStates.AsNoTracking().Where(state => state.OwnerId == owner &&
            state.EntityKind == SyncEntityKind.WearLook && !state.IsDeleted).Select(state => state.PayloadJson);
        await foreach (var json in looks.AsAsyncEnumerable().WithCancellation(ct))
        {
            try
            {
                if (JsonSerializer.Deserialize<WearLookSnapshot>(json, Json) is { IsDeleted: false } look && look.Date == day)
                    return true;
            }
            catch (JsonException) { }
        }
        return false;
    }

    private IQueryable<TodayPushReminderEntity> Active() =>
        db.TodayPushReminders.Where(r => r.Endpoint != string.Empty && r.Device.RevokedAtUtc == null);
    private IQueryable<TodayPushReminderEntity> Current(TodayPushReminderEntity reminder) =>
        Active().Where(r => r.DeviceId == reminder.DeviceId && r.Revision == reminder.Revision);

    private async Task<TodayPushTestResult> ClearExpiredAsync(Guid deviceId, Guid revision, CancellationToken ct)
    {
        await ClearDeliveryAsync(Active().Where(r => r.DeviceId == deviceId && r.Revision == revision), ct);
        return TodayPushTestResult.Expired;
    }

    private static Task<int> ClearDeliveryAsync(IQueryable<TodayPushReminderEntity> reminders, CancellationToken ct) =>
        reminders.ExecuteUpdateAsync(update => update.SetProperty(r => r.Endpoint, string.Empty)
            .SetProperty(r => r.P256dh, string.Empty).SetProperty(r => r.Auth, string.Empty)
            .SetProperty(r => r.NextDueUnixSeconds, long.MaxValue).SetProperty(r => r.Revision, Guid.NewGuid()), ct);

    private TodayReminderStatus Status(TodayPushReminderEntity? reminder) => new(true, settings.PublicKey, reminder?.SubscriptionId,
        reminder is null ? null : $"{reminder.MinuteOfDay / 60:D2}:{reminder.MinuteOfDay % 60:D2}", reminder?.TimeZone);
}
