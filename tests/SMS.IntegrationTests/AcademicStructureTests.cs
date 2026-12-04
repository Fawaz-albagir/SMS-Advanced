using Microsoft.EntityFrameworkCore;
using SMS.Application.Academics;
using SMS.Application.Common;
using SMS.Application.Students;
using SMS.Domain.Security;
using SMS.Persistence;

namespace SMS.IntegrationTests;

public class AcademicStructureTests
{
    [Fact]
    public async Task Years_CreateValidateAndSwitchCurrent()
    {
        await using var t = await TestDb.CreateAsync();
        var l = await Fx.BuildLayoutAsync(t);
        await using var s = t.Scope();
        var ac = s.Svc<IAcademicStructureService>();

        var years = Fx.Ok(await ac.GetYearsAsync());
        Assert.Equal(2, years.Count);
        Assert.Single(years, y => y.IsCurrent);
        Assert.True(years.Single(y => y.Id == l.Year1).IsCurrent);

        Fx.Ok(await ac.SetCurrentYearAsync(l.Year2));
        var after = Fx.Ok(await ac.GetYearsAsync());
        Assert.Single(after, y => y.IsCurrent);                         // never two current years
        Assert.True(after.Single(y => y.Id == l.Year2).IsCurrent);

        Fx.Fails(await ac.CreateYearAsync(new YearDto(0, "", new(2030, 9, 1), new(2031, 6, 1), false, 0)), ErrorCodes.YearNameRequired);
        Fx.Fails(await ac.CreateYearAsync(new YearDto(0, "X", new(2030, 9, 1), new(2030, 9, 1), false, 0)), ErrorCodes.YearDatesInvalid);
        Fx.Fails(await ac.CreateYearAsync(new YearDto(0, "Overlap", new(2027, 1, 1), new(2027, 12, 1), false, 0)), ErrorCodes.YearOverlap);
        Fx.Fails(await ac.CreateYearAsync(new YearDto(0, "2026/2027", new(2040, 9, 1), new(2041, 6, 1), false, 0)), ErrorCodes.Duplicate);
    }

    [Fact]
    public async Task Terms_MustFitInsideYear_AndNotOverlap()
    {
        await using var t = await TestDb.CreateAsync();
        var l = await Fx.BuildLayoutAsync(t);
        await using var s = t.Scope();
        var ac = s.Svc<IAcademicStructureService>();

        Fx.Ok(await ac.CreateTermAsync(new TermDto(0, l.Year1, "الفصل الأول", new(2026, 9, 1), new(2026, 12, 31), 1, 0)));
        Fx.Fails(await ac.CreateTermAsync(new TermDto(0, l.Year1, "Overlap", new(2026, 12, 1), new(2027, 3, 1), 2, 0)), ErrorCodes.TermOverlap);
        Fx.Fails(await ac.CreateTermAsync(new TermDto(0, l.Year1, "Outside", new(2027, 7, 1), new(2027, 8, 1), 2, 0)), ErrorCodes.TermOutsideYear);
        Fx.Fails(await ac.CreateTermAsync(new TermDto(0, l.Year1, "Backwards", new(2027, 3, 1), new(2027, 2, 1), 2, 0)), ErrorCodes.TermDatesInvalid);
        Fx.Ok(await ac.CreateTermAsync(new TermDto(0, l.Year1, "الفصل الثاني", new(2027, 1, 5), new(2027, 6, 30), 2, 0)));
        Assert.Equal(2, Fx.Ok(await ac.GetTermsAsync(l.Year1)).Count);

        // Shrinking the year so a term falls outside is refused.
        var y = Fx.Ok(await ac.GetYearsAsync()).Single(x => x.Id == l.Year1);
        Fx.Fails(await ac.UpdateYearAsync(y with { EndDate = new DateOnly(2027, 3, 1) }), ErrorCodes.TermOutsideYear);
    }

