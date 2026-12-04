using SMS.Application.Navigation;
using SMS.Domain.Security;

namespace SMS.UnitTests;

public class NavigationCatalogTests
{
    private static readonly IReadOnlySet<string> Today = new HashSet<string> { NavIds.Home, NavIds.Students, NavIds.AcademicStructure };

    private static Func<string, bool> Holding(string roleName) =>
        RoleTemplates.All.Single(r => r.Name == roleName).PermissionCodes.Contains;

    [Fact]
    public void Groups_FollowTheAgreedMenuOrder() =>
        Assert.Equal(new[] { "home", "school", "academic", "finance", "services", "reports", "system" }, NavigationCatalog.Groups.Select(g => g.Id));

    [Fact]
    public void Catalogue_IsConsistent()
    {
        var ids = NavigationCatalog.Entries.Select(e => e.Id).ToList();
        Assert.Equal(ids.Count, ids.Distinct().Count());
        Assert.All(NavigationCatalog.Entries, e =>
        {
            Assert.Contains(NavigationCatalog.Groups, g => g.Id == e.GroupId);
            Assert.True(PermissionCatalog.Exists(e.PermissionCode), $"{e.Id}: unknown permission {e.PermissionCode}");
            Assert.False(string.IsNullOrWhiteSpace(e.TitleKey));
        });
        // Every NavIds constant is in the catalogue and vice versa.
        var constants = typeof(NavIds).GetFields().Where(f => f.IsLiteral).Select(f => (string)f.GetRawConstantValue()!).ToHashSet();
        Assert.True(constants.SetEquals(ids));
    }

    [Fact]
    public void Administrator_SeesOnlyPagesThatExist_EvenThoughTheCatalogueListsMore()
    {
        var sections = NavigationCatalog.Build(_ => true, Today);
        Assert.Equal(new[] { "home", "school", "academic" }, sections.Select(s => s.Group.Id));
        Assert.Equal(new[] { NavIds.Home, NavIds.Students, NavIds.AcademicStructure }, sections.SelectMany(s => s.Entries).Select(e => e.Id));
        // Payroll-like, library and finance pages are planned but have no page yet, so they cannot appear.
        Assert.DoesNotContain(sections.SelectMany(s => s.Entries), e => e.Id is NavIds.Library or NavIds.Fees or NavIds.Backup);
    }

    [Fact]
    public void NoPermissions_MeansNoMenu() =>
        Assert.Empty(NavigationCatalog.Build(_ => false, Today));

    [Fact]
    public void RegisteringAPage_MakesItAppear_ForRolesThatMaySeeIt()
    {
        var withBackup = new HashSet<string>(Today) { NavIds.Backup, NavIds.Fees };
        var admin = NavigationCatalog.Build(_ => true, withBackup).SelectMany(s => s.Entries).Select(e => e.Id).ToList();
        Assert.Contains(NavIds.Backup, admin);
        Assert.Contains(NavIds.Fees, admin);

        var teacher = NavigationCatalog.Build(Holding(RoleTemplates.Teacher), withBackup).SelectMany(s => s.Entries).Select(e => e.Id).ToList();
        Assert.DoesNotContain(NavIds.Backup, teacher);      // teachers cannot see backup
        Assert.DoesNotContain(NavIds.Fees, teacher);        // nor finance
    }

    [Theory]
    [InlineData(RoleTemplates.Teacher, new[] { NavIds.Home, NavIds.Students, NavIds.AcademicStructure })]
    [InlineData(RoleTemplates.Accountant, new[] { NavIds.Home, NavIds.Students })]
    [InlineData(RoleTemplates.HrOfficer, new[] { NavIds.Home })]
    [InlineData(RoleTemplates.Librarian, new[] { NavIds.Home, NavIds.Students })]
    [InlineData(RoleTemplates.Storekeeper, new[] { NavIds.Home })]
    [InlineData(RoleTemplates.StudentAffairs, new[] { NavIds.Home, NavIds.Students, NavIds.AcademicStructure })]
    public void RoleTemplates_SeeTheExpectedPagesToday(string role, string[] expected)
    {
        var visible = NavigationCatalog.Build(Holding(role), Today).SelectMany(s => s.Entries).Select(e => e.Id);
        Assert.Equal(expected, visible);
    }

    [Fact]
    public void Find_And_GroupOf()
    {
        var students = NavigationCatalog.Find(NavIds.Students)!;
        Assert.Equal("school", NavigationCatalog.GroupOf(students)!.Id);
        Assert.Null(NavigationCatalog.Find("nope"));
    }
}
