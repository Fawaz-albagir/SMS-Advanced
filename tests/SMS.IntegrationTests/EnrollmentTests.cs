using Microsoft.EntityFrameworkCore;
using SMS.Application.Academics;
using SMS.Application.Common;
using SMS.Application.Students;
using SMS.Domain.Students;
using SMS.Persistence;

namespace SMS.IntegrationTests;

public class EnrollmentTests
{
    private static readonly DateOnly D = new(2026, 9, 15);

    [Fact]
    public async Task Enroll_Rules_Capacity_AndOneActivePerYear()
    {
        await using var t = await TestDb.CreateAsync();
        var l = await Fx.BuildLayoutAsync(t);
        long small;
        await using (var s = t.Scope())
            small = Fx.Ok(await s.Svc<IAcademicStructureService>().CreateClassAsync(Fx.Cls(l.Year1, l.G1, "سعة", 1)));
        var a = await Fx.RegisterAsync(t, null, "طالب أ");
        var b = await Fx.RegisterAsync(t, null, "طالب ب", new DateOnly(2018, 9, 9));

        await using var s2 = t.Scope();
        var svc = s2.Svc<IEnrollmentService>();
        Fx.Ok(await svc.EnrollAsync(a.StudentId, small, D));
        Fx.Fails(await svc.EnrollAsync(a.StudentId, l.C1A, D), ErrorCodes.EnrollmentAlreadyEnrolled);   // one active enrollment per year
        Fx.Fails(await svc.EnrollAsync(b.StudentId, small, D), ErrorCodes.EnrollmentClassFull);
        Fx.Fails(await svc.EnrollAsync(b.StudentId, 99999, D), ErrorCodes.NotFound);
        Fx.Fails(await svc.EnrollAsync(b.StudentId, l.C1A, default), ErrorCodes.StudentDateRequired);
        Fx.Ok(await svc.EnrollAsync(b.StudentId, l.C1A, D));

        var roster = Fx.Ok(await svc.GetClassRosterAsync(l.C1A));
        Assert.Equal(b.StudentNumber, Assert.Single(roster).StudentNumber);
    }

    [Fact]
    public async Task ChangeClass_KeepsHistory_RecordsTransfer_AndGuardsGrade()
    {
        await using var t = await TestDb.CreateAsync();
        var l = await Fx.BuildLayoutAsync(t);
        var reg = await Fx.RegisterAsync(t, l.C1A);
        await using var s = t.Scope();
        var svc = s.Svc<IEnrollmentService>();

        Fx.Fails(await svc.ChangeClassAsync(reg.StudentId, l.C1A, D, null), ErrorCodes.EnrollmentSameClass);
        Fx.Fails(await svc.ChangeClassAsync(reg.StudentId, l.C2A, D, null), ErrorCodes.EnrollmentGradeMismatch);
        Fx.Fails(await svc.ChangeClassAsync(reg.StudentId, l.Y2C1A, D, null), ErrorCodes.EnrollmentNotEnrolled);   // not enrolled in that year

        Fx.Ok(await svc.ChangeClassAsync(reg.StudentId, l.C1B, new DateOnly(2026, 10, 1), "Parent request"));
        var history = Fx.Ok(await svc.GetStudentEnrollmentsAsync(reg.StudentId));
        Assert.Equal(2, history.Count);
        Assert.Equal(EnrollmentStatus.Active, history[0].Status);
        Assert.Equal(l.C1B, history[0].SchoolClassId);
        Assert.Equal(EnrollmentStatus.ChangedClass, history[1].Status);
        Assert.Equal(new DateOnly(2026, 10, 1), history[1].EndedOn);

        var transfer = await s.Svc<AppDbContext>().StudentTransfers.SingleAsync();
        Assert.Equal(TransferType.Internal, transfer.Type);
        Assert.Equal(l.C1A, transfer.FromClassId);
        Assert.Equal(l.C1B, transfer.ToClassId);
        Assert.Empty(Fx.Ok(await svc.GetClassRosterAsync(l.C1A)));
        Assert.Single(Fx.Ok(await svc.GetClassRosterAsync(l.C1B)));

        // Explicitly allowed grade correction.
        Fx.Ok(await svc.ChangeClassAsync(reg.StudentId, l.C2A, new DateOnly(2026, 10, 2), "Placement test", allowDifferentGrade: true));
        Assert.Single(Fx.Ok(await svc.GetClassRosterAsync(l.C2A)));
    }

