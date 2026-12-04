using SMS.Shared;

namespace SMS.Application.Academics;

// One record serves as input and output. Id = 0 when creating. Version is the value last read; an update fails with
// "Common.Conflict" if someone else changed the record in between.
public sealed record YearDto(long Id, string Name, DateOnly StartDate, DateOnly EndDate, bool IsCurrent, long Version);
public sealed record TermDto(long Id, long AcademicYearId, string Name, DateOnly StartDate, DateOnly EndDate, int SortOrder, long Version);
public sealed record StageDto(long Id, string NameAr, string NameEn, int SortOrder, bool IsActive, long Version);
public sealed record GradeDto(long Id, long StageId, string NameAr, string NameEn, int SortOrder, long? NextGradeId, bool IsActive, long Version);
public sealed record ClassroomDto(long Id, string Name, int? Capacity, string? Location, bool IsActive, long Version);
public sealed record ClassDto(long Id, long AcademicYearId, long GradeId, string GradeNameAr, string GradeNameEn, string Name,
    long? ClassroomId, int? Capacity, long? HomeroomTeacherId, int EnrolledCount, long Version);
public sealed record SubjectDto(long Id, string Code, string NameAr, string NameEn, bool IsActive, long Version);
public sealed record GradeSubjectDto(long SubjectId, string SubjectNameAr, string SubjectNameEn, int WeeklyPeriods, bool IsCompulsory);

public interface IAcademicStructureService
{
    // Academic years (Academics.View/Create/Edit/Delete)
    Task<Result<IReadOnlyList<YearDto>>> GetYearsAsync(CancellationToken ct = default);
    Task<Result<long>> CreateYearAsync(YearDto year, CancellationToken ct = default);
    Task<Result> UpdateYearAsync(YearDto year, CancellationToken ct = default);
    /// <summary>Makes this the only current year (Academics.Approve).</summary>
    Task<Result> SetCurrentYearAsync(long yearId, CancellationToken ct = default);

    Task<Result<IReadOnlyList<TermDto>>> GetTermsAsync(long yearId, CancellationToken ct = default);
    Task<Result<long>> CreateTermAsync(TermDto term, CancellationToken ct = default);
    Task<Result> UpdateTermAsync(TermDto term, CancellationToken ct = default);
    Task<Result> DeleteTermAsync(long termId, CancellationToken ct = default);

    Task<Result<IReadOnlyList<StageDto>>> GetStagesAsync(CancellationToken ct = default);
    Task<Result<long>> CreateStageAsync(StageDto stage, CancellationToken ct = default);
    Task<Result> UpdateStageAsync(StageDto stage, CancellationToken ct = default);
    Task<Result> DeleteStageAsync(long stageId, CancellationToken ct = default);

    Task<Result<IReadOnlyList<GradeDto>>> GetGradesAsync(long? stageId = null, CancellationToken ct = default);
    Task<Result<long>> CreateGradeAsync(GradeDto grade, CancellationToken ct = default);
    Task<Result> UpdateGradeAsync(GradeDto grade, CancellationToken ct = default);
    Task<Result> DeleteGradeAsync(long gradeId, CancellationToken ct = default);

    Task<Result<IReadOnlyList<ClassroomDto>>> GetClassroomsAsync(CancellationToken ct = default);
    Task<Result<long>> CreateClassroomAsync(ClassroomDto room, CancellationToken ct = default);
    Task<Result> UpdateClassroomAsync(ClassroomDto room, CancellationToken ct = default);
    Task<Result> DeleteClassroomAsync(long roomId, CancellationToken ct = default);

    Task<Result<IReadOnlyList<ClassDto>>> GetClassesAsync(long yearId, long? gradeId = null, CancellationToken ct = default);
    Task<Result<long>> CreateClassAsync(ClassDto cls, CancellationToken ct = default);
    Task<Result> UpdateClassAsync(ClassDto cls, CancellationToken ct = default);
    Task<Result> DeleteClassAsync(long classId, CancellationToken ct = default);
    /// <summary>Creates the same classes (grade, name, room, capacity) in another year. Existing classes are skipped. Returns how many were created.</summary>
    Task<Result<int>> CopyClassesAsync(long fromYearId, long toYearId, CancellationToken ct = default);

    Task<Result<IReadOnlyList<SubjectDto>>> GetSubjectsAsync(CancellationToken ct = default);
    Task<Result<long>> CreateSubjectAsync(SubjectDto subject, CancellationToken ct = default);
    Task<Result> UpdateSubjectAsync(SubjectDto subject, CancellationToken ct = default);
    Task<Result> DeleteSubjectAsync(long subjectId, CancellationToken ct = default);

    Task<Result<IReadOnlyList<GradeSubjectDto>>> GetGradeSubjectsAsync(long gradeId, CancellationToken ct = default);
    /// <summary>Replaces the full subject list of a grade.</summary>
    Task<Result> SetGradeSubjectsAsync(long gradeId, IReadOnlyList<GradeSubjectDto> subjects, CancellationToken ct = default);
}
