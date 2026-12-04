namespace SMS.Domain.Security;

public sealed record RoleTemplate(string Name, string DisplayNameAr, string DisplayNameEn, IReadOnlySet<string> PermissionCodes);

/// <summary>
/// Starting permission sets for the nine roles in the specification. They are seeded once when a role is first created;
/// after that the school edits them in Users &amp; Permissions. They are policy defaults, not curriculum or financial rules.
/// </summary>
public static class RoleTemplates
{
    public const string Administrator = "Administrator";
    public const string Principal = "Principal";
    public const string DeputyPrincipal = "DeputyPrincipal";
    public const string StudentAffairs = "StudentAffairsOfficer";
    public const string Accountant = "Accountant";
    public const string Teacher = "Teacher";
    public const string HrOfficer = "HROfficer";
    public const string Librarian = "Librarian";
    public const string Storekeeper = "Storekeeper";

    private static readonly PermissionAction[] Everyday =
    {
        PermissionAction.View, PermissionAction.Create, PermissionAction.Edit, PermissionAction.Archive,
        PermissionAction.Print, PermissionAction.Export
    };

    public static IReadOnlyList<RoleTemplate> All { get; } = Build();

    private static List<RoleTemplate> Build()
    {
        var list = new List<RoleTemplate>();

        // Administrator: everything.
        list.Add(new RoleTemplate(Administrator, "مدير النظام", "System Administrator", PermissionCatalog.AllCodes));

        // Principal: sees and prints everything, approves results, finance and staff matters.
        var principal = new HashSet<string>();
        foreach (var m in PermissionCatalog.ModuleNames)
        {
            Add(principal, m, PermissionAction.View, PermissionAction.Print, PermissionAction.Export);
        }
        Add(principal, Modules.Exams, PermissionAction.Approve);
        Add(principal, Modules.Finance, PermissionAction.Approve, PermissionAction.ReverseTransactions);
        Add(principal, Modules.Staff, PermissionAction.Approve);
        Add(principal, Modules.Academics, PermissionAction.Approve);
        principal.Remove(PermissionCatalog.Code(Modules.Users, PermissionAction.Print));
        principal.Remove(PermissionCatalog.Code(Modules.Users, PermissionAction.Export));
        principal.RemoveWhere(c => !PermissionCatalog.Exists(c));
        list.Add(new RoleTemplate(Principal, "مدير المدرسة", "School Principal", principal));

        // Deputy principal: runs daily academic operations.
        var deputy = new HashSet<string>();
        Add(deputy, Modules.Dashboard, PermissionAction.View);
        foreach (var m in new[] { Modules.Students, Modules.Academics, Modules.Attendance, Modules.Timetable, Modules.Exams })
            Add(deputy, m, Everyday);
        Add(deputy, Modules.Staff, PermissionAction.View);
        Add(deputy, Modules.Reports, PermissionAction.View, PermissionAction.Print, PermissionAction.Export);
        list.Add(new RoleTemplate(DeputyPrincipal, "نائب المدير", "Deputy Principal", deputy));

        // Student affairs officer.
        var affairs = new HashSet<string>();
        Add(affairs, Modules.Dashboard, PermissionAction.View);
        Add(affairs, Modules.Students, Everyday);
        Add(affairs, Modules.Academics, PermissionAction.View);
        Add(affairs, Modules.Attendance, Everyday);
        Add(affairs, Modules.Reports, PermissionAction.View, PermissionAction.Print, PermissionAction.Export);
        list.Add(new RoleTemplate(StudentAffairs, "مسؤول شؤون الطلاب", "Student Affairs Officer", affairs));

        // Accountant: finance without approval/reversal (those go to the principal by default).
        var accountant = new HashSet<string>();
        Add(accountant, Modules.Dashboard, PermissionAction.View);
        Add(accountant, Modules.Finance, Everyday);
        Add(accountant, Modules.Students, PermissionAction.View);
        Add(accountant, Modules.Staff, PermissionAction.View);
        Add(accountant, Modules.Reports, PermissionAction.View, PermissionAction.Print, PermissionAction.Export);
        list.Add(new RoleTemplate(Accountant, "المحاسب", "Accountant", accountant));

        // Teacher: attendance and marks for their classes (class scoping is enforced in the exam/attendance modules).
        var teacher = new HashSet<string>();
        Add(teacher, Modules.Dashboard, PermissionAction.View);
        Add(teacher, Modules.Students, PermissionAction.View);
        Add(teacher, Modules.Academics, PermissionAction.View);
        Add(teacher, Modules.Attendance, PermissionAction.View, PermissionAction.Create, PermissionAction.Edit);
        Add(teacher, Modules.Exams, PermissionAction.View, PermissionAction.Create, PermissionAction.Edit);
        Add(teacher, Modules.Timetable, PermissionAction.View, PermissionAction.Print);
        Add(teacher, Modules.Reports, PermissionAction.View, PermissionAction.Print);
        list.Add(new RoleTemplate(Teacher, "معلم", "Teacher", teacher));

        // HR officer.
        var hr = new HashSet<string>();
        Add(hr, Modules.Dashboard, PermissionAction.View);
        Add(hr, Modules.Staff, Everyday);
        Add(hr, Modules.Attendance, PermissionAction.View);
        Add(hr, Modules.Reports, PermissionAction.View, PermissionAction.Print, PermissionAction.Export);
        list.Add(new RoleTemplate(HrOfficer, "مسؤول الموارد البشرية", "HR Officer", hr));

        // Librarian.
        var librarian = new HashSet<string>();
        Add(librarian, Modules.Dashboard, PermissionAction.View);
        Add(librarian, Modules.Library, Everyday);
        Add(librarian, Modules.Students, PermissionAction.View);
        Add(librarian, Modules.Reports, PermissionAction.View, PermissionAction.Print, PermissionAction.Export);
        list.Add(new RoleTemplate(Librarian, "أمين المكتبة", "Librarian", librarian));

        // Storekeeper.
        var store = new HashSet<string>();
        Add(store, Modules.Dashboard, PermissionAction.View);
        Add(store, Modules.Inventory, Everyday);
        Add(store, Modules.Reports, PermissionAction.View, PermissionAction.Print, PermissionAction.Export);
        list.Add(new RoleTemplate(Storekeeper, "أمين المخزن", "Storekeeper", store));

        return list;
    }

    private static void Add(HashSet<string> set, string module, params PermissionAction[] actions)
    {
        foreach (var a in actions)
        {
            var code = PermissionCatalog.Code(module, a);
            if (PermissionCatalog.Exists(code)) set.Add(code);
        }
    }
}
