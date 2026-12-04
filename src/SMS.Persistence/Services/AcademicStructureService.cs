using Microsoft.EntityFrameworkCore;
using SMS.Application.Abstractions;
using SMS.Application.Academics;
using SMS.Application.Common;
using SMS.Application.Security;
using SMS.Domain.Academics;
using SMS.Domain.Security;
using SMS.Domain.Students;
using SMS.Shared;

namespace SMS.Persistence.Services;

public sealed class AcademicStructureService : ServiceBase, IAcademicStructureService
{
    private const string M = Modules.Academics;

    public AcademicStructureService(AppDbContext db, ICurrentUser current, IAuditService audit, IClock clock)
        : base(db, current, audit, clock) { }

    private static Result<IReadOnlyList<T>> Ok<T>(List<T> list) => Result<IReadOnlyList<T>>.Success(list);

    // ------------------------------------------------------------------ years
    public async Task<Result<IReadOnlyList<YearDto>>> GetYearsAsync(CancellationToken ct = default)
    {
        if (!Can(M, PermissionAction.View)) return Forbidden<IReadOnlyList<YearDto>>();
        return Ok(await Db.AcademicYears.AsNoTracking().OrderByDescending(y => y.StartDate)
            .Select(y => new YearDto(y.Id, y.Name, y.StartDate, y.EndDate, y.IsCurrent, y.Version)).ToListAsync(ct));
    }

    private async Task<string?> ValidateYearAsync(YearDto y, long? selfId, CancellationToken ct)
    {
        if (InputRules.Clean(y.Name).Length == 0) return ErrorCodes.YearNameRequired;
        if (y.EndDate <= y.StartDate) return ErrorCodes.YearDatesInvalid;
        var overlaps = await Db.AcademicYears.AnyAsync(o => o.Id != (selfId ?? 0) && o.StartDate <= y.EndDate && o.EndDate >= y.StartDate, ct);
        return overlaps ? ErrorCodes.YearOverlap : null;
    }

    public async Task<Result<long>> CreateYearAsync(YearDto year, CancellationToken ct = default)
    {
        if (!Can(M, PermissionAction.Create)) return Forbidden<long>();
        if (await ValidateYearAsync(year, null, ct) is { } bad) return Result<long>.Failure(bad);
        var name = InputRules.Clean(year.Name);
        if (await Db.AcademicYears.IgnoreQueryFilters().AnyAsync(y => y.Name == name, ct)) return Result<long>.Failure(ErrorCodes.Duplicate);

        await using var tx = await Db.Database.BeginTransactionAsync(ct);
        var e = new AcademicYear { Name = name, StartDate = year.StartDate, EndDate = year.EndDate, IsCurrent = false };
        Db.AcademicYears.Add(e);
        if (await SaveAsync(ct) is { } err) return Result<long>.Failure(err);
        RecordAudit("Create", nameof(AcademicYear), e.Id, newValues: Summary(("Name", e.Name), ("Start", e.StartDate), ("End", e.EndDate)));
        if (await SaveAsync(ct) is { } err2) return Result<long>.Failure(err2);
        await tx.CommitAsync(ct);
        return Result<long>.Success(e.Id);
    }

    public async Task<Result> UpdateYearAsync(YearDto year, CancellationToken ct = default)
    {
        if (!Can(M, PermissionAction.Edit)) return Forbidden();
        var e = await Db.AcademicYears.FirstOrDefaultAsync(y => y.Id == year.Id, ct);
        if (e is null) return Result.Failure(ErrorCodes.NotFound);
        if (await ValidateYearAsync(year, e.Id, ct) is { } bad) return Result.Failure(bad);
        if (await Db.AcademicTerms.AnyAsync(t => t.AcademicYearId == e.Id && (t.StartDate < year.StartDate || t.EndDate > year.EndDate), ct))
            return Result.Failure(ErrorCodes.TermOutsideYear);

        ExpectVersion(e, year.Version);
        e.Name = InputRules.Clean(year.Name);
        e.StartDate = year.StartDate;
        e.EndDate = year.EndDate;
        var (o, n) = Diff(e);
        if (n is not null) RecordAudit("Update", nameof(AcademicYear), e.Id, o, n);
        return await FinishAsync(ct);
    }

