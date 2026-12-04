using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SMS.Application.Abstractions;
using SMS.Domain.Security;
using SMS.Domain.Settings;
using SMS.Persistence;

namespace SMS.IntegrationTests;

public class FirstRunTests
{
    private static async Task<(bool Ok, string? Code)> Run(TestDb t, FirstRunRequest request)
    {
        await using var scope = t.Scope();
        var r = await scope.ServiceProvider.GetRequiredService<IFirstRunService>().CompleteSetupAsync(request);
        return (r.IsSuccess, r.ErrorCode);
    }

    private static async Task<int> UserCount(TestDb t)
    {
        await using var scope = t.Scope();
        return await scope.ServiceProvider.GetRequiredService<AppDbContext>().Users.IgnoreQueryFilters().CountAsync();
    }

    [Fact]
    public async Task Setup_IsRequired_UntilCompleted()
    {
        await using var t = await TestDb.CreateAsync();
        await using (var s = t.Scope())
            Assert.True(await s.ServiceProvider.GetRequiredService<IFirstRunService>().IsSetupRequiredAsync());

        await t.CompleteSetupAsync();

        await using var s2 = t.Scope();
        Assert.False(await s2.ServiceProvider.GetRequiredService<IFirstRunService>().IsSetupRequiredAsync());
    }

    [Fact]
    public async Task Setup_CreatesAdministrator_WithArgon2Hash_NotPlainPassword()
    {
        await using var t = await TestDb.CreateAsync();
        await t.CompleteSetupAsync("Principal.Admin", "Str0ngPass1");

        await using var scope = t.Scope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var user = await db.Users.Include(u => u.UserRoles).ThenInclude(ur => ur.Role).SingleAsync();

        Assert.Equal("Principal.Admin", user.Username);
        Assert.Equal("principal.admin", user.NormalizedUsername);
        Assert.StartsWith("$argon2id$", user.PasswordHash);
        Assert.DoesNotContain("Str0ngPass1", user.PasswordHash);
        Assert.Equal(RoleTemplates.Administrator, Assert.Single(user.UserRoles).Role.Name);
        Assert.True(t.Hasher.Verify("Str0ngPass1", user.PasswordHash));
    }

    [Fact]
    public async Task Setup_SavesSchoolSettings_AndCurrentAcademicYear()
    {
        await using var t = await TestDb.CreateAsync();
        await t.CompleteSetupAsync();

        await using var scope = t.Scope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Equal("مدرسة النيل الخاصة", (await db.SystemSettings.FindAsync(SettingKeys.SchoolName))!.Value);
        Assert.Equal("true", (await db.SystemSettings.FindAsync(SettingKeys.SetupCompleted))!.Value);

        var year = await db.AcademicYears.SingleAsync();
        Assert.True(year.IsCurrent);
        Assert.Equal(new DateOnly(2026, 9, 1), year.StartDate);
        Assert.Equal(new DateOnly(2027, 6, 30), year.EndDate);

        var info = await scope.ServiceProvider.GetRequiredService<ISchoolInfoService>().GetAsync();
        Assert.Equal("2026/2027", info.CurrentAcademicYear);
    }

    [Fact]
    public async Task Setup_CanOnlyRunOnce()
    {
        await using var t = await TestDb.CreateAsync();
        await t.CompleteSetupAsync();
        var (ok, code) = await Run(t, TestDb.ValidRequest("second", "An0therPass1"));
        Assert.False(ok);
        Assert.Equal("Setup.AlreadyDone", code);
        Assert.Equal(1, await UserCount(t));
    }

    [Theory]
    [InlineData("short1", "Password.TooShort")]
    [InlineData("onlyletters", "Password.NeedsDigit")]
    [InlineData("12345678", "Password.NeedsLetter")]
    [InlineData("admin12345", "Password.ContainsUsername")]
    public async Task Setup_RejectsWeakPasswords_AndCreatesNothing(string password, string expected)
    {
        await using var t = await TestDb.CreateAsync();
        var (ok, code) = await Run(t, TestDb.ValidRequest("admin", password));
        Assert.False(ok);
        Assert.Equal(expected, code);
        Assert.Equal(0, await UserCount(t));
    }

