using SMS.Domain.Common;

namespace SMS.Domain.Settings;

public class SystemSetting
{
    public string Key { get; set; } = "";
    public string Value { get; set; } = "";
    public DateTime UpdatedAtUtc { get; set; }
}

/// <summary>
/// Named counters for human-facing numbers (student number, receipt number).
/// Incremented inside the caller's database transaction, so a rolled-back operation does not burn a number.
/// </summary>
public class NumberSequence
{
    public string Name { get; set; } = "";
    public string Prefix { get; set; } = "";
    public long NextValue { get; set; } = 1;
    public int PadWidth { get; set; } = 6;
    public long Version { get; set; }
}

public enum BackupKind { Manual = 0, Automatic = 1, PreRestore = 2 }
public enum BackupStatus { Verified = 0, Failed = 1 }

public class BackupHistory : BaseEntity
{
    public string FilePath { get; set; } = "";
    public long SizeBytes { get; set; }
    public string Sha256 { get; set; } = "";
    public BackupKind Kind { get; set; }
    public BackupStatus Status { get; set; }
    public string? Notes { get; set; }
}

public static class SettingKeys
{
    public const string SchoolName = "School.Name";
    public const string SchoolNameEn = "School.NameEn";
    public const string SchoolAddress = "School.Address";
    public const string SchoolPhone = "School.Phone";
    public const string SchoolEmail = "School.Email";
    public const string SchoolLogoPath = "School.LogoPath";
    public const string Language = "App.Language";
    public const string CurrencyCode = "Currency.Code";
    public const string SetupCompleted = "Setup.Completed";
    public const string SchemaVersion = "Db.SchemaVersion";
    public const string SessionTimeoutMinutes = "Security.SessionTimeoutMinutes";
    public const string MaxFailedLogins = "Security.MaxFailedLogins";
    public const string LockoutMinutes = "Security.LockoutMinutes";
    public const string BackupAutoEnabled = "Backup.AutoEnabled";
    public const string BackupAutoIntervalHours = "Backup.AutoIntervalHours";
    public const string BackupKeepAutomatic = "Backup.KeepAutomatic";
    public const string BackupDestination = "Backup.Destination";
    public const string AttendanceLateCountsAsPresent = "Attendance.LateCountsAsPresent";
    public const string AttendanceExcusedCountsAsPresent = "Attendance.ExcusedCountsAsPresent";
    public const string ExamOverallPassPercent = "Exams.OverallPassPercent";
    public const string ExamRequireAllSubjectsPass = "Exams.RequireAllSubjectsPass";
    public const string RequireGuardian = "Students.RequireGuardian";
    public const string RequireTeacherQualification = "Academics.RequireTeacherQualification";
}

public static class SequenceNames
{
    public const string StudentNumber = "StudentNumber";
    public const string ReceiptNumber = "ReceiptNumber";
    public const string EmployeeNumber = "EmployeeNumber";
    public const string ExpenseNumber = "ExpenseNumber";
}