    public async Task<Result> SetCurrentYearAsync(long yearId, CancellationToken ct = default)
    {
        if (!Can(M, PermissionAction.Approve)) return Forbidden();
        var target = await Db.AcademicYears.FirstOrDefaultAsync(y => y.Id == yearId, ct);
        if (target is null) return Result.Failure(ErrorCodes.NotFound);
        if (target.IsCurrent) return Result.Success();

        await using var tx = await Db.Database.BeginTransactionAsync(ct);
        // Clear first: the unique index allows only one current year at any moment.
        var previous = await Db.AcademicYears.Where(y => y.IsCurrent).ToListAsync(ct);
        foreach (var p in previous) p.IsCurrent = false;
        if (await SaveAsync(ct) is { } err) return Result.Failure(err);
        target.IsCurrent = true;
        RecordAudit("SetCurrentYear", nameof(AcademicYear), target.Id, newValues: Summary(("Name", target.Name)),
            details: previous.Count > 0 ? $"Previous current year: {string.Join(", ", previous.Select(p => p.Name))}" : null);
        if (await SaveAsync(ct) is { } err2) return Result.Failure(err2);
        await tx.CommitAsync(ct);
        return Result.Success();
    }

    // ------------------------------------------------------------------ terms
    public async Task<Result<IReadOnlyList<TermDto>>> GetTermsAsync(long yearId, CancellationToken ct = default)
    {
        if (!Can(M, PermissionAction.View)) return Forbidden<IReadOnlyList<TermDto>>();
        return Ok(await Db.AcademicTerms.AsNoTracking().Where(t => t.AcademicYearId == yearId).OrderBy(t => t.StartDate)
            .Select(t => new TermDto(t.Id, t.AcademicYearId, t.Name, t.StartDate, t.EndDate, t.SortOrder, t.Version)).ToListAsync(ct));
    }

    private async Task<string?> ValidateTermAsync(TermDto t, long? selfId, CancellationToken ct)
    {
        if (InputRules.Clean(t.Name).Length == 0) return ErrorCodes.NameRequired;
        if (t.EndDate <= t.StartDate) return ErrorCodes.TermDatesInvalid;
        var year = await Db.AcademicYears.AsNoTracking().FirstOrDefaultAsync(y => y.Id == t.AcademicYearId, ct);
        if (year is null) return ErrorCodes.NotFound;
        if (t.StartDate < year.StartDate || t.EndDate > year.EndDate) return ErrorCodes.TermOutsideYear;
        var overlaps = await Db.AcademicTerms.AnyAsync(o => o.AcademicYearId == t.AcademicYearId && o.Id != (selfId ?? 0)
            && o.StartDate <= t.EndDate && o.EndDate >= t.StartDate, ct);
        return overlaps ? ErrorCodes.TermOverlap : null;
    }

    public async Task<Result<long>> CreateTermAsync(TermDto term, CancellationToken ct = default)
    {
        if (!Can(M, PermissionAction.Create)) return Forbidden<long>();
        if (await ValidateTermAsync(term, null, ct) is { } bad) return Result<long>.Failure(bad);
        var e = new AcademicTerm { AcademicYearId = term.AcademicYearId, Name = InputRules.Clean(term.Name), StartDate = term.StartDate, EndDate = term.EndDate, SortOrder = term.SortOrder };
        return await CreateAsync(e, nameof(AcademicTerm), Summary(("Name", e.Name), ("Start", e.StartDate), ("End", e.EndDate)), ct);
    }

    public async Task<Result> UpdateTermAsync(TermDto term, CancellationToken ct = default)
    {
        if (!Can(M, PermissionAction.Edit)) return Forbidden();
        var e = await Db.AcademicTerms.FirstOrDefaultAsync(t => t.Id == term.Id, ct);
        if (e is null) return Result.Failure(ErrorCodes.NotFound);
        if (await ValidateTermAsync(term with { AcademicYearId = e.AcademicYearId }, e.Id, ct) is { } bad) return Result.Failure(bad);
        ExpectVersion(e, term.Version);
        e.Name = InputRules.Clean(term.Name);
        e.StartDate = term.StartDate;
        e.EndDate = term.EndDate;
        e.SortOrder = term.SortOrder;
        var (o, n) = Diff(e);
        if (n is not null) RecordAudit("Update", nameof(AcademicTerm), e.Id, o, n);
        return await FinishAsync(ct);
    }

