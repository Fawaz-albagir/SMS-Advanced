using System.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using SMS.Application.Abstractions;
using SMS.Application.Security;
using SMS.Domain.Security;
using SMS.Domain.Settings;

namespace SMS.Persistence;

public sealed class DatabaseInitializer : IDatabaseInitializer
{
    private readonly AppDbContext _db;
    private readonly IClock _clock;
    private readonly ILogger<DatabaseInitializer> _log;
    private readonly IAppPaths _paths;

    public DatabaseInitializer(AppDbContext db, IClock clock, ILogger<DatabaseInitializer> log, IAppPaths paths)
    {
        _db = db;
        _clock = clock;
        _log = log;
        _paths = paths;
    }

    public async Task InitializeAsync(CancellationToken ct = default)
    {
        if (_db.Database.GetMigrations().Any())
        {
            // An upgrade of an existing database first gets a safety copy, so a failed migration can never cost the school its data.
            var applied = await _db.Database.GetAppliedMigrationsAsync(ct);
            var pending = await _db.Database.GetPendingMigrationsAsync(ct);
            if (applied.Any() && pending.Any() && File.Exists(_paths.DatabaseFile))
            {
                Directory.CreateDirectory(_paths.Backups);
                var copy = Path.Combine(_paths.Backups, $"sms-pre-migration-{_clock.UtcNow:yyyyMMdd-HHmmss}.db");
                SqliteFileOps.Backup(_paths.DatabaseFile, copy);
                _log.LogInformation("Pre-migration safety copy written to {Copy}", copy);
            }
            await _db.Database.MigrateAsync(ct);
        }
        else
        {
            // Fallback used by tests and by a source tree where migrations have not been generated yet.
            // Release builds run scripts/Add-Migration.ps1 first so production databases are always migrated.
            _log.LogWarning("No EF Core migrations found; creating schema with EnsureCreated.");
            await _db.Database.EnsureCreatedAsync(ct);
        }

        // WAL for crash safety + readers during writes; FULL sync because school PCs may lose power suddenly.
        await _db.Database.ExecuteSqlRawAsync("PRAGMA journal_mode=WAL;", ct);
        await _db.Database.ExecuteSqlRawAsync("PRAGMA synchronous=FULL;", ct);

        await SeedPermissionsAsync(ct);
        await SeedRolesAsync(ct);
        await SeedSequencesAsync(ct);
        await SeedSettingsAsync(ct);
        await _db.SaveChangesAsync(ct);
    }

    private async Task SeedPermissionsAsync(CancellationToken ct)
    {
        var existing = (await _db.Permissions.Select(p => p.Code).ToListAsync(ct)).ToHashSet();
        foreach (var def in PermissionCatalog.All.Where(d => !existing.Contains(d.Code)))
            _db.Permissions.Add(new Permission { Code = def.Code, Module = def.Module, Action = def.Action.ToString() });
        await _db.SaveChangesAsync(ct);
    }

    private async Task SeedRolesAsync(CancellationToken ct)
    {
        var permissionsByCode = await _db.Permissions.ToDictionaryAsync(p => p.Code, ct);

        foreach (var template in RoleTemplates.All)
        {
            var role = await _db.Roles.IgnoreQueryFilters()
                .Include(r => r.RolePermissions)
                .FirstOrDefaultAsync(r => r.Name == template.Name, ct);

            if (role is null)
            {
                role = new Role
                {
                    Name = template.Name,
                    DisplayNameAr = template.DisplayNameAr,
                    DisplayNameEn = template.DisplayNameEn,
                    IsSystem = true,
                    IsActive = true
                };
                foreach (var code in template.PermissionCodes)
                    role.RolePermissions.Add(new RolePermission { Role = role, Permission = permissionsByCode[code] });
                _db.Roles.Add(role);
            }
            else if (template.Name == RoleTemplates.Administrator)
            {
                // The administrator always holds every permission, including ones added by later versions.
                var held = role.RolePermissions.Select(rp => rp.PermissionId).ToHashSet();
                foreach (var p in permissionsByCode.Values.Where(p => !held.Contains(p.Id)))
                    role.RolePermissions.Add(new RolePermission { Role = role, Permission = p });
            }
            // Other existing roles are left untouched: the school may have customised them.
        }
        await _db.SaveChangesAsync(ct);
    }

    private async Task SeedSequencesAsync(CancellationToken ct)
    {
        await EnsureSequence(SequenceNames.StudentNumber, "S-", 6, ct);
        await EnsureSequence(SequenceNames.ReceiptNumber, "R-", 6, ct);
        await EnsureSequence(SequenceNames.EmployeeNumber, "E-", 6, ct);
        await EnsureSequence(SequenceNames.ExpenseNumber, "X-", 6, ct);
    }

    private async Task EnsureSequence(string name, string prefix, int pad, CancellationToken ct)
    {
        if (await _db.NumberSequences.FindAsync(new object[] { name }, ct) is null)
            _db.NumberSequences.Add(new NumberSequence { Name = name, Prefix = prefix, PadWidth = pad, NextValue = 1 });
    }

    private async Task SeedSettingsAsync(CancellationToken ct)
    {
        var defaults = new Dictionary<string, string>
        {
            [SettingKeys.Language] = "ar",
            [SettingKeys.CurrencyCode] = "SDG",
            [SettingKeys.SessionTimeoutMinutes] = "30",
            [SettingKeys.MaxFailedLogins] = "5",
            [SettingKeys.LockoutMinutes] = "15",
            [SettingKeys.SchemaVersion] = "1",
            [SettingKeys.BackupAutoEnabled] = "true",
            [SettingKeys.BackupAutoIntervalHours] = "24",
            [SettingKeys.BackupKeepAutomatic] = "14",
            [SettingKeys.BackupDestination] = "",
            [SettingKeys.AttendanceLateCountsAsPresent] = "true",
            [SettingKeys.AttendanceExcusedCountsAsPresent] = "false",
            [SettingKeys.ExamOverallPassPercent] = "50",
            [SettingKeys.ExamRequireAllSubjectsPass] = "false",
            [SettingKeys.RequireGuardian] = "true",
            [SettingKeys.RequireTeacherQualification] = "true"
        };
        foreach (var (key, value) in defaults)
        {
            if (await _db.SystemSettings.FindAsync(new object[] { key }, ct) is null)
                _db.SystemSettings.Add(new SystemSetting { Key = key, Value = value, UpdatedAtUtc = _clock.UtcNow });
        }
    }

    public async Task<DatabaseHealth> VerifyIntegrityAsync(CancellationToken ct = default)
    {
        var conn = _db.Database.GetDbConnection();
        var wasClosed = conn.State != ConnectionState.Open;
        if (wasClosed) await conn.OpenAsync(ct);
        try
        {
            await using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "PRAGMA integrity_check;";
                var result = (await cmd.ExecuteScalarAsync(ct))?.ToString();
                if (!string.Equals(result, "ok", StringComparison.OrdinalIgnoreCase))
                    return new DatabaseHealth(false, $"integrity_check: {result}");
            }

            await using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "PRAGMA foreign_key_check;";
                await using var reader = await cmd.ExecuteReaderAsync(ct);
                if (await reader.ReadAsync(ct))
                    return new DatabaseHealth(false, "foreign_key_check reported violations");
            }

            return new DatabaseHealth(true, "ok");
        }
        finally
        {
            if (wasClosed) await conn.CloseAsync();
        }
    }
}
