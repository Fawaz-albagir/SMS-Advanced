using SMS.Domain.Settings;
using SMS.Shared;

namespace SMS.Application.Backup;

public sealed record BackupInfo(long Id, string FilePath, long SizeBytes, string Sha256, BackupKind Kind, BackupStatus Status, DateTime CreatedAtUtc, string? Notes);

/// <summary>Automatic-backup configuration. An empty Destination means the default Backups folder.</summary>
public sealed record BackupSettings(bool AutoEnabled, int IntervalHours, int KeepAutomatic, string Destination);

public interface IBackupService
{
    /// <summary>Needs Backup.View.</summary>
    Task<Result<BackupSettings>> GetSettingsAsync(CancellationToken ct = default);

    /// <summary>Needs Backup.ManageSettings. Interval is limited to 1-168 hours and the keep count to 1-365. A destination that cannot be used is refused.</summary>
    Task<Result> SaveSettingsAsync(BackupSettings settings, CancellationToken ct = default);

    /// <summary>
    /// Writes a consistent copy of the database (SQLite online backup, safe while the app is in use), verifies it and records it in the history.
    /// <paramref name="destinationFolder"/> overrides the configured destination for this one backup.
    /// Needs Backup.Create. The destination must not be inside the database folder.
    /// </summary>
    Task<Result<BackupInfo>> CreateBackupAsync(string? destinationFolder = null, CancellationToken ct = default);

    /// <summary>Runs an automatic backup when automatic backups are enabled and the configured interval has passed. Called by the host, not by a user; returns null when nothing was due.</summary>
    Task<Result<BackupInfo?>> RunAutomaticIfDueAsync(CancellationToken ct = default);

    Task<Result<IReadOnlyList<BackupInfo>>> GetHistoryAsync(CancellationToken ct = default);

    /// <summary>Checks that a file is an intact backup of this application (integrity check plus expected tables). Needs Backup.View.</summary>
    Task<Result> VerifyBackupFileAsync(string filePath, CancellationToken ct = default);

    /// <summary>
    /// Replaces the current database with a verified backup. A safety copy of the current data is taken first and put back if the restore fails.
    /// Needs Backup.ManageSettings. The application must be restarted afterwards.
    /// </summary>
    Task<Result> RestoreAsync(string backupFilePath, CancellationToken ct = default);
}
