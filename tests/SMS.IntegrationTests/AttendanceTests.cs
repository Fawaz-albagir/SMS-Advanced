using Microsoft.EntityFrameworkCore;
using SMS.Application.Attendance;
using SMS.Application.Common;
using SMS.Domain.Attendance;
using SMS.Domain.Settings;
using SMS.Persistence;

namespace SMS.IntegrationTests;

public class AttendanceTests
{
    private static readonly DateOnly D1 = new(2026, 10, 4);

    private static async Task<(Layout L, long A, long B)> TwoStudentsAsync(TestDb t)
    {
        var l = await Fx.BuildLayoutAsync(t);
        var a = await Fx.RegisterAsync(t, l.C1A, "طالب أ");
        var b = await Fx.RegisterAsync(t, l.C1A, "طالب ب", new DateOnly(2018, 9, 9));
        return (l, a.StudentId, b.StudentId);
    }

    [Fact]
    public async Task Sheet_ListsTheRosterOfThatDate_WithExistingMarks()
    {
        await using var t = await TestDb.CreateAsync();
        var (l, a, b) = await TwoStudentsAsync(t);
        await using var s = t.Scope();
        var svc = s.Svc<IAttendanceService>();

        var sheet = Fx.Ok(await svc.GetClassSheetAsync(l.C1A, D1));
        Assert.Equal(2, sheet.Count);
        Assert.All(sheet, r => Assert.Null(r.Status));

        Fx.Ok(await svc.SaveClassAttendanceAsync(l.C1A, D1, 0, new[] { new AttendanceEntry(a, AttendanceStatus.Present, null), new AttendanceEntry(b, AttendanceStatus.Absent, "مريض") }));
        sheet = Fx.Ok(await svc.GetClassSheetAsync(l.C1A, D1));
        Assert.Equal(AttendanceStatus.Absent, sheet.Single(r => r.StudentId == b).Status);
        Assert.Equal("مريض", sheet.Single(r => r.StudentId == b).Note);

        // Before the students were enrolled (2026-09-01) the roster is empty.
        Assert.Empty(Fx.Ok(await svc.GetClassSheetAsync(l.C1A, new DateOnly(2026, 8, 1))));
    }

    [Fact]
    public async Task Save_NeverCreatesDuplicates_AndCorrectionsUpdateInPlace()
    {
        await using var t = await TestDb.CreateAsync();
        var (l, a, _) = await TwoStudentsAsync(t);
        await using var s = t.Scope();
        var svc = s.Svc<IAttendanceService>();
        var entry = new[] { new AttendanceEntry(a, AttendanceStatus.Absent, null) };

        Assert.Equal(1, Fx.Ok(await svc.SaveClassAttendanceAsync(l.C1A, D1, 0, entry)));
        Assert.Equal(0, Fx.Ok(await svc.SaveClassAttendanceAsync(l.C1A, D1, 0, entry)));        // identical save changes nothing
        Assert.Equal(1, Fx.Ok(await svc.SaveClassAttendanceAsync(l.C1A, D1, 0, new[] { new AttendanceEntry(a, AttendanceStatus.Excused, "إذن") })));   // correction

        var db = s.Svc<AppDbContext>();
        Assert.Equal(1, await db.StudentAttendance.CountAsync(x => x.StudentId == a && x.Date == D1 && x.Session == 0));
        Assert.Equal(AttendanceStatus.Excused, (await db.StudentAttendance.SingleAsync()).Status);

        // A different session on the same day is a separate record.
        Fx.Ok(await svc.SaveClassAttendanceAsync(l.C1A, D1, 1, entry));
        Assert.Equal(2, await db.StudentAttendance.CountAsync());
        Assert.Contains(await db.AuditLogs.Select(x => x.Operation).ToListAsync(), o => o == "CorrectAttendance");

        // The database itself refuses a duplicate even if a service bug tried to insert one.
        db.StudentAttendance.Add(new StudentAttendance { StudentId = a, SchoolClassId = l.C1A, Date = D1, Session = 0, Status = AttendanceStatus.Present });
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }

