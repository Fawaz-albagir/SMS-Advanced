using Microsoft.EntityFrameworkCore;
using SMS.Application.Abstractions;
using SMS.Application.Security;
using SMS.Domain.Auditing;
using SMS.Domain.Settings;

namespace SMS.Persistence.Services;

public sealed class AuditService : IAuditService
{
    private readonly AppDbContext _db;
    private readonly IClock _clock;
    private readonly ICurrentUser _user;

    public AuditService(AppDbContext db, IClock clock, ICurrentUser user)
    {
        _db = db;
        _clock = clock;
        _user = user;
    }

    public void Record(string operation, string entityName, string recordId, string? oldValues = null, string? newValues = null, string? details = null)
    {
        _db.AuditLogs.Add(new AuditLog
        {
            TimestampUtc = _clock.UtcNow,
            UserId = _user.UserId,
            Username = _user.Username ?? "(system)",
            Operation = operation,
            EntityName = entityName,
            RecordId = recordId,
            OldValues = oldValues,
            NewValues = newValues,
            Details = details
        });
    }
}

public sealed class SettingsService : ISettingsService
{
    private readonly AppDbContext _db;
    private readonly IClock _clock;

    public SettingsService(AppDbContext db, IClock clock)
    {
        _db = db;
        _clock = clock;
    }

    public async Task<string?> GetAsync(string key, CancellationToken ct = default)
        => (await _db.SystemSettings.FindAsync(new object[] { key }, ct))?.Value;

    public async Task<string> GetAsync(string key, string defaultValue, CancellationToken ct = default)
        => await GetAsync(key, ct) ?? defaultValue;

    public async Task<int> GetIntAsync(string key, int defaultValue, CancellationToken ct = default)
        => int.TryParse(await GetAsync(key, ct), out var v) ? v : defaultValue;

    public async Task SetAsync(string key, string value, CancellationToken ct = default)
    {
        var s = await _db.SystemSettings.FindAsync(new object[] { key }, ct);
        if (s is null)
            _db.SystemSettings.Add(new SystemSetting { Key = key, Value = value, UpdatedAtUtc = _clock.UtcNow });
        else
        {
            s.Value = value;
            s.UpdatedAtUtc = _clock.UtcNow;
        }
    }
}

public sealed class NumberSequenceService : INumberSequenceService
{
    private readonly AppDbContext _db;

    public NumberSequenceService(AppDbContext db) => _db = db;

    public async Task<string> NextAsync(string sequenceName, CancellationToken ct = default)
    {
        // FindAsync returns the already-tracked instance on repeat calls, so several numbers in one unit of work stay distinct.
        var seq = await _db.NumberSequences.FindAsync(new object[] { sequenceName }, ct)
                  ?? throw new InvalidOperationException($"Unknown number sequence '{sequenceName}'.");
        var value = seq.NextValue;
        seq.NextValue = value + 1;
        return seq.Prefix + value.ToString().PadLeft(seq.PadWidth, '0');
    }
}

public sealed class PermissionService : IPermissionService
{
    private readonly AppDbContext _db;

    public PermissionService(AppDbContext db) => _db = db;

    public async Task<IReadOnlySet<string>> GetPermissionsForUserAsync(long userId, CancellationToken ct = default)
    {
        var codes = await _db.UserRoles
            .Where(ur => ur.UserId == userId && ur.Role.IsActive)
            .SelectMany(ur => ur.Role.RolePermissions)
            .Select(rp => rp.Permission.Code)
            .Distinct()
            .ToListAsync(ct);
        return codes.ToHashSet();
    }
}
