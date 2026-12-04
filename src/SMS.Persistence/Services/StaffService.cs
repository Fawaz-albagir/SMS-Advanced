using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using SMS.Application.Abstractions;
using SMS.Application.Common;
using SMS.Application.Security;
using SMS.Application.Staff;
using SMS.Domain.Security;
using SMS.Domain.Settings;
using SMS.Domain.Staff;
using SMS.Shared;

namespace SMS.Persistence.Services;

public sealed class StaffService : ServiceBase, IStaffService
{
    private const string S = Modules.Staff;
    private const string A = Modules.Academics;

    private readonly INumberSequenceService _numbers;
    private readonly ISettingsService _settings;

    public StaffService(AppDbContext db, ICurrentUser current, IAuditService audit, IClock clock,
        INumberSequenceService numbers, ISettingsService settings) : base(db, current, audit, clock)
    {
        _numbers = numbers;
        _settings = settings;
    }

    private Expression<Func<Employee, EmployeeDto>> ToDto => e =>
        new EmployeeDto(e.Id, e.EmployeeNumber, e.FullNameAr, e.FullNameEn, e.Gender, e.DateOfBirth, e.NationalId, e.Phone, e.Email,
            e.Address, e.JobTitle, e.Department, e.HireDate, e.EmploymentType, e.ContractEndDate, e.EmergencyContactName,
            e.EmergencyContactPhone, e.Status, e.StatusChangedOn, e.StatusReason, Db.Teachers.Any(t => t.EmployeeId == e.Id), e.Version);

    // ------------------------------------------------------------------ employees
    private string? Validate(EmployeeDto d)
    {
        if (InputRules.Clean(d.FullNameAr).Length == 0) return ErrorCodes.EmployeeNameRequired;
        if (InputRules.Clean(d.JobTitle).Length == 0) return ErrorCodes.EmployeeJobRequired;
        if (d.HireDate < new DateOnly(1950, 1, 1) || d.HireDate > Today.AddYears(1)) return ErrorCodes.EmployeeHireDateInvalid;
        if (d.DateOfBirth is { } dob && (dob > Today || dob < new DateOnly(1900, 1, 1))) return ErrorCodes.StudentDobInvalid;
        if (d.ContractEndDate is { } end && end < d.HireDate) return ErrorCodes.EmployeeContractDateInvalid;
        if (!string.IsNullOrWhiteSpace(d.Phone) && !InputRules.IsValidPhone(d.Phone)) return ErrorCodes.StudentPhoneInvalid;
        if (!string.IsNullOrWhiteSpace(d.EmergencyContactPhone) && !InputRules.IsValidPhone(d.EmergencyContactPhone)) return ErrorCodes.StudentPhoneInvalid;
        if (!string.IsNullOrWhiteSpace(d.Email) && !InputRules.IsValidEmail(d.Email)) return ErrorCodes.StudentEmailInvalid;
        if (!string.IsNullOrWhiteSpace(d.NationalId) && !InputRules.IsValidNationalId(d.NationalId)) return ErrorCodes.StudentNationalIdInvalid;
        return null;
    }

    private static void Apply(Employee e, EmployeeDto d)
    {
        e.FullNameAr = InputRules.Clean(d.FullNameAr);
        e.FullNameEn = InputRules.CleanOrNull(d.FullNameEn);
        e.Gender = d.Gender;
        e.DateOfBirth = d.DateOfBirth;
        e.NationalId = InputRules.CleanOrNull(d.NationalId);
        e.Phone = InputRules.CleanOrNull(d.Phone);
        e.Email = InputRules.CleanOrNull(d.Email);
        e.Address = InputRules.CleanOrNull(d.Address);
        e.JobTitle = InputRules.Clean(d.JobTitle);
        e.Department = InputRules.CleanOrNull(d.Department);
        e.HireDate = d.HireDate;
        e.EmploymentType = d.EmploymentType;
        e.ContractEndDate = d.ContractEndDate;
        e.EmergencyContactName = InputRules.CleanOrNull(d.EmergencyContactName);
        e.EmergencyContactPhone = InputRules.CleanOrNull(d.EmergencyContactPhone);
    }

