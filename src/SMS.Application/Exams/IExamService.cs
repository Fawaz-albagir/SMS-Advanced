using SMS.Domain.Exams;
using SMS.Shared;

namespace SMS.Application.Exams;

public sealed record ExamDto(long Id, long AcademicYearId, long? TermId, long GradeId, string Name, ExamType Type, DateOnly? Date, ExamStatus Status, long Version);
public sealed record ExamSubjectDto(long SubjectId, string SubjectNameAr, decimal MaxMarks, decimal PassMarks);
public sealed record MarkSheetRow(long StudentId, string StudentNumber, string FullNameAr, decimal? Marks, bool IsAbsent);
public sealed record MarkEntry(long StudentId, decimal? Marks, bool IsAbsent);
public sealed record GradeBandDto(decimal MinPercent, string Letter, string? DescriptionAr, string? DescriptionEn);

public sealed record ResultRow(long StudentId, string StudentNumber, string FullNameAr, long ClassId, string ClassName, decimal Total, decimal MaxTotal,
    decimal Percentage, string? Letter, bool Passed, int ClassRank, int GradeRank);
public sealed record ReportCardSubject(string SubjectNameAr, string SubjectNameEn, decimal Marks, bool IsAbsent, decimal MaxMarks, decimal PassMarks, decimal Percentage, string? Letter, bool Passed);
public sealed record ReportCard(long ExamId, string ExamName, string AcademicYear, string GradeNameAr, long StudentId, string StudentNumber, string StudentNameAr,
    string ClassName, IReadOnlyList<ReportCardSubject> Subjects, decimal Total, decimal MaxTotal, decimal Percentage, string? Letter, bool Passed,
    int ClassRank, int ClassSize, int GradeRank, int GradeSize, string SchoolName, string? SchoolAddress);

/// <summary>Everything the calculation needs; configured by the school, never hardcoded.</summary>
public sealed record ResultRules(decimal OverallPassPercent, bool RequireAllSubjectsPass);
public sealed record SubjectSpec(long SubjectId, decimal MaxMarks, decimal PassMarks);
public sealed record StudentMarks(long StudentId, long ClassId, IReadOnlyDictionary<long, decimal> MarksBySubject);
public sealed record Computed(long StudentId, long ClassId, decimal Total, decimal MaxTotal, decimal Percentage, string? Letter, bool Passed, int ClassRank, int GradeRank);

public static class ResultCalculator
{
    /// <summary>Percentage = total / maximum x 100, rounded to 2 places (half away from zero).</summary>
    public static decimal Percent(decimal marks, decimal max) => max <= 0 ? 0 : Math.Round(marks * 100m / max, 2, MidpointRounding.AwayFromZero);

    /// <summary>The letter of the highest band whose minimum the percentage reaches; null when no bands are configured or none is reached.</summary>
    public static string? LetterFor(decimal percentage, IReadOnlyList<GradeBandDto> bands) =>
        bands.Where(b => b.MinPercent <= percentage).OrderByDescending(b => b.MinPercent).Select(b => b.Letter).FirstOrDefault();

    /// <summary>Competition ranking: equal scores share a rank and the next rank is skipped (1, 2, 2, 4).</summary>
    public static Dictionary<long, int> Rank(IEnumerable<(long Id, decimal Percentage)> items)
    {
        var ordered = items.OrderByDescending(i => i.Percentage).ToList();
        var ranks = new Dictionary<long, int>();
        for (var i = 0; i < ordered.Count; i++)
            ranks[ordered[i].Id] = i > 0 && ordered[i].Percentage == ordered[i - 1].Percentage ? ranks[ordered[i - 1].Id] : i + 1;
        return ranks;
    }

    public static IReadOnlyList<Computed> Compute(IReadOnlyList<SubjectSpec> subjects, IReadOnlyList<StudentMarks> students, ResultRules rules, IReadOnlyList<GradeBandDto> bands)
    {
        var maxTotal = subjects.Sum(s => s.MaxMarks);
        var basics = students.Select(st =>
        {
            var total = subjects.Sum(s => st.MarksBySubject.GetValueOrDefault(s.SubjectId));
            var pct = Percent(total, maxTotal);
            var allSubjects = subjects.All(s => st.MarksBySubject.GetValueOrDefault(s.SubjectId) >= s.PassMarks);
            var passed = pct >= rules.OverallPassPercent && (!rules.RequireAllSubjectsPass || allSubjects);
            return (st.StudentId, st.ClassId, total, pct, passed);
        }).ToList();

        var gradeRank = Rank(basics.Select(b => (b.StudentId, b.pct)));
        var classRank = new Dictionary<long, int>();
        foreach (var group in basics.GroupBy(b => b.ClassId))
            foreach (var kv in Rank(group.Select(b => (b.StudentId, b.pct)))) classRank[kv.Key] = kv.Value;

        return basics.Select(b => new Computed(b.StudentId, b.ClassId, b.total, maxTotal, b.pct, LetterFor(b.pct, bands), b.passed, classRank[b.StudentId], gradeRank[b.StudentId])).ToList();
    }
}

public interface IExamService
{
    // grading configuration (Exams.Approve to change, Exams.View to read)
    Task<Result<IReadOnlyList<GradeBandDto>>> GetGradeBandsAsync(CancellationToken ct = default);
    Task<Result> SetGradeBandsAsync(IReadOnlyList<GradeBandDto> bands, CancellationToken ct = default);

    Task<Result<IReadOnlyList<ExamDto>>> GetExamsAsync(long yearId, long? gradeId = null, CancellationToken ct = default);
    Task<Result<long>> CreateExamAsync(ExamDto exam, CancellationToken ct = default);
    Task<Result> UpdateExamAsync(ExamDto exam, CancellationToken ct = default);
    Task<Result> DeleteExamAsync(long examId, CancellationToken ct = default);
    Task<Result<IReadOnlyList<ExamSubjectDto>>> GetExamSubjectsAsync(long examId, CancellationToken ct = default);
    /// <summary>Replaces the subjects of a draft exam. Subjects must be taught in the exam's grade; a subject that already has marks cannot be removed.</summary>
    Task<Result> SetExamSubjectsAsync(long examId, IReadOnlyList<ExamSubjectDto> subjects, CancellationToken ct = default);

    Task<Result<IReadOnlyList<MarkSheetRow>>> GetMarkSheetAsync(long examId, long subjectId, long classId, CancellationToken ct = default);
    /// <summary>Saves marks of one subject for one class. Marks must be 0..maximum with at most 2 decimals; absent students have no mark. Approved exams are locked.</summary>
    Task<Result<int>> SaveMarksAsync(long examId, long subjectId, IReadOnlyList<MarkEntry> entries, CancellationToken ct = default);

    /// <summary>Live results of a draft exam, or the stored snapshot of an approved one.</summary>
    Task<Result<IReadOnlyList<ResultRow>>> GetResultsAsync(long examId, long? classId = null, CancellationToken ct = default);
    /// <summary>Checks that every student has every mark, computes ranks and pass/fail, stores the snapshot and locks the exam (Exams.Approve). Nothing is published before this.</summary>
    Task<Result<int>> ApproveAsync(long examId, CancellationToken ct = default);
    /// <summary>Only for approved exams.</summary>
    Task<Result<ReportCard>> GetReportCardAsync(long examId, long studentId, CancellationToken ct = default);
}
