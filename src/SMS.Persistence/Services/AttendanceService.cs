using Microsoft.EntityFrameworkCore;
using SMS.Application.Abstractions;
using SMS.Application.Attendance;
using SMS.Application.Common;
using SMS.Application.Security;
using SMS.Domain.Attendance;
using SMS.Domain.Security;
using SMS.Domain.Settings;
using SMS.Domain.Staff;
using SMS.Shared;

namespace SMS.Persistence.Services;

public sealed class AttendanceService : ServiceBase, IAttendanceService
{
    private const string M = Modules.Attendance;
    private readonly ISettingsService _settings;

    public AttendanceService(AppDbContext db, ICurrentUser current, IAuditService audit, IClock clock, ISettingsService settings)
        : base(db, current, audit, clock) => _settings = settings;

    // ------------------------------------------------------------------ shared helpers
    private static string? Note(string? note) => InputRules.CleanOrNull(note);

    private string? ValidateCommon(DateOnly date, int? session, int entryCount, IEnumerable<long> ids, IEnumerable<(AttendanceStatus Status, string? Note)> values)
    {
        if (date == default || date > Today) return ErrorCodes.AttendanceFutureDate;
        if (session is { } s && (s < 0 || s > AttendanceMath.MaxSession)) return ErrorCodes.AttendanceSessionInvalid;
        if (entryCount == 0) return ErrorCodes.AttendanceNoEntries;
        if (ids.GroupBy(i => i).Any(g => g.Count() > 1)) return ErrorCodes.Duplicate;
        if (values.Any(v => !Enum.IsDefined(v.Status) || (Note(v.Note)?.Length ?? 0) > AttendanceMath.MaxNoteLength)) return ErrorCodes.AttendanceEntryInvalid;
        return null;
    }

    private async Task<(bool Late, bool Excused)> PolicyAsync(CancellationToken ct) =>
        (await Flag(SettingKeys.AttendanceLateCountsAsPresent, true, ct), await Flag(SettingKeys.AttendanceExcusedCountsAsPresent, false, ct));

    private async Task<bool> Flag(string key, bool fallback, CancellationToken ct) =>
        bool.TryParse(await _settings.GetAsync(key, ct), out var v) ? v : fallback;

    private static (int Present, int Late, int Excused, int Absent) Tally(IEnumerable<(AttendanceStatus Status, int N)> rows)
    {
        int p = 0, l = 0, e = 0, a = 0;
        foreach (var (status, n) in rows)
            switch (status)
            {
                case AttendanceStatus.Present: p += n; break;
                case AttendanceStatus.Late: l += n; break;
                case AttendanceStatus.Excused: e += n; break;
                case AttendanceStatus.Absent: a += n; break;
            }
        return (p, l, e, a);
    }

    private static string? CheckRange(DateOnly from, DateOnly to) => from == default || to == default || from > to ? ErrorCodes.AttendanceRangeInvalid : null;

    /// <summary>Students enrolled in the class on that date (an enrollment covers its start day and ends before its end day).</summary>
    private IQueryable<SMS.Domain.Students.Enrollment> RosterOn(long classId, DateOnly date) =>
        Db.Enrollments.Where(e => e.SchoolClassId == classId && e.EnrolledOn <= date && (e.EndedOn == null || e.EndedOn > date));

    // ------------------------------------------------------------------ student register
    public async Task<Result<IReadOnlyList<ClassSheetRow>>> GetClassSheetAsync(long classId, DateOnly date, int session = 0, CancellationToken ct = default)
    {
        if (!Can(M, PermissionAction.View)) return Forbidden<IReadOnlyList<ClassSheetRow>>();
        if (session < 0 || session > AttendanceMath.MaxSession) return Result<IReadOnlyList<ClassSheetRow>>.Failure(ErrorCodes.AttendanceSessionInvalid);
        if (!await Db.SchoolClasses.AnyAsync(c => c.Id == classId, ct)) return Result<IReadOnlyList<ClassSheetRow>>.Failure(ErrorCodes.NotFound);

        var roster = await RosterOn(classId, date).AsNoTracking()
            .Select(e => new { e.StudentId, e.Student.StudentNumber, e.Student.FullNameAr, e.Student.FullNameEn })
            .Distinct().OrderBy(s => s.FullNameAr).ToListAsync(ct);
        var ids = roster.Select(r => r.StudentId).ToList();
        var marks = await Db.StudentAttendance.AsNoTracking()
            .Where(x => x.Date == date && x.Session == session && ids.Contains(x.StudentId))
            .ToDictionaryAsync(x => x.StudentId, ct);

        var rows = roster.Select(r => marks.TryGetValue(r.StudentId, out var m)
            ? new ClassSheetRow(r.StudentId, r.StudentNumber, r.FullNameAr, r.FullNameEn, m.Status, m.Note)
            : new ClassSheetRow(r.StudentId, r.StudentNumber, r.FullNameAr, r.FullNameEn, null, null)).ToList();
        return Result<IReadOnlyList<ClassSheetRow>>.Success(rows);
    }

