using Microsoft.EntityFrameworkCore;
using SMS.Application.Common;
using SMS.Application.Students;
using SMS.Domain.Students;
using SMS.Persistence;

namespace SMS.IntegrationTests;

public class GuardianTests
{
    [Fact]
    public async Task OneGuardian_CanBeLinkedToSeveralStudents()
    {
        await using var t = await TestDb.CreateAsync();
        await Fx.BuildLayoutAsync(t);
        long guardianId;
        await using (var s = t.Scope())
            guardianId = Fx.Ok(await s.Svc<IGuardianService>().CreateAsync(Fx.NewGuardian("والد مشترك", "0911000111")));

        // Two siblings registered against the same existing guardian.
        var link = new GuardianLinkInput(guardianId, null, GuardianRelationship.Father, null, false, false, true);
        var a = await Fx.RegisterAsync(t, null, "الأخ الأول", new DateOnly(2016, 1, 1), guardians: new[] { link });
        var b = await Fx.RegisterAsync(t, null, "الأخ الثاني", new DateOnly(2018, 2, 2), guardians: new[] { link });

        await using var s2 = t.Scope();
        var svc = s2.Svc<IGuardianService>();
        var kids = Fx.Ok(await svc.GetLinksForGuardianAsync(guardianId));
        Assert.Equal(2, kids.Count);
        Assert.Equal(new[] { a.StudentNumber, b.StudentNumber }.Order(), kids.Select(k => k.StudentNumber).Order());
        Assert.Equal(1, await s2.Svc<AppDbContext>().Guardians.CountAsync());   // not duplicated

        Fx.Fails(await svc.DeleteAsync(guardianId), ErrorCodes.GuardianHasStudents);
        Assert.Single(Fx.Ok(await svc.SearchAsync("0911000111")).Items);
        Assert.Single(Fx.Ok(await svc.SearchAsync("والد مشترك")).Items);
    }

    [Fact]
    public async Task Link_Primary_Emergency_AndDuplicateRules()
    {
        await using var t = await TestDb.CreateAsync();
        await Fx.BuildLayoutAsync(t);
        var reg = await Fx.RegisterAsync(t, null, "طالب", guardians: new[] { Fx.NewLink("الأب", "0911000001", primary: true) });
        await using var s = t.Scope();
        var svc = s.Svc<IGuardianService>();

        var motherLink = new GuardianLinkInput(null, Fx.NewGuardian("الأم", "0911000002"), GuardianRelationship.Mother, null, false, true, false);
        Fx.Ok(await svc.LinkAsync(reg.StudentId, motherLink));
        var links = Fx.Ok(await svc.GetLinksForStudentAsync(reg.StudentId));
        Assert.Equal(2, links.Count);
        Assert.Single(links, l => l.IsPrimaryContact);                       // still exactly one primary
        var mother = links.Single(l => l.GuardianNameAr == "الأم");
        var father = links.Single(l => l.GuardianNameAr == "الأب");
        Assert.True(father.IsPrimaryContact);
        Assert.True(mother.IsEmergencyContact);

        Fx.Fails(await svc.LinkAsync(reg.StudentId, new GuardianLinkInput(mother.GuardianId, null, GuardianRelationship.Mother, null, false, false, false)), ErrorCodes.GuardianDuplicateLink);

        // Moving the primary role keeps the database rule (exactly one) intact.
        Fx.Ok(await svc.SetPrimaryAsync(reg.StudentId, mother.GuardianId));
        links = Fx.Ok(await svc.GetLinksForStudentAsync(reg.StudentId));
        Assert.Single(links, l => l.IsPrimaryContact);
        Assert.True(links.Single(l => l.GuardianNameAr == "الأم").IsPrimaryContact);

        // A third guardian linked as primary takes over from the mother.
        Fx.Ok(await svc.LinkAsync(reg.StudentId, new GuardianLinkInput(null, Fx.NewGuardian("العم", "0911000003"), GuardianRelationship.Uncle, null, true, false, false)));
        links = Fx.Ok(await svc.GetLinksForStudentAsync(reg.StudentId));
        Assert.Single(links, l => l.IsPrimaryContact);
        Assert.True(links.Single(l => l.GuardianNameAr == "العم").IsPrimaryContact);

        // Update link details.
        Fx.Ok(await svc.UpdateLinkAsync(reg.StudentId, father.GuardianId, new GuardianLinkInput(father.GuardianId, null, GuardianRelationship.LegalGuardian, "وصي", false, true, true, false)));
        var updated = Fx.Ok(await svc.GetLinksForStudentAsync(reg.StudentId)).Single(l => l.GuardianId == father.GuardianId);
        Assert.Equal(GuardianRelationship.LegalGuardian, updated.Relationship);
        Assert.Equal("وصي", updated.RelationshipNote);
        Assert.False(updated.CanPickUp);
        Fx.Fails(await svc.SetPrimaryAsync(reg.StudentId, 99999), ErrorCodes.GuardianNotLinked);
    }