    public async Task<Result> DeleteTermAsync(long termId, CancellationToken ct = default)
    {
        if (!Can(M, PermissionAction.Delete)) return Forbidden();
        var e = await Db.AcademicTerms.FirstOrDefaultAsync(t => t.Id == termId, ct);
        if (e is null) return Result.Failure(ErrorCodes.NotFound);
        RecordAudit("Delete", nameof(AcademicTerm), e.Id, oldValues: Summary(("Name", e.Name)));
        Db.AcademicTerms.Remove(e);
        return await FinishAsync(ct);
    }

    // ------------------------------------------------------------------ stages
    public async Task<Result<IReadOnlyList<StageDto>>> GetStagesAsync(CancellationToken ct = default)
    {
        if (!Can(M, PermissionAction.View)) return Forbidden<IReadOnlyList<StageDto>>();
        return Ok(await Db.EducationalStages.AsNoTracking().OrderBy(s => s.SortOrder).ThenBy(s => s.NameAr)
            .Select(s => new StageDto(s.Id, s.NameAr, s.NameEn, s.SortOrder, s.IsActive, s.Version)).ToListAsync(ct));
    }

    public async Task<Result<long>> CreateStageAsync(StageDto stage, CancellationToken ct = default)
    {
        if (!Can(M, PermissionAction.Create)) return Forbidden<long>();
        var nameAr = InputRules.Clean(stage.NameAr);
        if (nameAr.Length == 0) return Result<long>.Failure(ErrorCodes.NameRequired);
        if (await Db.EducationalStages.AnyAsync(s => s.NameAr == nameAr, ct)) return Result<long>.Failure(ErrorCodes.Duplicate);
        var e = new EducationalStage { NameAr = nameAr, NameEn = InputRules.Clean(stage.NameEn), SortOrder = stage.SortOrder, IsActive = stage.IsActive };
        return await CreateAsync(e, nameof(EducationalStage), Summary(("NameAr", e.NameAr), ("NameEn", e.NameEn)), ct);
    }

    public async Task<Result> UpdateStageAsync(StageDto stage, CancellationToken ct = default)
    {
        if (!Can(M, PermissionAction.Edit)) return Forbidden();
        var e = await Db.EducationalStages.FirstOrDefaultAsync(s => s.Id == stage.Id, ct);
        if (e is null) return Result.Failure(ErrorCodes.NotFound);
        var nameAr = InputRules.Clean(stage.NameAr);
        if (nameAr.Length == 0) return Result.Failure(ErrorCodes.NameRequired);
        if (await Db.EducationalStages.AnyAsync(s => s.NameAr == nameAr && s.Id != e.Id, ct)) return Result.Failure(ErrorCodes.Duplicate);
        ExpectVersion(e, stage.Version);
        e.NameAr = nameAr;
        e.NameEn = InputRules.Clean(stage.NameEn);
        e.SortOrder = stage.SortOrder;
        e.IsActive = stage.IsActive;
        var (o, n) = Diff(e);
        if (n is not null) RecordAudit("Update", nameof(EducationalStage), e.Id, o, n);
        return await FinishAsync(ct);
    }

    public async Task<Result> DeleteStageAsync(long stageId, CancellationToken ct = default)
    {
        if (!Can(M, PermissionAction.Delete)) return Forbidden();
        var e = await Db.EducationalStages.FirstOrDefaultAsync(s => s.Id == stageId, ct);
        if (e is null) return Result.Failure(ErrorCodes.NotFound);
        if (await Db.Grades.AnyAsync(g => g.EducationalStageId == stageId, ct)) return Result.Failure(ErrorCodes.InUse);
        RecordAudit("Delete", nameof(EducationalStage), e.Id, oldValues: Summary(("NameAr", e.NameAr)));
        Db.EducationalStages.Remove(e);
        return await FinishAsync(ct);
    }

    // ------------------------------------------------------------------ grades
    public async Task<Result<IReadOnlyList<GradeDto>>> GetGradesAsync(long? stageId = null, CancellationToken ct = default)
    {
        if (!Can(M, PermissionAction.View)) return Forbidden<IReadOnlyList<GradeDto>>();
        var q = Db.Grades.AsNoTracking().AsQueryable();
        if (stageId is not null) q = q.Where(g => g.EducationalStageId == stageId);
        return Ok(await q.OrderBy(g => g.Stage.SortOrder).ThenBy(g => g.SortOrder).ThenBy(g => g.NameAr)
            .Select(g => new GradeDto(g.Id, g.EducationalStageId, g.NameAr, g.NameEn, g.SortOrder, g.NextGradeId, g.IsActive, g.Version)).ToListAsync(ct));
    }

