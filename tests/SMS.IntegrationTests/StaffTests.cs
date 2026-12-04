using Microsoft.EntityFrameworkCore;
using SMS.Application.Academics;
using SMS.Application.Common;
using SMS.Application.Staff;
using SMS.Domain.Security;
using SMS.Domain.Settings;
using SMS.Domain.Staff;
using SMS.Persistence;

namespace SMS.IntegrationTests;

public class StaffTests
{
    private static readonly DateOnly D = new(2026, 11, 1);

    [Fact]
    public async Task Employee_Create_Numbering_Validation_Duplicates()
    {
        await using var t = await TestDb.CreateAsync();
        t.SignInAdmin();
        await using var s = t.Scope();
        var svc = s.Svc<IStaffService>();

        var id1 = Fx.Ok(await svc.CreateEmployeeAsync(Fx.NewEmployee("موظف أول", nationalId: "EMP-1")));
        var id2 = Fx.Ok(await svc.CreateEmployeeAsync(Fx.NewEmployee("موظف ثان")));
        Assert.Equal("E-000001", Fx.Ok(await svc.GetEmployeeAsync(id1)).EmployeeNumber);
        Assert.Equal("E-000002", Fx.Ok(await svc.GetEmployeeAsync(id2)).EmployeeNumber);

        Fx.Fails(await svc.CreateEmployeeAsync(Fx.NewEmployee("   ")), ErrorCodes.EmployeeNameRequired);
        Fx.Fails(await svc.CreateEmployeeAsync(Fx.NewEmployee(job: " ")), ErrorCodes.EmployeeJobRequired);
        Fx.Fails(await svc.CreateEmployeeAsync(Fx.NewEmployee("x", nationalId: "EMP-1")), ErrorCodes.EmployeeDuplicateNationalId);
        Fx.Fails(await svc.CreateEmployeeAsync(Fx.NewEmployee() with { HireDate = new DateOnly(1900, 1, 1) }), ErrorCodes.EmployeeHireDateInvalid);
        Fx.Fails(await svc.CreateEmployeeAsync(Fx.NewEmployee() with { ContractEndDate = new DateOnly(2000, 1, 1) }), ErrorCodes.EmployeeContractDateInvalid);
        Fx.Fails(await svc.CreateEmployeeAsync(Fx.NewEmployee() with { Phone = "x" }), ErrorCodes.StudentPhoneInvalid);
        Fx.Fails(await svc.CreateEmployeeAsync(Fx.NewEmployee() with { DateOfBirth = new DateOnly(2090, 1, 1) }), ErrorCodes.StudentDobInvalid);
        Assert.Equal(2, Fx.Ok(await svc.SearchEmployeesAsync(new EmployeeQuery())).TotalCount);   // nothing leaked from the failures

        var dto = Fx.Ok(await svc.GetEmployeeAsync(id1));
        Fx.Ok(await svc.UpdateEmployeeAsync(dto with { JobTitle = "رئيس القسم", Department = "العلوم" }));
        Fx.Fails(await svc.UpdateEmployeeAsync(dto with { JobTitle = "قديم" }), ErrorCodes.Conflict);
        Assert.Equal("E-000001", Fx.Ok(await svc.GetEmployeeAsync(id1)).EmployeeNumber);   // number cannot change
    }

    [Fact]
    public async Task Employee_Search_Filters()
    {
        await using var t = await TestDb.CreateAsync();
        var l = await Fx.BuildLayoutAsync(t);
        await Fx.NewTeacherAsync(t, "معلمة الرياضيات", null, l.Math);
        await using var s = t.Scope();
        var svc = s.Svc<IStaffService>();
        Fx.Ok(await svc.CreateEmployeeAsync(Fx.NewEmployee("محاسب", "محاسب") with { EmploymentType = EmploymentType.Contract }));

        Assert.Equal(2, Fx.Ok(await svc.SearchEmployeesAsync(new EmployeeQuery())).TotalCount);
        Assert.Equal(1, Fx.Ok(await svc.SearchEmployeesAsync(new EmployeeQuery(IsTeacher: true))).TotalCount);
        Assert.Equal(1, Fx.Ok(await svc.SearchEmployeesAsync(new EmployeeQuery(IsTeacher: false))).TotalCount);
        Assert.Equal(1, Fx.Ok(await svc.SearchEmployeesAsync(new EmployeeQuery(EmploymentType: EmploymentType.Contract))).TotalCount);
        Assert.Equal(1, Fx.Ok(await svc.SearchEmployeesAsync(new EmployeeQuery(Text: "الرياضيات"))).TotalCount);
        Assert.Equal(1, Fx.Ok(await svc.SearchEmployeesAsync(new EmployeeQuery(Text: "E-000002"))).TotalCount);
        Assert.Equal(2, Fx.Ok(await svc.SearchEmployeesAsync(new EmployeeQuery(Status: EmployeeStatus.Active))).TotalCount);
    }

