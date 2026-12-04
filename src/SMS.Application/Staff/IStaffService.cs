using SMS.Application.Common;
using SMS.Domain.Common;
using SMS.Domain.Staff;
using SMS.Shared;

namespace SMS.Application.Staff;

public sealed record EmployeeDto(long Id, string EmployeeNumber, string FullNameAr, string? FullNameEn, Gender Gender,
    DateOnly? DateOfBirth, string? NationalId, string? Phone, string? Email, string? Address, string JobTitle, string? Department,
    DateOnly HireDate, EmploymentType EmploymentType, DateOnly? ContractEndDate, string? EmergencyContactName,
    string? EmergencyContactPhone, EmployeeStatus Status, DateOnly? StatusChangedOn, string? StatusReason, bool IsTeacher, long Version);

public sealed record EmployeeQuery(string? Text = null, EmployeeStatus? Status = null, EmploymentType? EmploymentType = null,
    bool? IsTeacher = null, int Page = 1, int PageSize = 25);

public sealed record QualificationDto(long Id, long EmployeeId, string Degree, string? Field, string? Institution, int? YearAwarded, string? Notes, long Version);

public sealed record TeacherDto(long Id, long EmployeeId, string EmployeeNumber, string FullNameAr, string? Specialization,
    int? MaxWeeklyPeriods, bool IsActive, IReadOnlyList<long> SubjectIds, int AssignedWeeklyPeriods, long Version);

public sealed record AssignmentDto(long Id, long TeacherId, string TeacherNameAr, long SchoolClassId, string ClassName,
    string GradeNameAr, long SubjectId, string SubjectNameAr, int WeeklyPeriods);

public interface IStaffService
{
    // Employees (Staff.*)
    Task<Result<long>> CreateEmployeeAsync(EmployeeDto employee, CancellationToken ct = default);
    Task<Result> UpdateEmployeeAsync(EmployeeDto employee, CancellationToken ct = default);
    Task<Result<EmployeeDto>> GetEmployeeAsync(long employeeId, CancellationToken ct = default);
    Task<Result<PagedResult<EmployeeDto>>> SearchEmployeesAsync(EmployeeQuery query, CancellationToken ct = default);
    /// <summary>Changes employment status. Ending employment is refused while the teacher still has class assignments or a homeroom.</summary>
    Task<Result> ChangeEmployeeStatusAsync(long employeeId, EmployeeStatus status, DateOnly date, string? reason, CancellationToken ct = default);
    Task<Result> DeleteEmployeeAsync(long employeeId, CancellationToken ct = default);

    Task<Result<IReadOnlyList<QualificationDto>>> GetQualificationsAsync(long employeeId, CancellationToken ct = default);
    Task<Result<long>> AddQualificationAsync(QualificationDto qualification, CancellationToken ct = default);
    Task<Result> UpdateQualificationAsync(QualificationDto qualification, CancellationToken ct = default);
    Task<Result> RemoveQualificationAsync(long qualificationId, CancellationToken ct = default);

    // Teachers
    Task<Result<long>> CreateTeacherAsync(long employeeId, string? specialization, int? maxWeeklyPeriods, IReadOnlyList<long> subjectIds, CancellationToken ct = default);
    Task<Result> UpdateTeacherAsync(TeacherDto teacher, CancellationToken ct = default);
    Task<Result<IReadOnlyList<TeacherDto>>> GetTeachersAsync(bool activeOnly = true, CancellationToken ct = default);

    // Assignments (Academics.Edit): teacher + subject + class
    Task<Result<long>> AssignAsync(long teacherId, long classId, long subjectId, CancellationToken ct = default);
    Task<Result> UnassignAsync(long assignmentId, CancellationToken ct = default);
    Task<Result<IReadOnlyList<AssignmentDto>>> GetAssignmentsByClassAsync(long classId, CancellationToken ct = default);
    Task<Result<IReadOnlyList<AssignmentDto>>> GetAssignmentsByTeacherAsync(long teacherId, long? yearId = null, CancellationToken ct = default);
}