    private async Task<string?> ValidateGradeAsync(GradeDto g, long? selfId, CancellationToken ct)
    {
        if (InputRules.Clean(g.NameAr).Length == 0) return ErrorCodes.NameRequired;
        if (!await Db.EducationalStages.AnyAsync(s => s.Id == g.StageId, ct)) return ErrorCodes.NotFound;
        var nameAr = InputRules.Clean(g.NameAr);
        if (await Db.Grades.AnyAsync(o => o.EducationalStageId == g.StageId && o.NameAr == nameAr && o.Id != (selfId ?? 0), ct)) return ErrorCodes.Duplicate;
        if (g.NextGradeId is { } next)
        {
            if (selfId is not null && next == selfId) return ErrorCodes.GradeCycle;
            var links = await Db.Grades.AsNoTracking().Select(x => new { x.Id, x.NextGradeId }).ToDictionaryAsync(x => x.Id, x => x.NextGradeId, ct);
            if (!links.ContainsKey(next)) return ErrorCodes.NotFound;
            // Follow the promotion chain from the proposed next grade; reaching this grade again would make a loop.
            var seen = new HashSet<long>();
            long? cursor = next;
            while (cursor is { } id && seen.Add(id))
            {
                if (selfId is not null && id == selfId) return ErrorCodes.GradeCycle;
                cursor = links.TryGetValue(id, out var nx) ? nx : null;
            }
        }
        return null;
    }

    public async Task<Result<long>> CreateGradeAsync(GradeDto grade, CancellationToken ct = default)
    {
        if (!Can(M, PermissionAction.Create)) return Forbidden<long>();
        if (await ValidateGradeAsync(grade, null, ct) is { } bad) return Result<long>.Failure(bad);
        var e = new Grade { EducationalStageId = grade.StageId, NameAr = InputRules.Clean(grade.NameAr), NameEn = InputRules.Clean(grade.NameEn),
            SortOrder = grade.SortOrder, NextGradeId = grade.NextGradeId, IsActive = grade.IsActive };
        return await CreateAsync(e, nameof(Grade), Summary(("NameAr", e.NameAr), ("NextGradeId", e.NextGradeId)), ct);
    }

    public async Task<Result> UpdateGradeAsync(GradeDto grade, CancellationToken ct = default)
    {
        if (!Can(M, PermissionAction.Edit)) return Forbidden();
        var e = await Db.Grades.FirstOrDefaultAsync(g => g.Id == grade.Id, ct);
        if (e is null) return Result.Failure(ErrorCodes.NotFound);
        if (await ValidateGradeAsync(grade, e.Id, ct) is { } bad) return Result.Failure(bad);
        ExpectVersion(e, grade.Version);
        e.EducationalStageId = grade.StageId;
        e.NameAr = InputRules.Clean(grade.NameAr);
        e.NameEn = InputRules.Clean(grade.NameEn);
        e.SortOrder = grade.SortOrder;
        e.NextGradeId = grade.NextGradeId;
        e.IsActive = grade.IsActive;
        var (o, n) = Diff(e);
        if (n is not null) RecordAudit("Update", nameof(Grade), e.Id, o, n);
        return await FinishAsync(ct);
    }

    public async Task<Result> DeleteGradeAsync(long gradeId, CancellationToken ct = default)
    {
        if (!Can(M, PermissionAction.Delete)) return Forbidden();
        var e = await Db.Grades.FirstOrDefaultAsync(g => g.Id == gradeId, ct);
        if (e is null) return Result.Failure(ErrorCodes.NotFound);
        if (await Db.SchoolClasses.AnyAsync(c => c.GradeId == gradeId, ct) || await Db.Grades.AnyAsync(g => g.NextGradeId == gradeId, ct))
            return Result.Failure(ErrorCodes.InUse);
        Db.GradeSubjects.RemoveRange(Db.GradeSubjects.Where(gs => gs.GradeId == gradeId));
        RecordAudit("Delete", nameof(Grade), e.Id, oldValues: Summary(("NameAr", e.NameAr)));
        Db.Grades.Remove(e);
        return await FinishAsync(ct);
    }

