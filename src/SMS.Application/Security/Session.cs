using SMS.Application.Abstractions;

namespace SMS.Application.Security;

public sealed record AuthenticatedUser(long Id, string Username, string FullName, string Language, IReadOnlySet<string> Permissions);

/// <summary>Who is acting right now. Read by the DbContext for audit stamps and by services for authorization.</summary>
public interface ICurrentUser
{
    bool IsAuthenticated { get; }
    long? UserId { get; }
    string? Username { get; }
    bool Has(string permissionCode);
}

/// <summary>Application-wide singleton session with inactivity timeout.</summary>
public sealed class UserSession : ICurrentUser
{
    private readonly IClock _clock;
    private AuthenticatedUser? _user;
    private DateTime _lastActivityUtc;

    public UserSession(IClock clock) => _clock = clock;

    public bool IsAuthenticated => _user is not null;
    public long? UserId => _user?.Id;
    public string? Username => _user?.Username;
    public AuthenticatedUser? User => _user;

    public void SignIn(AuthenticatedUser user)
    {
        _user = user;
        Touch();
    }

    public void SignOut() => _user = null;

    public void Touch() => _lastActivityUtc = _clock.UtcNow;

    public bool IsExpired(TimeSpan timeout) => _user is not null && _clock.UtcNow - _lastActivityUtc > timeout;

    public bool Has(string permissionCode) => _user?.Permissions.Contains(permissionCode) ?? false;
}

/// <summary>Used where no user is signed in (first-run setup, login, migrations).</summary>
public sealed class AnonymousUser : ICurrentUser
{
    public bool IsAuthenticated => false;
    public long? UserId => null;
    public string? Username => null;
    public bool Has(string permissionCode) => false;
}
