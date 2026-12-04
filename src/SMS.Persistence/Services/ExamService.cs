using System.Globalization;
using Microsoft.EntityFrameworkCore;
using SMS.Application.Abstractions;
using SMS.Application.Common;
using SMS.Application.Exams;
using SMS.Application.Security;
using SMS.Domain.Exams;
using SMS.Domain.Security;
using SMS.Domain.Settings;
using SMS.Domain.Students;
using SMS.Shared;

namespace SMS.Persistence.Services;

public sealed class ExamService : ServiceBase, IExamService
{
    private const string M = Modules.Exams;
    private const decimal MaxAllowedMarks = 1000m;
    private readonly ISettingsService _settings;

    public ExamService(AppDbContext db, ICurrentUser current, IAuditService audit, IClock clock, ISettingsService settings)
        : base(db, current, audit, clock) => _settings = settings;

    private static bool TwoDecimals(decimal v) => decimal.Round(v, 2) == v;

    // ------------------------------------------------------------------ grade bands
    public async Task<Result<IReadOnlyList<GradeBandDto>>> GetGradeBandsAsync(CancellationToken ct = default)
    {
        if (!Can(M, PermissionAction.View)) return Forbidden<IReadOnlyList<GradeBandDto>>();
        return Result<IReadOnlyList<GradeBandDto>>.Success(await LoadBandsAsync(ct));
    }

    private async Task<IReadOnlyList<GradeBandDto>> LoadBandsAsync(CancellationToken ct)
    {
        var rows = await Db.GradeBands.AsNoTracking().ToListAsync(ct);
        return rows.OrderByDescending(b => b.MinPercent)
            .Select(b => new GradeBandDto(b.MinPercent, b.Letter, b.DescriptionAr, b.DescriptionEn)).ToList();
    }

    public async Task<Result> SetGradeBandsAsync(IReadOnlyList<GradeBandDto> bands, CancellationToken ct = default)
    {
        if (!Can(M, PermissionAction.Approve)) return Forbidden();
        bands ??= Array.Empty<GradeBandDto>();
        var cleaned = bands.Select(b => b with { Letter = InputRules.Clean(b.Letter) }).ToList();
        if (cleaned.Any(b => b.Letter.Length is 0 or > 10 || b.MinPercent < 0 || b.MinPercent > 100 || !TwoDecimals(b.MinPercent))
            || cleaned.Select(b => b.MinPercent).Distinct().Count() != cleaned.Count
            || cleaned.Select(b => b.Letter.ToLowerInvariant()).Distinct().Count() != cleaned.Count)
            return Result.Failure(ErrorCodes.ExamBandsInvalid);

        // Two saves (free the unique MinPercent values, then re-add) inside one transaction: all or nothing.
        await using var tx = await Db.Database.BeginTransactionAsync(ct);
        Db.GradeBands.RemoveRange(await Db.GradeBands.ToListAsync(ct));
        if (await SaveAsync(ct) is { } e1) return Result.Failure(e1);

        foreach (var b in cleaned)
            Db.GradeBands.Add(new GradeBand
            {
                MinPercent = b.MinPercent, Letter = b.Letter,
                DescriptionAr = InputRules.CleanOrNull(b.DescriptionAr), DescriptionEn = InputRules.CleanOrNull(b.DescriptionEn)
            });
        RecordAudit("SetGradeBands", nameof(GradeBand), 0, newValues: string.Join(", ", cleaned.Select(b => $"{b.Letter}>={b.MinPercent.ToString(CultureInfo.InvariantCulture)}")));
        if (await SaveAsync(ct) is { } e2) return Result.Failure(e2);
        await tx.CommitAsync(ct);
        return Result.Success();
    }

    // ------------------------------------------------------------------ exams
    private static ExamDto ToDto(Exam e) => new(e.Id, e.AcademicYearId, e.AcademicTermId, e.GradeId, e.Name, e.Type, e.Date, e.Status, e.Version);

    public async Task<Result<IReadOnlyList<ExamDto>>> GetExamsAsync(long yearId, long? gradeId = null, CancellationToken ct = default)
    {
        if (!Can(M, PermissionAction.View)) return Forbidden<IReadOnlyList<ExamDto>>();
        var q = Db.Exams.AsNoTracking().Where(e => e.AcademicYearId == yearId);
        if (gradeId is { } g) q = q.Where(e => e.GradeId == g);
        var list = await q.OrderBy(e => e.GradeId).ThenBy(e => e.Date).ThenBy(e => e.Name).ToListAsync(ct);
        return Result<IReadOnlyList<ExamDto>>.Success(list.Select(ToDto).ToList());
    }

