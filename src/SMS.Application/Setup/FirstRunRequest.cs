namespace SMS.Application.Abstractions;

public sealed class FirstRunRequest
{
    public string SchoolName { get; set; } = "";
    public string? SchoolNameEn { get; set; }
    public string? Address { get; set; }
    public string? Phone { get; set; }
    public string? Email { get; set; }
    /// <summary>Optional path to a PNG/JPG chosen by the user; copied into the Attachments folder.</summary>
    public string? LogoSourcePath { get; set; }
    public string AdminUsername { get; set; } = "";
    public string AdminFullName { get; set; } = "";
    public string AdminPassword { get; set; } = "";
    public string AcademicYearName { get; set; } = "";
    public DateOnly AcademicYearStart { get; set; }
    public DateOnly AcademicYearEnd { get; set; }
    public string Language { get; set; } = "ar";
}
