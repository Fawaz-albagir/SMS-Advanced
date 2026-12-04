using System.Linq.Expressions;
using SMS.Application.Common;
using SMS.Application.Students;
using SMS.Domain.Students;

namespace SMS.Persistence.Services;

internal static class GuardianRules
{
    public static string? Validate(GuardianDto g)
    {
        if (InputRules.Clean(g.FullNameAr).Length == 0) return ErrorCodes.GuardianNameRequired;
        if (!InputRules.IsValidPhone(g.Phone)) return ErrorCodes.GuardianPhoneInvalid;
        if (!string.IsNullOrWhiteSpace(g.AlternatePhone) && !InputRules.IsValidPhone(g.AlternatePhone)) return ErrorCodes.GuardianPhoneInvalid;
        if (!string.IsNullOrWhiteSpace(g.Email) && !InputRules.IsValidEmail(g.Email)) return ErrorCodes.GuardianEmailInvalid;
        if (!string.IsNullOrWhiteSpace(g.NationalId) && !InputRules.IsValidNationalId(g.NationalId)) return ErrorCodes.GuardianNationalIdInvalid;
        return null;
    }

    public static void Apply(Guardian e, GuardianDto g)
    {
        e.FullNameAr = InputRules.Clean(g.FullNameAr);
        e.FullNameEn = InputRules.CleanOrNull(g.FullNameEn);
        e.NationalId = InputRules.CleanOrNull(g.NationalId);
        e.Phone = InputRules.Clean(g.Phone);
        e.AlternatePhone = InputRules.CleanOrNull(g.AlternatePhone);
        e.Email = InputRules.CleanOrNull(g.Email);
        e.Address = InputRules.CleanOrNull(g.Address);
        e.Occupation = InputRules.CleanOrNull(g.Occupation);
    }

    public static readonly Expression<Func<Guardian, GuardianDto>> ToDto = g =>
        new GuardianDto(g.Id, g.FullNameAr, g.FullNameEn, g.NationalId, g.Phone, g.AlternatePhone, g.Email, g.Address, g.Occupation, g.Version);

    public static readonly Expression<Func<StudentGuardian, GuardianLinkDto>> LinkToDto = sg =>
        new GuardianLinkDto(sg.StudentId, sg.GuardianId, sg.Guardian.FullNameAr, sg.Guardian.Phone, sg.Student.StudentNumber,
            sg.Student.FullNameAr, sg.Relationship, sg.RelationshipNote, sg.IsPrimaryContact, sg.IsEmergencyContact,
            sg.IsFinancialResponsible, sg.CanPickUp);
}

internal static class StudentRules
{
    public static string? Validate(StudentDto s, DateOnly today)
    {
        if (InputRules.Clean(s.FullNameAr).Length == 0) return ErrorCodes.StudentNameRequired;
        if (s.DateOfBirth > today || s.DateOfBirth < new DateOnly(1900, 1, 1)) return ErrorCodes.StudentDobInvalid;
        if (s.AdmissionDate < s.DateOfBirth) return ErrorCodes.StudentDobInvalid;
        if (!string.IsNullOrWhiteSpace(s.Phone) && !InputRules.IsValidPhone(s.Phone)) return ErrorCodes.StudentPhoneInvalid;
        if (!string.IsNullOrWhiteSpace(s.Email) && !InputRules.IsValidEmail(s.Email)) return ErrorCodes.StudentEmailInvalid;
        if (!string.IsNullOrWhiteSpace(s.NationalId) && !InputRules.IsValidNationalId(s.NationalId)) return ErrorCodes.StudentNationalIdInvalid;
        return null;
    }

    /// <summary>Copies editable profile fields (never the number, status, photo or audit columns).</summary>
    public static void Apply(Student e, StudentDto s)
    {
        e.FullNameAr = InputRules.Clean(s.FullNameAr);
        e.FullNameEn = InputRules.CleanOrNull(s.FullNameEn);
        e.Gender = s.Gender;
        e.DateOfBirth = s.DateOfBirth;
        e.PlaceOfBirth = InputRules.CleanOrNull(s.PlaceOfBirth);
        e.Nationality = InputRules.CleanOrNull(s.Nationality);
        e.NationalId = InputRules.CleanOrNull(s.NationalId);
        e.Address = InputRules.CleanOrNull(s.Address);
        e.Phone = InputRules.CleanOrNull(s.Phone);
        e.Email = InputRules.CleanOrNull(s.Email);
        e.BloodType = InputRules.CleanOrNull(s.BloodType);
        e.MedicalNotes = InputRules.CleanOrNull(s.MedicalNotes);
        e.PreviousSchool = InputRules.CleanOrNull(s.PreviousSchool);
        e.AdmissionDate = s.AdmissionDate;
    }

    public static StudentDto ToDto(Student s) =>
        new(s.Id, s.StudentNumber, s.FullNameAr, s.FullNameEn, s.Gender, s.DateOfBirth, s.PlaceOfBirth, s.Nationality, s.NationalId,
            s.Address, s.Phone, s.Email, s.BloodType, s.MedicalNotes, s.PreviousSchool, s.AdmissionDate, s.PhotoPath,
            s.Status, s.StatusChangedOn, s.StatusReason, s.Version);
}
