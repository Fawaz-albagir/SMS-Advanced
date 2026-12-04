using Microsoft.EntityFrameworkCore;
using SMS.Application.Abstractions;
using SMS.Application.Security;
using SMS.Domain.Settings;
using SMS.Shared;

namespace SMS.Persistence.Services;

public sealed class AuthService : IAuthService
{
    private static readonly object DummyLock = new();
    private static string? _dummyHash;

    private readonly AppDbContext _db;
    private readonly IPasswordHasher _hasher;
    private readonly IClock _clock;
    private readonly IAuditService _audit;
    private readonly ISettingsService _settings;
    private readonly IPermissionService _permissions;

    public AuthService(AppDbContext db, IPasswordHasher hasher, IClock clock, IAuditService audit,
        ISettingsService settings, IPermissionService permissions)
    {
        _db = db;
        _hasher = hasher;
        _clock = clock;
        _audit = audit;
        _settings = settings;
        _permissions = permissions;
    }

    public async Task<Result<AuthenticatedUser>> LoginAsync(string username, string password, CancellationToken ct = default)
    {
        var normalized = (username ?? "").Trim().ToLowerInvariant();
        if (normalized.Length == 0 || string.IsNullOrEmpty(password))
            return Result<AuthenticatedUser>.Failure("Login.Invalid");

        var now = _clock.UtcNow;
        var user = await _db.Users.FirstOrDefaultAsync(u => u.NormalizedUsername == normalized, ct);

        if (user is null)
        {
            // Spend comparable time so response time does not reveal whether a username exists.
            _hasher.Verify(password, GetDummyHash());
            _audit.Record("LoginFailed", "User", "0", details: "Unknown username");
            await _db.SaveChangesAsync(ct);
            return Result<AuthenticatedUser>.Failure("Login.Invalid");
        }

        if (user.LockoutEndUtc is { } lockEnd && lockEnd > now)
        {
            _audit.Record("LoginBlocked", "User", user.Id.ToString(), details: "Account temporarily locked");
            await _db.SaveChangesAsync(ct);
            return Result<AuthenticatedUser>.Failure("Login.LockedOut");
        }

        if (!_hasher.Verify(password, user.PasswordHash))
        {
            var max = await _settings.GetIntAsync(SettingKeys.MaxFailedLogins, 5, ct);
            var lockMinutes = await _settings.GetIntAsync(SettingKeys.LockoutMinutes, 15, ct);
            user.FailedLoginCount++;
            var locked = user.FailedLoginCount >= max;
            if (locked)
            {
                user.LockoutEndUtc = now.AddMinutes(lockMinutes);
                user.FailedLoginCount = 0;
            }
            _audit.Record(locked ? "AccountLocked" : "LoginFailed", "User", user.Id.ToString(),
                details: locked ? $"Locked for {lockMinutes} minutes after {max} failed attempts" : "Wrong password");
            await _db.SaveChangesAsync(ct);
            return Result<AuthenticatedUser>.Failure(locked ? "Login.LockedOut" : "Login.Invalid");
        }

        if (!user.IsActive)
        {
            _audit.Record("LoginBlocked", "User", user.Id.ToString(), details: "Inactive account");
            await _db.SaveChangesAsync(ct);
            return Result<AuthenticatedUser>.Failure("Login.Inactive");
        }

        user.FailedLoginCount = 0;
        user.LockoutEndUtc = null;
        user.LastLoginUtc = now;
        if (_hasher.NeedsRehash(user.PasswordHash))
            user.PasswordHash = _hasher.Hash(password);

        var permissions = await _permissions.GetPermissionsForUserAsync(user.Id, ct);
        _audit.Record("Login", "User", user.Id.ToString());
        await _db.SaveChangesAsync(ct);

        return Result<AuthenticatedUser>.Success(
            new AuthenticatedUser(user.Id, user.Username, user.FullName, user.PreferredLanguage, permissions));
    }

    private string GetDummyHash()
    {
        lock (DummyLock)
            return _dummyHash ??= _hasher.Hash("not-a-real-password-1");
    }
}