    [Fact]
    public async Task Save_Validation()
    {
        await using var t = await TestDb.CreateAsync();
        var (l, a, _) = await TwoStudentsAsync(t);
        var outsider = await Fx.RegisterAsync(t, l.C1B, "طالب آخر", new DateOnly(2018, 1, 1));
        await using var s = t.Scope();
        var svc = s.Svc<IAttendanceService>();
        AttendanceEntry E(long id) => new(id, AttendanceStatus.Present, null);

        Fx.Fails(await svc.SaveClassAttendanceAsync(l.C1A, new DateOnly(2030, 1, 1), 0, new[] { E(a) }), ErrorCodes.AttendanceFutureDate);
        Fx.Fails(await svc.SaveClassAttendanceAsync(l.C1A, D1, -1, new[] { E(a) }), ErrorCodes.AttendanceSessionInvalid);
        Fx.Fails(await svc.SaveClassAttendanceAsync(l.C1A, D1, 0, Array.Empty<AttendanceEntry>()), ErrorCodes.AttendanceNoEntries);
        Fx.Fails(await svc.SaveClassAttendanceAsync(l.C1A, D1, 0, new[] { E(a), E(a) }), ErrorCodes.Duplicate);
        Fx.Fails(await svc.SaveClassAttendanceAsync(l.C1A, D1, 0, new[] { E(outsider.StudentId) }), ErrorCodes.AttendanceNotInClass);
        Fx.Fails(await svc.SaveClassAttendanceAsync(l.C1A, D1, 0, new[] { new AttendanceEntry(a, (AttendanceStatus)9, null) }), ErrorCodes.AttendanceEntryInvalid);
        Fx.Fails(await svc.SaveClassAttendanceAsync(9999, D1, 0, new[] { E(a) }), ErrorCodes.NotFound);
        Assert.Equal(0, await s.Svc<AppDbContext>().StudentAttendance.CountAsync());   // nothing was written by any failure
    }

    [Fact]
    public async Task Withdrawn_Student_IsNotOnLaterSheets_ButKeepsHistory()
    {
        await using var t = await TestDb.CreateAsync();
        var (l, a, b) = await TwoStudentsAsync(t);
        await using var s = t.Scope();
        var att = s.Svc<IAttendanceService>();
        Fx.Ok(await att.SaveClassAttendanceAsync(l.C1A, D1, 0, new[] { new AttendanceEntry(a, AttendanceStatus.Present, null), new AttendanceEntry(b, AttendanceStatus.Present, null) }));

        Fx.Ok(await s.Svc<SMS.Application.Students.IStudentService>().ChangeStatusAsync(b, new SMS.Application.Students.StatusChange(SMS.Domain.Students.StudentStatus.Withdrawn, new DateOnly(2026, 10, 10), "x")));
        Assert.Single(Fx.Ok(await att.GetClassSheetAsync(l.C1A, new DateOnly(2026, 10, 20))));          // gone from later dates
        Assert.Equal(2, Fx.Ok(await att.GetClassSheetAsync(l.C1A, D1)).Count);                          // still on the old date
        Assert.Equal(1, Fx.Ok(await att.GetStudentSummaryAsync(b, new DateOnly(2026, 9, 1), new DateOnly(2026, 12, 31))).Present);
    }

    [Fact]
    public async Task Summaries_Percentages_FollowTheSchoolPolicy()
    {
        await using var t = await TestDb.CreateAsync();
        var (l, a, b) = await TwoStudentsAsync(t);
        await using (var s0 = t.Scope())
        {
            var att = s0.Svc<IAttendanceService>();
            var days = new[] { new DateOnly(2026, 10, 4), new DateOnly(2026, 10, 5), new DateOnly(2026, 10, 6), new DateOnly(2026, 10, 7) };
            var plan = new[] { AttendanceStatus.Present, AttendanceStatus.Late, AttendanceStatus.Excused, AttendanceStatus.Absent };
            for (var i = 0; i < 4; i++)
                Fx.Ok(await att.SaveClassAttendanceAsync(l.C1A, days[i], 0, new[] { new AttendanceEntry(a, plan[i], null), new AttendanceEntry(b, AttendanceStatus.Present, null) }));
        }

        await using (var s = t.Scope())
        {
            var att = s.Svc<IAttendanceService>();
            var sum = Fx.Ok(await att.GetStudentSummaryAsync(a, new DateOnly(2026, 10, 1), new DateOnly(2026, 10, 31)));
            Assert.Equal((1, 1, 1, 1, 4), (sum.Present, sum.Late, sum.Excused, sum.Absent, sum.Total));
            Assert.Equal(50.0m, sum.Percentage);                                  // default policy: present + late count => 2 of 4

            var cls = Fx.Ok(await att.GetClassSummaryAsync(l.C1A, new DateOnly(2026, 10, 1), new DateOnly(2026, 10, 31)));
            Assert.Equal(2, cls.Count);
            Assert.Equal(100.0m, cls.Single(r => r.PersonId == b).Percentage);
        }

        await using (var s = t.Scope())
        {
            var db = s.Svc<AppDbContext>();
            (await db.SystemSettings.FindAsync(SettingKeys.AttendanceExcusedCountsAsPresent))!.Value = "true";
            (await db.SystemSettings.FindAsync(SettingKeys.AttendanceLateCountsAsPresent))!.Value = "true";
            await db.SaveChangesAsync();
        }
        await using (var s = t.Scope())
        {
            var sum = Fx.Ok(await s.Svc<IAttendanceService>().GetStudentSummaryAsync(a, new DateOnly(2026, 10, 1), new DateOnly(2026, 10, 31)));
            Assert.Equal(75.0m, sum.Percentage);                                  // present + late + excused = 3 of 4 under the changed policy (differs from the default 50)
        }
    }