    [Fact]
    public async Task Status_Transitions_AndAssignmentsBlockEndingEmployment()
    {
        await using var t = await TestDb.CreateAsync();
        var l = await Fx.BuildLayoutAsync(t);
        var teacherId = await Fx.NewTeacherAsync(t, "معلمة", null, l.Math);
        await using var s = t.Scope();
        var staff = s.Svc<IStaffService>();
        var empId = Fx.Ok(await staff.GetTeachersAsync(false)).Single().EmployeeId;

        Fx.Ok(await staff.ChangeEmployeeStatusAsync(empId, EmployeeStatus.OnLeave, D, "Maternity leave"));
        Fx.Ok(await staff.ChangeEmployeeStatusAsync(empId, EmployeeStatus.Active, D.AddDays(30), null));
        Fx.Fails(await staff.ChangeEmployeeStatusAsync(empId, EmployeeStatus.Active, D, null), ErrorCodes.EmployeeInvalidTransition);   // same status
        Fx.Fails(await staff.ChangeEmployeeStatusAsync(empId, EmployeeStatus.Resigned, default, null), ErrorCodes.EmployeeDateRequired);

        // A teacher with a class assignment (or homeroom) cannot leave until relieved.
        var assignment = Fx.Ok(await staff.AssignAsync(teacherId, l.C1A, l.Math));
        Fx.Fails(await staff.ChangeEmployeeStatusAsync(empId, EmployeeStatus.Resigned, D, "x"), ErrorCodes.EmployeeHasAssignments);
        Fx.Fails(await staff.DeleteEmployeeAsync(empId), ErrorCodes.EmployeeHasAssignments);
        Fx.Ok(await staff.UnassignAsync(assignment));

        var ac = s.Svc<IAcademicStructureService>();
        var cls = Fx.Ok(await ac.GetClassesAsync(l.Year1, l.G1)).Single(c => c.Id == l.C1B);
        Fx.Ok(await ac.UpdateClassAsync(cls with { HomeroomTeacherId = teacherId }));
        Fx.Fails(await staff.ChangeEmployeeStatusAsync(empId, EmployeeStatus.Resigned, D, "x"), ErrorCodes.EmployeeHasAssignments);   // homeroom counts
        cls = Fx.Ok(await ac.GetClassesAsync(l.Year1, l.G1)).Single(c => c.Id == l.C1B);
        Fx.Ok(await ac.UpdateClassAsync(cls with { HomeroomTeacherId = null }));

        Fx.Ok(await staff.ChangeEmployeeStatusAsync(empId, EmployeeStatus.Resigned, D, "Resigned"));
        Assert.False(Fx.Ok(await staff.GetTeachersAsync(false)).Single().IsActive);           // teaching profile deactivated too
        Assert.Empty(Fx.Ok(await staff.GetTeachersAsync(true)));
        Fx.Fails(await staff.ChangeEmployeeStatusAsync(empId, EmployeeStatus.OnLeave, D, null), ErrorCodes.EmployeeInvalidTransition);   // ended -> only rehire
        Fx.Ok(await staff.ChangeEmployeeStatusAsync(empId, EmployeeStatus.Active, D.AddDays(60), "Rehired"));

        // Fired teachers cannot be assigned classes, even after being made active again as employees, until the profile is reactivated.
        Fx.Fails(await staff.AssignAsync(teacherId, l.C1A, l.Math), ErrorCodes.TeacherNotActive);
        var profile = Fx.Ok(await staff.GetTeachersAsync(false)).Single();
        Fx.Ok(await staff.UpdateTeacherAsync(profile with { IsActive = true }));
        Fx.Ok(await staff.AssignAsync(teacherId, l.C1A, l.Math));
    }

