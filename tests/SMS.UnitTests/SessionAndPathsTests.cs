using SMS.Application.Security;
using SMS.Infrastructure.Environment;

namespace SMS.UnitTests;

public class SessionAndPathsTests
{
    private static AuthenticatedUser User(params string[] perms) =>
        new(1, "admin", "Admin", "ar", perms.ToHashSet());

    [Fact]
    public void Session_TracksPermissionsAndSignOut()
    {
        var session = new UserSession(new FakeClock());
        Assert.False(session.IsAuthenticated);
        Assert.False(session.Has("Finance.View"));

        session.SignIn(User("Finance.View"));
        Assert.True(session.IsAuthenticated);
        Assert.True(session.Has("Finance.View"));
        Assert.False(session.Has("Finance.Create"));

        session.SignOut();
        Assert.False(session.Has("Finance.View"));
        Assert.Null(session.UserId);
    }

    [Fact]
    public void Session_ExpiresAfterInactivity_AndTouchResetsTimer()
    {
        var clock = new FakeClock();
        var session = new UserSession(clock);
        session.SignIn(User());
        var timeout = TimeSpan.FromMinutes(30);

        clock.Advance(TimeSpan.FromMinutes(29));
        Assert.False(session.IsExpired(timeout));

        session.Touch();
        clock.Advance(TimeSpan.FromMinutes(29));
        Assert.False(session.IsExpired(timeout));

        clock.Advance(TimeSpan.FromMinutes(2));
        Assert.True(session.IsExpired(timeout));
    }

    [Fact]
    public void Session_NotSignedIn_NeverReportsExpired()
        => Assert.False(new UserSession(new FakeClock()).IsExpired(TimeSpan.Zero));

    [Fact]
    public void AppPaths_CreatesAllDataFolders_OutsideTheInstallDirectory()
    {
        var root = Path.Combine(Path.GetTempPath(), "sms-paths-" + Guid.NewGuid().ToString("N"));
        try
        {
            var paths = new AppPaths(root, isPortable: false);
            paths.EnsureCreated();

            foreach (var dir in new[] { paths.Database, paths.Backups, paths.Logs, paths.Reports, paths.Exports, paths.Attachments })
                Assert.True(Directory.Exists(dir), dir);

            Assert.StartsWith(paths.Database, paths.DatabaseFile);
            Assert.DoesNotContain(AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar), paths.DatabaseFile);
            // The write probe must not leave files behind.
            Assert.Empty(Directory.GetFiles(root, ".write-test-*", SearchOption.AllDirectories));
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }
}