    public async Task<Result<long>> CreateEmployeeAsync(EmployeeDto employee, CancellationToken ct = default)
    {
        if (!Can(S, PermissionAction.Create)) return Forbidden<long>();
        if (Validate(employee) is { } bad) return Result<long>.Failure(bad);
        var nid = InputRules.CleanOrNull(employee.NationalId);
        if (nid is not null && await Db.Employees.IgnoreQueryFilters().AnyAsync(x => x.NationalId == nid, ct))
            return Result<long>.Failure(ErrorCodes.EmployeeDuplicateNationalId);

        await using var tx = await Db.Database.BeginTransactionAsync(ct);
        var e = new Employee { Status = EmployeeStatus.Active };
        Apply(e, employee);
        e.EmployeeNumber = await _numbers.NextAsync(SequenceNames.EmployeeNumber, ct);
        Db.Employees.Add(e);
        if (await SaveAsync(ct) is { } err) return Result<long>.Failure(err);
        RecordAudit("Create", nameof(Employee), e.Id, newValues: Summary(("EmployeeNumber", e.EmployeeNumber), ("FullNameAr", e.FullNameAr), ("JobTitle", e.JobTitle)));
        if (await SaveAsync(ct) is { } err2) return Result<long>.Failure(err2);
        await tx.CommitAsync(ct);
        return Result<long>.Success(e.Id);
    }

    public async Task<Result> UpdateEmployeeAsync(EmployeeDto employee, CancellationToken ct = default)
    {
        if (!Can(S, PermissionAction.Edit)) return Forbidden();
        var e = await Db.Employees.FirstOrDefaultAsync(x => x.Id == employee.Id, ct);
        if (e is null) return Result.Failure(ErrorCodes.NotFound);
        if (Validate(employee) is { } bad) return Result.Failure(bad);
        var nid = InputRules.CleanOrNull(employee.NationalId);
        if (nid is not null && await Db.Employees.IgnoreQueryFilters().AnyAsync(x => x.NationalId == nid && x.Id != e.Id, ct))
            return Result.Failure(ErrorCodes.EmployeeDuplicateNationalId);

        ExpectVersion(e, employee.Version);
        Apply(e, employee);
        var (o, n) = Diff(e);
        if (n is not null) RecordAudit("Update", nameof(Employee), e.Id, o, n);
        return await SaveAsync(ct) is { } err ? Result.Failure(err) : Result.Success();
    }

    public async Task<Result<EmployeeDto>> GetEmployeeAsync(long employeeId, CancellationToken ct = default)
    {
        if (!Can(S, PermissionAction.View)) return Forbidden<EmployeeDto>();
        var dto = await Db.Employees.AsNoTracking().Where(e => e.Id == employeeId).Select(ToDto).FirstOrDefaultAsync(ct);
        return dto is null ? Result<EmployeeDto>.Failure(ErrorCodes.NotFound) : Result<EmployeeDto>.Success(dto);
    }

    public async Task<Result<PagedResult<EmployeeDto>>> SearchEmployeesAsync(EmployeeQuery query, CancellationToken ct = default)
    {
        if (!Can(S, PermissionAction.View)) return Forbidden<PagedResult<EmployeeDto>>();
        var page = Math.Max(1, query.Page);
        var size = Math.Clamp(query.PageSize, 1, 200);
        var q = Db.Employees.AsNoTracking().AsQueryable();
        if (query.Status is { } st) q = q.Where(e => e.Status == st);
        if (query.EmploymentType is { } et) q = q.Where(e => e.EmploymentType == et);
        if (query.IsTeacher is { } isTeacher) q = q.Where(e => Db.Teachers.Any(t => t.EmployeeId == e.Id) == isTeacher);
        var text = InputRules.Clean(query.Text);
        if (text.Length > 0)
        {
            var like = LikeContains(text);
            q = q.Where(e => EF.Functions.Like(e.EmployeeNumber, like, "\\") || EF.Functions.Like(e.FullNameAr, like, "\\")
                || (e.FullNameEn != null && EF.Functions.Like(e.FullNameEn, like, "\\"))
                || (e.Phone != null && EF.Functions.Like(e.Phone, like, "\\")) || (e.NationalId != null && EF.Functions.Like(e.NationalId, like, "\\"))
                || EF.Functions.Like(e.JobTitle, like, "\\"));
        }
        var total = await q.CountAsync(ct);
        var items = await q.OrderBy(e => e.EmployeeNumber).ThenBy(e => e.Id).Skip((page - 1) * size).Take(size).Select(ToDto).ToListAsync(ct);
        return Result<PagedResult<EmployeeDto>>.Success(new PagedResult<EmployeeDto>(items, total, page, size));
    }

