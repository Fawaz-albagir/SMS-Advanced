using SMS.Application.Academics;
using SMS.Application.Common;
using SMS.Application.Staff;
using SMS.Application.Students;
using SMS.Domain.Security;
using SMS.Domain.Students;

namespace SMS.IntegrationTests;

/// <summary>The shipped role templates, exercised against the real services (not just the permission lists).</summary>
public class RolePermissionTests
{
    [Fact]
    public async Task StudentAffairs_CanRegisterAndEnrol_ButNotPromoteOrManageStaff()
    {
        await using var t = await TestDb.CreateAsync();
        var l = await Fx.BuildLayoutAsync(t);
        t.SignInAsRole(RoleTemplates.StudentAffairs);

        var reg = await Fx.RegisterAsync(t, l.C1A);
        await using var s = t.Scope();
        Fx.Ok(await s.Svc<IEnrollmentService>().ChangeClassAsync(reg.StudentId, l.C1B, new DateOnly(2026, 10, 1), null));
        Fx.Ok(await s.Svc<IStudentService>().ChangeStatusAsync(reg.StudentId, new StatusChange(StudentStatus.Withdrawn, new DateOnly(2026, 10, 2), null)));

        Fx.Fails(await s.Svc<IEnrollmentService>().GetPromotionCandidatesAsync(l.Year1, l.Year2), ErrorCodes.Forbidden);
        Fx.Fails(await s.Svc<IStaffService>().CreateEmployeeAsync(Fx.NewEmployee()), ErrorCodes.Forbidden);
        Fx.Fails(await s.Svc<IAcademicStructureService>().CreateStageAsync(new StageDto(0, "x", "x", 1, true, 0)), ErrorCodes.Forbidden);
        Fx.Fails(await s.Svc<IStudentService>().DeleteAsync(reg.StudentId), ErrorCodes.Forbidden);          // no Delete by default
    }

    [Fact]
    public async Task Accountant_CanSeeStudents_ButNotChangeThem()
    {
        await using var t = await TestDb.CreateAsync();
        var l = await Fx.BuildLayoutAsync(t);
        var reg = await Fx.RegisterAsync(t, l.C1A);
        t.SignInAsRole(RoleTemplates.Accountant);
        await using var s = t.Scope();
        var svc = s.Svc<IStudentService>();

        Assert.Single(Fx.Ok(await svc.SearchAsync(new StudentQuery())).Items);
        Fx.Fails(await svc.RegisterAsync(new RegisterStudentRequest(Fx.NewStudent("آخر"), new[] { Fx.NewLink() }, null, null)), ErrorCodes.Forbidden);
        Fx.Fails(await svc.UpdateAsync(Fx.Ok(await svc.GetAsync(reg.StudentId)).Student), ErrorCodes.Forbidden);
        Fx.Fails(await svc.GetIdCardDataAsync(reg.StudentId), ErrorCodes.Forbidden);
    }

    [Fact]
    public async Task HrOfficer_ManagesStaff_ButNotStudents()
    {
        await using var t = await TestDb.CreateAsync();
        await Fx.BuildLayoutAsync(t);
        t.SignInAsRole(RoleTemplates.HrOfficer);
        await using var s = t.Scope();

        Fx.Ok(await s.Svc<IStaffService>().CreateEmployeeAsync(Fx.NewEmployee()));
        Fx.Fails(await s.Svc<IStudentService>().SearchAsync(new StudentQuery()), ErrorCodes.Forbidden);
        Fx.Fails(await s.Svc<IStaffService>().DeleteEmployeeAsync(1), ErrorCodes.Forbidden);                // no Delete by default
    }

    [Fact]
    public async Task Principal_CanApprovePromotion_AndAdministratorCanDoEverything()
    {
        await using var t = await TestDb.CreateAsync();
        var l = await Fx.BuildLayoutAsync(t);
        var reg = await Fx.RegisterAsync(t, l.C1A);
        var request = new PromotionRequest(l.Year1, l.Year2, new DateOnly(2027, 9, 1), new[] { new PromotionItem(reg.StudentId, EnrollmentOutcome.Promoted, l.Y2C2A) });

        t.SignInAsRole(RoleTemplates.Principal);
        await using (var s = t.Scope())
        {
            Assert.Single(Fx.Ok(await s.Svc<IEnrollmentService>().GetPromotionCandidatesAsync(l.Year1, l.Year2)));
            Fx.Fails(await s.Svc<IStudentService>().RegisterAsync(new RegisterStudentRequest(Fx.NewStudent("آخر"), new[] { Fx.NewLink() }, null, null)), ErrorCodes.Forbidden);   // principal views but does not register
            Fx.Ok(await s.Svc<IEnrollmentService>().PromoteAsync(request));
        }

        t.SignInAdmin();
        await using var s2 = t.Scope();
        Fx.Ok(await s2.Svc<IStudentService>().SearchAsync(new StudentQuery()));
    }
}
