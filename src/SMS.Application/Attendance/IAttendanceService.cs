using SMS.Domain.Attendance;
using SMS.Shared;

namespace SMS.Application.Attendance;

public sealed record AttendanceEntry(long StudentId, AttendanceStatus Status, string? Note);
public sealed record StaffAttendanceEntry(long EmployeeId, AttendanceStatus Status, string? Note);

/// <summary>One line of a class register. <see cref="Status"/> is null when nothing has been recorded yet.</summary>
public sealed record ClassSheetRow(long StudentId, string StudentNumber, string NameAr, string? NameEn, AttendanceStatus? Status, string? Note);

/// <summary>One line of the staff register. <see cref="Status"/> is null when nothing has been recorded yet.</summary>
public sealed record StaffSheetRow(long EmployeeId, string EmployeeNumber, string NameAr, string? NameEn, string JobTitle, AttendanceStatus? Status, string? Note);

/// <summary>Counts and percentage for one student or employee over a period. Percentage is null when nothing was recorded.</summary>
public sealed record AttendanceSummary(int Present, int Late, int Excused, int Absent, int Total, decimal? Percentage);

public sealed record PersonAttendanceSummary(long PersonId, string Number, string NameAr, string? NameEn,
    int Present, int Late, int Excused, int Absent, int Total, decimal? Percentage);

public sealed record DailySummary(DateOnly Date, int Enrolled, int Present, int Late, int Excused, int Absent, int Unrecorded);

public interface IAttendanceService
{
    /// <summary>The register of a class for a date: every student enrolled in it that day, with any mark already saved. Session 0 = whole day.</summary>
    Task<Result<IReadOnlyList<ClassSheetRow>>> GetClassSheetAsync(long classId, DateOnly date, int session = 0, CancellationToken ct = default);

    /// <summary>
    /// Saves marks (insert or update in place; never duplicates). Returns how many rows were added or changed.
    /// Recording needs Attendance.Create; changing a mark that already exists needs Attendance.Edit and is audited as a correction.
    /// All-or-nothing: if any entry is invalid nothing is written.
    /// </summary>
    Task<Result<int>> SaveClassAttendanceAsync(long classId, DateOnly date, int session, IReadOnlyList<AttendanceEntry> entries, CancellationToken ct = default);

    Task<Result<AttendanceSummary>> GetStudentSummaryAsync(long studentId, DateOnly from, DateOnly to, CancellationToken ct = default);
    Task<Result<IReadOnlyList<PersonAttendanceSummary>>> GetClassSummaryAsync(long classId, DateOnly from, DateOnly to, CancellationToken ct = default);

    /// <summary>School-wide picture of one day from the whole-day registers (session 0).</summary>
    Task<Result<DailySummary>> GetDailySummaryAsync(DateOnly date, CancellationToken ct = default);

    Task<Result<IReadOnlyList<StaffSheetRow>>> GetStaffSheetAsync(DateOnly date, CancellationToken ct = default);
    Task<Result<int>> SaveStaffAttendanceAsync(DateOnly date, IReadOnlyList<StaffAttendanceEntry> entries, CancellationToken ct = default);
    Task<Result<IReadOnlyList<PersonAttendanceSummary>>> GetStaffSummaryAsync(DateOnly from, DateOnly to, CancellationToken ct = default);
}

public static class AttendanceMath
{
    public const int MaxSession = 12;
    public const int MaxNoteLength = 300;

    /// <summary>
    /// Attendance percentage under the school policy, rounded to one decimal.
    /// Present always counts; late and excused count only when the policy says so. Null when nothing was recorded.
    /// </summary>
    public static decimal? Percentage(int present, int absent, int late, int excused, bool lateCountsAsPresent, bool excusedCountsAsPresent)
    {
        var total = present + absent + late + excused;
        if (total == 0) return null;
        var attended = present + (lateCountsAsPresent ? late : 0) + (excusedCountsAsPresent ? excused : 0);
        return Math.Round(100m * attended / total, 1, MidpointRounding.AwayFromZero);
    }
}
