using Microsoft.EntityFrameworkCore;
using SMS.Application.Common;
using SMS.Application.Students;
using SMS.Domain.Settings;
using SMS.Domain.Students;
using SMS.Persistence;

namespace SMS.IntegrationTests;

public class StudentTests
{
    private static string TempFile(string ext, byte[] bytes)
    {
        var path = Path.Combine(Path.GetTempPath(), "sms-" + Guid.NewGuid().ToString("N") + ext);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    private static byte[] Png(int extra = 16) => new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }.Concat(new byte[extra]).ToArray();
    private static byte[] Jpg() => new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 0, 0x10, 0x4A, 0x46 };
    private static byte[] Pdf() => "%PDF-1.4 test"u8.ToArray();

    // ------------------------------------------------------------------ registration
    [Fact]
    public async Task Register_CreatesStudentGuardianAndEnrollment_Atomically()
    {
        await using var t = await TestDb.CreateAsync();
        var l = await Fx.BuildLayoutAsync(t);
        var reg = await Fx.RegisterAsync(t, l.C1A);

        Assert.Equal("S-000001", reg.StudentNumber);
        await using var s = t.Scope();
        var d = Fx.Ok(await s.Svc<IStudentService>().GetAsync(reg.StudentId));
        Assert.Equal(l.C1A, d.CurrentClassId);
        var link = Assert.Single(d.Guardians);
        Assert.True(link.IsPrimaryContact);      // first guardian becomes primary
        Assert.True(link.IsEmergencyContact);    // and the emergency contact when none is flagged
        Assert.Equal(StudentStatus.Active, d.Student.Status);
        Assert.Equal("أحمد محمد علي", d.Student.FullNameAr);
    }

    [Fact]
    public async Task Register_NumbersAreSequential_AndFailedRegistrationDoesNotBurnOne()
    {
        await using var t = await TestDb.CreateAsync();
        var l = await Fx.BuildLayoutAsync(t);
        long tiny;
        await using (var s = t.Scope())
            tiny = Fx.Ok(await s.Svc<SMS.Application.Academics.IAcademicStructureService>().CreateClassAsync(Fx.Cls(l.Year1, l.G1, "صغير", capacity: 1)));

        Assert.Equal("S-000001", (await Fx.RegisterAsync(t, tiny, "طالب أول")).StudentNumber);

        await using (var s = t.Scope())
        {
            var r = await s.Svc<IStudentService>().RegisterAsync(new RegisterStudentRequest(Fx.NewStudent("طالب ثان", new DateOnly(2018, 6, 6)),
                new[] { Fx.NewLink("ولي", Fx.UniquePhone()) }, tiny, new DateOnly(2026, 9, 1)));
            Fx.Fails(r, ErrorCodes.EnrollmentClassFull);
        }
        Assert.Equal("S-000002", (await Fx.RegisterAsync(t, l.C1B, "طالب ثالث", new DateOnly(2018, 7, 7))).StudentNumber);

        await using var check = t.Scope();
        Assert.Equal(2, await check.Svc<AppDbContext>().Students.CountAsync());   // the failed one left nothing behind
    }

    [Fact]
    public async Task Register_RequiresAGuardian_UnlessTheSchoolTurnsItOff()
    {
        await using var t = await TestDb.CreateAsync();
        await Fx.BuildLayoutAsync(t);
        var none = new RegisterStudentRequest(Fx.NewStudent(), Array.Empty<GuardianLinkInput>(), null, null);

        await using (var s = t.Scope())
            Fx.Fails(await s.Svc<IStudentService>().RegisterAsync(none), ErrorCodes.StudentGuardianRequired);

        await using (var s = t.Scope())
        {
            var db = s.Svc<AppDbContext>();
            (await db.SystemSettings.FindAsync(SettingKeys.RequireGuardian))!.Value = "false";
            await db.SaveChangesAsync();
        }
        await using (var s = t.Scope())
            Fx.Ok(await s.Svc<IStudentService>().RegisterAsync(none));
    }

    [Fact]
    public async Task Register_RejectsBadInput()
    {
        await using var t = await TestDb.CreateAsync();
        await Fx.BuildLayoutAsync(t);
        await using var s = t.Scope();
        var svc = s.Svc<IStudentService>();
        var ok = new[] { Fx.NewLink() };
        Task<SMS.Shared.Result<RegisteredStudent>> Try(StudentDto st, IReadOnlyList<GuardianLinkInput>? g = null) =>
            svc.RegisterAsync(new RegisterStudentRequest(st, g ?? ok, null, null));

        Fx.Fails(await Try(Fx.NewStudent("  ")), ErrorCodes.StudentNameRequired);
        Fx.Fails(await Try(Fx.NewStudent(dob: new DateOnly(2090, 1, 1))), ErrorCodes.StudentDobInvalid);
        Fx.Fails(await Try(Fx.NewStudent(dob: new DateOnly(1850, 1, 1))), ErrorCodes.StudentDobInvalid);
        Fx.Fails(await Try(Fx.NewStudent() with { Phone = "abc" }), ErrorCodes.StudentPhoneInvalid);
        Fx.Fails(await Try(Fx.NewStudent() with { Email = "nope" }), ErrorCodes.StudentEmailInvalid);
        Fx.Fails(await Try(Fx.NewStudent(nationalId: "!!")), ErrorCodes.StudentNationalIdInvalid);
        Fx.Fails(await Try(Fx.NewStudent() with { AdmissionDate = new DateOnly(2000, 1, 1) }), ErrorCodes.StudentDobInvalid);

        // Missing / malformed guardian details.
        Fx.Fails(await Try(Fx.NewStudent(), new[] { Fx.NewLink(phone: "") }), ErrorCodes.GuardianPhoneInvalid);
        Fx.Fails(await Try(Fx.NewStudent(), new[] { Fx.NewLink(name: " ") }), ErrorCodes.GuardianNameRequired);
        Fx.Fails(await Try(Fx.NewStudent(), new[] { Fx.NewLink(primary: true), Fx.NewLink("آخر", "0911222333", primary: true) }), ErrorCodes.StudentMultiplePrimary);
        Fx.Fails(await Try(Fx.NewStudent(), new[] { new GuardianLinkInput(null, null, GuardianRelationship.Father, null, false, false, false) }), ErrorCodes.GuardianNameRequired);

        await using var check = t.Scope();
        Assert.Equal(0, await check.Svc<AppDbContext>().Students.CountAsync());
    }

    [Fact]
    public async Task Register_DetectsDuplicates()
    {
        await using var t = await TestDb.CreateAsync();
        await Fx.BuildLayoutAsync(t);
        await Fx.RegisterAsync(t, nationalId: "NID-1001");

        await using var s = t.Scope();
        var svc = s.Svc<IStudentService>();
        var g = new[] { Fx.NewLink("ولي جديد", Fx.UniquePhone()) };

        Fx.Fails(await svc.RegisterAsync(new RegisterStudentRequest(Fx.NewStudent("اسم مختلف", nationalId: "NID-1001"), g, null, null)), ErrorCodes.StudentDuplicateNationalId);
        // Same name + date of birth: warned, and allowed only when the operator confirms.
        Fx.Fails(await svc.RegisterAsync(new RegisterStudentRequest(Fx.NewStudent(), g, null, null)), ErrorCodes.StudentPossibleDuplicate);
        var twin = Fx.Ok(await svc.RegisterAsync(new RegisterStudentRequest(Fx.NewStudent(), g, null, null, AllowPossibleDuplicate: true)));
        Assert.Equal("S-000002", twin.StudentNumber);
    }

    // ------------------------------------------------------------------ update
    [Fact]
    public async Task Update_ChangesFields_AuditsOldAndNew_AndRejectsStaleEdits()
    {
        await using var t = await TestDb.CreateAsync();
        await Fx.BuildLayoutAsync(t);
        var reg = await Fx.RegisterAsync(t);
        await using var s = t.Scope();
        var svc = s.Svc<IStudentService>();
        var dto = Fx.Ok(await svc.GetAsync(reg.StudentId)).Student;

        Fx.Ok(await svc.UpdateAsync(dto with { Phone = "0123456789", FullNameAr = "  أحمد   محمد  " }));
        var after = Fx.Ok(await svc.GetAsync(reg.StudentId)).Student;
        Assert.Equal("0123456789", after.Phone);
        Assert.Equal("أحمد محمد", after.FullNameAr);                 // whitespace normalised
        Assert.Equal(reg.StudentNumber, after.StudentNumber);          // the number can never be edited
        Assert.True(after.Version > dto.Version);

        var audit = await s.Svc<AppDbContext>().AuditLogs.Where(a => a.EntityName == "Student" && a.Operation == "Update").SingleAsync();
        Assert.Contains("Phone", audit.NewValues);
        Assert.Contains("0123456789", audit.NewValues);

        Fx.Fails(await svc.UpdateAsync(dto with { Phone = "0999999999" }), ErrorCodes.Conflict);   // stale copy
        Fx.Fails(await svc.UpdateAsync(after with { FullNameAr = "" }), ErrorCodes.StudentNameRequired);
    }

    // ------------------------------------------------------------------ search
    [Fact]
    public async Task Search_FiltersPagesAndHidesArchived()
    {
        await using var t = await TestDb.CreateAsync();
        var l = await Fx.BuildLayoutAsync(t);
        var ids = new List<long>();
        var names = new[] { "أحمد حسن", "عمر خالد", "سارة محمود", "ليلى إبراهيم", "يوسف عبدالله" };
        for (var i = 0; i < names.Length; i++)
            ids.Add((await Fx.RegisterAsync(t, i < 3 ? l.C1A : l.C2A, names[i], new DateOnly(2017 + i % 2, 1 + i, 10 + i), guardians: new[] { Fx.NewLink("ولي " + names[i], "09120000" + i + "0") })).StudentId);

        await using var s = t.Scope();
        var svc = s.Svc<IStudentService>();

        var all = Fx.Ok(await svc.SearchAsync(new StudentQuery()));
        Assert.Equal(5, all.TotalCount);
        Assert.Equal(new[] { "S-000001", "S-000002", "S-000003", "S-000004", "S-000005" }, all.Items.Select(i => i.StudentNumber));

        var paged = Fx.Ok(await svc.SearchAsync(new StudentQuery(PageSize: 2, Page: 3)));
        Assert.Equal(5, paged.TotalCount);
        Assert.Equal(3, paged.TotalPages);
        Assert.Single(paged.Items);

        Assert.Single(Fx.Ok(await svc.SearchAsync(new StudentQuery(Text: "سارة"))).Items);                 // Arabic name
        Assert.Single(Fx.Ok(await svc.SearchAsync(new StudentQuery(Text: "S-000004"))).Items);             // student number
        Assert.Single(Fx.Ok(await svc.SearchAsync(new StudentQuery(Text: "091200003"))).Items);            // guardian phone
        Assert.Empty(Fx.Ok(await svc.SearchAsync(new StudentQuery(Text: "100%"))).Items);                  // wildcard chars are literal
        Assert.Equal(3, Fx.Ok(await svc.SearchAsync(new StudentQuery(ClassId: l.C1A))).TotalCount);
        Assert.Equal(2, Fx.Ok(await svc.SearchAsync(new StudentQuery(GradeId: l.G2))).TotalCount);
        Assert.Equal(all.Items.Count(i => i.Gender == SMS.Domain.Common.Gender.Male), Fx.Ok(await svc.SearchAsync(new StudentQuery(Gender: SMS.Domain.Common.Gender.Male))).TotalCount);

        var row = all.Items.First();
        Assert.Equal("أ", row.ClassName);
        Assert.Equal("الصف الأول", row.GradeNameAr);
        Assert.StartsWith("ولي", row.PrimaryGuardianName);

        // Archive one: hidden by default, visible with the flag or the status filter.
        Fx.Ok(await svc.ChangeStatusAsync(ids[0], new StatusChange(StudentStatus.Withdrawn, new DateOnly(2026, 10, 1), "x")));
        Fx.Ok(await svc.ChangeStatusAsync(ids[0], new StatusChange(StudentStatus.Archived, new DateOnly(2026, 10, 2), null)));
        Assert.Equal(4, Fx.Ok(await svc.SearchAsync(new StudentQuery())).TotalCount);
        Assert.Equal(5, Fx.Ok(await svc.SearchAsync(new StudentQuery(IncludeArchived: true))).TotalCount);
        Assert.Single(Fx.Ok(await svc.SearchAsync(new StudentQuery(Status: StudentStatus.Archived))).Items);
    }

    // ------------------------------------------------------------------ lifecycle
    [Fact]
    public async Task Withdraw_ClosesEnrollment_AndReadmissionNeedsANewOne()
    {
        await using var t = await TestDb.CreateAsync();
        var l = await Fx.BuildLayoutAsync(t);
        var reg = await Fx.RegisterAsync(t, l.C1A);
        await using var s = t.Scope();
        var svc = s.Svc<IStudentService>();
        var enr = s.Svc<SMS.Application.Students.IEnrollmentService>();

        Fx.Ok(await svc.ChangeStatusAsync(reg.StudentId, new StatusChange(StudentStatus.Withdrawn, new DateOnly(2026, 10, 5), "Moved away")));
        var history = Fx.Ok(await enr.GetStudentEnrollmentsAsync(reg.StudentId));
        var e = Assert.Single(history);
        Assert.Equal(EnrollmentStatus.Withdrawn, e.Status);
        Assert.Equal(new DateOnly(2026, 10, 5), e.EndedOn);
        Assert.Equal("Moved away", e.EndReason);
        Assert.Empty(Fx.Ok(await enr.GetClassRosterAsync(l.C1A)));

        Fx.Fails(await enr.EnrollAsync(reg.StudentId, l.C1A, new DateOnly(2026, 10, 6)), ErrorCodes.StudentNotActive);
        Fx.Ok(await svc.ChangeStatusAsync(reg.StudentId, new StatusChange(StudentStatus.Active, new DateOnly(2026, 10, 20), "Returned")));
        Fx.Ok(await enr.EnrollAsync(reg.StudentId, l.C1A, new DateOnly(2026, 10, 20)));
        Assert.Equal(2, Fx.Ok(await enr.GetStudentEnrollmentsAsync(reg.StudentId)).Count);   // history kept, new row added
    }

    [Fact]
    public async Task TransferOut_RecordsTransfer_AndInvalidTransitionsAreRefused()
    {
        await using var t = await TestDb.CreateAsync();
        var l = await Fx.BuildLayoutAsync(t);
        var reg = await Fx.RegisterAsync(t, l.C1A);
        await using var s = t.Scope();
        var svc = s.Svc<IStudentService>();

        Fx.Fails(await svc.ChangeStatusAsync(reg.StudentId, new StatusChange(StudentStatus.Archived, new DateOnly(2026, 10, 1), null)), ErrorCodes.StudentInvalidTransition);   // active -> archived
        Fx.Fails(await svc.ChangeStatusAsync(reg.StudentId, new StatusChange(StudentStatus.Withdrawn, default, null)), ErrorCodes.StudentDateRequired);

        Fx.Ok(await svc.ChangeStatusAsync(reg.StudentId, new StatusChange(StudentStatus.TransferredOut, new DateOnly(2026, 11, 1), "Family moved", "مدرسة الأمل")));
        var tr = await s.Svc<AppDbContext>().StudentTransfers.SingleAsync();
        Assert.Equal(TransferType.Out, tr.Type);
        Assert.Equal("مدرسة الأمل", tr.OtherSchool);
        Assert.Equal(l.C1A, tr.FromClassId);
        Assert.NotEqual(default, tr.CreatedAtUtc);   // append-only rows are still stamped

        Fx.Fails(await svc.ChangeStatusAsync(reg.StudentId, new StatusChange(StudentStatus.Graduated, new DateOnly(2026, 11, 2), null)), ErrorCodes.StudentInvalidTransition);
    }

    [Fact]
    public async Task Archive_NeedsTheArchivePermission()
    {
        await using var t = await TestDb.CreateAsync();
        await Fx.BuildLayoutAsync(t);
        var reg = await Fx.RegisterAsync(t);
        await using (var s = t.Scope())
            Fx.Ok(await s.Svc<IStudentService>().ChangeStatusAsync(reg.StudentId, new StatusChange(StudentStatus.Withdrawn, new DateOnly(2026, 10, 1), null)));

        t.SignIn("Students.View", "Students.Edit");
        await using (var s = t.Scope())
            Fx.Fails(await s.Svc<IStudentService>().ChangeStatusAsync(reg.StudentId, new StatusChange(StudentStatus.Archived, new DateOnly(2026, 10, 2), null)), ErrorCodes.Forbidden);

        t.SignIn("Students.View", "Students.Edit", "Students.Archive");
        await using (var s = t.Scope())
        {
            var svc = s.Svc<IStudentService>();
            Fx.Ok(await svc.ChangeStatusAsync(reg.StudentId, new StatusChange(StudentStatus.Archived, new DateOnly(2026, 10, 2), null)));
            Fx.Ok(await svc.ChangeStatusAsync(reg.StudentId, new StatusChange(StudentStatus.Withdrawn, new DateOnly(2026, 10, 3), "un-archived")));
        }
    }

    [Fact]
    public async Task Delete_OnlyForRecordsWithoutHistory_AndIsSoft()
    {
        await using var t = await TestDb.CreateAsync();
        var l = await Fx.BuildLayoutAsync(t);
        var enrolled = await Fx.RegisterAsync(t, l.C1A, "مسجل");
        var mistake = await Fx.RegisterAsync(t, null, "خطأ إدخال", new DateOnly(2018, 2, 2));

        await using var s = t.Scope();
        var svc = s.Svc<IStudentService>();
        Fx.Fails(await svc.DeleteAsync(enrolled.StudentId), ErrorCodes.StudentHasHistory);
        Fx.Ok(await svc.DeleteAsync(mistake.StudentId));
        Fx.Fails(await svc.GetAsync(mistake.StudentId), ErrorCodes.NotFound);
        Assert.True(await s.Svc<AppDbContext>().Students.IgnoreQueryFilters().AnyAsync(x => x.Id == mistake.StudentId && x.IsDeleted));
    }

    // ------------------------------------------------------------------ files
    [Fact]
    public async Task Photo_AcceptsRealImages_RejectsDisguisedOrOversizedFiles()
    {
        await using var t = await TestDb.CreateAsync();
        await Fx.BuildLayoutAsync(t);
        var reg = await Fx.RegisterAsync(t);
        await using var s = t.Scope();
        var svc = s.Svc<IStudentService>();
        var files = new List<string>();
        string F(string ext, byte[] b) { var p = TempFile(ext, b); files.Add(p); return p; }
        try
        {
            var rel = Fx.Ok(await svc.SetPhotoAsync(reg.StudentId, F(".png", Png())));
            Assert.True(File.Exists(Path.Combine(t.Paths.Attachments, rel)));
            Assert.Contains(reg.StudentNumber, rel);

            Fx.Fails(await svc.SetPhotoAsync(reg.StudentId, F(".png", "MZ-this-is-a-program"u8.ToArray())), ErrorCodes.FileType);   // wrong signature
            Fx.Fails(await svc.SetPhotoAsync(reg.StudentId, F(".gif", Png())), ErrorCodes.FileType);                                  // extension not allowed
            Fx.Fails(await svc.SetPhotoAsync(reg.StudentId, F(".png", Png(2 * 1024 * 1024))), ErrorCodes.FileTooLarge);
            Fx.Fails(await svc.SetPhotoAsync(reg.StudentId, Path.Combine(Path.GetTempPath(), "nope.png")), ErrorCodes.FileMissing);

            // Replacing with a JPEG removes the old PNG so no orphan files pile up.
            var rel2 = Fx.Ok(await svc.SetPhotoAsync(reg.StudentId, F(".jpg", Jpg())));
            Assert.EndsWith(".jpg", rel2);
            Assert.False(File.Exists(Path.Combine(t.Paths.Attachments, rel)));
            Assert.Equal(rel2, Fx.Ok(await svc.GetAsync(reg.StudentId)).Student.PhotoPath);
        }
        finally { foreach (var f in files) File.Delete(f); }
    }

    [Fact]
    public async Task Documents_AddListAndSoftRemove()
    {
        await using var t = await TestDb.CreateAsync();
        await Fx.BuildLayoutAsync(t);
        var reg = await Fx.RegisterAsync(t);
        await using var s = t.Scope();
        var svc = s.Svc<IStudentService>();
        var pdf = TempFile(".pdf", Pdf());
        var exe = TempFile(".exe", new byte[] { 0x4D, 0x5A, 0, 0, 0, 0 });
        try
        {
            var id = Fx.Ok(await svc.AddDocumentAsync(reg.StudentId, DocumentType.BirthCertificate, "شهادة الميلاد", pdf));
            var d = Fx.Ok(await svc.GetAsync(reg.StudentId)).Documents.Single();
            Assert.Equal("شهادة الميلاد", d.Title);
            Assert.True(File.Exists(Path.Combine(t.Paths.Attachments, d.FilePath)));
            Assert.Equal(64, (await s.Svc<AppDbContext>().StudentDocuments.SingleAsync()).Sha256.Length);

            Fx.Fails(await svc.AddDocumentAsync(reg.StudentId, DocumentType.Other, "x", exe), ErrorCodes.FileType);
            Fx.Fails(await svc.AddDocumentAsync(reg.StudentId, DocumentType.Other, " ", pdf), ErrorCodes.NameRequired);

            Fx.Ok(await svc.RemoveDocumentAsync(id));
            Assert.Empty(Fx.Ok(await svc.GetAsync(reg.StudentId)).Documents);
            Assert.True(File.Exists(Path.Combine(t.Paths.Attachments, d.FilePath)));   // the file itself is kept for the record
        }
        finally { File.Delete(pdf); File.Delete(exe); }
    }

    // ------------------------------------------------------------------ export + ID card
    [Fact]
    public async Task ExportCsv_IsUtf8WithBom_EscapesFormulas_AndNeedsExportPermission()
    {
        await using var t = await TestDb.CreateAsync();
        var l = await Fx.BuildLayoutAsync(t);
        await Fx.RegisterAsync(t, l.C1A, "=SUM(1+1)", guardians: new[] { Fx.NewLink("ولي \"الأمر\"", "+249912345678") });
        await Fx.RegisterAsync(t, l.C1A, "طالب عادي", new DateOnly(2018, 8, 8));

        string path;
        await using (var s = t.Scope())
            path = Fx.Ok(await s.Svc<IStudentService>().ExportCsvAsync(new StudentQuery()));

        var bytes = await File.ReadAllBytesAsync(path);
        Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, bytes.Take(3).ToArray());
        var text = System.Text.Encoding.UTF8.GetString(bytes);
        Assert.Contains("\"'=SUM(1+1)\"", text);          // formula neutralised
        Assert.Contains("\"+249912345678\"", text);       // a phone number is not mangled
        Assert.Contains("طالب عادي", text);
        Assert.Contains("\"ولي \"\"الأمر\"\"\"", text);   // quotes doubled
        Assert.Equal(3, text.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length);   // header + 2 rows
        Assert.StartsWith(t.Paths.Exports, path);

        t.SignIn("Students.View");
        await using var s2 = t.Scope();
        Fx.Fails(await s2.Svc<IStudentService>().ExportCsvAsync(new StudentQuery()), ErrorCodes.Forbidden);
    }

    [Fact]
    public async Task IdCard_HasQrThatRoundTrips_AndNeedsActiveStudent()
    {
        await using var t = await TestDb.CreateAsync();
        var l = await Fx.BuildLayoutAsync(t);
        var reg = await Fx.RegisterAsync(t, l.C1A);
        await using var s = t.Scope();
        var svc = s.Svc<IStudentService>();

        var card = Fx.Ok(await svc.GetIdCardDataAsync(reg.StudentId));
        Assert.Equal(reg.StudentNumber, card.StudentNumber);
        Assert.Equal("2026/2027", card.AcademicYear);
        Assert.Equal("الصف الأول", card.GradeNameAr);
        Assert.True(StudentQr.TryParse(card.QrPayload, out var number));
        Assert.Equal(reg.StudentNumber, number);

        Fx.Ok(await svc.ChangeStatusAsync(reg.StudentId, new StatusChange(StudentStatus.Withdrawn, new DateOnly(2026, 10, 5), null)));
        Fx.Fails(await svc.GetIdCardDataAsync(reg.StudentId), ErrorCodes.StudentNotActive);
    }
}