    private async Task<string?> ValidateExamAsync(ExamDto d, CancellationToken ct)
    {
        var name = InputRules.Clean(d.Name);
        if (name.Length is 0 or > 150) return ErrorCodes.NameRequired;
        if (!Enum.IsDefined(d.Type)) return ErrorCodes.ExamMarksInvalid;
        if (!await Db.AcademicYears.AnyAsync(y => y.Id == d.AcademicYearId, ct) || !await Db.Grades.AnyAsync(g => g.Id == d.GradeId, ct))
            return ErrorCodes.NotFound;
        if (d.TermId is { } t && !await Db.AcademicTerms.AnyAsync(x => x.Id == t && x.AcademicYearId == d.AcademicYearId, ct))
            return ErrorCodes.NotFound;
        return null;
    }

    public async Task<Result<long>> CreateExamAsync(ExamDto exam, CancellationToken ct = default)
    {
        if (!Can(M, PermissionAction.Create)) return Forbidden<long>();
        if (await ValidateExamAsync(exam, ct) is { } bad) return Result<long>.Failure(bad);
        var e = new Exam
        {
            AcademicYearId = exam.AcademicYearId, AcademicTermId = exam.TermId, GradeId = exam.GradeId,
            Name = InputRules.Clean(exam.Name), Type = exam.Type, Date = exam.Date, Status = ExamStatus.Draft
        };
        Db.Exams.Add(e);
        RecordAudit("Create", nameof(Exam), 0, newValues: Summary(("Name", e.Name), ("Type", e.Type), ("GradeId", e.GradeId)));
        if (await SaveAsync(ct) is { } err) return Result<long>.Failure(err);
        return Result<long>.Success(e.Id);
    }

    public async Task<Result> UpdateExamAsync(ExamDto exam, CancellationToken ct = default)
    {
        if (!Can(M, PermissionAction.Edit)) return Forbidden();
        var e = await Db.Exams.FirstOrDefaultAsync(x => x.Id == exam.Id, ct);
        if (e is null) return Result.Failure(ErrorCodes.NotFound);
        if (e.Status == ExamStatus.Approved) return Result.Failure(ErrorCodes.ExamLocked);
        if (await ValidateExamAsync(exam, ct) is { } bad) return Result.Failure(bad);
        // Changing grade or year would invalidate the subjects already chosen.
        if ((exam.GradeId != e.GradeId || exam.AcademicYearId != e.AcademicYearId) && await Db.ExamSubjects.AnyAsync(s => s.ExamId == e.Id, ct))
            return Result.Failure(ErrorCodes.InUse);

        ExpectVersion(e, exam.Version);
        var old = Summary(("Name", e.Name), ("Type", e.Type), ("Date", e.Date));
        e.AcademicYearId = exam.AcademicYearId; e.AcademicTermId = exam.TermId; e.GradeId = exam.GradeId;
        e.Name = InputRules.Clean(exam.Name); e.Type = exam.Type; e.Date = exam.Date;
        RecordAudit("Update", nameof(Exam), e.Id, old, Summary(("Name", e.Name), ("Type", e.Type), ("Date", e.Date)));
        return await SaveAsync(ct) is { } err ? Result.Failure(err) : Result.Success();
    }

    public async Task<Result> DeleteExamAsync(long examId, CancellationToken ct = default)
    {
        if (!Can(M, PermissionAction.Delete)) return Forbidden();
        var e = await Db.Exams.FirstOrDefaultAsync(x => x.Id == examId, ct);
        if (e is null) return Result.Failure(ErrorCodes.NotFound);
        if (e.Status == ExamStatus.Approved) return Result.Failure(ErrorCodes.ExamLocked);

        var subjects = await Db.ExamSubjects.Where(s => s.ExamId == examId).ToListAsync(ct);
        var ids = subjects.Select(s => s.Id).ToList();
        Db.Marks.RemoveRange(await Db.Marks.Where(m => ids.Contains(m.ExamSubjectId)).ToListAsync(ct));
        Db.ExamSubjects.RemoveRange(subjects);
        Db.Exams.Remove(e);
        RecordAudit("Delete", nameof(Exam), e.Id, Summary(("Name", e.Name)));
        return await SaveAsync(ct) is { } err ? Result.Failure(err) : Result.Success();
    }

