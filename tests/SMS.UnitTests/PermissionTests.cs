using SMS.Domain.Security;

namespace SMS.UnitTests;

public class PermissionTests
{
    [Fact]
    public void Catalog_CodesAreUniqueAndWellFormed()
    {
        var codes = PermissionCatalog.All.Select(p => p.Code).ToList();
        Assert.NotEmpty(codes);
        Assert.Equal(codes.Count, codes.Distinct().Count());
        Assert.All(PermissionCatalog.All, p => Assert.Equal($"{p.Module}.{p.Action}", p.Code));
    }

    [Fact]
    public void Catalog_CoversEverySpecifiedAction()
    {
        var actions = PermissionCatalog.All.Select(p => p.Action).ToHashSet();
        foreach (var required in Enum.GetValues<PermissionAction>())
            Assert.Contains(required, actions);
    }

    [Fact]
    public void RoleTemplates_ContainTheNineSpecifiedRoles()
    {
        var names = RoleTemplates.All.Select(r => r.Name).ToHashSet();
        Assert.Equal(9, names.Count);
        foreach (var n in new[] { RoleTemplates.Administrator, RoleTemplates.Principal, RoleTemplates.DeputyPrincipal,
                     RoleTemplates.StudentAffairs, RoleTemplates.Accountant, RoleTemplates.Teacher,
                     RoleTemplates.HrOfficer, RoleTemplates.Librarian, RoleTemplates.Storekeeper })
            Assert.Contains(n, names);
    }

    [Fact]
    public void RoleTemplates_OnlyReferenceKnownPermissions()
    {
        foreach (var role in RoleTemplates.All)
            Assert.All(role.PermissionCodes, c => Assert.True(PermissionCatalog.Exists(c), $"{role.Name}: unknown permission {c}"));
    }

    [Fact]
    public void Administrator_HoldsEveryPermission()
        => Assert.Equal(PermissionCatalog.AllCodes.Count,
            RoleTemplates.All.Single(r => r.Name == RoleTemplates.Administrator).PermissionCodes.Count);

    [Fact]
    public void EveryRole_CanViewDashboard()
        => Assert.All(RoleTemplates.All, r => Assert.Contains("Dashboard.View", r.PermissionCodes));

    [Fact]
    public void SeparationOfDuties_Defaults()
    {
        var byName = RoleTemplates.All.ToDictionary(r => r.Name, r => r.PermissionCodes);

        // Only the administrator manages users and settings.
        Assert.Equal(new[] { RoleTemplates.Administrator },
            RoleTemplates.All.Where(r => r.PermissionCodes.Contains("Users.Create")).Select(r => r.Name).ToArray());
        Assert.Equal(new[] { RoleTemplates.Administrator },
            RoleTemplates.All.Where(r => r.PermissionCodes.Contains("Settings.ManageSettings")).Select(r => r.Name).ToArray());

        // Accountant records payments but cannot reverse or approve them by default.
        Assert.Contains("Finance.Create", byName[RoleTemplates.Accountant]);
        Assert.DoesNotContain("Finance.ReverseTransactions", byName[RoleTemplates.Accountant]);
        Assert.DoesNotContain("Finance.Approve", byName[RoleTemplates.Accountant]);

        // Teachers see no finance data and cannot approve results.
        Assert.DoesNotContain("Finance.View", byName[RoleTemplates.Teacher]);
        Assert.DoesNotContain("Exams.Approve", byName[RoleTemplates.Teacher]);

        // Results approval sits with the principal.
        Assert.Contains("Exams.Approve", byName[RoleTemplates.Principal]);
    }
}