    private static bool CanChange(EmployeeStatus from, EmployeeStatus to)
    {
        if (from == to) return false;
        // An ended employment can only be reopened (rehire); active/on-leave staff may move to any other status.
        return !EmployeeStatusRules.IsEnded(from) || to == EmployeeStatus.Active;
    }

    public async Task<Result> ChangeEmployeeStatusAsync(long employeeId, EmployeeStatus status, DateOnly date, string? reason, CancellationToken ct = default)
    {
        if (!Can(S, PermissionAction.Edit)) return Forbidden();
        var e = await Db.Employees.FirstOrDefaultAsync(x => x.Id == employeeId, ct);
        if (e is null) return Result.Failure(ErrorCodes.NotFound);
        if (!CanChange(e.Status, status)) return Result.Failure(ErrorCodes.EmployeeInvalidTransition);
        if (date == default) return Result.Failure(ErrorCodes.EmployeeDateRequired);

        await using var tx = await Db.Database.BeginTransactionAsync(ct);
        var teacher = await Db.Teachers.FirstOrDefaultAsync(t => t.EmployeeId == e.Id, ct);
        if (teacher is not null && EmployeeStatusRules.IsEnded(status))
        {
            if (await HasClassCommitmentsAsync(teacher.Id, ct)) return Result.Failure(ErrorCodes.EmployeeHasAssignments);
            teacher.IsActive = false;
        }

        var old = e.Status;
        e.Status = status;
        e.StatusChangedOn = date;
        e.StatusReason = InputRules.CleanOrNull(reason);
        RecordAudit("StatusChange", nameof(Employee), e.Id, Summary(("Status", old)), Summary(("Status", status), ("Date", date), ("Reason", e.StatusReason)));
        if (await SaveAsync(ct) is { } err) return Result.Failure(err);
        await tx.CommitAsync(ct);
        return Result.Success();
    }

    public async Task<Result> DeleteEmployeeAsync(long employeeId, CancellationToken ct = default)
    {
        if (!Can(S, PermissionAction.Delete)) return Forbidden();
        var e = await Db.Employees.FirstOrDefaultAsync(x => x.Id == employeeId, ct);
        if (e is null) return Result.Failure(ErrorCodes.NotFound);
        var teacher = await Db.Teachers.FirstOrDefaultAsync(t => t.EmployeeId == e.Id, ct);
        if (teacher is not null)
        {
            if (await HasClassCommitmentsAsync(teacher.Id, ct)) return Result.Failure(ErrorCodes.EmployeeHasAssignments);
            teacher.IsActive = false;
        }
        RecordAudit("Delete", nameof(Employee), e.Id, oldValues: Summary(("EmployeeNumber", e.EmployeeNumber), ("FullNameAr", e.FullNameAr)));
        Db.Employees.Remove(e);   // soft delete
        return await SaveAsync(ct) is { } err ? Result.Failure(err) : Result.Success();
    }

    private async Task<bool> HasClassCommitmentsAsync(long teacherId, CancellationToken ct) =>
        await Db.TeacherAssignments.AnyAsync(a => a.TeacherId == teacherId, ct) || await Db.SchoolClasses.AnyAsync(c => c.HomeroomTeacherId == teacherId, ct);

    // ------------------------------------------------------------------ qualifications
    public async Task<Result<IReadOnlyList<QualificationDto>>> GetQualificationsAsync(long employeeId, CancellationToken ct = default)
    {
        if (!Can(S, PermissionAction.View)) return Forbidden<IReadOnlyList<QualificationDto>>();
        var list = await Db.EmployeeQualifications.AsNoTracking().Where(q => q.EmployeeId == employeeId).OrderByDescending(q => q.YearAwarded)
            .Select(q => new QualificationDto(q.Id, q.EmployeeId, q.Degree, q.Field, q.Institution, q.YearAwarded, q.Notes, q.Version)).ToListAsync(ct);
        return Result<IReadOnlyList<QualificationDto>>.Success(list);
    }