    public async Task<Result<IReadOnlyList<ExamSubjectDto>>> GetExamSubjectsAsync(long examId, CancellationToken ct = default)
    {
        if (!Can(M, PermissionAction.View)) return Forbidden<IReadOnlyList<ExamSubjectDto>>();
        if (!await Db.Exams.AnyAsync(e => e.Id == examId, ct)) return Result<IReadOnlyList<ExamSubjectDto>>.Failure(ErrorCodes.NotFound);
        var rows = await Db.ExamSubjects.AsNoTracking().Where(s => s.ExamId == examId)
            .Select(s => new { s.SubjectId, s.Subject.NameAr, s.MaxMarks, s.PassMarks }).ToListAsync(ct);
        return Result<IReadOnlyList<ExamSubjectDto>>.Success(
            rows.OrderBy(r => r.NameAr).Select(r => new ExamSubjectDto(r.SubjectId, r.NameAr, r.MaxMarks, r.PassMarks)).ToList());
    }

    public async Task<Result> SetExamSubjectsAsync(long examId, IReadOnlyList<ExamSubjectDto> subjects, CancellationToken ct = default)
    {
        if (!Can(M, PermissionAction.Edit)) return Forbidden();
        subjects ??= Array.Empty<ExamSubjectDto>();
        var exam = await Db.Exams.FirstOrDefaultAsync(e => e.Id == examId, ct);
        if (exam is null) return Result.Failure(ErrorCodes.NotFound);
        if (exam.Status == ExamStatus.Approved) return Result.Failure(ErrorCodes.ExamLocked);
        if (subjects.GroupBy(s => s.SubjectId).Any(g => g.Count() > 1)) return Result.Failure(ErrorCodes.Duplicate);
        if (subjects.Any(s => s.MaxMarks <= 0 || s.MaxMarks > MaxAllowedMarks || s.PassMarks < 0 || s.PassMarks > s.MaxMarks
                              || !TwoDecimals(s.MaxMarks) || !TwoDecimals(s.PassMarks)))
            return Result.Failure(ErrorCodes.ExamMarkMaxInvalid);

        var taught = (await Db.GradeSubjects.Where(g => g.GradeId == exam.GradeId).Select(g => g.SubjectId).ToListAsync(ct)).ToHashSet();
        if (subjects.Any(s => !taught.Contains(s.SubjectId))) return Result.Failure(ErrorCodes.ExamSubjectNotInGrade);

        var existing = await Db.ExamSubjects.Where(s => s.ExamId == examId).ToListAsync(ct);
        var keep = subjects.Select(s => s.SubjectId).ToHashSet();
        foreach (var gone in existing.Where(x => !keep.Contains(x.SubjectId)))
        {
            if (await Db.Marks.AnyAsync(m => m.ExamSubjectId == gone.Id, ct)) return Result.Failure(ErrorCodes.ExamSubjectHasMarks);
            Db.ExamSubjects.Remove(gone);
        }
        foreach (var s in subjects)
        {
            var row = existing.FirstOrDefault(x => x.SubjectId == s.SubjectId);
            if (row is null) Db.ExamSubjects.Add(new ExamSubject { ExamId = examId, SubjectId = s.SubjectId, MaxMarks = s.MaxMarks, PassMarks = s.PassMarks });
            else { row.MaxMarks = s.MaxMarks; row.PassMarks = s.PassMarks; }
        }
        RecordAudit("SetSubjects", nameof(Exam), examId, newValues: $"{subjects.Count} subjects");
        return await SaveAsync(ct) is { } err ? Result.Failure(err) : Result.Success();
    }

    // ------------------------------------------------------------------ marks
    private sealed record Enrolled(long StudentId, string Number, string NameAr, long ClassId, string ClassName);

    /// <summary>Students taking the exam: enrolled that year in a class of the exam's grade (active or completed enrollment).</summary>
    private async Task<List<Enrolled>> RosterAsync(Exam exam, long? classId, CancellationToken ct)
    {
        var q = Db.Enrollments.AsNoTracking().Where(e => e.AcademicYearId == exam.AcademicYearId && e.SchoolClass.GradeId == exam.GradeId
            && (e.Status == EnrollmentStatus.Active || e.Status == EnrollmentStatus.Completed));
        if (classId is { } c) q = q.Where(e => e.SchoolClassId == c);
        var rows = await q.Select(e => new Enrolled(e.StudentId, e.Student.StudentNumber, e.Student.FullNameAr, e.SchoolClassId, e.SchoolClass.Name)).ToListAsync(ct);
        return rows.GroupBy(r => r.StudentId).Select(g => g.First()).OrderBy(r => r.NameAr).ToList();
    }