    public async Task<Result<int>> SaveClassAttendanceAsync(long classId, DateOnly date, int session, IReadOnlyList<AttendanceEntry> entries, CancellationToken ct = default)
    {
        if (!Can(M, PermissionAction.Create) && !Can(M, PermissionAction.Edit)) return Forbidden<int>();
        entries ??= Array.Empty<AttendanceEntry>();
        if (ValidateCommon(date, session, entries.Count, entries.Select(e => e.StudentId), entries.Select(e => (e.Status, e.Note))) is { } bad)
            return Result<int>.Failure(bad);
        if (!await Db.SchoolClasses.AnyAsync(c => c.Id == classId, ct)) return Result<int>.Failure(ErrorCodes.NotFound);

        var roster = (await RosterOn(classId, date).Select(e => e.StudentId).ToListAsync(ct)).ToHashSet();
        if (entries.Any(e => !roster.Contains(e.StudentId))) return Result<int>.Failure(ErrorCodes.AttendanceNotInClass);

        var ids = entries.Select(e => e.StudentId).ToList();
        var existing = await Db.StudentAttendance.Where(x => x.Date == date && x.Session == session && ids.Contains(x.StudentId))
            .ToDictionaryAsync(x => x.StudentId, ct);

        // Plan first, write later: a user who may record but not correct must not get a half-saved sheet.
        var inserts = new List<AttendanceEntry>();
        var corrections = new List<(StudentAttendance Row, AttendanceEntry Entry)>();
        foreach (var e in entries)
        {
            if (!existing.TryGetValue(e.StudentId, out var row)) inserts.Add(e);
            else if (row.Status != e.Status || row.Note != Note(e.Note) || row.SchoolClassId != classId) corrections.Add((row, e));
        }
        if (inserts.Count > 0 && !Can(M, PermissionAction.Create)) return Forbidden<int>();
        if (corrections.Count > 0 && !Can(M, PermissionAction.Edit)) return Forbidden<int>();
        if (inserts.Count + corrections.Count == 0) return Result<int>.Success(0);

        foreach (var e in inserts)
            Db.StudentAttendance.Add(new StudentAttendance { StudentId = e.StudentId, SchoolClassId = classId, Date = date, Session = session, Status = e.Status, Note = Note(e.Note) });

        foreach (var (row, e) in corrections)
        {
            var old = Summary(("Status", row.Status), ("Note", row.Note), ("ClassId", row.SchoolClassId));
            row.Status = e.Status;
            row.Note = Note(e.Note);
            row.SchoolClassId = classId;
            RecordAudit("CorrectAttendance", nameof(StudentAttendance), row.Id, old,
                Summary(("Status", row.Status), ("Note", row.Note), ("ClassId", classId)), $"{row.StudentId} {date:yyyy-MM-dd} session {session}");
        }
        if (inserts.Count > 0)
            RecordAudit("RecordAttendance", nameof(StudentAttendance), classId, newValues: Summary(("Date", date), ("Session", session), ("Marks", inserts.Count)));

        if (await SaveAsync(ct) is { } err) return Result<int>.Failure(err);
        return Result<int>.Success(inserts.Count + corrections.Count);
    }

    public async Task<Result<AttendanceSummary>> GetStudentSummaryAsync(long studentId, DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        if (!Can(M, PermissionAction.View)) return Forbidden<AttendanceSummary>();
        if (CheckRange(from, to) is { } bad) return Result<AttendanceSummary>.Failure(bad);
        if (!await Db.Students.AnyAsync(s => s.Id == studentId, ct)) return Result<AttendanceSummary>.Failure(ErrorCodes.NotFound);

        var rows = await Db.StudentAttendance.AsNoTracking().Where(x => x.StudentId == studentId && x.Date >= from && x.Date <= to)
            .GroupBy(x => x.Status).Select(g => new { Status = g.Key, N = g.Count() }).ToListAsync(ct);
        var (p, l, e, a) = Tally(rows.Select(r => (r.Status, r.N)));
        var (late, excused) = await PolicyAsync(ct);
        return Result<AttendanceSummary>.Success(new AttendanceSummary(p, l, e, a, p + l + e + a, AttendanceMath.Percentage(p, a, l, e, late, excused)));
    }

