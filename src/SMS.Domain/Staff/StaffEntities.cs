using SMS.Domain.Academics;
using SMS.Domain.Common;

namespace SMS.Domain.Staff;

public enum EmploymentType { FullTime = 0, PartTime = 1, Contract = 2, Temporary = 3 }
public enum EmployeeStatus { Active = 0, OnLeave = 1, Resigned = 2, Terminated = 3, Retired = 4 }

public static class EmployeeStatusRules
{
    public static bool IsEnded(EmployeeStatus s) => s is EmployeeStatus.Resigned or EmployeeStatus.Terminated or EmployeeStatus.Retired;
}

public class Employee : BaseEntity, ISoftDeletable
{
    public string EmployeeNumber { get; set; } = "";
    public string FullNameAr { get; set; } = "";
    public string? FullNameEn { get; set; }
    public Gender Gender { get; set; }
    public DateOnly? DateOfBirth { get; set; }
    public string? NationalId { get; set; }
    public string? Phone { get; set; }
    public string? Email { get; set; }
    public string? Address { get; set; }
    public string JobTitle { get; set; } = "";
    public string? Department { get; set; }
    public DateOnly HireDate { get; set; }
    public EmploymentType EmploymentType { get; set; }
    public DateOnly? ContractEndDate { get; set; }
    public string? EmergencyContactName { get; set; }
    public string? EmergencyContactPhone { get; set; }
    public EmployeeStatus Status { get; set; } = EmployeeStatus.Active;
    public DateOnly? StatusChangedOn { get; set; }
    public string? StatusReason { get; set; }
    public bool IsDeleted { get; set; }
    public DateTime? DeletedAtUtc { get; set; }

    public List<EmployeeQualification> Qualifications { get; set; } = new();
    public Teacher? Teacher { get; set; }
}

public class EmployeeQualification : BaseEntity
{
    public long EmployeeId { get; set; }
    public Employee Employee { get; set; } = null!;
    public string Degree { get; set; } = "";
    public string? Field { get; set; }
    public string? Institution { get; set; }
    public int? YearAwarded { get; set; }
    public string? Notes { get; set; }
}

/// <summary>Teaching profile of an employee (one employee has at most one).</summary>
public class Teacher : BaseEntity
{
    public long EmployeeId { get; set; }
    public Employee Employee { get; set; } = null!;
    public string? Specialization { get; set; }
    /// <summary>Optional load limit; assignments are refused beyond it.</summary>
    public int? MaxWeeklyPeriods { get; set; }
    public bool IsActive { get; set; } = true;
    public List<TeacherSubject> Subjects { get; set; } = new();
}

/// <summary>Subjects a teacher is qualified to teach.</summary>
public class TeacherSubject
{
    public long TeacherId { get; set; }
    public Teacher Teacher { get; set; } = null!;
    public long SubjectId { get; set; }
    public Subject Subject { get; set; } = null!;
}

/// <summary>This teacher teaches this subject to this class (the class belongs to one academic year).</summary>
public class TeacherAssignment : BaseEntity
{
    public long TeacherId { get; set; }
    public Teacher Teacher { get; set; } = null!;
    public long SchoolClassId { get; set; }
    public SchoolClass SchoolClass { get; set; } = null!;
    public long SubjectId { get; set; }
    public Subject Subject { get; set; } = null!;
}
