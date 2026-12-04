using Microsoft.Extensions.DependencyInjection;
using SMS.Application.Academics;
using SMS.Application.Staff;
using SMS.Application.Students;
using SMS.Domain.Common;
using SMS.Domain.Staff;
using SMS.Domain.Students;
using SMS.Shared;

namespace SMS.IntegrationTests;

/// <summary>Ids of a small but complete school structure used by the Phase 4 tests.</summary>
public sealed record Layout(long Year1, long Year2, long Stage, long G1, long G2, long G3,
    long C1A, long C1B, long C2A, long C3A, long Y2C1A, long Y2C2A, long Y2C3A, long Math, long Arabic);

public static class Fx
{
    public static T Svc<T>(this AsyncServiceScope s) where T : notnull => s.ServiceProvider.GetRequiredService<T>();

    public static T Svc2<T>(this AsyncServiceScope s) where T : notnull => s.ServiceProvider.GetRequiredService<T>();

    public static T Ok<T>(Result<T> r)
    {
        Assert.True(r.IsSuccess, $"expected success, got {r.ErrorCode} {r.Message}");
        return r.Value!;
    }

    public static void Ok(Result r) => Assert.True(r.IsSuccess, $"expected success, got {r.ErrorCode} {r.Message}");

    public static void Fails(Result r, string code) { Assert.True(r.IsFailure, "expected failure"); Assert.Equal(code, r.ErrorCode); }

    public static ClassDto Cls(long year, long grade, string name, int? capacity = null) =>
        new(0, year, grade, "", "", name, null, capacity, null, 0, 0);

    /// <summary>Signs in as administrator and builds: 2 years (2026/27 current, 2027/28), grades 1→2→3 (3 is final), classes, 2 subjects.</summary>
    public static async Task<Layout> BuildLayoutAsync(TestDb t)
    {
        t.SignInAdmin();
        await using var s = t.Scope();
        var ac = s.Svc<IAcademicStructureService>();

        var y1 = Ok(await ac.CreateYearAsync(new YearDto(0, "2026/2027", new(2026, 9, 1), new(2027, 6, 30), false, 0)));
        var y2 = Ok(await ac.CreateYearAsync(new YearDto(0, "2027/2028", new(2027, 9, 1), new(2028, 6, 30), false, 0)));
        Ok(await ac.SetCurrentYearAsync(y1));

        var stage = Ok(await ac.CreateStageAsync(new StageDto(0, "المرحلة الأساسية", "Basic", 1, true, 0)));
        var g3 = Ok(await ac.CreateGradeAsync(new GradeDto(0, stage, "الصف الثالث", "Grade 3", 3, null, true, 0)));
        var g2 = Ok(await ac.CreateGradeAsync(new GradeDto(0, stage, "الصف الثاني", "Grade 2", 2, g3, true, 0)));
        var g1 = Ok(await ac.CreateGradeAsync(new GradeDto(0, stage, "الصف الأول", "Grade 1", 1, g2, true, 0)));

        var c1a = Ok(await ac.CreateClassAsync(Cls(y1, g1, "أ")));
        var c1b = Ok(await ac.CreateClassAsync(Cls(y1, g1, "ب")));
        var c2a = Ok(await ac.CreateClassAsync(Cls(y1, g2, "أ")));
        var c3a = Ok(await ac.CreateClassAsync(Cls(y1, g3, "أ")));
        var y2c1a = Ok(await ac.CreateClassAsync(Cls(y2, g1, "أ")));
        var y2c2a = Ok(await ac.CreateClassAsync(Cls(y2, g2, "أ")));
        var y2c3a = Ok(await ac.CreateClassAsync(Cls(y2, g3, "أ")));

        var math = Ok(await ac.CreateSubjectAsync(new SubjectDto(0, "math", "الرياضيات", "Mathematics", true, 0)));
        var arabic = Ok(await ac.CreateSubjectAsync(new SubjectDto(0, "ARAB", "اللغة العربية", "Arabic", true, 0)));
        foreach (var g in new[] { g1, g2 })
            Ok(await ac.SetGradeSubjectsAsync(g, new[]
            {
                new GradeSubjectDto(math, "", "", 5, true),
                new GradeSubjectDto(arabic, "", "", 6, true)
            }));

        return new Layout(y1, y2, stage, g1, g2, g3, c1a, c1b, c2a, c3a, y2c1a, y2c2a, y2c3a, math, arabic);
    }

    public static StudentDto NewStudent(string nameAr = "أحمد محمد علي", DateOnly? dob = null, string? nationalId = null) =>
        new(0, "", nameAr, "Ahmed Mohamed", Gender.Male, dob ?? new DateOnly(2018, 3, 5), null, null, nationalId, null, null, null,
            null, null, null, new DateOnly(2026, 9, 1), null, StudentStatus.Active, null, null, 0);

    public static GuardianDto NewGuardian(string name = "محمد علي حسن", string phone = "0912345678", string? nationalId = null) =>
        new(0, name, null, nationalId, phone, null, null, null, null, 0);

    public static GuardianLinkInput NewLink(string name = "محمد علي حسن", string phone = "0912345678", bool primary = false, bool emergency = false) =>
        new(null, NewGuardian(name, phone), GuardianRelationship.Father, null, primary, emergency, false);

    public static async Task<RegisteredStudent> RegisterAsync(TestDb t, long? classId = null, string nameAr = "أحمد محمد علي",
        DateOnly? dob = null, string? nationalId = null, IReadOnlyList<GuardianLinkInput>? guardians = null)
    {
        await using var s = t.Scope();
        return Ok(await s.Svc<IStudentService>().RegisterAsync(new RegisterStudentRequest(
            NewStudent(nameAr, dob, nationalId), guardians ?? new[] { NewLink(nameAr + " (ولي)", UniquePhone()) },
            classId, classId is null ? null : new DateOnly(2026, 9, 1))));
    }

    private static int _phone = 100000;
    public static string UniquePhone() => "0912" + Interlocked.Increment(ref _phone);

    public static EmployeeDto NewEmployee(string nameAr = "فاطمة أحمد", string job = "معلمة", string? nationalId = null) =>
        new(0, "", nameAr, "Fatima Ahmed", Gender.Female, new DateOnly(1990, 1, 1), nationalId, "0911111111", null, null, job, null,
            new DateOnly(2024, 9, 1), EmploymentType.FullTime, null, null, null, EmployeeStatus.Active, null, null, false, 0);

    /// <summary>Creates an employee and a teacher profile qualified for the given subjects.</summary>
    public static async Task<long> NewTeacherAsync(TestDb t, string nameAr = "فاطمة أحمد", int? maxPeriods = null, params long[] subjects)
    {
        await using var s = t.Scope();
        var staff = s.Svc<IStaffService>();
        var emp = Ok(await staff.CreateEmployeeAsync(NewEmployee(nameAr)));
        return Ok(await staff.CreateTeacherAsync(emp, "Test", maxPeriods, subjects));
    }
}
