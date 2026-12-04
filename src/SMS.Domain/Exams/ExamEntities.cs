using SMS.Domain.Academics;
using SMS.Domain.Common;
using SMS.Domain.Students;

namespace SMS.Domain.Exams;

public enum ExamType { Quiz = 0, Midterm = 1, Final = 2, Assignment = 3, Other = 4 }
public enum ExamStatus { Draft = 0, Approved = 1 }

public class Exam : BaseEntity
{
    public long AcademicYearId { get; set; }
    public AcademicYear AcademicYear { get; set; } = null!;
    public long? AcademicTermId { get; set; }
    public AcademicTerm? Term { get; set; }
    public long GradeId { get; set; }
    public Grade Grade { get; set; } = null!;
    public string Name { get; set; } = "";
    public ExamType Type { get; set; }
    public DateOnly? Date { get; set; }
    /// <summary>Draft exams can be edited. Approved exams are locked: marks, subjects and results never change again.</summary>
    public ExamStatus Status { get; set; } = ExamStatus.Draft;
    public DateOnly? ApprovedOn { get; set; }
    public List<ExamSubject> Subjects { get; set; } = new();
}

public class ExamSubject : BaseEntity
{
    public long ExamId { get; set; }
    public Exam Exam { get; set; } = null!;
    public long SubjectId { get; set; }
    public Subject Subject { get; set; } = null!;
    public decimal MaxMarks { get; set; }
    public decimal PassMarks { get; set; }
}

public class Mark : BaseEntity
{
    public long ExamSubjectId { get; set; }
    public ExamSubject ExamSubject { get; set; } = null!;
    public long StudentId { get; set; }
    public Student Student { get; set; } = null!;
    /// <summary>Null only when the student was absent.</summary>
    public decimal? MarksObtained { get; set; }
    public bool IsAbsent { get; set; }
}

/// <summary>School-defined grade letters: from this percentage upward the student gets this letter. Nothing is hardcoded.</summary>
public class GradeBand : BaseEntity
{
    public decimal MinPercent { get; set; }
    public string Letter { get; set; } = "";
    public string? DescriptionAr { get; set; }
    public string? DescriptionEn { get; set; }
}

/// <summary>Snapshot written when an exam is approved. Append-only.</summary>
public class ExamResult : BaseEntity, IAppendOnly
{
    public long ExamId { get; set; }
    public Exam Exam { get; set; } = null!;
    public long StudentId { get; set; }
    public Student Student { get; set; } = null!;
    public long SchoolClassId { get; set; }
    public SchoolClass SchoolClass { get; set; } = null!;
    public decimal TotalMarks { get; set; }
    public decimal MaxTotal { get; set; }
    public decimal Percentage { get; set; }
    public string? Letter { get; set; }
    public bool Passed { get; set; }
    public int ClassRank { get; set; }
    public int GradeRank { get; set; }
}
