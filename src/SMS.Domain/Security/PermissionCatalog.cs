namespace SMS.Domain.Security;

public enum PermissionAction
{
    View,
    Create,
    Edit,
    Delete,
    Archive,
    Print,
    Export,
    Approve,
    ReverseTransactions,
    ManageSettings
}

public static class Modules
{
    public const string Dashboard = "Dashboard";
    public const string Students = "Students";
    public const string Academics = "Academics";
    public const string Staff = "Staff";
    public const string Attendance = "Attendance";
    public const string Timetable = "Timetable";
    public const string Exams = "Exams";
    public const string Finance = "Finance";
    public const string Library = "Library";
    public const string Inventory = "Inventory";
    public const string Reports = "Reports";
    public const string Users = "Users";
    public const string Backup = "Backup";
    public const string Settings = "Settings";
}

public sealed record PermissionDefinition(string Code, string Module, PermissionAction Action);

/// <summary>
/// The fixed list of permissions the application can check. Seeded into the Permissions table at startup.
/// Which roles hold which permissions is data (RolePermissions), editable by an administrator.
/// </summary>
public static class PermissionCatalog
{
    private static readonly PermissionAction[] CrudPrintExport =
    {
        PermissionAction.View, PermissionAction.Create, PermissionAction.Edit, PermissionAction.Delete,
        PermissionAction.Archive, PermissionAction.Print, PermissionAction.Export
    };

    private static readonly Dictionary<string, PermissionAction[]> ModuleActions = new()
    {
        [Modules.Dashboard] = new[] { PermissionAction.View },
        [Modules.Students] = CrudPrintExport,
        [Modules.Academics] = CrudPrintExport.Append(PermissionAction.Approve).ToArray(),
        [Modules.Staff] = CrudPrintExport.Append(PermissionAction.Approve).ToArray(),
        [Modules.Attendance] = CrudPrintExport,
        [Modules.Timetable] = CrudPrintExport,
        [Modules.Exams] = CrudPrintExport.Append(PermissionAction.Approve).ToArray(),
        [Modules.Finance] = CrudPrintExport.Concat(new[] { PermissionAction.Approve, PermissionAction.ReverseTransactions }).ToArray(),
        [Modules.Library] = CrudPrintExport,
        [Modules.Inventory] = CrudPrintExport.Append(PermissionAction.Approve).ToArray(),
        [Modules.Reports] = new[] { PermissionAction.View, PermissionAction.Print, PermissionAction.Export },
        [Modules.Users] = new[] { PermissionAction.View, PermissionAction.Create, PermissionAction.Edit, PermissionAction.Delete },
        [Modules.Backup] = new[] { PermissionAction.View, PermissionAction.Create, PermissionAction.Export, PermissionAction.ManageSettings },
        [Modules.Settings] = new[] { PermissionAction.View, PermissionAction.ManageSettings }
    };

    public static string Code(string module, PermissionAction action) => $"{module}.{action}";

    public static IReadOnlyList<PermissionDefinition> All { get; } =
        ModuleActions
            .SelectMany(kv => kv.Value.Select(a => new PermissionDefinition(Code(kv.Key, a), kv.Key, a)))
            .ToList();

    public static IReadOnlySet<string> AllCodes { get; } = All.Select(p => p.Code).ToHashSet();

    public static IReadOnlyCollection<string> ModuleNames => ModuleActions.Keys;

    public static bool Exists(string code) => AllCodes.Contains(code);
}
