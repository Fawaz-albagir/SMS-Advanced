using SMS.Domain.Academics;
using SMS.Domain.Common;

namespace SMS.Domain.Students;

public enum StudentStatus { Active = 0, Withdrawn = 1, TransferredOut = 2, Graduated = 3, Archived = 4 }
public enum GuardianRelationship { Father = 0, Mother = 1, Brother = 2, Sister = 3, Grandfather = 4, Grandmother = 5, Uncle = 6, Aunt = 7, LegalGuardian = 8, Other = 9 }
public enum DocumentType { BirthCertificate = 0, IdentityCopy = 1, TransferCertificate = 2, MedicalReport = 3, PreviousResults = 4, Other = 5 }
public enum EnrollmentStatus { Active = 0, ChangedClass = 1, Completed = 2, Withdrawn = 3, TransferredOut = 4 }
public enum EnrollmentOutcome { None = 0, Promoted = 1, Repeated = 2, Graduated = 3 }
public enum TransferType { Internal = 0, Out = 1, In = 2 }

public static class StudentStatusRules
{
    /// <summary>Allowed status changes. Everything else is rejected.</summary>
    public static bool CanTransition(StudentStatus from, StudentStatus to) => (from, to) switch
    {
        (StudentStatus.Active, StudentStatus.Withdrawn or StudentStatus.TransferredOut or StudentStatus.Graduated) => true,
        (StudentStatus.Withdrawn or StudentStatus.TransferredOut, StudentStatus.Active) => true,       // re-admission
        (StudentStatus.Withdrawn or StudentStatus.TransferredOut or StudentStatus.Graduated, StudentStatus.Archived) => true,
        (StudentStatus.Archived, StudentStatus.Withdrawn) => true,                                      // un-archive
        _ => false
    };
}

public class Student : BaseEntity, ISoftDeletable
{
    public string StudentNumber { get; set; } = "";
    public string FullNameAr { get; set; } = "";
    public string? FullNameEn { get; set; }
    public Gender Gender { get; set; }
    public DateOnly DateOfBirth { get; set; }
    public string? PlaceOfBirth { get; set; }
    public string? Nationality { get; set; }
    public string? NationalId { get; set; }
    public string? Address { get; set; }
    public string? Phone { get; set; }
    public string? Email { get; set; }
    public string? BloodType { get; set; }
    public string? MedicalNotes { get; set; }
    public string? PreviousSchool { get; set; }
    public DateOnly AdmissionDate { get; set; }
    /// <summary>Path relative to the Attachments folder.</summary>
    public string? PhotoPath { get; set; }
    public StudentStatus Status { get; set; } = StudentStatus.Active;
    public DateOnly? StatusChangedOn { get; set; }
    public string? StatusReason { get; set; }
    public bool IsDeleted { get; set; }
    public DateTime? DeletedAtUtc { get; set; }

    public List<StudentGuardian> Guardians { get; set; } = new();
    public List<Enrollment> Enrollments { get; set; } = new();
    public List<StudentDocument> Documents { get; set; } = new();
}

public class Guardian : BaseEntity, ISoftDeletable
{
    public string FullNameAr { get; set; } = "";
    public string? FullNameEn { get; set; }
    public string? NationalId { get; set; }
    public string Phone { get; set; } = "";
    public string? AlternatePhone { get; set; }
    public string? Email { get; set; }
    public string? Address { get; set; }
    public string? Occupation { get; set; }
    public bool IsDeleted { get; set; }
    public DateTime? DeletedAtUtc { get; set; }

    public List<StudentGuardian> Students { get; set; } = new();
}

/// <summary>Many-to-many link between students and guardians (siblings share a guardian).</summary>
public class StudentGuardian
{
    public long StudentId { get; set; }
    public Student Student { get; set; } = null!;
    public long GuardianId { get; set; }
    public Guardian Guardian { get; set; } = null!;
    public GuardianRelationship Relationship { get; set; }
    public string? RelationshipNote { get; set; }
    /// <summary>Exactly one per student (enforced by a filtered unique index).</summary>
    public bool IsPrimaryContact { get; set; }
    public bool IsEmergencyContact { get; set; }
    public bool IsFinancialResponsible { get; set; }
    public bool CanPickUp { get; set; } = true;
}

public class StudentDocument : BaseEntity, ISoftDeletable
{
    public long StudentId { get; set; }
    public Student Student { get; set; } = null!;
    public DocumentType Type { get; set; }
    public string Title { get; set; } = "";
    public string FilePath { get; set; } = "";
    public string OriginalFileName { get; set; } = "";
    public long SizeBytes { get; set; }
    public string Sha256 { get; set; } = "";
    public bool IsDeleted { get; set; }
    public DateTime? DeletedAtUtc { get; set; }
}

/// <summary>A student's place in a class for one academic year. Class changes and year ends close the row and open a new one, so history is kept.</summary>
public class Enrollment : BaseEntity
{
    public long StudentId { get; set; }
    public Student Student { get; set; } = null!;
    public long AcademicYearId { get; set; }
    public AcademicYear AcademicYear { get; set; } = null!;
    public long SchoolClassId { get; set; }
    public SchoolClass SchoolClass { get; set; } = null!;
    public DateOnly EnrolledOn { get; set; }
    public DateOnly? EndedOn { get; set; }
    public EnrollmentStatus Status { get; set; } = EnrollmentStatus.Active;
    public EnrollmentOutcome Outcome { get; set; }
    public string? EndReason { get; set; }
}

/// <summary>History of class changes and school transfers. Append-only.</summary>
public class StudentTransfer : BaseEntity, IAppendOnly
{
    public long StudentId { get; set; }
    public Student Student { get; set; } = null!;
    public TransferType Type { get; set; }
    public DateOnly Date { get; set; }
    public long? FromClassId { get; set; }
    public long? ToClassId { get; set; }
    public string? OtherSchool { get; set; }
    public string? Reason { get; set; }
}
