using SMS.Domain.Common;
using SMS.Domain.Staff;

namespace SMS.Domain.Academics;

public class AcademicTerm : BaseEntity
{
    public long AcademicYearId { get; set; }
    public AcademicYear AcademicYear { get; set; } = null!;
    public string Name { get; set; } = "";
    public DateOnly StartDate { get; set; }
    public DateOnly EndDate { get; set; }
    public int SortOrder { get; set; }
}

/// <summary>A stage such as Basic or Secondary. Names and order are data entered by the school, not hardcoded.</summary>
public class EducationalStage : BaseEntity
{
    public string NameAr { get; set; } = "";
    public string NameEn { get; set; } = "";
    public int SortOrder { get; set; }
    public bool IsActive { get; set; } = true;
    public List<Grade> Grades { get; set; } = new();
}

public class Grade : BaseEntity
{
    public long EducationalStageId { get; set; }
    public EducationalStage Stage { get; set; } = null!;
    public string NameAr { get; set; } = "";
    public string NameEn { get; set; } = "";
    public int SortOrder { get; set; }
    /// <summary>Promotion rule: the grade a student moves to. Null = final grade (students graduate).</summary>
    public long? NextGradeId { get; set; }
    public Grade? NextGrade { get; set; }
    public bool IsActive { get; set; } = true;
}

/// <summary>A physical room.</summary>
public class Classroom : BaseEntity
{
    public string Name { get; set; } = "";
    public int? Capacity { get; set; }
    public string? Location { get; set; }
    public bool IsActive { get; set; } = true;
}

/// <summary>A class (section) of one grade in one academic year, e.g. "Grade 3 - A" in 2026/2027.</summary>
public class SchoolClass : BaseEntity
{
    public long AcademicYearId { get; set; }
    public AcademicYear AcademicYear { get; set; } = null!;
    public long GradeId { get; set; }
    public Grade Grade { get; set; } = null!;
    public string Name { get; set; } = "";
    public long? ClassroomId { get; set; }
    public Classroom? Classroom { get; set; }
    /// <summary>Overrides the classroom capacity. Null on both = no limit.</summary>
    public int? Capacity { get; set; }
    public long? HomeroomTeacherId { get; set; }
    public Teacher? HomeroomTeacher { get; set; }
}

public class Subject : BaseEntity
{
    public string Code { get; set; } = "";
    public string NameAr { get; set; } = "";
    public string NameEn { get; set; } = "";
    public bool IsActive { get; set; } = true;
}

/// <summary>Which subjects a grade teaches, and how many periods per week.</summary>
public class GradeSubject
{
    public long GradeId { get; set; }
    public Grade Grade { get; set; } = null!;
    public long SubjectId { get; set; }
    public Subject Subject { get; set; } = null!;
    public int WeeklyPeriods { get; set; }
    public bool IsCompulsory { get; set; } = true;
}
