using SMS.Domain.Common;

namespace SMS.Domain.Academics;

/// <summary>Minimal academic year created by the first-run wizard. Terms, grades and classes are added in Phase 4.</summary>
public class AcademicYear : BaseEntity, ISoftDeletable
{
    public string Name { get; set; } = "";
    public DateOnly StartDate { get; set; }
    public DateOnly EndDate { get; set; }
    public bool IsCurrent { get; set; }
    public bool IsDeleted { get; set; }
    public DateTime? DeletedAtUtc { get; set; }
}