    [Fact]
    public async Task Qualifications_Crud_AndValidation()
    {
        await using var t = await TestDb.CreateAsync();
        t.SignInAdmin();
        await using var s = t.Scope();
        var svc = s.Svc<IStaffService>();
        var emp = Fx.Ok(await svc.CreateEmployeeAsync(Fx.NewEmployee()));

        Fx.Fails(await svc.AddQualificationAsync(new QualificationDto(0, emp, " ", null, null, 2010, null, 0)), ErrorCodes.QualificationDegreeRequired);
        Fx.Fails(await svc.AddQualificationAsync(new QualificationDto(0, emp, "بكالوريوس", null, null, 1800, null, 0)), ErrorCodes.QualificationYearInvalid);
        Fx.Fails(await svc.AddQualificationAsync(new QualificationDto(0, 999, "بكالوريوس", null, null, 2010, null, 0)), ErrorCodes.NotFound);

        var q1 = Fx.Ok(await svc.AddQualificationAsync(new QualificationDto(0, emp, "بكالوريوس", "رياضيات", "جامعة الخرطوم", 2012, null, 0)));
        Fx.Ok(await svc.AddQualificationAsync(new QualificationDto(0, emp, "ماجستير", "تربية", "جامعة النيلين", 2016, null, 0)));
        var list = Fx.Ok(await svc.GetQualificationsAsync(emp));
        Assert.Equal(new[] { "ماجستير", "بكالوريوس" }, list.Select(q => q.Degree));       // newest first

        var first = list.Single(q => q.Id == q1);
        Fx.Ok(await svc.UpdateQualificationAsync(first with { Notes = "بتقدير جيد جدا" }));
        Fx.Fails(await svc.UpdateQualificationAsync(first with { Notes = "stale" }), ErrorCodes.Conflict);
        Fx.Ok(await svc.RemoveQualificationAsync(q1));
        Assert.Single(Fx.Ok(await svc.GetQualificationsAsync(emp)));
    }

    [Fact]
    public async Task Teacher_Profile_Rules()
    {
        await using var t = await TestDb.CreateAsync();
        var l = await Fx.BuildLayoutAsync(t);
        await using var s = t.Scope();
        var staff = s.Svc<IStaffService>();
        var emp = Fx.Ok(await staff.CreateEmployeeAsync(Fx.NewEmployee("معلم")));

        Fx.Fails(await staff.CreateTeacherAsync(emp, "x", 0, new[] { l.Math }), ErrorCodes.PeriodsInvalid);
        Fx.Fails(await staff.CreateTeacherAsync(emp, "x", null, new[] { l.Math, l.Math }), ErrorCodes.Duplicate);
        Fx.Fails(await staff.CreateTeacherAsync(emp, "x", null, new long[] { 999 }), ErrorCodes.NotFound);
        var teacher = Fx.Ok(await staff.CreateTeacherAsync(emp, "رياضيات", 20, new[] { l.Math }));
        Fx.Fails(await staff.CreateTeacherAsync(emp, "again", null, Array.Empty<long>()), ErrorCodes.EmployeeAlreadyTeacher);

        var profile = Fx.Ok(await staff.GetTeachersAsync()).Single();
        Assert.Equal(new[] { l.Math }, profile.SubjectIds);
        Assert.Equal(0, profile.AssignedWeeklyPeriods);

        // Change qualifications; removing a subject the teacher is already teaching is refused.
        Fx.Ok(await staff.UpdateTeacherAsync(profile with { SubjectIds = new[] { l.Math, l.Arabic } }));
        Fx.Ok(await staff.AssignAsync(teacher, l.C1A, l.Arabic));
        profile = Fx.Ok(await staff.GetTeachersAsync()).Single();
        Assert.Equal(6, profile.AssignedWeeklyPeriods);                       // Arabic = 6 periods in Grade 1
        Fx.Fails(await staff.UpdateTeacherAsync(profile with { SubjectIds = new[] { l.Math } }), ErrorCodes.InUse);
        Fx.Fails(await staff.UpdateTeacherAsync(profile with { MaxWeeklyPeriods = 5 }), ErrorCodes.TeacherOverloaded);   // below current load
        Fx.Fails(await staff.UpdateTeacherAsync(profile with { IsActive = false }), ErrorCodes.EmployeeHasAssignments);

        var ended = Fx.Ok(await staff.CreateEmployeeAsync(Fx.NewEmployee("منتهي")));
        Fx.Ok(await staff.ChangeEmployeeStatusAsync(ended, EmployeeStatus.Resigned, D, "x"));
        Fx.Fails(await staff.CreateTeacherAsync(ended, null, null, Array.Empty<long>()), ErrorCodes.TeacherNotActive);
    }