    private string? ValidateQualification(QualificationDto q)
    {
        if (InputRules.Clean(q.Degree).Length == 0) return ErrorCodes.QualificationDegreeRequired;
        if (q.YearAwarded is { } y && (y < 1950 || y > Today.Year)) return ErrorCodes.QualificationYearInvalid;
        return null;
    }

    public async Task<Result<long>> AddQualificationAsync(QualificationDto qualification, CancellationToken ct = default)
    {
        if (!Can(S, PermissionAction.Edit)) return Forbidden<long>();
        if (ValidateQualification(qualification) is { } bad) return Result<long>.Failure(bad);
        if (!await Db.Employees.AnyAsync(e => e.Id == qualification.EmployeeId, ct)) return Result<long>.Failure(ErrorCodes.NotFound);

        await using var tx = await Db.Database.BeginTransactionAsync(ct);
        var q = new EmployeeQualification { EmployeeId = qualification.EmployeeId, Degree = InputRules.Clean(qualification.Degree),
            Field = InputRules.CleanOrNull(qualification.Field), Institution = InputRules.CleanOrNull(qualification.Institution),
            YearAwarded = qualification.YearAwarded, Notes = InputRules.CleanOrNull(qualification.Notes) };
        Db.EmployeeQualifications.Add(q);
        if (await SaveAsync(ct) is { } err) return Result<long>.Failure(err);
        RecordAudit("AddQualification", nameof(EmployeeQualification), q.Id, newValues: Summary(("EmployeeId", q.EmployeeId), ("Degree", q.Degree), ("Field", q.Field)));
        if (await SaveAsync(ct) is { } err2) return Result<long>.Failure(err2);
        await tx.CommitAsync(ct);
        return Result<long>.Success(q.Id);
    }

    public async Task<Result> UpdateQualificationAsync(QualificationDto qualification, CancellationToken ct = default)
    {
        if (!Can(S, PermissionAction.Edit)) return Forbidden();
        var q = await Db.EmployeeQualifications.FirstOrDefaultAsync(x => x.Id == qualification.Id, ct);
        if (q is null) return Result.Failure(ErrorCodes.NotFound);
        if (ValidateQualification(qualification) is { } bad) return Result.Failure(bad);
        ExpectVersion(q, qualification.Version);
        q.Degree = InputRules.Clean(qualification.Degree);
        q.Field = InputRules.CleanOrNull(qualification.Field);
        q.Institution = InputRules.CleanOrNull(qualification.Institution);
        q.YearAwarded = qualification.YearAwarded;
        q.Notes = InputRules.CleanOrNull(qualification.Notes);
        var (o, n) = Diff(q);
        if (n is not null) RecordAudit("UpdateQualification", nameof(EmployeeQualification), q.Id, o, n);
        return await SaveAsync(ct) is { } err ? Result.Failure(err) : Result.Success();
    }

    public async Task<Result> RemoveQualificationAsync(long qualificationId, CancellationToken ct = default)
    {
        if (!Can(S, PermissionAction.Edit)) return Forbidden();
        var q = await Db.EmployeeQualifications.FirstOrDefaultAsync(x => x.Id == qualificationId, ct);
        if (q is null) return Result.Failure(ErrorCodes.NotFound);
        RecordAudit("RemoveQualification", nameof(EmployeeQualification), q.Id, oldValues: Summary(("EmployeeId", q.EmployeeId), ("Degree", q.Degree)));
        Db.EmployeeQualifications.Remove(q);
        return await SaveAsync(ct) is { } err ? Result.Failure(err) : Result.Success();
    }

    // ------------------------------------------------------------------ teachers
    private async Task<string?> CheckSubjectsAsync(IReadOnlyList<long> subjectIds, CancellationToken ct)
    {
        if (subjectIds.Distinct().Count() != subjectIds.Count) return ErrorCodes.Duplicate;
        var found = await Db.Subjects.CountAsync(s => subjectIds.Contains(s.Id), ct);
        return found == subjectIds.Count ? null : ErrorCodes.NotFound;
    }

