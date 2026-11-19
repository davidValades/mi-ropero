using Microsoft.EntityFrameworkCore;

namespace Wardrobe.Api.Storage;

public sealed class WardrobeDbContext(DbContextOptions<WardrobeDbContext> options) : DbContext(options)
{
    public DbSet<OwnerEntity> Owners => Set<OwnerEntity>();
    public DbSet<DeviceEntity> Devices => Set<DeviceEntity>();
    public DbSet<PasskeyCredentialEntity> PasskeyCredentials => Set<PasskeyCredentialEntity>();
    public DbSet<SessionEntity> Sessions => Set<SessionEntity>();
    public DbSet<PairingEntity> Pairings => Set<PairingEntity>();
    public DbSet<PasskeyCeremonyEntity> PasskeyCeremonies => Set<PasskeyCeremonyEntity>();
    public DbSet<RecoveryCodeEntity> RecoveryCodes => Set<RecoveryCodeEntity>();
    public DbSet<PasswordAccessEntity> PasswordAccess => Set<PasswordAccessEntity>();
    public DbSet<SyncOperationEntity> SyncOperations => Set<SyncOperationEntity>();
    public DbSet<EntityStateEntity> EntityStates => Set<EntityStateEntity>();
    public DbSet<EntityHistoryEntity> EntityHistory => Set<EntityHistoryEntity>();
    public DbSet<SyncRevisionEntity> SyncRevisions => Set<SyncRevisionEntity>();
    public DbSet<MediaObjectEntity> MediaObjects => Set<MediaObjectEntity>();
    public DbSet<BrandEntity> Brands => Set<BrandEntity>();
    public DbSet<BrandKeyEntity> BrandKeys => Set<BrandKeyEntity>();
    public DbSet<BrandMigrationEntity> BrandMigrations => Set<BrandMigrationEntity>();
    public DbSet<OutfitPreferenceEntity> OutfitPreferences => Set<OutfitPreferenceEntity>();
    public DbSet<TodayPushReminderEntity> TodayPushReminders => Set<TodayPushReminderEntity>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<TodayPushReminderEntity>(entity =>
        {
            entity.HasKey(reminder => reminder.DeviceId);
            entity.HasOne(reminder => reminder.Device).WithMany().HasForeignKey(reminder => reminder.DeviceId).OnDelete(DeleteBehavior.Cascade);
            entity.HasIndex(reminder => reminder.NextDueUnixSeconds);
            entity.HasIndex(reminder => reminder.SubscriptionId).IsUnique();
            entity.Property(reminder => reminder.Revision).IsConcurrencyToken();
            entity.Property(reminder => reminder.SubscriptionId).HasMaxLength(64);
            entity.Property(reminder => reminder.Endpoint).HasMaxLength(2048);
            entity.Property(reminder => reminder.P256dh).HasMaxLength(88);
            entity.Property(reminder => reminder.Auth).HasMaxLength(24);
            entity.Property(reminder => reminder.TimeZone).HasMaxLength(64);
        });
        modelBuilder.Entity<PasswordAccessEntity>(entity =>
        {
            entity.HasKey(access => access.Id);
            entity.Property(access => access.Id).ValueGeneratedNever();
            entity.Property(access => access.PasswordHash).HasMaxLength(1024);
            entity.Property(access => access.Version).IsConcurrencyToken();
            entity.HasData(new PasswordAccessEntity());
        });
        modelBuilder.Entity<OutfitPreferenceEntity>(entity =>
        {
            entity.HasKey(p => new { p.OwnerId, p.Key });
            entity.Property(p => p.Key).HasMaxLength(64);
        });
        modelBuilder.Entity<BrandEntity>().HasKey(b => new { b.OwnerId, b.Id });
        modelBuilder.Entity<BrandKeyEntity>(entity =>
        {
            entity.HasKey(b => new { b.OwnerId, b.NormalizedKey });
            entity.Property(b => b.NormalizedKey).HasMaxLength(128);
            entity.HasOne<BrandEntity>().WithMany().HasForeignKey(b => new { b.OwnerId, Id = b.BrandId })
                .OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<BrandMigrationEntity>().HasKey(m => m.Id);
        modelBuilder.Entity<OwnerEntity>(entity =>
        {
            entity.HasKey(owner => owner.Id);
            entity.HasIndex(owner => owner.SingletonKey).IsUnique();
        });

        modelBuilder.Entity<DeviceEntity>(entity =>
        {
            entity.HasKey(device => device.Id);
            entity.HasIndex(device => new { device.OwnerId, device.Name });
            entity.HasOne(device => device.Owner)
                .WithMany(owner => owner.Devices)
                .HasForeignKey(device => device.OwnerId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<PasskeyCredentialEntity>(entity =>
        {
            entity.HasKey(credential => credential.CredentialId);
            entity.HasIndex(credential => credential.DeviceId);
        });

        modelBuilder.Entity<SessionEntity>(entity =>
        {
            entity.HasKey(session => session.Id);
            entity.HasIndex(session => session.TokenHash).IsUnique();
        });

        modelBuilder.Entity<PairingEntity>(entity =>
        {
            entity.HasKey(pairing => pairing.Id);
            entity.HasIndex(pairing => pairing.TokenHash).IsUnique();
        });

        modelBuilder.Entity<PasskeyCeremonyEntity>(entity =>
        {
            entity.HasKey(ceremony => ceremony.Id);
            entity.HasIndex(ceremony => ceremony.ExpiresAtUtc);
        });

        modelBuilder.Entity<RecoveryCodeEntity>(entity =>
        {
            entity.HasKey(code => code.Id);
            entity.HasIndex(code => code.CodeHash).IsUnique();
        });

        modelBuilder.Entity<SyncOperationEntity>(entity =>
        {
            entity.HasKey(operation => operation.OperationId);
            entity.HasIndex(operation => operation.OperationId).IsUnique();
            entity.HasIndex(operation => new { operation.OwnerId, operation.ServerRevision });
        });

        modelBuilder.Entity<EntityStateEntity>(entity =>
        {
            entity.HasKey(state => new { state.EntityKind, state.EntityId });
            entity.HasIndex(state => new { state.EntityKind, state.EntityId }).IsUnique();
        });

        modelBuilder.Entity<EntityHistoryEntity>(entity =>
        {
            entity.HasKey(history => history.Id);
            entity.HasIndex(history => new { history.OwnerId, history.EntityKind, history.EntityId, history.ServerRevision });
        });

        modelBuilder.Entity<SyncRevisionEntity>(entity =>
        {
            entity.HasKey(revision => revision.Revision);
            entity.Property(revision => revision.Revision).ValueGeneratedNever();
            entity.HasIndex(revision => new { revision.OwnerId, revision.Revision });
        });

        modelBuilder.Entity<MediaObjectEntity>(entity =>
        {
            entity.HasKey(media => new { media.OwnerId, media.Sha256 });
        });
    }
}
