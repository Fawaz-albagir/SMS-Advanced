using Microsoft.EntityFrameworkCore;
using SMS.Application.Abstractions;
using SMS.Application.Common;
using SMS.Application.Security;
using SMS.Application.Students;
using SMS.Domain.Security;
using SMS.Domain.Students;
using SMS.Shared;

namespace SMS.Persistence.Services;

public sealed class EnrollmentService : ServiceBase, IEnrollmentService
{
    public EnrollmentService(AppDbContext db, ICurrentUser current, IAuditService audit, IClock clock)
        : base(db, current, audit, clock) { }

    public async Task<Result<long>> EnrollAsync(long studentId, long classId, DateOnly date, CancellationToken ct = default)
    {
        if (!Can(Modules.Students, PermissionAction.Edit)) return Forbidden<long>();
        if (date == default) return Result<long>.Failure(ErrorCodes.StudentDateRequired);

        var student = await Db.Students.FirstOrDefaultAsync(s => s.Id == studentId, ct);
        if (student is null) return Result<long>.Failure(ErrorCodes.NotFound);
        if (student.Status != StudentStatus.Active) return Result<long>.Failure(ErrorCodes.StudentNotActive);
        var cls = await Db.SchoolClasses.FirstOrDefaultAsync(c => c.Id == classId, ct);
        if (cls is null) return Result<long>.Failure(ErrorCodes.NotFound);

        if (await Db.Enrollments.AnyAsync(e => e.StudentId == studentId && e.AcademicYearId == cls.AcademicYearId && e.Status == EnrollmentStatus.Active, ct))
            return Result<long>.Failure(ErrorCodes.EnrollmentAlreadyEnrolled);
        if (await Placement.CheckCapacityAsync(Db, cls, 1, ct) is { } full) return Result<long>.Failure(full);

        await using var tx = await Db.Database.BeginTransactionAsync(ct);
        var enrollment = new Enrollment { StudentId = studentId, AcademicYearId = cls.AcademicYearId, SchoolClassId = cls.Id, EnrolledOn = date, Status = EnrollmentStatus.Active };
        Db.Enrollments.Add(enrollment);
        if (await SaveAsync(ct) is { } err) return Result<long>.Failure(err);
        RecordAudit("Enroll", nameof(Enrollment), enrollment.Id, newValues: Summary(("StudentId", studentId), ("ClassId", classId), ("YearId", cls.AcademicYearId)));
        if (await SaveAsync(ct) is { } err2) return Result<long>.Failure(err2);
        await tx.CommitAsync(ct);
        return Result<long>.Success(enrollment.Id);
    }

