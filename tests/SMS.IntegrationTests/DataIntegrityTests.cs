using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SMS.Application.Security;
using SMS.Domain.Academics;
using SMS.Domain.Auditing;
using SMS.Domain.Security;
using SMS.Persistence;

namespace SMS.IntegrationTests;

public class DataIntegrityTests
{
    private static AppDbContext Db(AsyncServiceScope s) => s.ServiceProvider.GetRequiredService<AppDbContext>();

    private static User NewUser(string name) => new()
    {
        Username = name, NormalizedUsername = name.ToLowerInvariant(), FullName = name, PasswordHash = "$argon2id$placeholder"
    };

    [Fact]
    public async Task AuditLog_CannotBeModified()
    {
        await using var t = await TestDb.CreateAsync();
        await using var scope = t.Scope();
        var db = Db(scope);
        db.AuditLogs.Add(new AuditLog { TimestampUtc = t.Clock.UtcNow, Username = "x", Operation = "Test", EntityName = "E", RecordId = "1" });
        await db.SaveChangesAsync();

        var row = await db.AuditLogs.SingleAsync();
        row.Details = "tampered";
        await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
    }

    [Fact]
    public async Task AuditLog_CannotBeDeleted()
    {
        await using var t = await TestDb.CreateAsync();
        await using var scope = t.Scope();
        var db = Db(scope);
        db.AuditLogs.Add(new AuditLog { TimestampUtc = t.Clock.UtcNow, Username = "x", Operation = "Test", EntityName = "E", RecordId = "1" });
        await db.SaveChangesAsync();

        db.AuditLogs.Remove(await db.AuditLogs.SingleAsync());
        await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
    }

    [Fact]
    public async Task Remove_OnSoftDeletableEntity_ArchivesInsteadOfDeleting()
    {
        await using var t = await TestDb.CreateAsync();
        await using (var scope = t.Scope())
        {
            var db = Db(scope);
            db.Users.Add(NewUser("temp"));
            await db.SaveChangesAsync();
            db.Users.Remove(await db.Users.SingleAsync(u => u.Username == "temp"));
            await db.SaveChangesAsync();
        }

        await using var check = t.Scope();
        var db2 = Db(check);
        Assert.False(await db2.Users.AnyAsync(u => u.Username == "temp"));          // hidden from normal queries
        var archived = await db2.Users.IgnoreQueryFilters().SingleAsync(u => u.Username == "temp");
        Assert.True(archived.IsDeleted);                                              // but the row is preserved
        Assert.Equal(t.Clock.UtcNow, archived.DeletedAtUtc);
    }

    [Fact]
    public async Task SaveChanges_StampsCreatedAndUpdated_WithUtcTimeAndCurrentUser()
    {
        await using var t = await TestDb.CreateAsync();
        t.Session.SignIn(new AuthenticatedUser(42, "tester", "Tester", "en", new HashSet<string>()));

        long id;
        await using (var scope = t.Scope())
        {
            var db = Db(scope);
            var u = NewUser("stamped");
            db.Users.Add(u);
            await db.SaveChangesAsync();
            id = u.Id;
        }

        t.Clock.Advance(TimeSpan.FromHours(2));
        await using (var scope = t.Scope())
        {
            var db = Db(scope);
            (await db.Users.SingleAsync(x => x.Id == id)).FullName = "Renamed";
            await db.SaveChangesAsync();
        }

        await using var check = t.Scope();
        var row = await Db(check).Users.SingleAsync(x => x.Id == id);
        Assert.Equal(42, row.CreatedBy);
        Assert.Equal(DateTimeKind.Utc, row.CreatedAtUtc.Kind);
        Assert.Equal(new DateTime(2026, 11, 10, 8, 0, 0, DateTimeKind.Utc), row.CreatedAtUtc);
        Assert.Equal(new DateTime(2026, 11, 10, 10, 0, 0, DateTimeKind.Utc), row.UpdatedAtUtc);
        Assert.Equal(42, row.UpdatedBy);
        Assert.Equal(1, row.Version);
    }

    [Fact]
    public async Task ConcurrentEdits_SecondSaveIsRejected_NotSilentlyOverwritten()
    {
        await using var t = await TestDb.CreateAsync();
        await using var a = t.Scope();
        await using var b = t.Scope();
        var roleA = await Db(a).Roles.SingleAsync(r => r.Name == RoleTemplates.Teacher);
        var roleB = await Db(b).Roles.SingleAsync(r => r.Name == RoleTemplates.Teacher);

        roleA.DisplayNameEn = "Edited by A";
        await Db(a).SaveChangesAsync();

        roleB.DisplayNameEn = "Edited by B";
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => Db(b).SaveChangesAsync());
    }

    [Fact]
    public async Task DuplicateUsername_IsRejectedByTheDatabase()
    {
        await using var t = await TestDb.CreateAsync();
        await using var scope = t.Scope();
        var db = Db(scope);
        db.Users.Add(NewUser("dup"));
        db.Users.Add(NewUser("DUP"));
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }

    [Fact]
    public async Task ForeignKeys_AreEnforced()
    {
        await using var t = await TestDb.CreateAsync();
        await using var scope = t.Scope();
        var db = Db(scope);
        var u = NewUser("fk");
        db.Users.Add(u);
        await db.SaveChangesAsync();

        db.UserRoles.Add(new UserRole { UserId = u.Id, RoleId = 9999 });
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }

    [Fact]
    public async Task OnlyOneCurrentAcademicYear_IsAllowed()
    {
        await using var t = await TestDb.CreateAsync();
        await using var scope = t.Scope();
        var db = Db(scope);
        db.AcademicYears.Add(new AcademicYear { Name = "2026/2027", StartDate = new(2026, 9, 1), EndDate = new(2027, 6, 30), IsCurrent = true });
        db.AcademicYears.Add(new AcademicYear { Name = "2027/2028", StartDate = new(2027, 9, 1), EndDate = new(2028, 6, 30), IsCurrent = true });
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }

    [Fact]
    public async Task ArabicText_RoundTripsExactly()
    {
        await using var t = await TestDb.CreateAsync();
        const string name = "مدرسة الأمل الأساسية — الخرطوم ١٢٣";
        await using (var scope = t.Scope())
        {
            var u = NewUser("ar-user");
            u.FullName = name;
            Db(scope).Users.Add(u);
            await Db(scope).SaveChangesAsync();
        }
        await using var check = t.Scope();
        Assert.Equal(name, (await Db(check).Users.SingleAsync(x => x.Username == "ar-user")).FullName);
    }
}