    [Fact]
    public async Task Unlink_KeepsAtLeastOneGuardian_AndPromotesAHeirWhenPrimaryLeaves()
    {
        await using var t = await TestDb.CreateAsync();
        await Fx.BuildLayoutAsync(t);
        var reg = await Fx.RegisterAsync(t, null, "طالب", guardians: new[]
        {
            Fx.NewLink("الأب", "0911000001", primary: true),
            Fx.NewLink("الأم", "0911000002", emergency: true)
        });
        await using var s = t.Scope();
        var svc = s.Svc<IGuardianService>();
        var links = Fx.Ok(await svc.GetLinksForStudentAsync(reg.StudentId));
        var father = links.Single(l => l.IsPrimaryContact);
        var mother = links.Single(l => !l.IsPrimaryContact);

        Fx.Ok(await svc.UnlinkAsync(reg.StudentId, father.GuardianId));
        var left = Assert.Single(Fx.Ok(await svc.GetLinksForStudentAsync(reg.StudentId)));
        Assert.Equal(mother.GuardianId, left.GuardianId);
        Assert.True(left.IsPrimaryContact);                                  // heir promoted

        Fx.Fails(await svc.UnlinkAsync(reg.StudentId, mother.GuardianId), ErrorCodes.GuardianLastGuardian);
        Fx.Fails(await svc.UnlinkAsync(reg.StudentId, father.GuardianId), ErrorCodes.GuardianNotLinked);

        // The father is now unlinked everywhere and may be deleted (soft delete).
        Fx.Ok(await svc.DeleteAsync(father.GuardianId));
        Fx.Fails(await svc.GetAsync(father.GuardianId), ErrorCodes.NotFound);
    }

    [Fact]
    public async Task Guardian_Validation_Duplicates_AndConcurrency()
    {
        await using var t = await TestDb.CreateAsync();
        await Fx.BuildLayoutAsync(t);
        await using var s = t.Scope();
        var svc = s.Svc<IGuardianService>();

        Fx.Fails(await svc.CreateAsync(Fx.NewGuardian("", "0911000001")), ErrorCodes.GuardianNameRequired);
        Fx.Fails(await svc.CreateAsync(Fx.NewGuardian("اسم", "12")), ErrorCodes.GuardianPhoneInvalid);
        Fx.Fails(await svc.CreateAsync(Fx.NewGuardian("اسم", "0911000001") with { Email = "bad" }), ErrorCodes.GuardianEmailInvalid);

        var id = Fx.Ok(await svc.CreateAsync(Fx.NewGuardian("ولي", "0911000001", "GNID-1")));
        Fx.Fails(await svc.CreateAsync(Fx.NewGuardian("آخر", "0911000009", "GNID-1")), ErrorCodes.GuardianDuplicateNationalId);

        var dto = Fx.Ok(await svc.GetAsync(id));
        Fx.Ok(await svc.UpdateAsync(dto with { Occupation = "مهندس", AlternatePhone = "0911999999" }));
        Fx.Fails(await svc.UpdateAsync(dto with { Occupation = "طبيب" }), ErrorCodes.Conflict);
    }

    [Fact]
    public async Task Guardian_Operations_RequirePermissions()
    {
        await using var t = await TestDb.CreateAsync();
        await Fx.BuildLayoutAsync(t);
        var reg = await Fx.RegisterAsync(t);
        t.SignIn("Students.View");
        await using var s = t.Scope();
        var svc = s.Svc<IGuardianService>();
        Assert.NotEmpty(Fx.Ok(await svc.GetLinksForStudentAsync(reg.StudentId)));
        Fx.Fails(await svc.CreateAsync(Fx.NewGuardian()), ErrorCodes.Forbidden);
        Fx.Fails(await svc.SetPrimaryAsync(reg.StudentId, 1), ErrorCodes.Forbidden);
        Fx.Fails(await svc.UnlinkAsync(reg.StudentId, 1), ErrorCodes.Forbidden);
        Fx.Fails(await svc.DeleteAsync(1), ErrorCodes.Forbidden);
    }
}
