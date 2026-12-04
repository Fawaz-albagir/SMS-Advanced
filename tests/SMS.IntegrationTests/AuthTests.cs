using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SMS.Application.Abstractions;
using SMS.Domain.Security;
using SMS.Infrastructure.Security;
using SMS.Persistence;
using SMS.Shared;
using SMS.Application.Security;

namespace SMS.IntegrationTests;

public class AuthTests
{
    private static async Task<Result<AuthenticatedUser>> Login(TestDb t, string user, string pass)
    {
        await using var scope = t.Scope();
        return await scope.ServiceProvider.GetRequiredService<IAuthService>().LoginAsync(user, pass);
    }

    private static async Task<TestDb> WithAdmin()
    {
        var t = await TestDb.CreateAsync();
        await t.CompleteSetupAsync("admin", "Str0ngPass1");
        return t;
    }

    [Fact]
    public async Task Login_Succeeds_AndReturnsAllAdministratorPermissions()
    {
        await using var t = await WithAdmin();
        var r = await Login(t, "admin", "Str0ngPass1");
        Assert.True(r.IsSuccess, r.ErrorCode);
        Assert.Equal(PermissionCatalog.AllCodes.Count, r.Value!.Permissions.Count);
        Assert.Equal("ar", r.Value.Language);
    }

    [Fact]
    public async Task Login_UsernameIsCaseInsensitive_AndTrimmed()
    {
        await using var t = await WithAdmin();
        Assert.True((await Login(t, "  ADMIN ", "Str0ngPass1")).IsSuccess);
    }

    [Theory]
    [InlineData("admin", "wrong-password1")]
    [InlineData("nobody", "Str0ngPass1")]
    [InlineData("", "Str0ngPass1")]
    [InlineData("admin", "")]
    public async Task Login_Fails_WithSameGenericError(string user, string pass)
    {
        await using var t = await WithAdmin();
        var r = await Login(t, user, pass);
        Assert.True(r.IsFailure);
        Assert.Equal("Login.Invalid", r.ErrorCode); // unknown user and wrong password are indistinguishable
    }

    [Fact]
    public async Task Login_LocksAccount_AfterFiveFailures_ThenRecoversAfterLockoutPeriod()
    {
        await using var t = await WithAdmin();
        for (var i = 0; i < 4; i++)
            Assert.Equal("Login.Invalid", (await Login(t, "admin", "bad-pass-1")).ErrorCode);

        Assert.Equal("Login.LockedOut", (await Login(t, "admin", "bad-pass-1")).ErrorCode);
        // Even the correct password is refused while locked.
        Assert.Equal("Login.LockedOut", (await Login(t, "admin", "Str0ngPass1")).ErrorCode);

        t.Clock.Advance(TimeSpan.FromMinutes(16));
        Assert.True((await Login(t, "admin", "Str0ngPass1")).IsSuccess);
    }

    [Fact]
    public async Task Login_SuccessResetsFailureCounter()
    {
        await using var t = await WithAdmin();
        for (var i = 0; i < 3; i++) await Login(t, "admin", "bad-pass-1");
        Assert.True((await Login(t, "admin", "Str0ngPass1")).IsSuccess);
        for (var i = 0; i < 3; i++) await Login(t, "admin", "bad-pass-1");
        // 3 + success + 3 never reaches 5 consecutive failures.
        Assert.True((await Login(t, "admin", "Str0ngPass1")).IsSuccess);
    }

    [Fact]
    public async Task Login_InactiveAccount_IsRefused_OnlyAfterCorrectPassword()
    {
        await using var t = await WithAdmin();
        await using (var scope = t.Scope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            (await db.Users.SingleAsync()).IsActive = false;
            await db.SaveChangesAsync();
        }
        Assert.Equal("Login.Inactive", (await Login(t, "admin", "Str0ngPass1")).ErrorCode);
        Assert.Equal("Login.Invalid", (await Login(t, "admin", "bad-pass-1")).ErrorCode);
    }