    [Fact]
    public async Task Assign_Rules()
    {
        await using var t = await TestDb.CreateAsync();
        var l = await Fx.BuildLayoutAsync(t);
        long science;
        await using (var s0 = t.Scope())
            science = Fx.Ok(await s0.Svc<IAcademicStructureService>().CreateSubjectAsync(new SubjectDto(0, "SCI", "العلوم", "Science", true, 0)));
        var teacher = await Fx.NewTeacherAsync(t, "معلمة", 10, l.Math, science);

        await using var s = t.Scope();
        var staff = s.Svc<IStaffService>();

        Fx.Fails(await staff.AssignAsync(teacher, l.C1A, science), ErrorCodes.TeacherSubjectNotInGrade);     // grade 1 does not teach science
        Fx.Fails(await staff.AssignAsync(teacher, l.C1A, l.Arabic), ErrorCodes.TeacherNotQualified);          // not in the teacher's subjects
        Fx.Fails(await staff.AssignAsync(teacher, 99999, l.Math), ErrorCodes.NotFound);

        var a1 = Fx.Ok(await staff.AssignAsync(teacher, l.C1A, l.Math));   // 5 periods
        Fx.Fails(await staff.AssignAsync(teacher, l.C1A, l.Math), ErrorCodes.AssignmentExists);

        // Second teacher cannot take the same class+subject either.
        var other = await Fx.NewTeacherAsync(t, "معلم آخر", null, l.Math);
        Fx.Fails(await staff.AssignAsync(other, l.C1A, l.Math), ErrorCodes.AssignmentExists);

        Fx.Ok(await staff.AssignAsync(teacher, l.C1B, l.Math));            // 10 periods: exactly the limit
        Fx.Fails(await staff.AssignAsync(teacher, l.C2A, l.Math), ErrorCodes.TeacherOverloaded);              // would be 15

        // The load limit is per academic year: next year starts from zero.
        Fx.Ok(await staff.AssignAsync(teacher, l.Y2C1A, l.Math));

        // The qualification requirement is a school setting.
        await using (var s2 = t.Scope())
        {
            var db = s2.Svc<AppDbContext>();
            (await db.SystemSettings.FindAsync(SettingKeys.RequireTeacherQualification))!.Value = "false";
            await db.SaveChangesAsync();
        }
        await using var s3 = t.Scope();
        Fx.Ok(await s3.Svc<IStaffService>().AssignAsync(other, l.C1A, l.Arabic));   // 'other' is not qualified for Arabic; allowed now

        var byClass = Fx.Ok(await staff.GetAssignmentsByClassAsync(l.C1A));
        Assert.Equal(2, byClass.Count);
        var row = byClass.Single(r => r.SubjectId == l.Math);
        Assert.Equal(5, row.WeeklyPeriods);
        Assert.Equal("معلمة", row.TeacherNameAr);
        Assert.Equal(6, byClass.Single(r => r.SubjectId == l.Arabic).WeeklyPeriods);
        Assert.Equal(2, Fx.Ok(await staff.GetAssignmentsByTeacherAsync(teacher)).Count);                      // current year only
        Assert.Single(Fx.Ok(await staff.GetAssignmentsByTeacherAsync(teacher, l.Year2)));

        Fx.Ok(await staff.UnassignAsync(a1));
        Fx.Fails(await staff.UnassignAsync(a1), ErrorCodes.NotFound);
    }

    [Fact]
    public async Task OnLeaveTeacher_CannotReceiveNewAssignments()
    {
        await using var t = await TestDb.CreateAsync();
        var l = await Fx.BuildLayoutAsync(t);
        var teacher = await Fx.NewTeacherAsync(t, "معلمة", null, l.Math);
        await using var s = t.Scope();
        var staff = s.Svc<IStaffService>();
        var emp = Fx.Ok(await staff.GetTeachersAsync()).Single().EmployeeId;
        Fx.Ok(await staff.ChangeEmployeeStatusAsync(emp, EmployeeStatus.OnLeave, D, "Leave"));
        Fx.Fails(await staff.AssignAsync(teacher, l.C1A, l.Math), ErrorCodes.TeacherNotActive);
    }

    [Fact]
    public async Task Teachers_CanReadAcademicData_ButNotStaffRecords()
    {
        await using var t = await TestDb.CreateAsync();
        var l = await Fx.BuildLayoutAsync(t);
        var teacher = await Fx.NewTeacherAsync(t, "معلمة", null, l.Math);

        t.SignInAsRole(RoleTemplates.Teacher);
        await using var s = t.Scope();
        var staff = s.Svc<IStaffService>();
        Assert.Single(Fx.Ok(await staff.GetTeachersAsync()));                      // Academics.View is enough to list teachers
        Fx.Fails(await staff.SearchEmployeesAsync(new EmployeeQuery()), ErrorCodes.Forbidden);
        Fx.Fails(await staff.CreateEmployeeAsync(Fx.NewEmployee()), ErrorCodes.Forbidden);
        Fx.Fails(await staff.AssignAsync(teacher, l.C1A, l.Math), ErrorCodes.Forbidden);
        Fx.Fails(await staff.GetQualificationsAsync(1), ErrorCodes.Forbidden);
    }
}
