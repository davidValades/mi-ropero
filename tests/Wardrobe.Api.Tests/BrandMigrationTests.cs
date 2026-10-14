using System.Text.Json;
using System.Security.Cryptography;
using System.Text;
using Wardrobe.Api.Application;
using Wardrobe.Contracts;
using Xunit;

namespace Wardrobe.Api.Tests;

public sealed class BrandMigrationTests
{
    private static readonly DateTimeOffset Now = new(2026, 10, 14, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task MigrationBacksUpPreservesMetadataAndIsIdempotent()
    {
        await using var h = await Fakes.GarmentSyncHarness.CreateAsync(Now);
        var op = SyncFixtures.GarmentOperation(h.DeviceId, changedAt: Now);
        var item = JsonSerializer.Deserialize<GarmentSnapshot>(op.PayloadJson)! with { Brand = "Scalpers Co.", Size = "XL", Price = 29.95m };
        // Historical pre-catalog payload: seed directly so preview, not save normalization, migrates it.
        h.Db.EntityStates.Add(new() { OwnerId = h.OwnerId, EntityKind = SyncEntityKind.Garment, EntityId = item.Id, Version = 1, PayloadJson = JsonSerializer.Serialize(item, JsonSerializerOptions.Web) });
        await h.Db.SaveChangesAsync();
        var service = new BrandMigrationService(h.Db, h.Clock);
        var preview = await service.PreviewAsync(h.OwnerId, default);
        Assert.Equal("Scalpers", Assert.Single(preview.Entries).TargetName);
        Assert.Null(preview.BackupId);
        var applied = await service.ApplyAsync(h.OwnerId, preview.Id, default);
        Assert.True(applied.Applied); Assert.NotNull(applied.BackupId);
        var backup = h.Db.BrandMigrations.Single();
        Assert.NotNull(backup.BackupJson);
        Assert.Contains("Scalpers Co.", backup.BackupJson);
        Assert.Equal(Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(backup.BackupJson!))), backup.BackupSha256);
        var saved = JsonSerializer.Deserialize<GarmentSnapshot>(h.Db.EntityStates.Single().PayloadJson, JsonSerializerOptions.Web)!;
        Assert.Equal("Scalpers", saved.Brand); Assert.NotNull(saved.BrandId);
        Assert.Equal("XL", saved.Size); Assert.Equal(29.95m, saved.Price); Assert.Equal(item.Photos, saved.Photos);
        var version = h.Db.EntityStates.Single().Version;
        await service.ApplyAsync(h.OwnerId, preview.Id, default);
        Assert.Equal(version, h.Db.EntityStates.Single().Version);
    }

    [Fact]
    public async Task TypoIsLeftForReviewAndDeletedGarmentIsNotRestored()
    {
        await using var h = await Fakes.GarmentSyncHarness.CreateAsync(Now);
        var op = SyncFixtures.GarmentOperation(h.DeviceId, changedAt: Now);
        var original = JsonSerializer.Deserialize<GarmentSnapshot>(op.PayloadJson)!;
        foreach (var (id, name) in new[] { ("W001", "Scaplers"), ("W002", "Scalpers") })
            h.Db.EntityStates.Add(new() { OwnerId = h.OwnerId, EntityKind = SyncEntityKind.Garment, EntityId = id,
                Version = 1, IsDeleted = true, DeletedAtUtc = Now,
                PayloadJson = JsonSerializer.Serialize(original with { Id = id, Brand = name, IsDeleted = true, DeletedAtUtc = Now }, JsonSerializerOptions.Web) });
        await h.Db.SaveChangesAsync();
        var service = new BrandMigrationService(h.Db, h.Clock);
        var report = await service.PreviewAsync(h.OwnerId, default);
        Assert.False(report.Entries.Single(e => e.GarmentId == "W001").IsSafe);
        await service.ApplyAsync(h.OwnerId, report.Id, default);
        Assert.All(h.Db.EntityStates, s => Assert.True(s.IsDeleted));
        var typo = JsonSerializer.Deserialize<GarmentSnapshot>(h.Db.EntityStates.Single(s => s.EntityId == "W001").PayloadJson, JsonSerializerOptions.Web)!;
        Assert.Equal("Scaplers", typo.Brand); Assert.Null(typo.BrandId);
    }

    [Fact]
    public async Task StalePreviewAndForeignReportCannotBeApplied()
    {
        await using var h = await Fakes.GarmentSyncHarness.CreateAsync(Now);
        var service = new BrandMigrationService(h.Db, h.Clock);
        var report = await service.PreviewAsync(h.OwnerId, default);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.ApplyAsync(Guid.NewGuid(), report.Id, default));
        await h.Service.PushAsync(h.OwnerId, h.DeviceId, new([SyncFixtures.GarmentOperation(h.DeviceId, changedAt: Now)]), default);
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.ApplyAsync(h.OwnerId, report.Id, default));
        Assert.Null(h.Db.BrandMigrations.Single().BackupJson);
    }
}