    [Fact]
    public async Task DailySummary_CountsEnrolledAndRecorded()
    {
        await using var t = await TestDb.CreateAsync();
        var (l, a, b) = await TwoStudentsAsync(t);
        await using var s = t.Scope();
        var att = s.Svc<IAttendanceService>();
        Fx.Ok(await att.SaveClassAttendanceAsync(l.C1A, D1, 0, new[] { new AttendanceEntry(a, AttendanceStatus.Present, null) }));
        var day = Fx.Ok(await att.GetDailySummaryAsync(D1));
        Assert.Equal((2, 1, 0, 1), (day.Enrolled, day.Present, day.Absent, day.Unrecorded));
    }

    [Fact]
    public async Task StaffAttendance_Save_Sheet_Summary()
    {
        await using var t = await TestDb.CreateAsync();
        t.SignInAdmin();
        long e1, e2;
        await using (var s0 = t.Scope())
        {
            var staff = s0.Svc<SMS.Application.Staff.IStaffService>();
            e1 = Fx.Ok(await staff.CreateEmployeeAsync(Fx.NewEmployee("موظف أول")));
            e2 = Fx.Ok(await staff.CreateEmployeeAsync(Fx.NewEmployee("موظف ثان")));
        }
        await using var s = t.Scope();
        var att = s.Svc<IAttendanceService>();
        Assert.Equal(2, Fx.Ok(await att.GetStaffSheetAsync(D1)).Count);
        Assert.Equal(2, Fx.Ok(await att.SaveStaffAttendanceAsync(D1, new[] { new StaffAttendanceEntry(e1, AttendanceStatus.Present, null), new StaffAttendanceEntry(e2, AttendanceStatus.Absent, "غياب") })));
        Assert.Equal(0, Fx.Ok(await att.SaveStaffAttendanceAsync(D1, new[] { new StaffAttendanceEntry(e1, AttendanceStatus.Present, null) })));
        Fx.Ok(await att.SaveStaffAttendanceAsync(D1, new[] { new StaffAttendanceEntry(e2, AttendanceStatus.Late, null) }));
        var sum = Fx.Ok(await att.GetStaffSummaryAsync(new DateOnly(2026, 10, 1), new DateOnly(2026, 10, 31)));
        Assert.Equal(2, sum.Count);
        Assert.Equal(1, sum.Single(x => x.PersonId == e2).Late);
        Fx.Fails(await att.SaveStaffAttendanceAsync(new DateOnly(2030, 1, 1), new[] { new StaffAttendanceEntry(e1, AttendanceStatus.Present, null) }), ErrorCodes.AttendanceFutureDate);
        Fx.Fails(await att.SaveStaffAttendanceAsync(D1, new[] { new StaffAttendanceEntry(999, AttendanceStatus.Present, null) }), ErrorCodes.NotFound);
    }

    [Fact]
    public async Task Permissions_CreateVersusEdit()
    {
        await using var t = await TestDb.CreateAsync();
        var (l, a, _) = await TwoStudentsAsync(t);
        var entry = new[] { new AttendanceEntry(a, AttendanceStatus.Present, null) };
        await using (var s0 = t.Scope()) Fx.Ok(await s0.Svc<IAttendanceService>().SaveClassAttendanceAsync(l.C1A, D1, 0, entry));

        t.SignIn("Attendance.View", "Attendance.Create");                       // may record, may not correct
        await using (var s = t.Scope())
        {
            var att = s.Svc<IAttendanceService>();
            Fx.Fails(await att.SaveClassAttendanceAsync(l.C1A, D1, 0, new[] { new AttendanceEntry(a, AttendanceStatus.Absent, null) }), ErrorCodes.Forbidden);
            Fx.Ok(await att.SaveClassAttendanceAsync(l.C1A, new DateOnly(2026, 10, 5), 0, entry));
        }
        t.SignIn("Attendance.View");
        await using (var s = t.Scope())
        {
            Fx.Fails(await s.Svc<IAttendanceService>().SaveClassAttendanceAsync(l.C1A, new DateOnly(2026, 10, 6), 0, entry), ErrorCodes.Forbidden);
            Assert.NotEmpty(Fx.Ok(await s.Svc<IAttendanceService>().GetClassSheetAsync(l.C1A, D1)));
        }
        t.SignIn();
        await using (var s = t.Scope()) Fx.Fails(await s.Svc<IAttendanceService>().GetClassSheetAsync(l.C1A, D1), ErrorCodes.Forbidden);
    }
}