    // ------------------------------------------------------------------ classrooms
    public async Task<Result<IReadOnlyList<ClassroomDto>>> GetClassroomsAsync(CancellationToken ct = default)
    {
        if (!Can(M, PermissionAction.View)) return Forbidden<IReadOnlyList<ClassroomDto>>();
        return Ok(await Db.Classrooms.AsNoTracking().OrderBy(r => r.Name)
            .Select(r => new ClassroomDto(r.Id, r.Name, r.Capacity, r.Location, r.IsActive, r.Version)).ToListAsync(ct));
    }

    public async Task<Result<long>> CreateClassroomAsync(ClassroomDto room, CancellationToken ct = default)
    {
        if (!Can(M, PermissionAction.Create)) return Forbidden<long>();
        var name = InputRules.Clean(room.Name);
        if (name.Length == 0) return Result<long>.Failure(ErrorCodes.NameRequired);
        if (room.Capacity is < 1) return Result<long>.Failure(ErrorCodes.CapacityInvalid);
        if (await Db.Classrooms.AnyAsync(r => r.Name == name, ct)) return Result<long>.Failure(ErrorCodes.Duplicate);
        var e = new Classroom { Name = name, Capacity = room.Capacity, Location = InputRules.CleanOrNull(room.Location), IsActive = room.IsActive };
        return await CreateAsync(e, nameof(Classroom), Summary(("Name", e.Name), ("Capacity", e.Capacity)), ct);
    }

    public async Task<Result> UpdateClassroomAsync(ClassroomDto room, CancellationToken ct = default)
    {
        if (!Can(M, PermissionAction.Edit)) return Forbidden();
        var e = await Db.Classrooms.FirstOrDefaultAsync(r => r.Id == room.Id, ct);
        if (e is null) return Result.Failure(ErrorCodes.NotFound);
        var name = InputRules.Clean(room.Name);
        if (name.Length == 0) return Result.Failure(ErrorCodes.NameRequired);
        if (room.Capacity is < 1) return Result.Failure(ErrorCodes.CapacityInvalid);
        if (await Db.Classrooms.AnyAsync(r => r.Name == name && r.Id != e.Id, ct)) return Result.Failure(ErrorCodes.Duplicate);
        ExpectVersion(e, room.Version);
        e.Name = name;
        e.Capacity = room.Capacity;
        e.Location = InputRules.CleanOrNull(room.Location);
        e.IsActive = room.IsActive;
        var (o, n) = Diff(e);
        if (n is not null) RecordAudit("Update", nameof(Classroom), e.Id, o, n);
        return await FinishAsync(ct);
    }

    public async Task<Result> DeleteClassroomAsync(long roomId, CancellationToken ct = default)
    {
        if (!Can(M, PermissionAction.Delete)) return Forbidden();
        var e = await Db.Classrooms.FirstOrDefaultAsync(r => r.Id == roomId, ct);
        if (e is null) return Result.Failure(ErrorCodes.NotFound);
        if (await Db.SchoolClasses.AnyAsync(c => c.ClassroomId == roomId, ct)) return Result.Failure(ErrorCodes.InUse);
        RecordAudit("Delete", nameof(Classroom), e.Id, oldValues: Summary(("Name", e.Name)));
        Db.Classrooms.Remove(e);
        return await FinishAsync(ct);
    }

    // ------------------------------------------------------------------ classes
    public async Task<Result<IReadOnlyList<ClassDto>>> GetClassesAsync(long yearId, long? gradeId = null, CancellationToken ct = default)
    {
        if (!Can(M, PermissionAction.View)) return Forbidden<IReadOnlyList<ClassDto>>();
        var q = Db.SchoolClasses.AsNoTracking().Where(c => c.AcademicYearId == yearId);
        if (gradeId is not null) q = q.Where(c => c.GradeId == gradeId);
        return Ok(await q.OrderBy(c => c.Grade.Stage.SortOrder).ThenBy(c => c.Grade.SortOrder).ThenBy(c => c.Name)
            .Select(c => new ClassDto(c.Id, c.AcademicYearId, c.GradeId, c.Grade.NameAr, c.Grade.NameEn, c.Name, c.ClassroomId, c.Capacity,
                c.HomeroomTeacherId, Db.Enrollments.Count(e => e.SchoolClassId == c.Id && e.Status == EnrollmentStatus.Active), c.Version))
            .ToListAsync(ct));
    }

