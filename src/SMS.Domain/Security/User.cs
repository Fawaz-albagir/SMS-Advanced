using SMS.Domain.Common;

namespace SMS.Domain.Security;

public class User : BaseEntity, ISoftDeletable
{
    public string Username { get; set; } = "";
    /// <summary>Lower-cased invariant username used for unique lookups.</summary>
    public string NormalizedUsername { get; set; } = "";
    public string FullName { get; set; } = "";
    /// <summary>Argon2id encoded hash. Never a plain-text password.</summary>
    public string PasswordHash { get; set; } = "";
    public bool IsActive { get; set; } = true;
    public bool MustChangePassword { get; set; }
    public int FailedLoginCount { get; set; }
    public DateTime? LockoutEndUtc { get; set; }
    public DateTime? LastLoginUtc { get; set; }
    /// <summary>"ar" or "en".</summary>
    public string PreferredLanguage { get; set; } = "ar";
    public bool IsDeleted { get; set; }
    public DateTime? DeletedAtUtc { get; set; }

    public List<UserRole> UserRoles { get; set; } = new();
}

public class Role : BaseEntity, ISoftDeletable
{
    public string Name { get; set; } = "";
    public string DisplayNameAr { get; set; } = "";
    public string DisplayNameEn { get; set; } = "";
    /// <summary>System roles cannot be deleted; their permissions remain editable by an administrator.</summary>
    public bool IsSystem { get; set; }
    public bool IsActive { get; set; } = true;
    public bool IsDeleted { get; set; }
    public DateTime? DeletedAtUtc { get; set; }

    public List<RolePermission> RolePermissions { get; set; } = new();
    public List<UserRole> UserRoles { get; set; } = new();
}

public class Permission : BaseEntity
{
    /// <summary>Stable code such as "Finance.Create".</summary>
    public string Code { get; set; } = "";
    public string Module { get; set; } = "";
    public string Action { get; set; } = "";

    public List<RolePermission> RolePermissions { get; set; } = new();
}

public class RolePermission
{
    public long RoleId { get; set; }
    public Role Role { get; set; } = null!;
    public long PermissionId { get; set; }
    public Permission Permission { get; set; } = null!;
}

public class UserRole
{
    public long UserId { get; set; }
    public User User { get; set; } = null!;
    public long RoleId { get; set; }
    public Role Role { get; set; } = null!;
}