    public async Task<Result<IReadOnlyList<PersonAttendanceSummary>>> GetClassSummaryAsync(long classId, DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        if (!Can(M, PermissionAction.View)) return Forbidden<IReadOnlyList<PersonAttendanceSummary>>();
        if (CheckRange(from, to) is { } bad) return Result<IReadOnlyList<PersonAttendanceSummary>>.Failure(bad);
        if (!await Db.SchoolClasses.AnyAsync(c => c.Id == classId, ct)) return Result<IReadOnlyList<PersonAttendanceSummary>>.Failure(ErrorCodes.NotFound);

        var counts = await Db.StudentAttendance.AsNoTracking().Where(x => x.SchoolClassId == classId && x.Date >= from && x.Date <= to)
            .GroupBy(x => new { x.StudentId, x.Status }).Select(g => new { g.Key.StudentId, g.Key.Status, N = g.Count() }).ToListAsync(ct);
        var enrolled = await Db.Enrollments.AsNoTracking()
            .Where(e => e.SchoolClassId == classId && e.EnrolledOn <= to && (e.EndedOn == null || e.EndedOn > from))
            .Select(e => e.StudentId).Distinct().ToListAsync(ct);
        var studentIds = enrolled.Union(counts.Select(c => c.StudentId)).ToList();

        var students = await Db.Students.AsNoTracking().Where(s => studentIds.Contains(s.Id))
            .Select(s => new { s.Id, s.StudentNumber, s.FullNameAr, s.FullNameEn }).OrderBy(s => s.FullNameAr).ToListAsync(ct);
        var (late, excused) = await PolicyAsync(ct);

        var list = students.Select(s =>
        {
            var (p, l, e, a) = Tally(counts.Where(c => c.StudentId == s.Id).Select(c => (c.Status, c.N)));
            return new PersonAttendanceSummary(s.Id, s.StudentNumber, s.FullNameAr, s.FullNameEn, p, l, e, a, p + l + e + a,
                AttendanceMath.Percentage(p, a, l, e, late, excused));
        }).ToList();
        return Result<IReadOnlyList<PersonAttendanceSummary>>.Success(list);
    }

    public async Task<Result<DailySummary>> GetDailySummaryAsync(DateOnly date, CancellationToken ct = default)
    {
        if (!Can(M, PermissionAction.View)) return Forbidden<DailySummary>();
        var enrolled = await Db.Enrollments.AsNoTracking()
            .Where(e => e.EnrolledOn <= date && (e.EndedOn == null || e.EndedOn > date))
            .Select(e => e.StudentId).Distinct().ToListAsync(ct);
        var rows = await Db.StudentAttendance.AsNoTracking().Where(x => x.Date == date && x.Session == 0 && enrolled.Contains(x.StudentId))
            .Select(x => new { x.StudentId, x.Status }).ToListAsync(ct);
        var perStudent = rows.GroupBy(r => r.StudentId).Select(g => g.First().Status).ToList();   // unique index: one row per student for session 0
        var (present, late, excused, absent) = Tally(perStudent.GroupBy(s => s).Select(g => (g.Key, g.Count())));
        return Result<DailySummary>.Success(new DailySummary(date, enrolled.Count, present, late, excused, absent, enrolled.Count - perStudent.Count));
    }

    // ------------------------------------------------------------------ staff register
    private IQueryable<Employee> StaffOn(DateOnly date) =>
        Db.Employees.Where(e => e.HireDate <= date &&
            ((e.Status != EmployeeStatus.Resigned && e.Status != EmployeeStatus.Terminated && e.Status != EmployeeStatus.Retired) ||
             (e.StatusChangedOn != null && e.StatusChangedOn > date)));

    public async Task<Result<IReadOnlyList<StaffSheetRow>>> GetStaffSheetAsync(DateOnly date, CancellationToken ct = default)
    {
        if (!Can(M, PermissionAction.View)) return Forbidden<IReadOnlyList<StaffSheetRow>>();
        var staff = await StaffOn(date).AsNoTracking()
            .Select(e => new { e.Id, e.EmployeeNumber, e.FullNameAr, e.FullNameEn, e.JobTitle }).OrderBy(e => e.FullNameAr).ToListAsync(ct);
        var ids = staff.Select(s => s.Id).ToList();
        var marks = await Db.StaffAttendance.AsNoTracking().Where(x => x.Date == date && ids.Contains(x.EmployeeId)).ToDictionaryAsync(x => x.EmployeeId, ct);
        var rows = staff.Select(s => marks.TryGetValue(s.Id, out var m)
            ? new StaffSheetRow(s.Id, s.EmployeeNumber, s.FullNameAr, s.FullNameEn, s.JobTitle, m.Status, m.Note)
            : new StaffSheetRow(s.Id, s.EmployeeNumber, s.FullNameAr, s.FullNameEn, s.JobTitle, null, null)).ToList();
        return Result<IReadOnlyList<StaffSheetRow>>.Success(rows);
    }

