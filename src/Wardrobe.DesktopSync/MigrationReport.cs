namespace Wardrobe.DesktopSync;

public sealed record MigrationReport(
    string BackupPath,
    int GarmentCount,
    int PhotoCount,
    int PendingCountBeforeSync,
    bool Verified);

public sealed record MigrationProgress(string Stage, int Completed, int Total, long BytesProcessed);
