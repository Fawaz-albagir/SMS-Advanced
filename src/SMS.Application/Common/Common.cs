using System.Text.RegularExpressions;

namespace SMS.Application.Common;

/// <summary>Stable error codes returned by services. The UI maps each to an "Err_*" string (dots become underscores).</summary>
public static class ErrorCodes
{
    public const string Forbidden = "Auth.Forbidden";
    public const string NotFound = "Common.NotFound";
    public const string Conflict = "Common.Conflict";          // someone else changed the record first
    public const string Constraint = "Common.Constraint";      // duplicate or referenced record (database constraint)
    public const string Duplicate = "Common.Duplicate";
    public const string InUse = "Common.InUse";
    public const string NameRequired = "Common.NameRequired";
    public const string FileMissing = "Common.FileMissing";
    public const string FileType = "Common.FileType";
    public const string FileTooLarge = "Common.FileTooLarge";

    public const string BackupFailed = "Backup.Failed";
    public const string BackupInvalid = "Backup.Invalid";
    public const string BackupCorrupt = "Backup.Corrupt";
    public const string BackupDestinationInvalid = "Backup.DestinationInvalid";
    public const string BackupRestoreFailed = "Backup.RestoreFailed";

    public const string AttendanceFutureDate = "Attendance.FutureDate";
    public const string AttendanceSessionInvalid = "Attendance.SessionInvalid";
    public const string AttendanceNoEntries = "Attendance.NoEntries";
    public const string AttendanceEntryInvalid = "Attendance.EntryInvalid";
    public const string AttendanceNotInClass = "Attendance.NotInClass";
    public const string AttendanceRangeInvalid = "Attendance.RangeInvalid";

    public const string ExamBandsInvalid = "Exam.BandsInvalid";
    public const string ExamMarksInvalid = "Exam.MarksInvalid";
    public const string ExamMarkMaxInvalid = "Exam.MarkMaxInvalid";
    public const string ExamSubjectNotInGrade = "Exam.SubjectNotInGrade";
    public const string ExamSubjectHasMarks = "Exam.SubjectHasMarks";
    public const string ExamStudentNotInExam = "Exam.StudentNotInExam";
    public const string ExamLocked = "Exam.Locked";
    public const string ExamNoSubjects = "Exam.NoSubjects";
    public const string ExamMarksIncomplete = "Exam.MarksIncomplete";
    public const string ExamNotApproved = "Exam.NotApproved";

    public const string FinanceAmountInvalid = "Finance.AmountInvalid";
    public const string FinanceDateInvalid = "Finance.DateInvalid";
    public const string FinanceOverpayment = "Finance.Overpayment";
    public const string FinanceAllocationMismatch = "Finance.AllocationMismatch";
    public const string FinanceInstallmentsInvalid = "Finance.InstallmentsInvalid";
    public const string FinanceDiscountInvalid = "Finance.DiscountInvalid";
    public const string FinanceDiscountBelowPaid = "Finance.DiscountBelowPaid";
    public const string FinanceFeeCancelled = "Finance.FeeCancelled";
    public const string FinanceFeeHasPayments = "Finance.FeeHasPayments";
    public const string FinanceAlreadyReversed = "Finance.AlreadyReversed";
    public const string FinanceReasonRequired = "Finance.ReasonRequired";
    public const string FinanceDuplicatePayment = "Finance.DuplicatePayment";

    public const string YearNameRequired = "Year.NameRequired";
    public const string YearDatesInvalid = "Year.DatesInvalid";
    public const string YearOverlap = "Year.Overlap";
    public const string TermDatesInvalid = "Term.DatesInvalid";
    public const string TermOutsideYear = "Term.OutsideYear";
    public const string TermOverlap = "Term.Overlap";
    public const string GradeCycle = "Grade.CycleDetected";
    public const string CapacityInvalid = "Class.CapacityInvalid";
    public const string SubjectCodeRequired = "Subject.CodeRequired";
    public const string PeriodsInvalid = "Subject.PeriodsInvalid";

    public const string StudentNameRequired = "Student.NameRequired";
    public const string StudentDobInvalid = "Student.DobInvalid";
    public const string StudentPhoneInvalid = "Student.PhoneInvalid";
    public const string StudentEmailInvalid = "Student.EmailInvalid";
    public const string StudentNationalIdInvalid = "Student.NationalIdInvalid";
    public const string StudentDuplicateNationalId = "Student.DuplicateNationalId";
    public const string StudentPossibleDuplicate = "Student.PossibleDuplicate";
    public const string StudentGuardianRequired = "Student.GuardianRequired";
    public const string StudentMultiplePrimary = "Student.MultiplePrimary";
    public const string StudentInvalidTransition = "Student.InvalidTransition";
    public const string StudentNotActive = "Student.NotActive";
    public const string StudentHasHistory = "Student.HasHistory";
    public const string StudentDateRequired = "Student.DateRequired";