    public async Task<Result> ChangeClassAsync(long studentId, long newClassId, DateOnly date, string? reason, bool allowDifferentGrade = false, CancellationToken ct = default)
    {
        if (!Can(Modules.Students, PermissionAction.Edit)) return Forbidden();
        if (date == default) return Result.Failure(ErrorCodes.StudentDateRequired);

        var student = await Db.Students.FirstOrDefaultAsync(s => s.Id == studentId, ct);
        if (student is null) return Result.Failure(ErrorCodes.NotFound);
        if (student.Status != StudentStatus.Active) return Result.Failure(ErrorCodes.StudentNotActive);
        var target = await Db.SchoolClasses.FirstOrDefaultAsync(c => c.Id == newClassId, ct);
        if (target is null) return Result.Failure(ErrorCodes.NotFound);

        var current = await Db.Enrollments.Include(e => e.SchoolClass)
            .FirstOrDefaultAsync(e => e.StudentId == studentId && e.AcademicYearId == target.AcademicYearId && e.Status == EnrollmentStatus.Active, ct);
        if (current is null) return Result.Failure(ErrorCodes.EnrollmentNotEnrolled);
        if (current.SchoolClassId == newClassId) return Result.Failure(ErrorCodes.EnrollmentSameClass);
        if (current.SchoolClass.GradeId != target.GradeId && !allowDifferentGrade) return Result.Failure(ErrorCodes.EnrollmentGradeMismatch);
        if (date < current.EnrolledOn) return Result.Failure(ErrorCodes.StudentDateRequired);
        if (await Placement.CheckCapacityAsync(Db, target, 1, ct) is { } full) return Result.Failure(full);

        await using var tx = await Db.Database.BeginTransactionAsync(ct);
        var fromClassId = current.SchoolClassId;
        // Close the old row first: the database allows only one ACTIVE enrollment per student per year.
        current.Status = EnrollmentStatus.ChangedClass;
        current.EndedOn = date;
        current.EndReason = InputRules.CleanOrNull(reason);
        if (await SaveAsync(ct) is { } err) return Result.Failure(err);

        Db.Enrollments.Add(new Enrollment { StudentId = studentId, AcademicYearId = target.AcademicYearId, SchoolClassId = target.Id, EnrolledOn = date, Status = EnrollmentStatus.Active });
        Db.StudentTransfers.Add(new StudentTransfer { StudentId = studentId, Type = TransferType.Internal, Date = date, FromClassId = fromClassId, ToClassId = target.Id, Reason = InputRules.CleanOrNull(reason) });
        RecordAudit("ChangeClass", nameof(Enrollment), studentId, oldValues: Summary(("ClassId", fromClassId)), newValues: Summary(("ClassId", target.Id), ("Date", date)), details: InputRules.CleanOrNull(reason));
        if (await SaveAsync(ct) is { } err2) return Result.Failure(err2);
        await tx.CommitAsync(ct);
        return Result.Success();
    }

    public async Task<Result<IReadOnlyList<EnrollmentDto>>> GetStudentEnrollmentsAsync(long studentId, CancellationToken ct = default)
    {
        if (!Can(Modules.Students, PermissionAction.View)) return Forbidden<IReadOnlyList<EnrollmentDto>>();
        var list = await Db.Enrollments.AsNoTracking().Where(e => e.StudentId == studentId).OrderByDescending(e => e.EnrolledOn).ThenByDescending(e => e.Id)
            .Select(e => new EnrollmentDto(e.Id, e.StudentId, e.AcademicYearId, e.SchoolClassId, e.SchoolClass.Name, e.SchoolClass.Grade.NameAr,
                e.SchoolClass.Grade.NameEn, e.EnrolledOn, e.EndedOn, e.Status, e.Outcome, e.EndReason)).ToListAsync(ct);
        return Result<IReadOnlyList<EnrollmentDto>>.Success(list);
    }

    public async Task<Result<IReadOnlyList<RosterItem>>> GetClassRosterAsync(long classId, CancellationToken ct = default)
    {
        if (!Can(Modules.Students, PermissionAction.View)) return Forbidden<IReadOnlyList<RosterItem>>();
        var list = await Db.Enrollments.AsNoTracking().Where(e => e.SchoolClassId == classId && e.Status == EnrollmentStatus.Active)
            .OrderBy(e => e.Student.FullNameAr)
            .Select(e => new RosterItem(e.StudentId, e.Student.StudentNumber, e.Student.FullNameAr, e.Student.FullNameEn, e.Student.Gender, e.EnrolledOn)).ToListAsync(ct);
        return Result<IReadOnlyList<RosterItem>>.Success(list);
    }

    // ------------------------------------------------------------------ promotion
    private async Task<string?> CheckYearsAsync(long fromYearId, long toYearId, CancellationToken ct)
    {
        var years = await Db.AcademicYears.AsNoTracking().Where(y => y.Id == fromYearId || y.Id == toYearId).ToListAsync(ct);
        var from = years.FirstOrDefault(y => y.Id == fromYearId);
        var to = years.FirstOrDefault(y => y.Id == toYearId);
        if (from is null || to is null) return ErrorCodes.NotFound;
        return to.StartDate <= from.StartDate ? ErrorCodes.PromotionYearOrder : null;
    }

