using SMS.Application.Security;
using SMS.Shared;

namespace SMS.Application.Abstractions;

public interface IClock
{
    DateTime UtcNow { get; }
}

public interface IPasswordHasher
{
    /// <summary>Returns a self-describing encoded hash (algorithm, parameters, salt, hash).</summary>
    string Hash(string password);
    bool Verify(string password, string encodedHash);
    /// <summary>True when the stored hash uses weaker parameters than the current policy and should be re-hashed after a successful login.</summary>
    bool NeedsRehash(string encodedHash);
}

/// <summary>Resolves every folder the application reads or writes. Nothing else may build data paths.</summary>
public interface IAppPaths
{
    bool IsPortable { get; }
    string Root { get; }
    string Database { get; }
    string DatabaseFile { get; }
    string Backups { get; }
    string Logs { get; }
    string Reports { get; }
    string Exports { get; }
    string Attachments { get; }
    /// <summary>Creates all data directories. Throws a descriptive exception if a directory cannot be created or written.</summary>
    void EnsureCreated();
}

public interface IAuditService
{
    /// <summary>
    /// Adds an audit row to the current unit of work WITHOUT saving, so it commits or rolls back together with the operation it describes.
    /// The caller must call SaveChanges. Never pass passwords, hashes or tokens in any argument.
    /// </summary>
    void Record(string operation, string entityName, string recordId, string? oldValues = null, string? newValues = null, string? details = null);
}

public interface ISettingsService
{
    Task<string?> GetAsync(string key, CancellationToken ct = default);
    Task<string> GetAsync(string key, string defaultValue, CancellationToken ct = default);
    Task<int> GetIntAsync(string key, int defaultValue, CancellationToken ct = default);
    /// <summary>Stages the change in the current unit of work; caller saves.</summary>
    Task SetAsync(string key, string value, CancellationToken ct = default);
}

public interface INumberSequenceService
{
    /// <summary>
    /// Returns the next formatted number (e.g. "R-000042") and stages the counter increment in the current unit of work.
    /// Call it inside the same transaction/SaveChanges as the record that uses the number, so numbers are sequential and gap-free.
    /// </summary>
    Task<string> NextAsync(string sequenceName, CancellationToken ct = default);
}

public sealed record DatabaseHealth(bool IsHealthy, string Detail);

public interface IDatabaseInitializer
{
    /// <summary>Creates/migrates the schema, applies pragmas, seeds permissions, roles and default settings (idempotent).</summary>
    Task InitializeAsync(CancellationToken ct = default);
    /// <summary>Runs SQLite integrity and foreign-key checks.</summary>
    Task<DatabaseHealth> VerifyIntegrityAsync(CancellationToken ct = default);
}

public interface IPermissionService
{
    Task<IReadOnlySet<string>> GetPermissionsForUserAsync(long userId, CancellationToken ct = default);
}

public interface IAuthService
{
    Task<Result<AuthenticatedUser>> LoginAsync(string username, string password, CancellationToken ct = default);
}

public interface IFirstRunService
{
    Task<bool> IsSetupRequiredAsync(CancellationToken ct = default);
    Task<Result> CompleteSetupAsync(FirstRunRequest request, CancellationToken ct = default);
}

public sealed record SchoolInfo(string Name, string NameEn, string? CurrentAcademicYear, string? LogoRelativePath, int SessionTimeoutMinutes);

public interface ISchoolInfoService
{
    Task<SchoolInfo> GetAsync(CancellationToken ct = default);
}
