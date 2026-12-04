using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using SMS.Application.Abstractions;
using SMS.Application.Security;
using SMS.Domain.Security;
using SMS.Infrastructure.Environment;
using SMS.Infrastructure.Security;
using SMS.Persistence;

namespace SMS.IntegrationTests;

public sealed class FakeClock : IClock
{
    public DateTime UtcNow { get; set; } = new(2026, 11, 10, 8, 0, 0, DateTimeKind.Utc);
    public void Advance(TimeSpan by) => UtcNow += by;
}

/// <summary>
/// A real SQLite database (in memory, foreign keys ON) with the production DbContext, services and seeding.
/// Each instance is isolated. Uses cheap Argon2 parameters for speed.
/// </summary>
public sealed class TestDb : IAsyncDisposable
{
    private readonly SqliteConnection _connection;
    private readonly string _root;

    public FakeClock Clock { get; } = new();
    public UserSession Session { get; }
    public AppPaths Paths { get; }
    public ServiceProvider Provider { get; }
    public IPasswordHasher Hasher { get; } = new Argon2idPasswordHasher(1024, 1, 1);

    private TestDb()
    {
        _root = Path.Combine(Path.GetTempPath(), "sms-it-" + Guid.NewGuid().ToString("N"));
        Paths = new AppPaths(_root, isPortable: false);
        Paths.EnsureCreated();
        Session = new UserSession(Clock);

        _connection = new SqliteConnection("Data Source=:memory:;Foreign Keys=True");
        _connection.Open();

        var services = new ServiceCollection();
        services.AddSingleton<IClock>(Clock);
        services.AddSingleton(Session);
        services.AddSingleton<ICurrentUser>(Session);
        services.AddSingleton(Hasher);
        services.AddSingleton<IAppPaths>(Paths);
        services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
        services.AddDbContext<AppDbContext>(o => o.UseSqlite(_connection));
        services.AddPersistenceServices();
        Provider = services.BuildServiceProvider();
    }

    public static async Task<TestDb> CreateAsync()
    {
        var db = new TestDb();
        await using var scope = db.Provider.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IDatabaseInitializer>().InitializeAsync();
        return db;
    }

    public AsyncServiceScope Scope() => Provider.CreateAsyncScope();

    /// <summary>Signs in a user holding every permission (the administrator).</summary>
    public void SignInAdmin() => SignIn(PermissionCatalog.AllCodes.ToArray());

    /// <summary>Signs in a user holding exactly these permission codes.</summary>
    public void SignIn(params string[] permissions) =>
        Session.SignIn(new AuthenticatedUser(1, "tester", "Tester", "en", permissions.ToHashSet()));

    /// <summary>Signs in with the permissions of one of the role templates.</summary>
    public void SignInAsRole(string roleName) =>
        SignIn(RoleTemplates.All.Single(r => r.Name == roleName).PermissionCodes.ToArray());

    public static FirstRunRequest ValidRequest(string username = "admin", string password = "Str0ngPass1") => new()
    {
        SchoolName = "مدرسة النيل الخاصة",
        SchoolNameEn = "Nile Private School",
        Address = "Khartoum",
        Phone = "0123456789",
        Email = "info@example.org",
        AdminUsername = username,
        AdminFullName = "Test Administrator",
        AdminPassword = password,
        AcademicYearName = "2026/2027",
        AcademicYearStart = new DateOnly(2026, 9, 1),
        AcademicYearEnd = new DateOnly(2027, 6, 30),
        Language = "ar"
    };

    public async Task CompleteSetupAsync(string username = "admin", string password = "Str0ngPass1")
    {
        await using var scope = Scope();
        var result = await scope.ServiceProvider.GetRequiredService<IFirstRunService>().CompleteSetupAsync(ValidRequest(username, password));
        if (result.IsFailure) throw new InvalidOperationException($"Setup failed: {result.ErrorCode}");
    }

    public async ValueTask DisposeAsync()
    {
        await Provider.DisposeAsync();
        await _connection.DisposeAsync();
        if (Directory.Exists(_root)) Directory.Delete(_root, true);
    }
}