    public async Task<Result<long>> CreateTeacherAsync(long employeeId, string? specialization, int? maxWeeklyPeriods, IReadOnlyList<long> subjectIds, CancellationToken ct = default)
    {
        if (!Can(S, PermissionAction.Edit)) return Forbidden<long>();
        var emp = await Db.Employees.AsNoTracking().FirstOrDefaultAsync(e => e.Id == employeeId, ct);
        if (emp is null) return Result<long>.Failure(ErrorCodes.NotFound);
        if (EmployeeStatusRules.IsEnded(emp.Status)) return Result<long>.Failure(ErrorCodes.TeacherNotActive);
        if (await Db.Teachers.AnyAsync(t => t.EmployeeId == employeeId, ct)) return Result<long>.Failure(ErrorCodes.EmployeeAlreadyTeacher);
        if (maxWeeklyPeriods is < 1) return Result<long>.Failure(ErrorCodes.PeriodsInvalid);
        subjectIds ??= Array.Empty<long>();
        if (await CheckSubjectsAsync(subjectIds, ct) is { } bad) return Result<long>.Failure(bad);

        await using var tx = await Db.Database.BeginTransactionAsync(ct);
        var t = new Teacher { EmployeeId = employeeId, Specialization = InputRules.CleanOrNull(specialization), MaxWeeklyPeriods = maxWeeklyPeriods, IsActive = true };
        foreach (var sid in subjectIds) t.Subjects.Add(new TeacherSubject { Teacher = t, SubjectId = sid });
        Db.Teachers.Add(t);
        if (await SaveAsync(ct) is { } err) return Result<long>.Failure(err);
        RecordAudit("Create", nameof(Teacher), t.Id, newValues: Summary(("EmployeeId", employeeId), ("Specialization", t.Specialization), ("Subjects", subjectIds.Count)));
        if (await SaveAsync(ct) is { } err2) return Result<long>.Failure(err2);
        await tx.CommitAsync(ct);
        return Result<long>.Success(t.Id);
    }

    public async Task<Result> UpdateTeacherAsync(TeacherDto teacher, CancellationToken ct = default)
    {
        if (!Can(S, PermissionAction.Edit)) return Forbidden();
        var t = await Db.Teachers.Include(x => x.Subjects).Include(x => x.Employee).FirstOrDefaultAsync(x => x.Id == teacher.Id, ct);
        if (t is null) return Result.Failure(ErrorCodes.NotFound);
        if (teacher.MaxWeeklyPeriods is < 1) return Result.Failure(ErrorCodes.PeriodsInvalid);
        var subjectIds = teacher.SubjectIds ?? Array.Empty<long>();
        if (await CheckSubjectsAsync(subjectIds, ct) is { } bad) return Result.Failure(bad);

        if (!teacher.IsActive && t.IsActive && await HasClassCommitmentsAsync(t.Id, ct)) return Result.Failure(ErrorCodes.EmployeeHasAssignments);
        if (teacher.IsActive && !t.IsActive && EmployeeStatusRules.IsEnded(t.Employee.Status)) return Result.Failure(ErrorCodes.TeacherNotActive);

        var removed = t.Subjects.Select(s => s.SubjectId).Except(subjectIds).ToList();
        if (removed.Count > 0 && await Db.TeacherAssignments.AnyAsync(a => a.TeacherId == t.Id && removed.Contains(a.SubjectId), ct))
            return Result.Failure(ErrorCodes.InUse);
        if (teacher.MaxWeeklyPeriods is { } max && await AssignedPeriodsAsync(t.Id, null, ct) > max) return Result.Failure(ErrorCodes.TeacherOverloaded);

        ExpectVersion(t, teacher.Version);
        t.Specialization = InputRules.CleanOrNull(teacher.Specialization);
        t.MaxWeeklyPeriods = teacher.MaxWeeklyPeriods;
        t.IsActive = teacher.IsActive;
        Db.TeacherSubjects.RemoveRange(t.Subjects.Where(s => removed.Contains(s.SubjectId)));
        foreach (var sid in subjectIds.Except(t.Subjects.Select(s => s.SubjectId))) t.Subjects.Add(new TeacherSubject { TeacherId = t.Id, SubjectId = sid });

        var (o, n) = Diff(t);
        RecordAudit("Update", nameof(Teacher), t.Id, o, n, $"subjects: {string.Join(',', subjectIds)}");
        return await SaveAsync(ct) is { } err ? Result.Failure(err) : Result.Success();
    }