    [Fact]
    public async Task Promotion_PromotesRepeatsAndGraduates_Atomically()
    {
        await using var t = await TestDb.CreateAsync();
        var l = await Fx.BuildLayoutAsync(t);
        var g1Student = await Fx.RegisterAsync(t, l.C1A, "طالب أول");
        var repeater = await Fx.RegisterAsync(t, l.C1A, "طالب معيد", new DateOnly(2018, 5, 5));
        var g3Student = await Fx.RegisterAsync(t, l.C3A, "طالب متخرج", new DateOnly(2016, 5, 5));

        await using var s = t.Scope();
        var svc = s.Svc<IEnrollmentService>();

        // Candidates: suggested outcome and target follow the grade chain; the final grade suggests graduation.
        var cand = Fx.Ok(await svc.GetPromotionCandidatesAsync(l.Year1, l.Year2));
        Assert.Equal(3, cand.Count);
        var c1 = cand.Single(c => c.StudentId == g1Student.StudentId);
        Assert.Equal(EnrollmentOutcome.Promoted, c1.SuggestedOutcome);
        Assert.Equal(l.Y2C2A, c1.SuggestedTargetClassId);      // grade 1 -> grade 2, same section name
        var c3 = cand.Single(c => c.StudentId == g3Student.StudentId);
        Assert.Equal(EnrollmentOutcome.Graduated, c3.SuggestedOutcome);
        Assert.Null(c3.SuggestedTargetClassId);

        var request = new PromotionRequest(l.Year1, l.Year2, new DateOnly(2027, 9, 1), new[]
        {
            new PromotionItem(g1Student.StudentId, EnrollmentOutcome.Promoted, l.Y2C2A),
            new PromotionItem(repeater.StudentId, EnrollmentOutcome.Repeated, l.Y2C1A),
            new PromotionItem(g3Student.StudentId, EnrollmentOutcome.Graduated, null)
        });
        Assert.Equal(3, Fx.Ok(await svc.PromoteAsync(request)));

        Assert.Single(Fx.Ok(await svc.GetClassRosterAsync(l.Y2C2A)));
        Assert.Single(Fx.Ok(await svc.GetClassRosterAsync(l.Y2C1A)));
        Assert.Empty(Fx.Ok(await svc.GetClassRosterAsync(l.C1A)));       // old year's classes are emptied of ACTIVE students
        var history = Fx.Ok(await svc.GetStudentEnrollmentsAsync(g1Student.StudentId));
        Assert.Equal(2, history.Count);
        Assert.Equal(EnrollmentOutcome.Promoted, history.Single(h => h.AcademicYearId == l.Year1).Outcome);   // old row kept as history

        var students = s.Svc<IStudentService>();
        Assert.Equal(StudentStatus.Graduated, Fx.Ok(await students.GetAsync(g3Student.StudentId)).Student.Status);
        Assert.Equal(StudentStatus.Active, Fx.Ok(await students.GetAsync(g1Student.StudentId)).Student.Status);

        // Running it again changes nothing: the old-year enrollments are no longer active.
        Fx.Fails(await svc.PromoteAsync(request), ErrorCodes.EnrollmentNotEnrolled);
    }