    public async Task<Result<IReadOnlyList<MarkSheetRow>>> GetMarkSheetAsync(long examId, long subjectId, long classId, CancellationToken ct = default)
    {
        if (!Can(M, PermissionAction.View)) return Forbidden<IReadOnlyList<MarkSheetRow>>();
        var exam = await Db.Exams.AsNoTracking().FirstOrDefaultAsync(e => e.Id == examId, ct);
        var es = await Db.ExamSubjects.AsNoTracking().FirstOrDefaultAsync(s => s.ExamId == examId && s.SubjectId == subjectId, ct);
        if (exam is null || es is null) return Result<IReadOnlyList<MarkSheetRow>>.Failure(ErrorCodes.NotFound);

        var roster = await RosterAsync(exam, classId, ct);
        var ids = roster.Select(r => r.StudentId).ToList();
        var marks = await Db.Marks.AsNoTracking().Where(m => m.ExamSubjectId == es.Id && ids.Contains(m.StudentId)).ToDictionaryAsync(m => m.StudentId, ct);
        var rows = roster.Select(r => marks.TryGetValue(r.StudentId, out var m)
            ? new MarkSheetRow(r.StudentId, r.Number, r.NameAr, m.MarksObtained, m.IsAbsent)
            : new MarkSheetRow(r.StudentId, r.Number, r.NameAr, null, false)).ToList();
        return Result<IReadOnlyList<MarkSheetRow>>.Success(rows);
    }

    public async Task<Result<int>> SaveMarksAsync(long examId, long subjectId, IReadOnlyList<MarkEntry> entries, CancellationToken ct = default)
    {
        if (!Can(M, PermissionAction.Edit)) return Forbidden<int>();
        entries ??= Array.Empty<MarkEntry>();
        var exam = await Db.Exams.FirstOrDefaultAsync(e => e.Id == examId, ct);
        var es = await Db.ExamSubjects.FirstOrDefaultAsync(s => s.ExamId == examId && s.SubjectId == subjectId, ct);
        if (exam is null || es is null) return Result<int>.Failure(ErrorCodes.NotFound);
        if (exam.Status == ExamStatus.Approved) return Result<int>.Failure(ErrorCodes.ExamLocked);
        if (entries.Count == 0) return Result<int>.Failure(ErrorCodes.AttendanceNoEntries);   // generic "nothing to save"
        if (entries.GroupBy(e => e.StudentId).Any(g => g.Count() > 1)) return Result<int>.Failure(ErrorCodes.Duplicate);
        if (entries.Any(e => e.IsAbsent ? e.Marks is not null : e.Marks is { } v && (v < 0 || v > es.MaxMarks || !TwoDecimals(v))))
            return Result<int>.Failure(ErrorCodes.ExamMarksInvalid);

        var roster = (await RosterAsync(exam, null, ct)).Select(r => r.StudentId).ToHashSet();
        if (entries.Any(e => !roster.Contains(e.StudentId))) return Result<int>.Failure(ErrorCodes.ExamStudentNotInExam);

        var ids = entries.Select(e => e.StudentId).ToList();
        var existing = await Db.Marks.Where(m => m.ExamSubjectId == es.Id && ids.Contains(m.StudentId)).ToDictionaryAsync(m => m.StudentId, ct);
        var changed = 0;
        foreach (var e in entries)
        {
            existing.TryGetValue(e.StudentId, out var row);
            var obtained = e.IsAbsent ? null : e.Marks;
            if (!e.IsAbsent && e.Marks is null)            // blank entry removes the mark
            {
                if (row is not null) { Db.Marks.Remove(row); changed++; }
                continue;
            }
            if (row is null)
            {
                Db.Marks.Add(new Mark { ExamSubjectId = es.Id, StudentId = e.StudentId, MarksObtained = obtained, IsAbsent = e.IsAbsent });
                changed++;
            }
            else if (row.IsAbsent != e.IsAbsent || row.MarksObtained != obtained)
            {
                row.IsAbsent = e.IsAbsent;
                row.MarksObtained = obtained;
                changed++;
            }
        }
        if (changed == 0) return Result<int>.Success(0);
        RecordAudit("SaveMarks", nameof(Mark), examId, newValues: Summary(("SubjectId", subjectId), ("Changed", changed)));
        return await SaveAsync(ct) is { } err ? Result<int>.Failure(err) : Result<int>.Success(changed);
    }

