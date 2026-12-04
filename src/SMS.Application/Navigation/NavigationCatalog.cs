namespace SMS.Application.Navigation;

public sealed record NavGroupDef(string Id, string TitleKey);
/// <summary>One page the sidebar can offer: which group it belongs to and the permission needed to see it.</summary>
public sealed record NavEntry(string Id, string GroupId, string TitleKey, string PermissionCode);
public sealed record NavSection(NavGroupDef Group, IReadOnlyList<NavEntry> Entries);

public static class NavIds
{
    public const string Home = "home";
    public const string Students = "students";
    public const string Guardians = "guardians";
    public const string Staff = "staff";
    public const string AcademicStructure = "academic-structure";
    public const string Promotion = "promotion";
    public const string Timetable = "timetable";
    public const string Attendance = "attendance";
    public const string Exams = "exams";
    public const string Fees = "fees";
    public const string Payments = "payments";
    public const string Expenses = "expenses";
    public const string Cash = "cash";
    public const string Library = "library";
    public const string Inventory = "inventory";
    public const string ReportsAcademic = "reports-academic";
    public const string ReportsStudents = "reports-students";
    public const string ReportsFinancial = "reports-financial";
    public const string ReportsAdmin = "reports-admin";
    public const string Users = "users";
    public const string Settings = "settings";
    public const string Backup = "backup";
}

/// <summary>
/// The complete map of the application's menu: which group each page lives in and which permission opens it.
/// It lists pages that are planned as well as pages that exist; the sidebar shows an entry only when the user holds its permission AND a
/// page has actually been registered for it (<c>implementedIds</c>), so the menu never contains a link that leads nowhere.
/// Pure logic with no WPF types, so it is unit-tested on any platform.
/// </summary>
public static class NavigationCatalog
{
    public static IReadOnlyList<NavGroupDef> Groups { get; } = new[]
    {
        new NavGroupDef("home", "Grp_Home"),
        new NavGroupDef("school", "Grp_School"),
        new NavGroupDef("academic", "Grp_Academic"),
        new NavGroupDef("finance", "Grp_Finance"),
        new NavGroupDef("services", "Grp_Services"),
        new NavGroupDef("reports", "Grp_Reports"),
        new NavGroupDef("system", "Grp_System")
    };

    public static IReadOnlyList<NavEntry> Entries { get; } = new[]
    {
        new NavEntry(NavIds.Home, "home", "Main_Home", "Dashboard.View"),

        new NavEntry(NavIds.Students, "school", "Nav_Students", "Students.View"),
        new NavEntry(NavIds.Guardians, "school", "Nav_Guardians", "Students.View"),
        new NavEntry(NavIds.Staff, "school", "Nav_Staff", "Staff.View"),

        new NavEntry(NavIds.AcademicStructure, "academic", "Nav_Academics", "Academics.View"),
        new NavEntry(NavIds.Promotion, "academic", "Nav_Promotion", "Academics.Approve"),
        new NavEntry(NavIds.Timetable, "academic", "Nav_Timetable", "Timetable.View"),
        new NavEntry(NavIds.Attendance, "academic", "Nav_Attendance", "Attendance.View"),
        new NavEntry(NavIds.Exams, "academic", "Nav_Exams", "Exams.View"),

        new NavEntry(NavIds.Fees, "finance", "Nav_Fees", "Finance.View"),
        new NavEntry(NavIds.Payments, "finance", "Nav_Payments", "Finance.View"),
        new NavEntry(NavIds.Expenses, "finance", "Nav_Expenses", "Finance.View"),
        new NavEntry(NavIds.Cash, "finance", "Nav_Cash", "Finance.View"),

        new NavEntry(NavIds.Library, "services", "Nav_Library", "Library.View"),
        new NavEntry(NavIds.Inventory, "services", "Nav_Inventory", "Inventory.View"),

        new NavEntry(NavIds.ReportsAcademic, "reports", "Nav_ReportsAcademic", "Reports.View"),
        new NavEntry(NavIds.ReportsStudents, "reports", "Nav_ReportsStudents", "Reports.View"),
        new NavEntry(NavIds.ReportsFinancial, "reports", "Nav_ReportsFinancial", "Reports.View"),
        new NavEntry(NavIds.ReportsAdmin, "reports", "Nav_ReportsAdmin", "Reports.View"),

        new NavEntry(NavIds.Users, "system", "Nav_Users", "Users.View"),
        new NavEntry(NavIds.Settings, "system", "Nav_Settings", "Settings.View"),
        new NavEntry(NavIds.Backup, "system", "Nav_Backup", "Backup.View")
    };

    public static NavEntry? Find(string id) => Entries.FirstOrDefault(e => e.Id == id);
    public static NavGroupDef? GroupOf(NavEntry entry) => Groups.FirstOrDefault(g => g.Id == entry.GroupId);

    /// <summary>Sections in menu order, each with only the entries the user may see and that have a page. Empty groups are dropped.</summary>
    public static IReadOnlyList<NavSection> Build(Func<string, bool> hasPermission, IReadOnlySet<string> implementedIds)
    {
        var sections = new List<NavSection>();
        foreach (var group in Groups)
        {
            var visible = Entries.Where(e => e.GroupId == group.Id && implementedIds.Contains(e.Id) && hasPermission(e.PermissionCode)).ToList();
            if (visible.Count > 0) sections.Add(new NavSection(group, visible));
        }
        return sections;
    }
}