    [Fact]
    public async Task Login_SoftDeletedUser_CannotSignIn()
    {
        await using var t = await WithAdmin();
        await using (var scope = t.Scope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.Users.Remove(await db.Users.SingleAsync());
            await db.SaveChangesAsync();
        }
        Assert.Equal("Login.Invalid", (await Login(t, "admin", "Str0ngPass1")).ErrorCode);
    }

    [Fact]
    public async Task Login_UpgradesWeakHash_OnSuccess()
    {
        await using var t = await WithAdmin();
        var weak = new Argon2idPasswordHasher(512, 1, 1).Hash("Str0ngPass1");
        await using (var scope = t.Scope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            (await db.Users.SingleAsync()).PasswordHash = weak;
            await db.SaveChangesAsync();
        }

        Assert.True((await Login(t, "admin", "Str0ngPass1")).IsSuccess);

        await using var check = t.Scope();
        var stored = (await check.ServiceProvider.GetRequiredService<AppDbContext>().Users.SingleAsync()).PasswordHash;
        Assert.NotEqual(weak, stored);
        Assert.StartsWith("$argon2id$v=19$m=1024", stored);
        Assert.True(t.Hasher.Verify("Str0ngPass1", stored));
    }

    [Fact]
    public async Task Login_WritesAuditTrail_WithoutPasswords()
    {
        await using var t = await WithAdmin();
        await Login(t, "admin", "bad-pass-1");
        await Login(t, "admin", "Str0ngPass1");
        await Login(t, "ghost", "Whatever123");

        await using var scope = t.Scope();
        var logs = await scope.ServiceProvider.GetRequiredService<AppDbContext>().AuditLogs.ToListAsync();
        Assert.Contains(logs, l => l.Operation == "LoginFailed");
        Assert.Contains(logs, l => l.Operation == "Login");
        foreach (var l in logs)
        {
            var text = string.Join('|', l.Username, l.Details, l.OldValues, l.NewValues);
            Assert.DoesNotContain("bad-pass-1", text);
            Assert.DoesNotContain("Str0ngPass1", text);
            Assert.DoesNotContain("ghost", text); // a mistyped password in the username box must not reach the log
        }
    }

    [Fact]
    public async Task Permissions_AreUnionOfActiveRoles()
    {
        await using var t = await WithAdmin();
        long userId;
        await using (var scope = t.Scope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var teacher = await db.Roles.SingleAsync(r => r.Name == RoleTemplates.Teacher);
            var librarian = await db.Roles.SingleAsync(r => r.Name == RoleTemplates.Librarian);
            var user = new User
            {
                Username = "multi", NormalizedUsername = "multi", FullName = "Multi",
                PasswordHash = t.Hasher.Hash("Str0ngPass1")
            };
            user.UserRoles.Add(new UserRole { User = user, Role = teacher });
            user.UserRoles.Add(new UserRole { User = user, Role = librarian });
            db.Users.Add(user);
            await db.SaveChangesAsync();
            userId = user.Id;
        }

        await using (var scope = t.Scope())
        {
            var perms = await scope.ServiceProvider.GetRequiredService<IPermissionService>().GetPermissionsForUserAsync(userId);
            Assert.Contains("Attendance.Create", perms);   // from Teacher
            Assert.Contains("Library.Create", perms);      // from Librarian
            Assert.DoesNotContain("Finance.View", perms);
        }

        // Deactivating a role removes its permissions.
        await using (var scope = t.Scope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            (await db.Roles.SingleAsync(r => r.Name == RoleTemplates.Librarian)).IsActive = false;
            await db.SaveChangesAsync();
        }
        await using (var scope = t.Scope())
        {
            var perms = await scope.ServiceProvider.GetRequiredService<IPermissionService>().GetPermissionsForUserAsync(userId);
            Assert.DoesNotContain("Library.Create", perms);
            Assert.Contains("Attendance.Create", perms);
        }
    }
}