    private async Task<string?> ValidateClassAsync(ClassDto c, long? selfId, CancellationToken ct)
    {
        var name = InputRules.Clean(c.Name);
        if (name.Length == 0) return ErrorCodes.NameRequired;
        if (c.Capacity is < 1) return ErrorCodes.CapacityInvalid;
        if (!await Db.AcademicYears.AnyAsync(y => y.Id == c.AcademicYearId, ct)) return ErrorCodes.NotFound;
        if (!await Db.Grades.AnyAsync(g => g.Id == c.GradeId, ct)) return ErrorCodes.NotFound;
        if (c.ClassroomId is { } room && !await Db.Classrooms.AnyAsync(r => r.Id == room, ct)) return ErrorCodes.NotFound;
        if (c.HomeroomTeacherId is { } t)
        {
            var teacher = await Db.Teachers.AsNoTracking().FirstOrDefaultAsync(x => x.Id == t, ct);
            if (teacher is null) return ErrorCodes.NotFound;
            if (!teacher.IsActive) return ErrorCodes.TeacherNotActive;
        }
        var dup = await Db.SchoolClasses.AnyAsync(o => o.AcademicYearId == c.AcademicYearId && o.GradeId == c.GradeId && o.Name == name && o.Id != (selfId ?? 0), ct);
        return dup ? ErrorCodes.Duplicate : null;
    }

    public async Task<Result<long>> CreateClassAsync(ClassDto cls, CancellationToken ct = default)
    {
        if (!Can(M, PermissionAction.Create)) return Forbidden<long>();
        if (await ValidateClassAsync(cls, null, ct) is { } bad) return Result<long>.Failure(bad);
        var e = new SchoolClass { AcademicYearId = cls.AcademicYearId, GradeId = cls.GradeId, Name = InputRules.Clean(cls.Name),
            ClassroomId = cls.ClassroomId, Capacity = cls.Capacity, HomeroomTeacherId = cls.HomeroomTeacherId };
        return await CreateAsync(e, nameof(SchoolClass), Summary(("Name", e.Name), ("GradeId", e.GradeId), ("YearId", e.AcademicYearId)), ct);
    }

    public async Task<Result> UpdateClassAsync(ClassDto cls, CancellationToken ct = default)
    {
        if (!Can(M, PermissionAction.Edit)) return Forbidden();
        var e = await Db.SchoolClasses.FirstOrDefaultAsync(c => c.Id == cls.Id, ct);
        if (e is null) return Result.Failure(ErrorCodes.NotFound);
        if (await ValidateClassAsync(cls, e.Id, ct) is { } bad) return Result.Failure(bad);
        var movesStructure = e.AcademicYearId != cls.AcademicYearId || e.GradeId != cls.GradeId;
        if (movesStructure && await Db.Enrollments.AnyAsync(x => x.SchoolClassId == e.Id, ct)) return Result.Failure(ErrorCodes.InUse);

        if (cls.Capacity is { } cap)
        {
            var enrolled = await Db.Enrollments.CountAsync(x => x.SchoolClassId == e.Id && x.Status == EnrollmentStatus.Active, ct);
            if (cap < enrolled) return Result.Failure(ErrorCodes.CapacityInvalid);   // cannot shrink below the students already in the class
        }

        ExpectVersion(e, cls.Version);
        e.AcademicYearId = cls.AcademicYearId;
        e.GradeId = cls.GradeId;
        e.Name = InputRules.Clean(cls.Name);
        e.ClassroomId = cls.ClassroomId;
        e.Capacity = cls.Capacity;
        e.HomeroomTeacherId = cls.HomeroomTeacherId;
        var (o, n) = Diff(e);
        if (n is not null) RecordAudit("Update", nameof(SchoolClass), e.Id, o, n);
        return await FinishAsync(ct);
    }

    public async Task<Result> DeleteClassAsync(long classId, CancellationToken ct = default)
    {
        if (!Can(M, PermissionAction.Delete)) return Forbidden();
        var e = await Db.SchoolClasses.FirstOrDefaultAsync(c => c.Id == classId, ct);
        if (e is null) return Result.Failure(ErrorCodes.NotFound);
        if (await Db.Enrollments.AnyAsync(x => x.SchoolClassId == classId, ct) || await Db.TeacherAssignments.AnyAsync(a => a.SchoolClassId == classId, ct))
            return Result.Failure(ErrorCodes.InUse);
        RecordAudit("Delete", nameof(SchoolClass), e.Id, oldValues: Summary(("Name", e.Name), ("YearId", e.AcademicYearId)));
        Db.SchoolClasses.Remove(e);
        return await FinishAsync(ct);
    }