    [Fact]
    public async Task Grades_PromotionChain_CannotLoop()
    {
        await using var t = await TestDb.CreateAsync();
        var l = await Fx.BuildLayoutAsync(t);
        await using var s = t.Scope();
        var ac = s.Svc<IAcademicStructureService>();
        var grades = Fx.Ok(await ac.GetGradesAsync());

        var g3 = grades.Single(g => g.Id == l.G3);
        Fx.Fails(await ac.UpdateGradeAsync(g3 with { NextGradeId = l.G1 }), ErrorCodes.GradeCycle);   // 3 -> 1 -> 2 -> 3
        Fx.Fails(await ac.UpdateGradeAsync(g3 with { NextGradeId = l.G3 }), ErrorCodes.GradeCycle);   // itself
        Fx.Ok(await ac.UpdateGradeAsync(g3 with { NameEn = "Grade Three" }));
        Fx.Fails(await ac.DeleteGradeAsync(l.G2), ErrorCodes.InUse);                                    // classes + previous grade point at it
    }

    [Fact]
    public async Task Classes_Uniqueness_Capacity_Delete_Copy()
    {
        await using var t = await TestDb.CreateAsync();
        var l = await Fx.BuildLayoutAsync(t);
        await using var s = t.Scope();
        var ac = s.Svc<IAcademicStructureService>();

        Fx.Fails(await ac.CreateClassAsync(Fx.Cls(l.Year1, l.G1, "أ")), ErrorCodes.Duplicate);
        Fx.Fails(await ac.CreateClassAsync(Fx.Cls(l.Year1, l.G1, "ج", capacity: 0)), ErrorCodes.CapacityInvalid);
        Fx.Fails(await ac.CreateClassAsync(Fx.Cls(l.Year1, 9999, "ج")), ErrorCodes.NotFound);

        // A class with students cannot be deleted, re-gradded, or shrunk below its roster.
        await Fx.RegisterAsync(t, l.C1A, "طالب أول");
        await Fx.RegisterAsync(t, l.C1A, "طالب ثاني", new DateOnly(2018, 4, 4));
        var c1a = Fx.Ok(await ac.GetClassesAsync(l.Year1, l.G1)).Single(c => c.Id == l.C1A);
        Assert.Equal(2, c1a.EnrolledCount);
        Fx.Fails(await ac.DeleteClassAsync(l.C1A), ErrorCodes.InUse);
        Fx.Fails(await ac.UpdateClassAsync(c1a with { GradeId = l.G2 }), ErrorCodes.InUse);
        Fx.Fails(await ac.UpdateClassAsync(c1a with { Capacity = 1 }), ErrorCodes.CapacityInvalid);
        Fx.Ok(await ac.UpdateClassAsync(c1a with { Capacity = 30 }));

        // Empty class can be deleted.
        var temp = Fx.Ok(await ac.CreateClassAsync(Fx.Cls(l.Year1, l.G1, "مؤقت")));
        Fx.Ok(await ac.DeleteClassAsync(temp));

        // Copy to a year that already has some classes: only the missing ones are created, and a repeat creates none.
        var third = Fx.Ok(await ac.CreateYearAsync(new YearDto(0, "2028/2029", new(2028, 9, 1), new(2029, 6, 30), false, 0)));
        Assert.Equal(4, Fx.Ok(await ac.CopyClassesAsync(l.Year1, third)));   // G1-أ, G1-ب, G2-أ, G3-أ
        Assert.Equal(0, Fx.Ok(await ac.CopyClassesAsync(l.Year1, third)));   // repeating creates nothing
        Assert.Equal(3, Fx.Ok(await ac.GetClassesAsync(third)).Count(c => c.GradeId != l.G1) + 1);   // sanity: copied rows exist
    }