    // ------------------------------------------------------------------ results
    private async Task<ResultRules> RulesAsync(CancellationToken ct)
    {
        var passText = await _settings.GetAsync(SettingKeys.ExamOverallPassPercent, "50", ct);
        var pass = decimal.TryParse(passText, NumberStyles.Number, CultureInfo.InvariantCulture, out var p) ? p : 50m;
        var all = bool.TryParse(await _settings.GetAsync(SettingKeys.ExamRequireAllSubjectsPass, "false", ct), out var a) && a;
        return new ResultRules(pass, all);
    }

    private async Task<(List<Enrolled> Roster, IReadOnlyList<Computed> Computed, int MissingMarks)> ComputeAsync(Exam exam, CancellationToken ct)
    {
        var subjects = await Db.ExamSubjects.AsNoTracking().Where(s => s.ExamId == exam.Id).ToListAsync(ct);
        var roster = await RosterAsync(exam, null, ct);
        var ids = roster.Select(r => r.StudentId).ToList();
        var esIds = subjects.Select(s => s.Id).ToList();
        var marks = await Db.Marks.AsNoTracking().Where(m => esIds.Contains(m.ExamSubjectId) && ids.Contains(m.StudentId)).ToListAsync(ct);

        var specs = subjects.Select(s => new SubjectSpec(s.SubjectId, s.MaxMarks, s.PassMarks)).ToList();
        var subjectOf = subjects.ToDictionary(s => s.Id, s => s.SubjectId);
        var students = roster.Select(r => new StudentMarks(r.StudentId, r.ClassId,
            marks.Where(m => m.StudentId == r.StudentId).ToDictionary(m => subjectOf[m.ExamSubjectId], m => m.MarksObtained ?? 0m))).ToList();
        var missing = roster.Count * subjects.Count - marks.Count;
        var computed = ResultCalculator.Compute(specs, students, await RulesAsync(ct), await LoadBandsAsync(ct));
        return (roster, computed, missing);
    }

    public async Task<Result<IReadOnlyList<ResultRow>>> GetResultsAsync(long examId, long? classId = null, CancellationToken ct = default)
    {
        if (!Can(M, PermissionAction.View)) return Forbidden<IReadOnlyList<ResultRow>>();
        var exam = await Db.Exams.AsNoTracking().FirstOrDefaultAsync(e => e.Id == examId, ct);
        if (exam is null) return Result<IReadOnlyList<ResultRow>>.Failure(ErrorCodes.NotFound);

        List<ResultRow> rows;
        if (exam.Status == ExamStatus.Approved)
        {
            var q = Db.ExamResults.AsNoTracking().Where(r => r.ExamId == examId);
            if (classId is { } c) q = q.Where(r => r.SchoolClassId == c);
            var stored = await q.Select(r => new
            {
                r.StudentId, r.Student.StudentNumber, r.Student.FullNameAr, r.SchoolClassId, ClassName = r.SchoolClass.Name,
                r.TotalMarks, r.MaxTotal, r.Percentage, r.Letter, r.Passed, r.ClassRank, r.GradeRank
            }).ToListAsync(ct);
            rows = stored.Select(r => new ResultRow(r.StudentId, r.StudentNumber, r.FullNameAr, r.SchoolClassId, r.ClassName,
                r.TotalMarks, r.MaxTotal, r.Percentage, r.Letter, r.Passed, r.ClassRank, r.GradeRank)).ToList();
        }
        else
        {
            var (roster, computed, _) = await ComputeAsync(exam, ct);
            var byId = roster.ToDictionary(r => r.StudentId);
            rows = computed.Where(x => classId is null || x.ClassId == classId)
                .Select(x => new ResultRow(x.StudentId, byId[x.StudentId].Number, byId[x.StudentId].NameAr, x.ClassId, byId[x.StudentId].ClassName,
                    x.Total, x.MaxTotal, x.Percentage, x.Letter, x.Passed, x.ClassRank, x.GradeRank)).ToList();
        }
        return Result<IReadOnlyList<ResultRow>>.Success(rows.OrderBy(r => r.GradeRank).ThenBy(r => r.FullNameAr).ToList());
    }