    public async Task<Result<int>> CopyClassesAsync(long fromYearId, long toYearId, CancellationToken ct = default)
    {
        if (!Can(M, PermissionAction.Create)) return Forbidden<int>();
        if (fromYearId == toYearId) return Result<int>.Failure(ErrorCodes.YearDatesInvalid);
        if (await Db.AcademicYears.CountAsync(y => y.Id == fromYearId || y.Id == toYearId, ct) != 2) return Result<int>.Failure(ErrorCodes.NotFound);

        var source = await Db.SchoolClasses.AsNoTracking().Where(c => c.AcademicYearId == fromYearId).ToListAsync(ct);
        var existing = (await Db.SchoolClasses.AsNoTracking().Where(c => c.AcademicYearId == toYearId).Select(c => new { c.GradeId, c.Name }).ToListAsync(ct))
            .Select(c => (c.GradeId, c.Name)).ToHashSet();

        var created = 0;
        foreach (var c in source.Where(c => !existing.Contains((c.GradeId, c.Name))))
        {
            Db.SchoolClasses.Add(new SchoolClass { AcademicYearId = toYearId, GradeId = c.GradeId, Name = c.Name, ClassroomId = c.ClassroomId, Capacity = c.Capacity });
            created++;
        }
        RecordAudit("CopyClasses", nameof(SchoolClass), toYearId, details: $"Copied {created} classes from year {fromYearId} to year {toYearId}");
        if (await SaveAsync(ct) is { } err) return Result<int>.Failure(err);
        return Result<int>.Success(created);
    }

    // ------------------------------------------------------------------ subjects
    public async Task<Result<IReadOnlyList<SubjectDto>>> GetSubjectsAsync(CancellationToken ct = default)
    {
        if (!Can(M, PermissionAction.View)) return Forbidden<IReadOnlyList<SubjectDto>>();
        return Ok(await Db.Subjects.AsNoTracking().OrderBy(s => s.NameAr)
            .Select(s => new SubjectDto(s.Id, s.Code, s.NameAr, s.NameEn, s.IsActive, s.Version)).ToListAsync(ct));
    }

    public async Task<Result<long>> CreateSubjectAsync(SubjectDto subject, CancellationToken ct = default)
    {
        if (!Can(M, PermissionAction.Create)) return Forbidden<long>();
        var code = InputRules.Clean(subject.Code).ToUpperInvariant();
        if (code.Length == 0) return Result<long>.Failure(ErrorCodes.SubjectCodeRequired);
        if (InputRules.Clean(subject.NameAr).Length == 0) return Result<long>.Failure(ErrorCodes.NameRequired);
        if (await Db.Subjects.AnyAsync(s => s.Code == code, ct)) return Result<long>.Failure(ErrorCodes.Duplicate);
        var e = new Subject { Code = code, NameAr = InputRules.Clean(subject.NameAr), NameEn = InputRules.Clean(subject.NameEn), IsActive = subject.IsActive };
        return await CreateAsync(e, nameof(Subject), Summary(("Code", e.Code), ("NameAr", e.NameAr)), ct);
    }

    public async Task<Result> UpdateSubjectAsync(SubjectDto subject, CancellationToken ct = default)
    {
        if (!Can(M, PermissionAction.Edit)) return Forbidden();
        var e = await Db.Subjects.FirstOrDefaultAsync(s => s.Id == subject.Id, ct);
        if (e is null) return Result.Failure(ErrorCodes.NotFound);
        var code = InputRules.Clean(subject.Code).ToUpperInvariant();
        if (code.Length == 0) return Result.Failure(ErrorCodes.SubjectCodeRequired);
        if (InputRules.Clean(subject.NameAr).Length == 0) return Result.Failure(ErrorCodes.NameRequired);
        if (await Db.Subjects.AnyAsync(s => s.Code == code && s.Id != e.Id, ct)) return Result.Failure(ErrorCodes.Duplicate);
        ExpectVersion(e, subject.Version);
        e.Code = code;
        e.NameAr = InputRules.Clean(subject.NameAr);
        e.NameEn = InputRules.Clean(subject.NameEn);
        e.IsActive = subject.IsActive;
        var (o, n) = Diff(e);
        if (n is not null) RecordAudit("Update", nameof(Subject), e.Id, o, n);
        return await FinishAsync(ct);
    }

