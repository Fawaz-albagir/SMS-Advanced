using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SMS.Application.Abstractions;
using SMS.Application.Common;
using SMS.Application.Security;
using SMS.Domain.Common;
using SMS.Domain.Security;
using SMS.Shared;

namespace SMS.Persistence.Services;

/// <summary>Shared plumbing: permission checks, saving with friendly error codes, optimistic concurrency, audit diffs.</summary>
public abstract class ServiceBase
{
    private static readonly JsonSerializerOptions Json = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private static readonly HashSet<string> SkipInAudit = new() { "Version", "UpdatedAtUtc", "UpdatedBy", "CreatedAtUtc", "CreatedBy" };

    protected ServiceBase(AppDbContext db, ICurrentUser current, IAuditService audit, IClock clock)
    {
        Db = db;
        Current = current;
        Audit = audit;
        Clock = clock;
    }

    protected AppDbContext Db { get; }
    protected ICurrentUser Current { get; }
    protected IAuditService Audit { get; }
    protected IClock Clock { get; }

    protected bool Can(string module, PermissionAction action) => Current.Has(PermissionCatalog.Code(module, action));

    protected static Result<T> Forbidden<T>() => Result<T>.Failure(ErrorCodes.Forbidden);
    protected static Result Forbidden() => Result.Failure(ErrorCodes.Forbidden);

    /// <summary>Today's date in the computer's local time zone (the school's calendar day).</summary>
    protected DateOnly Today => DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(Clock.UtcNow, TimeZoneInfo.Local));

    /// <summary>Saves; returns null on success or a stable error code for concurrency / constraint failures.</summary>
    protected async Task<string?> SaveAsync(CancellationToken ct)
    {
        try
        {
            await Db.SaveChangesAsync(ct);
            return null;
        }
        catch (DbUpdateConcurrencyException)
        {
            return ErrorCodes.Conflict;
        }
        catch (DbUpdateException)
        {
            return ErrorCodes.Constraint;
        }
    }

    /// <summary>Makes the update fail with a conflict if the row changed since the caller read it (version from the DTO).</summary>
    protected void ExpectVersion(object entity, long version) =>
        Db.Entry(entity).Property(nameof(BaseEntity.Version)).OriginalValue = version;

    protected void RecordAudit(string operation, string entityName, long id, string? oldValues = null, string? newValues = null, string? details = null) =>
        Audit.Record(operation, entityName, id.ToString(), oldValues, newValues, details);

    /// <summary>Old/new values of the properties changed so far on a tracked entity, as JSON. (null, null) when nothing changed.</summary>
    protected (string? Old, string? New) Diff(object entity)
    {
        Db.ChangeTracker.DetectChanges();
        var changed = Db.Entry(entity).Properties.Where(p => p.IsModified && !SkipInAudit.Contains(p.Metadata.Name)).ToList();
        if (changed.Count == 0) return (null, null);
        return (JsonSerializer.Serialize(changed.ToDictionary(p => p.Metadata.Name, p => Show(p.OriginalValue)), Json),
                JsonSerializer.Serialize(changed.ToDictionary(p => p.Metadata.Name, p => Show(p.CurrentValue)), Json));
    }

    protected static string Summary(params (string Key, object? Value)[] values) =>
        JsonSerializer.Serialize(values.ToDictionary(v => v.Key, v => Show(v.Value)), Json);

    private static string? Show(object? v) => v switch
    {
        null => null,
        DateOnly d => d.ToString("yyyy-MM-dd"),
        _ => v.ToString()
    };

    /// <summary>Escapes % _ \ for a LIKE ... ESCAPE '\' search and wraps with wildcards.</summary>
    protected static string LikeContains(string text) =>
        "%" + text.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";
}
