using SMS.Application.Common;
using SMS.Domain.Common;
using SMS.Domain.Students;
using SMS.Shared;

namespace SMS.Application.Students;

public sealed record StudentDto(long Id, string StudentNumber, string FullNameAr, string? FullNameEn, Gender Gender, DateOnly DateOfBirth,
    string? PlaceOfBirth, string? Nationality, string? NationalId, string? Address, string? Phone, string? Email,
    string? BloodType, string? MedicalNotes, string? PreviousSchool, DateOnly AdmissionDate, string? PhotoPath,
    StudentStatus Status, DateOnly? StatusChangedOn, string? StatusReason, long Version);

public sealed record GuardianDto(long Id, string FullNameAr, string? FullNameEn, string? NationalId, string Phone,
    string? AlternatePhone, string? Email, string? Address, string? Occupation, long Version);

public sealed record GuardianLinkDto(long StudentId, long GuardianId, string GuardianNameAr, string GuardianPhone, string StudentNumber,
    string StudentNameAr, GuardianRelationship Relationship, string? RelationshipNote, bool IsPrimaryContact,
    bool IsEmergencyContact, bool IsFinancialResponsible, bool CanPickUp);

/// <summary>Either link an existing guardian (siblings share one) or create a new one.</summary>
public sealed record GuardianLinkInput(long? ExistingGuardianId, GuardianDto? NewGuardian, GuardianRelationship Relationship,
    string? RelationshipNote, bool IsPrimaryContact, bool IsEmergencyContact, bool IsFinancialResponsible, bool CanPickUp = true);

public sealed record RegisterStudentRequest(StudentDto Student, IReadOnlyList<GuardianLinkInput> Guardians,
    long? EnrollClassId, DateOnly? EnrollDate, bool AllowPossibleDuplicate = false);
public sealed record RegisteredStudent(long StudentId, string StudentNumber);

public sealed record StudentDocumentDto(long Id, long StudentId, DocumentType Type, string Title, string FilePath,
    string OriginalFileName, long SizeBytes, DateTime UploadedAtUtc);

public sealed record StudentDetail(StudentDto Student, IReadOnlyList<GuardianLinkDto> Guardians,
    IReadOnlyList<StudentDocumentDto> Documents, long? CurrentClassId, string? CurrentClassName, string? CurrentGradeNameAr);

public enum StudentSort { Number = 0, Name = 1, Newest = 2 }

/// <param name="YearId">Academic year used to find the current class. Null = the current year.</param>
public sealed record StudentQuery(string? Text = null, StudentStatus? Status = null, long? YearId = null, long? GradeId = null,
    long? ClassId = null, Gender? Gender = null, bool IncludeArchived = false, int Page = 1, int PageSize = 25,
    StudentSort Sort = StudentSort.Number);

public sealed record StudentListItem(long Id, string StudentNumber, string FullNameAr, string? FullNameEn, Gender Gender,
    DateOnly DateOfBirth, StudentStatus Status, string? ClassName, string? GradeNameAr, string? GradeNameEn,
    string? PrimaryGuardianName, string? PrimaryGuardianPhone, long Version);

public sealed record StatusChange(StudentStatus NewStatus, DateOnly Date, string? Reason, string? OtherSchool = null);

public sealed record StudentIdCardData(string StudentNumber, string FullNameAr, string? FullNameEn, DateOnly DateOfBirth,
    string? GradeNameAr, string? GradeNameEn, string? ClassName, string? AcademicYear, string? PhotoFullPath, string QrPayload);

public interface IStudentService
{
    /// <summary>Registers a student, creates/links guardians and optionally enrols in a class, all in one transaction (Students.Create).</summary>
    Task<Result<RegisteredStudent>> RegisterAsync(RegisterStudentRequest request, CancellationToken ct = default);
    Task<Result> UpdateAsync(StudentDto student, CancellationToken ct = default);
    Task<Result<StudentDetail>> GetAsync(long studentId, CancellationToken ct = default);
    Task<Result<PagedResult<StudentListItem>>> SearchAsync(StudentQuery query, CancellationToken ct = default);

    /// <summary>Withdraw, transfer out, graduate, archive, re-admit. Closes the open enrollment where needed.
    /// Archive and un-archive need Students.Archive; the others need Students.Edit.</summary>
    Task<Result> ChangeStatusAsync(long studentId, StatusChange change, CancellationToken ct = default);
    /// <summary>Soft delete for records entered by mistake. Refused once a student has enrollments or transfers (Students.Delete).</summary>
    Task<Result> DeleteAsync(long studentId, CancellationToken ct = default);