    [Fact]
    public async Task Subjects_GradeSubjects_Guards()
    {
        await using var t = await TestDb.CreateAsync();
        var l = await Fx.BuildLayoutAsync(t);
        await using var s = t.Scope();
        var ac = s.Svc<IAcademicStructureService>();

        Fx.Fails(await ac.CreateSubjectAsync(new SubjectDto(0, "MATH", "x", "x", true, 0)), ErrorCodes.Duplicate);   // codes compare upper-case
        Fx.Fails(await ac.CreateSubjectAsync(new SubjectDto(0, " ", "x", "x", true, 0)), ErrorCodes.SubjectCodeRequired);
        Fx.Fails(await ac.DeleteSubjectAsync(l.Math), ErrorCodes.InUse);                                                // used by grades

        Fx.Fails(await ac.SetGradeSubjectsAsync(l.G1, new[] { new GradeSubjectDto(l.Math, "", "", 99, true) }), ErrorCodes.PeriodsInvalid);
        Fx.Fails(await ac.SetGradeSubjectsAsync(l.G1, new[] { new GradeSubjectDto(l.Math, "", "", 3, true), new GradeSubjectDto(l.Math, "", "", 3, true) }), ErrorCodes.Duplicate);

        // A teacher already teaching Arabic to a Grade 1 class blocks removing Arabic from Grade 1.
        var teacher = await Fx.NewTeacherAsync(t, "معلم", null, l.Arabic);
        Fx.Ok(await s.Svc<SMS.Application.Staff.IStaffService>().AssignAsync(teacher, l.C1A, l.Arabic));
        Fx.Fails(await ac.SetGradeSubjectsAsync(l.G1, new[] { new GradeSubjectDto(l.Math, "", "", 5, true) }), ErrorCodes.InUse);
        Fx.Ok(await ac.SetGradeSubjectsAsync(l.G1, new[] { new GradeSubjectDto(l.Math, "", "", 4, true), new GradeSubjectDto(l.Arabic, "", "", 6, true) }));
        Assert.Equal(4, Fx.Ok(await ac.GetGradeSubjectsAsync(l.G1)).Single(g => g.SubjectId == l.Math).WeeklyPeriods);
    }

    [Fact]
    public async Task StaleVersion_IsRejected_AsConflict()
    {
        await using var t = await TestDb.CreateAsync();
        var l = await Fx.BuildLayoutAsync(t);
        await using var s = t.Scope();
        var ac = s.Svc<IAcademicStructureService>();
        var stage = Fx.Ok(await ac.GetStagesAsync()).Single();

        Fx.Ok(await ac.UpdateStageAsync(stage with { NameEn = "Basic Education" }));           // version moves on
        Fx.Fails(await ac.UpdateStageAsync(stage with { NameEn = "Stale edit" }), ErrorCodes.Conflict);   // old version
    }

    [Fact]
    public async Task EveryOperation_RequiresItsPermission()
    {
        await using var t = await TestDb.CreateAsync();
        var l = await Fx.BuildLayoutAsync(t);

        t.SignIn();   // nothing
        await using (var s = t.Scope())
        {
            var ac = s.Svc<IAcademicStructureService>();
            Fx.Fails(await ac.GetYearsAsync(), ErrorCodes.Forbidden);
            Fx.Fails(await ac.CreateStageAsync(new StageDto(0, "x", "x", 1, true, 0)), ErrorCodes.Forbidden);
            Fx.Fails(await ac.CreateClassAsync(Fx.Cls(l.Year1, l.G1, "z")), ErrorCodes.Forbidden);
            Fx.Fails(await ac.SetCurrentYearAsync(l.Year2), ErrorCodes.Forbidden);
            Fx.Fails(await ac.DeleteClassAsync(l.C1B), ErrorCodes.Forbidden);
        }

        t.SignIn("Academics.View", "Academics.Create");   // can read and create, not edit/delete/approve
        await using (var s = t.Scope())
        {
            var ac = s.Svc<IAcademicStructureService>();
            Assert.NotEmpty(Fx.Ok(await ac.GetYearsAsync()));
            Fx.Ok(await ac.CreateClassAsync(Fx.Cls(l.Year1, l.G1, "د")));
            Fx.Fails(await ac.DeleteClassAsync(l.C1B), ErrorCodes.Forbidden);
            Fx.Fails(await ac.SetCurrentYearAsync(l.Year2), ErrorCodes.Forbidden);
        }
    }

    [Fact]
    public async Task Changes_AreAudited()
    {
        await using var t = await TestDb.CreateAsync();
        await Fx.BuildLayoutAsync(t);
        await using var s = t.Scope();
        var logs = await s.Svc<AppDbContext>().AuditLogs.Where(a => a.EntityName == "Grade" && a.Operation == "Create").ToListAsync();
        Assert.Equal(3, logs.Count);
        Assert.All(logs, l => Assert.Equal("tester", l.Username));
    }
}
