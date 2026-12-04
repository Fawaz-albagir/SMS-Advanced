using SMS.Domain.Academics;
using SMS.Domain.Common;
using SMS.Domain.Staff;
using SMS.Domain.Students;

namespace SMS.Domain.Attendance;

/// <summary>Stored as integers; never reorder or renumber.</summary>
public enum AttendanceStatus { Present = 0, Absent = 1, Late = 2, Excused = 3 }

/// <summary>
/// One student's mark for one date and session in one class. Session 0 is the whole-day register;
/// 1..n are optional per-period registers. The database guarantees at most one row per (student, date, session).
/// </summary>
public class StudentAttendance : BaseEntity
{
    public long StudentId { get; set; }
    public Student Student { get; set; } = null!;
    public long SchoolClassId { get; set; }
    public SchoolClass SchoolClass { get; set; } = null!;
    public DateOnly Date { get; set; }
    public int Session { get; set; }
    public AttendanceStatus Status { get; set; }
    public string? Note { get; set; }
}

/// <summary>One employee's mark for one date. At most one row per (employee, date).</summary>
public class StaffAttendance : BaseEntity
{
    public long EmployeeId { get; set; }
    public Employee Employee { get; set; } = null!;
    public DateOnly Date { get; set; }
    public AttendanceStatus Status { get; set; }
    public string? Note { get; set; }
}