    public async Task<Result<IReadOnlyList<TeacherDto>>> GetTeachersAsync(bool activeOnly = true, CancellationToken ct = default)
    {
        if (!Can(S, PermissionAction.View) && !Can(A, PermissionAction.View)) return Forbidden<IReadOnlyList<TeacherDto>>();
        var q = Db.Teachers.AsNoTracking().AsQueryable();
        if (activeOnly) q = q.Where(t => t.IsActive);
        var rows = await q.OrderBy(t => t.Employee.FullNameAr)
            .Select(t => new { t.Id, t.EmployeeId, t.Employee.EmployeeNumber, t.Employee.FullNameAr, t.Specialization, t.MaxWeeklyPeriods, t.IsActive, t.Version,
                SubjectIds = t.Subjects.Select(s => s.SubjectId).ToList() }).ToListAsync(ct);

        var load = await (from a in Db.TeacherAssignments.AsNoTracking().Where(a => a.SchoolClass.AcademicYear.IsCurrent)
                          join gs in Db.GradeSubjects.AsNoTracking() on new { a.SchoolClass.GradeId, a.SubjectId } equals new { gs.GradeId, gs.SubjectId }
                          select new { a.TeacherId, gs.WeeklyPeriods }).ToListAsync(ct);
        var perTeacher = load.GroupBy(x => x.TeacherId).ToDictionary(g => g.Key, g => g.Sum(x => x.WeeklyPeriods));

        var list = rows.Select(r => new TeacherDto(r.Id, r.EmployeeId, r.EmployeeNumber, r.FullNameAr, r.Specialization, r.MaxWeeklyPeriods,
            r.IsActive, r.SubjectIds, perTeacher.GetValueOrDefault(r.Id), r.Version)).ToList();
        return Result<IReadOnlyList<TeacherDto>>.Success(list);
    }

    /// <summary>Weekly periods the teacher already has. yearId null = the current academic year.</summary>
    private async Task<int> AssignedPeriodsAsync(long teacherId, long? yearId, CancellationToken ct)
    {
        var q = Db.TeacherAssignments.AsNoTracking().Where(a => a.TeacherId == teacherId);
        q = yearId is { } y ? q.Where(a => a.SchoolClass.AcademicYearId == y) : q.Where(a => a.SchoolClass.AcademicYear.IsCurrent);
        var periods = await (from a in q
                             join gs in Db.GradeSubjects.AsNoTracking() on new { a.SchoolClass.GradeId, a.SubjectId } equals new { gs.GradeId, gs.SubjectId }
                             select gs.WeeklyPeriods).ToListAsync(ct);
        return periods.Sum();
    }

