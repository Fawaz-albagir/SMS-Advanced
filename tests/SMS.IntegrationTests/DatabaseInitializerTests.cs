using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SMS.Application.Abstractions;
using SMS.Domain.Security;
using SMS.Domain.Settings;
using SMS.Persistence;

namespace SMS.IntegrationTests;

public class DatabaseInitializerTests
{
    [Fact]
    public async Task Initialize_SeedsPermissions_Roles_Sequences_AndSettings()
    {
        await using var t = await TestDb.CreateAsync();
        await using var scope = t.Scope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        Assert.Equal(PermissionCatalog.All.Count, await db.Permissions.CountAsync());
        Assert.Equal(9, await db.Roles.CountAsync());
        Assert.All(await db.Roles.ToListAsync(), r => Assert.True(r.IsSystem));
        Assert.NotNull(await db.NumberSequences.FindAsync(SequenceNames.ReceiptNumber));
        Assert.NotNull(await db.NumberSequences.FindAsync(SequenceNames.StudentNumber));
        Assert.Equal("SDG", (await db.SystemSettings.FindAsync(SettingKeys.CurrencyCode))!.Value);
    }

    [Fact]
    public async Task Administrator_GetsEveryPermission_OthersGetTheirTemplate()
    {
        await using var t = await TestDb.CreateAsync();
        await using var scope = t.Scope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var admin = await db.Roles.Include(r => r.RolePermissions).SingleAsync(r => r.Name == RoleTemplates.Administrator);
        Assert.Equal(PermissionCatalog.All.Count, admin.RolePermissions.Count);

        var teacher = await db.Roles.Include(r => r.RolePermissions).ThenInclude(rp => rp.Permission)
            .SingleAsync(r => r.Name == RoleTemplates.Teacher);
        var expected = RoleTemplates.All.Single(r => r.Name == RoleTemplates.Teacher).PermissionCodes;
        Assert.Equal(expected.OrderBy(x => x), teacher.RolePermissions.Select(rp => rp.Permission.Code).OrderBy(x => x));
    }

    [Fact]
    public async Task Initialize_IsIdempotent()
    {
        await using var t = await TestDb.CreateAsync();
        for (var i = 0; i < 2; i++)
        {
            await using var scope = t.Scope();
            await scope.ServiceProvider.GetRequiredService<IDatabaseInitializer>().InitializeAsync();
        }

        await using var check = t.Scope();
        var db = check.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Equal(PermissionCatalog.All.Count, await db.Permissions.CountAsync());
        Assert.Equal(9, await db.Roles.CountAsync());
        Assert.Equal(1, await db.NumberSequences.CountAsync(s => s.Name == SequenceNames.ReceiptNumber));
    }

    [Fact]
    public async Task Initialize_DoesNotOverwriteCustomisedRolesOrSettings()
    {
        await using var t = await TestDb.CreateAsync();
        await using (var scope = t.Scope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var teacher = await db.Roles.Include(r => r.RolePermissions).ThenInclude(rp => rp.Permission)
                .SingleAsync(r => r.Name == RoleTemplates.Teacher);
            teacher.RolePermissions.RemoveAll(rp => rp.Permission.Code == "Students.View");
            (await db.SystemSettings.FindAsync(SettingKeys.MaxFailedLogins))!.Value = "3";
            await db.SaveChangesAsync();
        }

        await using (var scope = t.Scope())
            await scope.ServiceProvider.GetRequiredService<IDatabaseInitializer>().InitializeAsync();

        await using var check = t.Scope();
        var db2 = check.ServiceProvider.GetRequiredService<AppDbContext>();
        var codes = await db2.RolePermissions.Where(rp => rp.Role.Name == RoleTemplates.Teacher).Select(rp => rp.Permission.Code).ToListAsync();
        Assert.DoesNotContain("Students.View", codes);
        Assert.Equal("3", (await db2.SystemSettings.FindAsync(SettingKeys.MaxFailedLogins))!.Value);
    }

    [Fact]
    public async Task VerifyIntegrity_ReportsHealthyDatabase()
    {
        await using var t = await TestDb.CreateAsync();
        await using var scope = t.Scope();
        var health = await scope.ServiceProvider.GetRequiredService<IDatabaseInitializer>().VerifyIntegrityAsync();
        Assert.True(health.IsHealthy, health.Detail);
    }
}