    public const string GuardianNameRequired = "Guardian.NameRequired";
    public const string GuardianPhoneInvalid = "Guardian.PhoneInvalid";
    public const string GuardianEmailInvalid = "Guardian.EmailInvalid";
    public const string GuardianNationalIdInvalid = "Guardian.NationalIdInvalid";
    public const string GuardianDuplicateNationalId = "Guardian.DuplicateNationalId";
    public const string GuardianDuplicateLink = "Guardian.DuplicateLink";
    public const string GuardianLastGuardian = "Guardian.LastGuardian";
    public const string GuardianHasStudents = "Guardian.HasStudents";
    public const string GuardianNotLinked = "Guardian.NotLinked";

    public const string EnrollmentAlreadyEnrolled = "Enrollment.AlreadyEnrolled";
    public const string EnrollmentClassFull = "Enrollment.ClassFull";
    public const string EnrollmentNotEnrolled = "Enrollment.NotEnrolled";
    public const string EnrollmentGradeMismatch = "Enrollment.GradeMismatch";
    public const string EnrollmentSameClass = "Enrollment.SameClass";
    public const string PromotionYearOrder = "Promotion.YearOrder";
    public const string PromotionNoItems = "Promotion.NoItems";
    public const string PromotionTargetRequired = "Promotion.TargetRequired";
    public const string PromotionTargetYearMismatch = "Promotion.TargetYearMismatch";
    public const string PromotionTargetGradeMismatch = "Promotion.TargetGradeMismatch";
    public const string PromotionNotFinalGrade = "Promotion.NotFinalGrade";

    public const string EmployeeNameRequired = "Employee.NameRequired";
    public const string EmployeeJobRequired = "Employee.JobRequired";
    public const string EmployeeHireDateInvalid = "Employee.HireDateInvalid";
    public const string EmployeeContractDateInvalid = "Employee.ContractDateInvalid";
    public const string EmployeeInvalidTransition = "Employee.InvalidTransition";
    public const string EmployeeDateRequired = "Employee.DateRequired";
    public const string EmployeeHasAssignments = "Employee.HasAssignments";
    public const string EmployeeAlreadyTeacher = "Employee.AlreadyTeacher";
    public const string EmployeeDuplicateNationalId = "Employee.DuplicateNationalId";
    public const string TeacherNotActive = "Teacher.NotActive";
    public const string TeacherNotQualified = "Teacher.NotQualified";
    public const string TeacherSubjectNotInGrade = "Teacher.SubjectNotInGrade";
    public const string TeacherOverloaded = "Teacher.Overloaded";
    public const string AssignmentExists = "Assignment.Exists";
    public const string QualificationDegreeRequired = "Qualification.DegreeRequired";
    public const string QualificationYearInvalid = "Qualification.YearInvalid";
}

public sealed record PagedResult<T>(IReadOnlyList<T> Items, int TotalCount, int Page, int PageSize)
{
    public int TotalPages => PageSize <= 0 ? 0 : (int)Math.Ceiling(TotalCount / (double)PageSize);
}

/// <summary>Shared input cleaning and format rules. Used by services and unit-tested without a database.</summary>
public static class InputRules
{
    private static readonly Regex Spaces = new(@"\s+", RegexOptions.Compiled);
    private static readonly Regex Phone = new(@"^\+?[0-9][0-9 \-()]{5,19}$", RegexOptions.Compiled);
    private static readonly Regex Email = new(@"^[^@\s]+@[^@\s]+\.[^@\s]+$", RegexOptions.Compiled);
    private static readonly Regex NationalId = new(@"^[A-Za-z0-9\-/]{4,25}$", RegexOptions.Compiled);

    /// <summary>Trims and collapses inner whitespace. Null becomes "".</summary>
    public static string Clean(string? s) => s is null ? "" : Spaces.Replace(s.Trim(), " ");

    public static string? CleanOrNull(string? s)
    {
        var c = Clean(s);
        return c.Length == 0 ? null : c;
    }

    public static bool IsValidPhone(string? s) => s is not null && Phone.IsMatch(s.Trim());
    public static bool IsValidEmail(string? s) => s is not null && Email.IsMatch(s.Trim());
    public static bool IsValidNationalId(string? s) => s is not null && NationalId.IsMatch(s.Trim());
}

/// <summary>Payload encoded in student ID card QR codes: "SMS1|number|check". The check detects typos and damaged codes; it is not a secret.</summary>
public static class StudentQr
{
    private const string Prefix = "SMS1";

    public static string Build(string studentNumber) => $"{Prefix}|{studentNumber}|{Check(studentNumber)}";

    public static bool TryParse(string? payload, out string studentNumber)
    {
        studentNumber = "";
        var parts = (payload ?? "").Split('|');
        if (parts.Length != 3 || parts[0] != Prefix || parts[1].Length == 0) return false;
        if (!string.Equals(parts[2], Check(parts[1]), StringComparison.Ordinal)) return false;
        studentNumber = parts[1];
        return true;
    }

    private static string Check(string number)
    {
        var hash = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(Prefix + "|" + number));
        return Convert.ToHexString(hash, 0, 3);
    }
}