    Task<Result<string>> SetPhotoAsync(long studentId, string sourceFilePath, CancellationToken ct = default);
    Task<Result<long>> AddDocumentAsync(long studentId, DocumentType type, string title, string sourceFilePath, CancellationToken ct = default);
    Task<Result> RemoveDocumentAsync(long documentId, CancellationToken ct = default);

    /// <summary>Writes the matching students to a UTF-8 CSV file (opens correctly in Excel with Arabic) in the Exports folder (Students.Export).</summary>
    Task<Result<string>> ExportCsvAsync(StudentQuery query, CancellationToken ct = default);
    Task<Result<StudentIdCardData>> GetIdCardDataAsync(long studentId, CancellationToken ct = default);
}

public interface IGuardianService
{
    Task<Result<long>> CreateAsync(GuardianDto guardian, CancellationToken ct = default);
    Task<Result> UpdateAsync(GuardianDto guardian, CancellationToken ct = default);
    Task<Result<GuardianDto>> GetAsync(long guardianId, CancellationToken ct = default);
    /// <summary>Search by name, phone or national id.</summary>
    Task<Result<PagedResult<GuardianDto>>> SearchAsync(string? text, int page = 1, int pageSize = 25, CancellationToken ct = default);
    Task<Result> DeleteAsync(long guardianId, CancellationToken ct = default);

    Task<Result<IReadOnlyList<GuardianLinkDto>>> GetLinksForStudentAsync(long studentId, CancellationToken ct = default);
    Task<Result<IReadOnlyList<GuardianLinkDto>>> GetLinksForGuardianAsync(long guardianId, CancellationToken ct = default);
    Task<Result> LinkAsync(long studentId, GuardianLinkInput link, CancellationToken ct = default);
    Task<Result> UpdateLinkAsync(long studentId, long guardianId, GuardianLinkInput link, CancellationToken ct = default);
    Task<Result> UnlinkAsync(long studentId, long guardianId, CancellationToken ct = default);
    Task<Result> SetPrimaryAsync(long studentId, long guardianId, CancellationToken ct = default);
}

public sealed record EnrollmentDto(long Id, long StudentId, long AcademicYearId, long SchoolClassId, string ClassName,
    string GradeNameAr, string GradeNameEn, DateOnly EnrolledOn, DateOnly? EndedOn, EnrollmentStatus Status,
    EnrollmentOutcome Outcome, string? EndReason);
public sealed record RosterItem(long StudentId, string StudentNumber, string FullNameAr, string? FullNameEn, Gender Gender, DateOnly EnrolledOn);

public sealed record PromotionCandidate(long StudentId, string StudentNumber, string FullNameAr, long CurrentClassId,
    string CurrentClassName, long CurrentGradeId, string GradeNameAr, EnrollmentOutcome SuggestedOutcome, long? SuggestedTargetClassId);
public sealed record PromotionItem(long StudentId, EnrollmentOutcome Outcome, long? TargetClassId);
public sealed record PromotionRequest(long FromYearId, long ToYearId, DateOnly EffectiveDate, IReadOnlyList<PromotionItem> Items);

public interface IEnrollmentService
{
    /// <summary>Places an active student in a class (Students.Edit). One active enrollment per student per year; class capacity is enforced.</summary>
    Task<Result<long>> EnrollAsync(long studentId, long classId, DateOnly date, CancellationToken ct = default);
    /// <summary>Moves a student to another class of the same year. Same grade unless allowDifferentGrade. Recorded as an internal transfer.</summary>
    Task<Result> ChangeClassAsync(long studentId, long newClassId, DateOnly date, string? reason, bool allowDifferentGrade = false, CancellationToken ct = default);
    Task<Result<IReadOnlyList<EnrollmentDto>>> GetStudentEnrollmentsAsync(long studentId, CancellationToken ct = default);
    Task<Result<IReadOnlyList<RosterItem>>> GetClassRosterAsync(long classId, CancellationToken ct = default);

    /// <summary>Proposes outcomes for students actively enrolled in the old year. Nothing is changed.</summary>
    Task<Result<IReadOnlyList<PromotionCandidate>>> GetPromotionCandidatesAsync(long fromYearId, long toYearId, long? classId = null, CancellationToken ct = default);
    /// <summary>Applies all outcomes atomically (Academics.Approve): all succeed or none. Returns the number of students processed.
    /// On failure Result.Message names the first student that blocked it.</summary>
    Task<Result<int>> PromoteAsync(PromotionRequest request, CancellationToken ct = default);
}