    public async Task<Result> DeleteSubjectAsync(long subjectId, CancellationToken ct = default)
    {
        if (!Can(M, PermissionAction.Delete)) return Forbidden();
        var e = await Db.Subjects.FirstOrDefaultAsync(s => s.Id == subjectId, ct);
        if (e is null) return Result.Failure(ErrorCodes.NotFound);
        if (await Db.GradeSubjects.AnyAsync(g => g.SubjectId == subjectId, ct) || await Db.TeacherSubjects.AnyAsync(t => t.SubjectId == subjectId, ct)
            || await Db.TeacherAssignments.AnyAsync(a => a.SubjectId == subjectId, ct))
            return Result.Failure(ErrorCodes.InUse);
        RecordAudit("Delete", nameof(Subject), e.Id, oldValues: Summary(("Code", e.Code)));
        Db.Subjects.Remove(e);
        return await FinishAsync(ct);
    }

    public async Task<Result<IReadOnlyList<GradeSubjectDto>>> GetGradeSubjectsAsync(long gradeId, CancellationToken ct = default)
    {
        if (!Can(M, PermissionAction.View)) return Forbidden<IReadOnlyList<GradeSubjectDto>>();
        return Ok(await Db.GradeSubjects.AsNoTracking().Where(g => g.GradeId == gradeId).OrderBy(g => g.Subject.NameAr)
            .Select(g => new GradeSubjectDto(g.SubjectId, g.Subject.NameAr, g.Subject.NameEn, g.WeeklyPeriods, g.IsCompulsory)).ToListAsync(ct));
    }

    public async Task<Result> SetGradeSubjectsAsync(long gradeId, IReadOnlyList<GradeSubjectDto> subjects, CancellationToken ct = default)
    {
        if (!Can(M, PermissionAction.Edit)) return Forbidden();
        if (!await Db.Grades.AnyAsync(g => g.Id == gradeId, ct)) return Result.Failure(ErrorCodes.NotFound);
        if (subjects.Any(s => s.WeeklyPeriods is < 0 or > 60)) return Result.Failure(ErrorCodes.PeriodsInvalid);
        var ids = subjects.Select(s => s.SubjectId).ToList();
        if (ids.Distinct().Count() != ids.Count) return Result.Failure(ErrorCodes.Duplicate);
        if (await Db.Subjects.CountAsync(s => ids.Contains(s.Id), ct) != ids.Count) return Result.Failure(ErrorCodes.NotFound);

        var current = await Db.GradeSubjects.Where(g => g.GradeId == gradeId).ToListAsync(ct);
        var removedIds = current.Select(c => c.SubjectId).Except(ids).ToList();
        // A subject that a teacher already teaches to a class of this grade cannot be taken away.
        if (removedIds.Count > 0 && await Db.TeacherAssignments.AnyAsync(a => a.SchoolClass.GradeId == gradeId && removedIds.Contains(a.SubjectId), ct))
            return Result.Failure(ErrorCodes.InUse);

        Db.GradeSubjects.RemoveRange(current.Where(c => removedIds.Contains(c.SubjectId)));
        foreach (var s in subjects)
        {
            var existing = current.FirstOrDefault(c => c.SubjectId == s.SubjectId);
            if (existing is null)
                Db.GradeSubjects.Add(new GradeSubject { GradeId = gradeId, SubjectId = s.SubjectId, WeeklyPeriods = s.WeeklyPeriods, IsCompulsory = s.IsCompulsory });
            else
            {
                existing.WeeklyPeriods = s.WeeklyPeriods;
                existing.IsCompulsory = s.IsCompulsory;
            }
        }
        RecordAudit("SetGradeSubjects", nameof(Grade), gradeId, details: $"{subjects.Count} subjects");
        return await FinishAsync(ct);
    }

    // ------------------------------------------------------------------ helpers
    private async Task<Result<long>> CreateAsync<T>(T entity, string entityName, string summary, CancellationToken ct) where T : Domain.Common.BaseEntity
    {
        await using var tx = await Db.Database.BeginTransactionAsync(ct);
        Db.Add(entity);
        if (await SaveAsync(ct) is { } err) return Result<long>.Failure(err);
        RecordAudit("Create", entityName, entity.Id, newValues: summary);
        if (await SaveAsync(ct) is { } err2) return Result<long>.Failure(err2);
        await tx.CommitAsync(ct);
        return Result<long>.Success(entity.Id);
    }

    private async Task<Result> FinishAsync(CancellationToken ct) =>
        await SaveAsync(ct) is { } err ? Result.Failure(err) : Result.Success();
}
