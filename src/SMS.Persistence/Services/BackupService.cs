using System.Data;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using SMS.Application.Abstractions;
using SMS.Application.Backup;
using SMS.Application.Common;
using SMS.Application.Security;
using SMS.Domain.Security;
using SMS.Domain.Settings;
using SMS.Shared;

namespace SMS.Persistence.Services;

public sealed class BackupService : ServiceBase, IBackupService
{
    private const string M = Modules.Backup;
    private readonly IAppPaths _paths;
    private readonly ISettingsService _settings;
    private readonly ILogger<BackupService> _log;

    public BackupService(AppDbContext db, ICurrentUser current, IAuditService audit, IClock clock, IAppPaths paths,
        ISettingsService settings, ILogger<BackupService> log) : base(db, current, audit, clock)
    {
        _paths = paths;
        _settings = settings;
        _log = log;
    }

    private static BackupInfo ToInfo(BackupHistory h) => new(h.Id, h.FilePath, h.SizeBytes, h.Sha256, h.Kind, h.Status, h.CreatedAtUtc, h.Notes);

    private static string Full(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));

    private static bool IsInside(string path, string root)
    {
        var p = Full(path);
        var r = Full(root);
        return p.Equals(r, StringComparison.OrdinalIgnoreCase) ||
               p.StartsWith(r + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The folder for a backup, or an error code when it is unusable (inside the database or program folder, not creatable, not writable).</summary>
    private async Task<(string? Folder, string? Error)> ResolveFolderAsync(string? requested, CancellationToken ct)
    {
        var configured = await _settings.GetAsync(SettingKeys.BackupDestination, "", ct);
        var folder = !string.IsNullOrWhiteSpace(requested) ? requested! : !string.IsNullOrWhiteSpace(configured) ? configured : _paths.Backups;
        try
        {
            folder = Full(folder);
            // The default Backups folder is always allowed: in portable mode it lives under the program folder by design.
            var isDefault = IsInside(folder, _paths.Backups);
            if (IsInside(folder, _paths.Database) || (!isDefault && IsInside(folder, AppContext.BaseDirectory)))
                return (null, ErrorCodes.BackupDestinationInvalid);
            Directory.CreateDirectory(folder);
            var probe = Path.Combine(folder, ".sms-write-test-" + Guid.NewGuid().ToString("N"));
            await File.WriteAllTextAsync(probe, "x", ct);
            File.Delete(probe);
            return (folder, null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            _log.LogWarning(ex, "Backup destination {Folder} is not usable", folder);
            return (null, ErrorCodes.BackupDestinationInvalid);
        }
    }

    public async Task<Result<BackupInfo>> CreateBackupAsync(string? destinationFolder = null, CancellationToken ct = default)
    {
        if (!Can(M, PermissionAction.Create)) return Forbidden<BackupInfo>();
        return await CreateAsync(BackupKind.Manual, destinationFolder, ct);
    }

    public async Task<Result<BackupInfo?>> RunAutomaticIfDueAsync(CancellationToken ct = default)
    {
        if (!bool.TryParse(await _settings.GetAsync(SettingKeys.BackupAutoEnabled, "true", ct), out var on) || !on)
            return Result<BackupInfo?>.Success(null);
        var hours = Math.Max(1, await _settings.GetIntAsync(SettingKeys.BackupAutoIntervalHours, 24, ct));
        var last = await Db.BackupHistory.AsNoTracking().Where(h => h.Kind == BackupKind.Automatic && h.Status == BackupStatus.Verified)
            .OrderByDescending(h => h.CreatedAtUtc).Select(h => (DateTime?)h.CreatedAtUtc).FirstOrDefaultAsync(ct);
        if (last is { } l && Clock.UtcNow - l < TimeSpan.FromHours(hours)) return Result<BackupInfo?>.Success(null);

        var made = await CreateAsync(BackupKind.Automatic, null, ct);
        if (made.IsFailure && made.ErrorCode == ErrorCodes.BackupDestinationInvalid)
        {
            _log.LogWarning("Configured backup destination is not available; using the default Backups folder");
            made = await CreateAsync(BackupKind.Automatic, _paths.Backups, ct);
        }
        if (made.IsFailure) return Result<BackupInfo?>.Failure(made.ErrorCode!, made.Message);
        await PruneAutomaticAsync(ct);
        return Result<BackupInfo?>.Success(made.Value);
    }

    private async Task<Result<BackupInfo>> CreateAsync(BackupKind kind, string? requestedFolder, CancellationToken ct)
    {
        var (folder, bad) = await ResolveFolderAsync(requestedFolder, ct);
        if (bad is not null) return Result<BackupInfo>.Failure(bad);

        var file = Path.Combine(folder!, $"sms-{kind.ToString().ToLowerInvariant()}-{Clock.UtcNow:yyyyMMdd-HHmmss}.db");
        for (var n = 2; File.Exists(file); n++)
            file = Path.Combine(folder!, $"sms-{kind.ToString().ToLowerInvariant()}-{Clock.UtcNow:yyyyMMdd-HHmmss}-{n}.db");

        try
        {
            await SnapshotLiveAsync(file, ct);
            var check = SqliteFileOps.Inspect(file);
            if (!check.Ok || !check.IsOurs)
            {
                TryDelete(file);
                _log.LogError("Backup verification failed: {Detail}", check.Detail);
                return Result<BackupInfo>.Failure(ErrorCodes.BackupFailed, check.Detail);
            }

            var row = new BackupHistory
            {
                FilePath = file,
                SizeBytes = new FileInfo(file).Length,
                Sha256 = SqliteFileOps.Sha256Hex(file),
                Kind = kind,
                Status = BackupStatus.Verified
            };
            Db.BackupHistory.Add(row);
            RecordAudit("Backup", nameof(BackupHistory), 0, newValues: Summary(("Kind", kind), ("File", Path.GetFileName(file)), ("Bytes", row.SizeBytes)));
            if (await SaveAsync(ct) is { } err)
            {
                TryDelete(file);
                return Result<BackupInfo>.Failure(err);
            }
            return Result<BackupInfo>.Success(ToInfo(row));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.LogError(ex, "Backup to {File} failed", file);
            TryDelete(file);
            return Result<BackupInfo>.Failure(ErrorCodes.BackupFailed, ex.Message);
        }
    }

    /// <summary>Keeps only the newest N automatic backups (setting Backup.KeepAutomatic); manual and pre-restore copies are never deleted.</summary>
    private async Task PruneAutomaticAsync(CancellationToken ct)
    {
        var keep = Math.Max(1, await _settings.GetIntAsync(SettingKeys.BackupKeepAutomatic, 14, ct));
        var old = await Db.BackupHistory.Where(h => h.Kind == BackupKind.Automatic).OrderByDescending(h => h.CreatedAtUtc).ThenByDescending(h => h.Id).Skip(keep).ToListAsync(ct);
        if (old.Count == 0) return;
        foreach (var h in old)
        {
            TryDelete(h.FilePath);
            Db.BackupHistory.Remove(h);
        }
        await SaveAsync(ct);
    }

    public async Task<Result<IReadOnlyList<BackupInfo>>> GetHistoryAsync(CancellationToken ct = default)
    {
        if (!Can(M, PermissionAction.View)) return Forbidden<IReadOnlyList<BackupInfo>>();
        var rows = await Db.BackupHistory.AsNoTracking().OrderByDescending(h => h.CreatedAtUtc).ThenByDescending(h => h.Id).ToListAsync(ct);
        return Result<IReadOnlyList<BackupInfo>>.Success(rows.Select(ToInfo).ToList());
    }

    public async Task<Result> VerifyBackupFileAsync(string filePath, CancellationToken ct = default)
    {
        if (!Can(M, PermissionAction.View)) return Forbidden();
        return await Task.Run(() => VerifyFile(filePath), ct);
    }

    private static Result VerifyFile(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath)) return Result.Failure(ErrorCodes.FileMissing);
        var (ok, ours, detail) = SqliteFileOps.Inspect(filePath);
        if (!ours) return Result.Failure(ErrorCodes.BackupInvalid, detail);
        return ok ? Result.Success() : Result.Failure(ErrorCodes.BackupCorrupt, detail);
    }

    public async Task<Result> RestoreAsync(string backupFilePath, CancellationToken ct = default)
    {
        if (!Can(M, PermissionAction.ManageSettings)) return Forbidden();
        var verified = await Task.Run(() => VerifyFile(backupFilePath), ct);
        if (verified.IsFailure) return verified;

        // A backup written by a newer version of the application may contain tables or columns this version does not know.
        if (IsFromNewerVersion(backupFilePath))
            return Result.Failure(ErrorCodes.BackupInvalid, "the backup was created by a newer version of the application");

        // Safety copy of what is about to be replaced, kept in the normal backup folder and listed in the history.
        var safety = await CreateAsync(BackupKind.PreRestore, null, ct);
        if (safety.IsFailure) return Result.Failure(ErrorCodes.BackupRestoreFailed, safety.Message);

        try
        {
            await RestoreLiveAsync(backupFilePath, ct);
            Db.ChangeTracker.Clear();
            _log.LogWarning("Database restored from {File}. A restart is required.", backupFilePath);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.LogError(ex, "Restore from {File} failed; putting the safety copy back", backupFilePath);
            try { await RestoreLiveAsync(safety.Value!.FilePath, CancellationToken.None); }
            catch (Exception undo) { _log.LogCritical(undo, "Could not put the safety copy {File} back", safety.Value!.FilePath); }
            Db.ChangeTracker.Clear();
            return Result.Failure(ErrorCodes.BackupRestoreFailed, ex.Message);
        }

        await RecordRestoreAsync(backupFilePath, safety.Value!, ct);
        return Result.Success();
    }

    // ------------------------------------------------------------------ live-connection helpers
    private SqliteConnection LiveConnection() => (SqliteConnection)Db.Database.GetDbConnection();

    /// <summary>Opens the context's own connection if needed, runs the action on it, and closes it again only if we opened it.</summary>
    private async Task WithLiveConnectionAsync(Action<SqliteConnection> action, CancellationToken ct)
    {
        var conn = LiveConnection();
        var opened = conn.State != ConnectionState.Open;
        if (opened) await Db.Database.OpenConnectionAsync(ct);
        try { await Task.Run(() => action(conn), ct); }
        finally { if (opened) await Db.Database.CloseConnectionAsync(); }
    }

    private Task SnapshotLiveAsync(string file, CancellationToken ct) =>
        WithLiveConnectionAsync(conn => SqliteFileOps.BackupFrom(conn, file), ct);

    private Task RestoreLiveAsync(string file, CancellationToken ct) =>
        WithLiveConnectionAsync(conn =>
        {
            SqliteFileOps.RestoreInto(file, conn);
            var after = SqliteFileOps.Inspect(conn);
            if (!after.Ok || !after.IsOurs) throw new InvalidOperationException("restored database failed verification: " + after.Detail);
        }, ct);

    private bool IsFromNewerVersion(string file)
    {
        var known = Db.Database.GetMigrations().ToHashSet();
        if (known.Count == 0) return false;   // schema created without migrations (tests): nothing to compare
        return SqliteFileOps.AppliedMigrations(file).Any(m => !known.Contains(m));
    }

    /// <summary>
    /// The restore replaced the audit log and backup history with the backup's copies, so write the restore itself back into them.
    /// Best effort: if the restored database has an older schema this can fail; the restart then migrates it and the log file has the details.
    /// </summary>
    private async Task RecordRestoreAsync(string backupFile, BackupInfo safety, CancellationToken ct)
    {
        try
        {
            Db.BackupHistory.Add(new BackupHistory
            {
                FilePath = safety.FilePath, SizeBytes = safety.SizeBytes, Sha256 = safety.Sha256,
                Kind = BackupKind.PreRestore, Status = BackupStatus.Verified,
                Notes = "Safety copy taken before restoring " + Path.GetFileName(backupFile)
            });
            RecordAudit("Restore", nameof(BackupHistory), 0, newValues: Summary(("From", Path.GetFileName(backupFile)), ("SafetyCopy", Path.GetFileName(safety.FilePath))));
            if (await SaveAsync(ct) is { } err) _log.LogWarning("Could not record the restore in the restored database: {Error}", err);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.LogWarning(ex, "Could not record the restore in the restored database");
            Db.ChangeTracker.Clear();
        }
    }

    // ------------------------------------------------------------------ settings
    public async Task<Result<BackupSettings>> GetSettingsAsync(CancellationToken ct = default)
    {
        if (!Can(M, PermissionAction.View)) return Forbidden<BackupSettings>();
        var on = !bool.TryParse(await _settings.GetAsync(SettingKeys.BackupAutoEnabled, "true", ct), out var v) || v;
        return Result<BackupSettings>.Success(new BackupSettings(on,
            await _settings.GetIntAsync(SettingKeys.BackupAutoIntervalHours, 24, ct),
            await _settings.GetIntAsync(SettingKeys.BackupKeepAutomatic, 14, ct),
            await _settings.GetAsync(SettingKeys.BackupDestination, "", ct)));
    }

    public async Task<Result> SaveSettingsAsync(BackupSettings settings, CancellationToken ct = default)
    {
        if (!Can(M, PermissionAction.ManageSettings)) return Forbidden();
        var destination = settings.Destination?.Trim() ?? "";
        if (destination.Length > 0)
        {
            var (_, bad) = await ResolveFolderAsync(destination, ct);   // creates the folder and proves it is writable
            if (bad is not null) return Result.Failure(bad);
        }
        var hours = Math.Clamp(settings.IntervalHours, 1, 168);
        var keep = Math.Clamp(settings.KeepAutomatic, 1, 365);

        await _settings.SetAsync(SettingKeys.BackupAutoEnabled, settings.AutoEnabled ? "true" : "false", ct);
        await _settings.SetAsync(SettingKeys.BackupAutoIntervalHours, hours.ToString(), ct);
        await _settings.SetAsync(SettingKeys.BackupKeepAutomatic, keep.ToString(), ct);
        await _settings.SetAsync(SettingKeys.BackupDestination, destination, ct);
        RecordAudit("BackupSettings", nameof(SMS.Domain.Settings.SystemSetting), 0,
            newValues: Summary(("Auto", settings.AutoEnabled), ("Hours", hours), ("Keep", keep), ("Destination", destination)));
        return await SaveAsync(ct) is { } err ? Result.Failure(err) : Result.Success();
    }

    private static void TryDelete(string file)
    {
        try { if (File.Exists(file)) File.Delete(file); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}
