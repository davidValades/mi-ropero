namespace Wardrobe.Api.Storage;

// Backend-only configuration. Never returned by any public catalog endpoint.
public sealed class PasswordAccessEntity
{
    public int Id { get; set; } = 1;
    public string? PasswordHash { get; set; }
    public int FailedAttempts { get; set; }
    public DateTimeOffset? LockedUntilUtc { get; set; }
    public long Version { get; set; }
}