    [Fact]
    public async Task Setup_ValidatesRequiredFields()
    {
        await using var t = await TestDb.CreateAsync();

        var r = TestDb.ValidRequest(); r.SchoolName = "  ";
        Assert.Equal("Setup.SchoolNameRequired", (await Run(t, r)).Code);

        r = TestDb.ValidRequest("a b");
        Assert.Equal("Setup.UsernameInvalid", (await Run(t, r)).Code);

        r = TestDb.ValidRequest(); r.AdminFullName = "";
        Assert.Equal("Setup.AdminNameRequired", (await Run(t, r)).Code);

        r = TestDb.ValidRequest(); r.Email = "not-an-email";
        Assert.Equal("Setup.EmailInvalid", (await Run(t, r)).Code);

        r = TestDb.ValidRequest(); r.AcademicYearEnd = r.AcademicYearStart;
        Assert.Equal("Setup.YearDatesInvalid", (await Run(t, r)).Code);

        r = TestDb.ValidRequest(); r.AcademicYearName = "";
        Assert.Equal("Setup.YearNameRequired", (await Run(t, r)).Code);

        r = TestDb.ValidRequest(); r.Language = "fr";
        Assert.Equal("Setup.LanguageInvalid", (await Run(t, r)).Code);

        Assert.Equal(0, await UserCount(t));
    }

    [Fact]
    public async Task Setup_CopiesLogoIntoAttachments()
    {
        await using var t = await TestDb.CreateAsync();
        var source = Path.Combine(Path.GetTempPath(), "logo-" + Guid.NewGuid().ToString("N") + ".png");
        await File.WriteAllBytesAsync(source, new byte[] { 0x89, 0x50, 0x4E, 0x47, 1, 2, 3 });
        try
        {
            var r = TestDb.ValidRequest(); r.LogoSourcePath = source;
            Assert.True((await Run(t, r)).Ok);

            await using var scope = t.Scope();
            var stored = (await scope.ServiceProvider.GetRequiredService<AppDbContext>().SystemSettings.FindAsync(SettingKeys.SchoolLogoPath))!.Value;
            Assert.True(File.Exists(Path.Combine(t.Paths.Attachments, stored)));
        }
        finally { File.Delete(source); }
    }

    [Fact]
    public async Task Setup_RejectsBadLogos_AndCreatesNothing()
    {
        await using var t = await TestDb.CreateAsync();

        var r = TestDb.ValidRequest(); r.LogoSourcePath = Path.Combine(Path.GetTempPath(), "missing-" + Guid.NewGuid() + ".png");
        Assert.Equal("Setup.LogoMissing", (await Run(t, r)).Code);

        var gif = Path.Combine(Path.GetTempPath(), "logo-" + Guid.NewGuid().ToString("N") + ".gif");
        var big = Path.Combine(Path.GetTempPath(), "logo-" + Guid.NewGuid().ToString("N") + ".png");
        await File.WriteAllBytesAsync(gif, new byte[] { 1 });
        await File.WriteAllBytesAsync(big, new byte[2 * 1024 * 1024 + 1]);
        try
        {
            r = TestDb.ValidRequest(); r.LogoSourcePath = gif;
            Assert.Equal("Setup.LogoType", (await Run(t, r)).Code);

            r = TestDb.ValidRequest(); r.LogoSourcePath = big;
            Assert.Equal("Setup.LogoTooLarge", (await Run(t, r)).Code);
        }
        finally { File.Delete(gif); File.Delete(big); }

        Assert.Equal(0, await UserCount(t));
    }

    [Fact]
    public async Task Setup_AuditsItself_WithoutLeakingSecrets()
    {
        await using var t = await TestDb.CreateAsync();
        await t.CompleteSetupAsync("admin", "Str0ngPass1");

        await using var scope = t.Scope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var hash = (await db.Users.SingleAsync()).PasswordHash;
        var logs = await db.AuditLogs.ToListAsync();

        Assert.Contains(logs, l => l.Operation == "Setup");
        foreach (var l in logs)
        {
            var text = string.Join('|', l.Username, l.Operation, l.EntityName, l.RecordId, l.OldValues, l.NewValues, l.Details);
            Assert.DoesNotContain("Str0ngPass1", text);
            Assert.DoesNotContain(hash, text);
        }
    }
}