    public async Task<Result<IReadOnlyList<PromotionCandidate>>> GetPromotionCandidatesAsync(long fromYearId, long toYearId, long? classId = null, CancellationToken ct = default)
    {
        if (!Can(Modules.Academics, PermissionAction.Approve)) return Forbidden<IReadOnlyList<PromotionCandidate>>();
        if (await CheckYearsAsync(fromYearId, toYearId, ct) is { } bad) return Result<IReadOnlyList<PromotionCandidate>>.Failure(bad);

        var targets = (await Db.SchoolClasses.AsNoTracking().Where(c => c.AcademicYearId == toYearId).Select(c => new { c.Id, c.GradeId, c.Name }).ToListAsync(ct))
            .GroupBy(c => (c.GradeId, c.Name)).ToDictionary(g => g.Key, g => g.First().Id);

        var q = Db.Enrollments.AsNoTracking().Where(e => e.AcademicYearId == fromYearId && e.Status == EnrollmentStatus.Active && e.Student.Status == StudentStatus.Active);
        if (classId is not null) q = q.Where(e => e.SchoolClassId == classId);
        var rows = await q.OrderBy(e => e.SchoolClass.Grade.SortOrder).ThenBy(e => e.SchoolClass.Name).ThenBy(e => e.Student.FullNameAr)
            .Select(e => new { e.StudentId, e.Student.StudentNumber, e.Student.FullNameAr, e.SchoolClassId, ClassName = e.SchoolClass.Name,
                e.SchoolClass.GradeId, GradeNameAr = e.SchoolClass.Grade.NameAr, e.SchoolClass.Grade.NextGradeId }).ToListAsync(ct);

        var list = rows.Select(r =>
        {
            var finalGrade = r.NextGradeId is null;
            long? suggested = !finalGrade && targets.TryGetValue((r.NextGradeId!.Value, r.ClassName), out var id) ? id : null;
            return new PromotionCandidate(r.StudentId, r.StudentNumber, r.FullNameAr, r.SchoolClassId, r.ClassName, r.GradeId, r.GradeNameAr,
                finalGrade ? EnrollmentOutcome.Graduated : EnrollmentOutcome.Promoted, suggested);
        }).ToList();
        return Result<IReadOnlyList<PromotionCandidate>>.Success(list);
    }