    [Fact]
    public async Task Promotion_WithOneBadItem_AppliesNothing()
    {
        await using var t = await TestDb.CreateAsync();
        var l = await Fx.BuildLayoutAsync(t);
        var a = await Fx.RegisterAsync(t, l.C1A, "طالب أ");
        var b = await Fx.RegisterAsync(t, l.C1A, "طالب ب", new DateOnly(2018, 5, 5));
        await using var s = t.Scope();
        var svc = s.Svc<IEnrollmentService>();
        var d = new DateOnly(2027, 9, 1);

        Task<SMS.Shared.Result<int>> Run(PromotionItem second) => svc.PromoteAsync(new PromotionRequest(l.Year1, l.Year2, d, new[]
        {
            new PromotionItem(a.StudentId, EnrollmentOutcome.Promoted, l.Y2C2A), second
        }));

        Fx.Fails(await Run(new PromotionItem(b.StudentId, EnrollmentOutcome.Promoted, l.Y2C3A)), ErrorCodes.PromotionTargetGradeMismatch);   // skips a grade
        Fx.Fails(await Run(new PromotionItem(b.StudentId, EnrollmentOutcome.Promoted, null)), ErrorCodes.PromotionTargetRequired);
        Fx.Fails(await Run(new PromotionItem(b.StudentId, EnrollmentOutcome.Promoted, l.C2A)), ErrorCodes.PromotionTargetYearMismatch);   // class of the OLD year
        Fx.Fails(await Run(new PromotionItem(b.StudentId, EnrollmentOutcome.Graduated, null)), ErrorCodes.PromotionNotFinalGrade);
        Fx.Fails(await Run(new PromotionItem(b.StudentId, EnrollmentOutcome.Repeated, l.Y2C2A)), ErrorCodes.PromotionTargetGradeMismatch);
        Fx.Fails(await Run(new PromotionItem(a.StudentId, EnrollmentOutcome.Promoted, l.Y2C2A)), ErrorCodes.Duplicate);                    // same student twice
        Fx.Fails(await Run(new PromotionItem(424242, EnrollmentOutcome.Promoted, l.Y2C2A)), ErrorCodes.EnrollmentNotEnrolled);

        Fx.Fails(await svc.PromoteAsync(new PromotionRequest(l.Year2, l.Year1, d, new[] { new PromotionItem(a.StudentId, EnrollmentOutcome.Promoted, l.C2A) })), ErrorCodes.PromotionYearOrder);
        Fx.Fails(await svc.PromoteAsync(new PromotionRequest(l.Year1, l.Year2, d, Array.Empty<PromotionItem>())), ErrorCodes.PromotionNoItems);

        // The valid first item was NOT applied by any failed attempt.
        Assert.Equal(2, Fx.Ok(await svc.GetClassRosterAsync(l.C1A)).Count);
        Assert.Empty(Fx.Ok(await svc.GetClassRosterAsync(l.Y2C2A)));
        await using var check = t.Scope();
        Assert.Equal(2, await check.Svc<AppDbContext>().Enrollments.CountAsync());
    }

    [Fact]
    public async Task Promotion_RespectsTargetClassCapacity()
    {
        await using var t = await TestDb.CreateAsync();
        var l = await Fx.BuildLayoutAsync(t);
        long tiny;
        await using (var s0 = t.Scope())
            tiny = Fx.Ok(await s0.Svc<IAcademicStructureService>().CreateClassAsync(Fx.Cls(l.Year2, l.G2, "صغير", 1)));
        var a = await Fx.RegisterAsync(t, l.C1A, "طالب أ");
        var b = await Fx.RegisterAsync(t, l.C1A, "طالب ب", new DateOnly(2018, 5, 5));

        await using var s = t.Scope();
        var svc = s.Svc<IEnrollmentService>();
        var r = await svc.PromoteAsync(new PromotionRequest(l.Year1, l.Year2, new DateOnly(2027, 9, 1), new[]
        {
            new PromotionItem(a.StudentId, EnrollmentOutcome.Promoted, tiny),
            new PromotionItem(b.StudentId, EnrollmentOutcome.Promoted, tiny)
        }));
        Fx.Fails(r, ErrorCodes.EnrollmentClassFull);
        Assert.Equal(2, Fx.Ok(await svc.GetClassRosterAsync(l.C1A)).Count);
    }

    [Fact]
    public async Task Enrollment_Operations_RequirePermissions()
    {
        await using var t = await TestDb.CreateAsync();
        var l = await Fx.BuildLayoutAsync(t);
        var reg = await Fx.RegisterAsync(t, l.C1A);

        t.SignIn("Students.View", "Students.Edit");   // can place students, cannot approve promotions
        await using var s = t.Scope();
        var svc = s.Svc<IEnrollmentService>();
        Fx.Ok(await svc.ChangeClassAsync(reg.StudentId, l.C1B, D, null));
        Fx.Fails(await svc.GetPromotionCandidatesAsync(l.Year1, l.Year2), ErrorCodes.Forbidden);
        Fx.Fails(await svc.PromoteAsync(new PromotionRequest(l.Year1, l.Year2, D, new[] { new PromotionItem(reg.StudentId, EnrollmentOutcome.Promoted, l.Y2C2A) })), ErrorCodes.Forbidden);

        t.SignIn("Students.View");
        await using var s2 = t.Scope();
        Fx.Fails(await s2.Svc<IEnrollmentService>().ChangeClassAsync(reg.StudentId, l.C1A, D, null), ErrorCodes.Forbidden);
    }
}