    // ------------------------------------------------------------------ assignments
    public async Task<Result<long>> AssignAsync(long teacherId, long classId, long subjectId, CancellationToken ct = default)
    {
        if (!Can(A, PermissionAction.Edit)) return Forbidden<long>();
        var teacher = await Db.Teachers.Include(t => t.Employee).Include(t => t.Subjects).FirstOrDefaultAsync(t => t.Id == teacherId, ct);
        if (teacher is null) return Result<long>.Failure(ErrorCodes.NotFound);
        if (!teacher.IsActive || teacher.Employee.Status != EmployeeStatus.Active) return Result<long>.Failure(ErrorCodes.TeacherNotActive);
        var cls = await Db.SchoolClasses.AsNoTracking().FirstOrDefaultAsync(c => c.Id == classId, ct);
        if (cls is null) return Result<long>.Failure(ErrorCodes.NotFound);
        var subject = await Db.Subjects.AsNoTracking().FirstOrDefaultAsync(s => s.Id == subjectId, ct);
        if (subject is null || !subject.IsActive) return Result<long>.Failure(ErrorCodes.NotFound);

        var gradeSubject = await Db.GradeSubjects.AsNoTracking().FirstOrDefaultAsync(g => g.GradeId == cls.GradeId && g.SubjectId == subjectId, ct);
        if (gradeSubject is null) return Result<long>.Failure(ErrorCodes.TeacherSubjectNotInGrade);

        var requireQualification = !string.Equals(await _settings.GetAsync(SettingKeys.RequireTeacherQualification, "true", ct), "false", StringComparison.OrdinalIgnoreCase);
        if (requireQualification && teacher.Subjects.All(s => s.SubjectId != subjectId)) return Result<long>.Failure(ErrorCodes.TeacherNotQualified);

        if (await Db.TeacherAssignments.AnyAsync(a => a.SchoolClassId == classId && a.SubjectId == subjectId, ct)) return Result<long>.Failure(ErrorCodes.AssignmentExists);
        if (teacher.MaxWeeklyPeriods is { } max && await AssignedPeriodsAsync(teacherId, cls.AcademicYearId, ct) + gradeSubject.WeeklyPeriods > max)
            return Result<long>.Failure(ErrorCodes.TeacherOverloaded);

        await using var tx = await Db.Database.BeginTransactionAsync(ct);
        var a = new TeacherAssignment { TeacherId = teacherId, SchoolClassId = classId, SubjectId = subjectId };
        Db.TeacherAssignments.Add(a);
        if (await SaveAsync(ct) is { } err) return Result<long>.Failure(err);
        RecordAudit("Assign", nameof(TeacherAssignment), a.Id, newValues: Summary(("TeacherId", teacherId), ("ClassId", classId), ("SubjectId", subjectId)));
        if (await SaveAsync(ct) is { } err2) return Result<long>.Failure(err2);
        await tx.CommitAsync(ct);
        return Result<long>.Success(a.Id);
    }

    public async Task<Result> UnassignAsync(long assignmentId, CancellationToken ct = default)
    {
        if (!Can(A, PermissionAction.Edit)) return Forbidden();
        var a = await Db.TeacherAssignments.FirstOrDefaultAsync(x => x.Id == assignmentId, ct);
        if (a is null) return Result.Failure(ErrorCodes.NotFound);
        RecordAudit("Unassign", nameof(TeacherAssignment), a.Id, oldValues: Summary(("TeacherId", a.TeacherId), ("ClassId", a.SchoolClassId), ("SubjectId", a.SubjectId)));
        Db.TeacherAssignments.Remove(a);
        return await SaveAsync(ct) is { } err ? Result.Failure(err) : Result.Success();
    }

    private IQueryable<AssignmentDto> AssignmentQuery(IQueryable<TeacherAssignment> source) =>
        from a in source.AsNoTracking()
        join gs in Db.GradeSubjects.AsNoTracking() on new { a.SchoolClass.GradeId, a.SubjectId } equals new { gs.GradeId, gs.SubjectId } into gj
        from gs in gj.DefaultIfEmpty()
        orderby a.SchoolClass.Name, a.Subject.NameAr
        select new AssignmentDto(a.Id, a.TeacherId, a.Teacher.Employee.FullNameAr, a.SchoolClassId, a.SchoolClass.Name,
            a.SchoolClass.Grade.NameAr, a.SubjectId, a.Subject.NameAr, gs == null ? 0 : gs.WeeklyPeriods);

    public async Task<Result<IReadOnlyList<AssignmentDto>>> GetAssignmentsByClassAsync(long classId, CancellationToken ct = default)
    {
        if (!Can(A, PermissionAction.View)) return Forbidden<IReadOnlyList<AssignmentDto>>();
        var list = await AssignmentQuery(Db.TeacherAssignments.Where(a => a.SchoolClassId == classId)).ToListAsync(ct);
        return Result<IReadOnlyList<AssignmentDto>>.Success(list);
    }

    public async Task<Result<IReadOnlyList<AssignmentDto>>> GetAssignmentsByTeacherAsync(long teacherId, long? yearId = null, CancellationToken ct = default)
    {
        if (!Can(A, PermissionAction.View)) return Forbidden<IReadOnlyList<AssignmentDto>>();
        var src = Db.TeacherAssignments.Where(a => a.TeacherId == teacherId);
        src = yearId is { } y ? src.Where(a => a.SchoolClass.AcademicYearId == y) : src.Where(a => a.SchoolClass.AcademicYear.IsCurrent);
        return Result<IReadOnlyList<AssignmentDto>>.Success(await AssignmentQuery(src).ToListAsync(ct));
    }
}