    public async Task<Result<int>> PromoteAsync(PromotionRequest request, CancellationToken ct = default)
    {
        if (!Can(Modules.Academics, PermissionAction.Approve)) return Forbidden<int>();
        if (request.Items is null || request.Items.Count == 0) return Result<int>.Failure(ErrorCodes.PromotionNoItems);
        if (request.EffectiveDate == default) return Result<int>.Failure(ErrorCodes.StudentDateRequired);
        if (await CheckYearsAsync(request.FromYearId, request.ToYearId, ct) is { } bad) return Result<int>.Failure(bad);

        var ids = request.Items.Select(i => i.StudentId).ToList();
        if (ids.Distinct().Count() != ids.Count) return Result<int>.Failure(ErrorCodes.Duplicate);

        var enrollments = await Db.Enrollments.Include(e => e.SchoolClass).Include(e => e.Student)
            .Where(e => e.AcademicYearId == request.FromYearId && e.Status == EnrollmentStatus.Active && ids.Contains(e.StudentId)).ToListAsync(ct);
        var byStudent = enrollments.ToDictionary(e => e.StudentId);

        var gradeNext = await Db.Grades.AsNoTracking().ToDictionaryAsync(g => g.Id, g => g.NextGradeId, ct);
        var targetIds = request.Items.Where(i => i.TargetClassId is not null).Select(i => i.TargetClassId!.Value).Distinct().ToList();
        var targets = await Db.SchoolClasses.Include(c => c.Classroom).Where(c => targetIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, ct);
        var alreadyInNewYear = (await Db.Enrollments.AsNoTracking()
            .Where(e => e.AcademicYearId == request.ToYearId && e.Status == EnrollmentStatus.Active && ids.Contains(e.StudentId)).Select(e => e.StudentId).ToListAsync(ct)).ToHashSet();

        // ---- validate everything first: all-or-nothing
        var planned = new Dictionary<long, int>();   // target class -> students being added
        Result<int> Fail(string code, Enrollment? e) => Result<int>.Failure(code, e?.Student.StudentNumber);

        foreach (var item in request.Items)
        {
            if (!byStudent.TryGetValue(item.StudentId, out var en)) return Result<int>.Failure(ErrorCodes.EnrollmentNotEnrolled, $"student id {item.StudentId}");
            var grade = en.SchoolClass.GradeId;
            var next = gradeNext.TryGetValue(grade, out var nx) ? nx : null;

            switch (item.Outcome)
            {
                case EnrollmentOutcome.Graduated:
                    if (next is not null) return Fail(ErrorCodes.PromotionNotFinalGrade, en);
                    break;

                case EnrollmentOutcome.Promoted or EnrollmentOutcome.Repeated:
                    if (item.TargetClassId is null) return Fail(ErrorCodes.PromotionTargetRequired, en);
                    if (!targets.TryGetValue(item.TargetClassId.Value, out var target)) return Fail(ErrorCodes.NotFound, en);
                    if (target.AcademicYearId != request.ToYearId) return Fail(ErrorCodes.PromotionTargetYearMismatch, en);
                    var expectedGrade = item.Outcome == EnrollmentOutcome.Promoted ? next : grade;
                    if (expectedGrade is null || target.GradeId != expectedGrade) return Fail(ErrorCodes.PromotionTargetGradeMismatch, en);
                    if (alreadyInNewYear.Contains(item.StudentId)) return Fail(ErrorCodes.EnrollmentAlreadyEnrolled, en);
                    planned[target.Id] = planned.GetValueOrDefault(target.Id) + 1;
                    break;

                default:
                    return Fail(ErrorCodes.PromotionTargetRequired, en);
            }
        }

        foreach (var (classId, adding) in planned)
            if (await Placement.CheckCapacityAsync(Db, targets[classId], adding, ct) is { } full)
                return Result<int>.Failure(full, targets[classId].Name);

        // ---- apply
        await using var tx = await Db.Database.BeginTransactionAsync(ct);
        int promoted = 0, repeated = 0, graduated = 0;
        foreach (var item in request.Items)
        {
            var en = byStudent[item.StudentId];
            en.Status = EnrollmentStatus.Completed;
            en.Outcome = item.Outcome;
            en.EndedOn = request.EffectiveDate;

            if (item.Outcome == EnrollmentOutcome.Graduated)
            {
                en.Student.Status = StudentStatus.Graduated;
                en.Student.StatusChangedOn = request.EffectiveDate;
                en.Student.StatusReason = null;
                graduated++;
            }
            else
            {
                Db.Enrollments.Add(new Enrollment { StudentId = item.StudentId, AcademicYearId = request.ToYearId, SchoolClassId = item.TargetClassId!.Value,
                    EnrolledOn = request.EffectiveDate, Status = EnrollmentStatus.Active });
                if (item.Outcome == EnrollmentOutcome.Promoted) promoted++; else repeated++;
            }
        }
        RecordAudit("Promote", nameof(Enrollment), request.ToYearId,
            newValues: Summary(("FromYearId", request.FromYearId), ("ToYearId", request.ToYearId), ("Promoted", promoted), ("Repeated", repeated), ("Graduated", graduated)),
            details: $"{request.Items.Count} students");
        if (await SaveAsync(ct) is { } err) return Result<int>.Failure(err);
        await tx.CommitAsync(ct);
        return Result<int>.Success(request.Items.Count);
    }
}