    public async Task<Result<int>> ApproveAsync(long examId, CancellationToken ct = default)
    {
        if (!Can(M, PermissionAction.Approve)) return Forbidden<int>();
        var exam = await Db.Exams.FirstOrDefaultAsync(e => e.Id == examId, ct);
        if (exam is null) return Result<int>.Failure(ErrorCodes.NotFound);
        if (exam.Status == ExamStatus.Approved) return Result<int>.Failure(ErrorCodes.ExamLocked);
        if (!await Db.ExamSubjects.AnyAsync(s => s.ExamId == examId, ct)) return Result<int>.Failure(ErrorCodes.ExamNoSubjects);

        var (roster, computed, missing) = await ComputeAsync(exam, ct);
        if (roster.Count == 0) return Result<int>.Failure(ErrorCodes.ExamStudentNotInExam);
        if (missing > 0) return Result<int>.Failure(ErrorCodes.ExamMarksIncomplete);

        foreach (var c in computed)
            Db.ExamResults.Add(new ExamResult
            {
                ExamId = examId, StudentId = c.StudentId, SchoolClassId = c.ClassId, TotalMarks = c.Total, MaxTotal = c.MaxTotal,
                Percentage = c.Percentage, Letter = c.Letter, Passed = c.Passed, ClassRank = c.ClassRank, GradeRank = c.GradeRank
            });
        exam.Status = ExamStatus.Approved;
        exam.ApprovedOn = Today;
        RecordAudit("Approve", nameof(Exam), examId, newValues: Summary(("Students", computed.Count), ("Passed", computed.Count(c => c.Passed))));
        return await SaveAsync(ct) is { } err ? Result<int>.Failure(err) : Result<int>.Success(computed.Count);
    }

    public async Task<Result<ReportCard>> GetReportCardAsync(long examId, long studentId, CancellationToken ct = default)
    {
        if (!Can(M, PermissionAction.View)) return Forbidden<ReportCard>();
        var exam = await Db.Exams.AsNoTracking().Include(e => e.AcademicYear).Include(e => e.Grade).FirstOrDefaultAsync(e => e.Id == examId, ct);
        if (exam is null) return Result<ReportCard>.Failure(ErrorCodes.NotFound);
        if (exam.Status != ExamStatus.Approved) return Result<ReportCard>.Failure(ErrorCodes.ExamNotApproved);

        var result = await Db.ExamResults.AsNoTracking().Include(r => r.Student).Include(r => r.SchoolClass)
            .FirstOrDefaultAsync(r => r.ExamId == examId && r.StudentId == studentId, ct);
        if (result is null) return Result<ReportCard>.Failure(ErrorCodes.NotFound);

        var bands = await LoadBandsAsync(ct);
        var subjects = await Db.ExamSubjects.AsNoTracking().Where(s => s.ExamId == examId)
            .Select(s => new { s.Id, s.Subject.NameAr, s.Subject.NameEn, s.MaxMarks, s.PassMarks }).ToListAsync(ct);
        var esIds = subjects.Select(s => s.Id).ToList();
        var marks = await Db.Marks.AsNoTracking().Where(m => esIds.Contains(m.ExamSubjectId) && m.StudentId == studentId).ToDictionaryAsync(m => m.ExamSubjectId, ct);
        var lines = subjects.OrderBy(s => s.NameAr).Select(s =>
        {
            marks.TryGetValue(s.Id, out var m);
            var absent = m?.IsAbsent ?? false;
            var got = m?.MarksObtained ?? 0m;
            var pct = ResultCalculator.Percent(got, s.MaxMarks);
            return new ReportCardSubject(s.NameAr, s.NameEn, got, absent, s.MaxMarks, s.PassMarks, pct, ResultCalculator.LetterFor(pct, bands), !absent && got >= s.PassMarks);
        }).ToList();

        var classIds = await Db.ExamResults.AsNoTracking().Where(r => r.ExamId == examId).Select(r => r.SchoolClassId).ToListAsync(ct);
        var school = await _settings.GetAsync(SettingKeys.SchoolName, "", ct);
        var address = await _settings.GetAsync(SettingKeys.SchoolAddress, ct);
        return Result<ReportCard>.Success(new ReportCard(exam.Id, exam.Name, exam.AcademicYear.Name, exam.Grade.NameAr, studentId,
            result.Student.StudentNumber, result.Student.FullNameAr, result.SchoolClass.Name, lines, result.TotalMarks, result.MaxTotal,
            result.Percentage, result.Letter, result.Passed, result.ClassRank, classIds.Count(c => c == result.SchoolClassId),
            result.GradeRank, classIds.Count, school, address));
    }
}