    public async Task<Result<int>> SaveStaffAttendanceAsync(DateOnly date, IReadOnlyList<StaffAttendanceEntry> entries, CancellationToken ct = default)
    {
        if (!Can(M, PermissionAction.Create) && !Can(M, PermissionAction.Edit)) return Forbidden<int>();
        entries ??= Array.Empty<StaffAttendanceEntry>();
        if (ValidateCommon(date, null, entries.Count, entries.Select(e => e.EmployeeId), entries.Select(e => (e.Status, e.Note))) is { } bad)
            return Result<int>.Failure(bad);

        var ids = entries.Select(e => e.EmployeeId).ToList();
        if (await Db.Employees.CountAsync(e => ids.Contains(e.Id), ct) != ids.Count) return Result<int>.Failure(ErrorCodes.NotFound);

        var existing = await Db.StaffAttendance.Where(x => x.Date == date && ids.Contains(x.EmployeeId)).ToDictionaryAsync(x => x.EmployeeId, ct);
        var inserts = new List<StaffAttendanceEntry>();
        var corrections = new List<(StaffAttendance Row, StaffAttendanceEntry Entry)>();
        foreach (var e in entries)
        {
            if (!existing.TryGetValue(e.EmployeeId, out var row)) inserts.Add(e);
            else if (row.Status != e.Status || row.Note != Note(e.Note)) corrections.Add((row, e));
        }
        if (inserts.Count > 0 && !Can(M, PermissionAction.Create)) return Forbidden<int>();
        if (corrections.Count > 0 && !Can(M, PermissionAction.Edit)) return Forbidden<int>();
        if (inserts.Count + corrections.Count == 0) return Result<int>.Success(0);

        foreach (var e in inserts)
            Db.StaffAttendance.Add(new StaffAttendance { EmployeeId = e.EmployeeId, Date = date, Status = e.Status, Note = Note(e.Note) });
        foreach (var (row, e) in corrections)
        {
            var old = Summary(("Status", row.Status), ("Note", row.Note));
            row.Status = e.Status;
            row.Note = Note(e.Note);
            RecordAudit("CorrectStaffAttendance", nameof(StaffAttendance), row.Id, old, Summary(("Status", row.Status), ("Note", row.Note)), $"{row.EmployeeId} {date:yyyy-MM-dd}");
        }
        if (inserts.Count > 0)
            RecordAudit("RecordStaffAttendance", nameof(StaffAttendance), 0, newValues: Summary(("Date", date), ("Marks", inserts.Count)));

        if (await SaveAsync(ct) is { } err) return Result<int>.Failure(err);
        return Result<int>.Success(inserts.Count + corrections.Count);
    }

    public async Task<Result<IReadOnlyList<PersonAttendanceSummary>>> GetStaffSummaryAsync(DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        if (!Can(M, PermissionAction.View)) return Forbidden<IReadOnlyList<PersonAttendanceSummary>>();
        if (CheckRange(from, to) is { } bad) return Result<IReadOnlyList<PersonAttendanceSummary>>.Failure(bad);

        var counts = await Db.StaffAttendance.AsNoTracking().Where(x => x.Date >= from && x.Date <= to)
            .GroupBy(x => new { x.EmployeeId, x.Status }).Select(g => new { g.Key.EmployeeId, g.Key.Status, N = g.Count() }).ToListAsync(ct);
        var active = await Db.Employees.AsNoTracking()
            .Where(e => e.HireDate <= to &&
                ((e.Status != EmployeeStatus.Resigned && e.Status != EmployeeStatus.Terminated && e.Status != EmployeeStatus.Retired) ||
                 (e.StatusChangedOn != null && e.StatusChangedOn > from)))
            .Select(e => e.Id).ToListAsync(ct);
        var ids = active.Union(counts.Select(c => c.EmployeeId)).ToList();

        var people = await Db.Employees.AsNoTracking().Where(e => ids.Contains(e.Id))
            .Select(e => new { e.Id, e.EmployeeNumber, e.FullNameAr, e.FullNameEn }).OrderBy(e => e.FullNameAr).ToListAsync(ct);
        var (late, excused) = await PolicyAsync(ct);
        var list = people.Select(s =>
        {
            var (p, l, e, a) = Tally(counts.Where(c => c.EmployeeId == s.Id).Select(c => (c.Status, c.N)));
            return new PersonAttendanceSummary(s.Id, s.EmployeeNumber, s.FullNameAr, s.FullNameEn, p, l, e, a, p + l + e + a,
                AttendanceMath.Percentage(p, a, l, e, late, excused));
        }).ToList();
        return Result<IReadOnlyList<PersonAttendanceSummary>>.Success(list);
    }
}
