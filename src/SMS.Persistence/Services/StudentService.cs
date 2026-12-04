using System.Text;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using SMS.Application.Abstractions;
using SMS.Application.Common;
using SMS.Application.Security;
using SMS.Application.Students;
using SMS.Domain.Academics;
using SMS.Domain.Security;
using SMS.Domain.Settings;
using SMS.Domain.Students;
using SMS.Shared;

namespace SMS.Persistence.Services;

internal static class Placement
{
    /// <summary>Checks that <paramref name="additional"/> more students fit in the class (class capacity, else classroom capacity, else unlimited).</summary>
    public static async Task<string?> CheckCapacityAsync(AppDbContext db, SchoolClass cls, int additional, CancellationToken ct)
    {
        var capacity = cls.Capacity ?? await db.Classrooms.Where(r => r.Id == cls.ClassroomId).Select(r => r.Capacity).FirstOrDefaultAsync(ct);
        if (capacity is null) return null;
        var enrolled = await db.Enrollments.CountAsync(e => e.SchoolClassId == cls.Id && e.Status == EnrollmentStatus.Active, ct);
        return enrolled + additional > capacity ? ErrorCodes.EnrollmentClassFull : null;
    }
}

public sealed class StudentService : ServiceBase, IStudentService
{
    private const string M = Modules.Students;
    private static readonly Regex PhoneLike = new(@"^\+?[0-9 ()\-]+$", RegexOptions.Compiled);

    private readonly INumberSequenceService _numbers;
    private readonly ISettingsService _settings;
    private readonly AttachmentStore _files;
    private readonly IAppPaths _paths;

    public StudentService(AppDbContext db, ICurrentUser current, IAuditService audit, IClock clock,
        INumberSequenceService numbers, ISettingsService settings, AttachmentStore files, IAppPaths paths)
        : base(db, current, audit, clock)
    {
        _numbers = numbers;
        _settings = settings;
        _files = files;
        _paths = paths;
    }

    // ------------------------------------------------------------------ register
    public async Task<Result<RegisteredStudent>> RegisterAsync(RegisterStudentRequest request, CancellationToken ct = default)
    {
        if (!Can(M, PermissionAction.Create)) return Forbidden<RegisteredStudent>();
        static Result<RegisteredStudent> Fail(string code) => Result<RegisteredStudent>.Failure(code);

        var s = request.Student;
        if (StudentRules.Validate(s, Today) is { } bad) return Fail(bad);

        var inputs = request.Guardians ?? Array.Empty<GuardianLinkInput>();
        var requireGuardian = !string.Equals(await _settings.GetAsync(SettingKeys.RequireGuardian, "true", ct), "false", StringComparison.OrdinalIgnoreCase);
        if (inputs.Count == 0 && requireGuardian) return Fail(ErrorCodes.StudentGuardianRequired);
        if (inputs.Count(l => l.IsPrimaryContact) > 1) return Fail(ErrorCodes.StudentMultiplePrimary);

        var existingIds = inputs.Where(l => l.ExistingGuardianId is not null).Select(l => l.ExistingGuardianId!.Value).ToList();
        if (existingIds.Distinct().Count() != existingIds.Count) return Fail(ErrorCodes.GuardianDuplicateLink);
        foreach (var l in inputs)
        {
            if ((l.ExistingGuardianId is null) == (l.NewGuardian is null)) return Fail(ErrorCodes.GuardianNameRequired); // exactly one of the two
            if (l.NewGuardian is not null && GuardianRules.Validate(l.NewGuardian) is { } gbad) return Fail(gbad);
        }
        var newNationalIds = inputs.Where(l => l.NewGuardian?.NationalId is { Length: > 0 }).Select(l => InputRules.Clean(l.NewGuardian!.NationalId)).ToList();
        if (newNationalIds.Distinct().Count() != newNationalIds.Count) return Fail(ErrorCodes.GuardianDuplicateNationalId);
        foreach (var nid in newNationalIds)
            if (await Db.Guardians.IgnoreQueryFilters().AnyAsync(g => g.NationalId == nid, ct)) return Fail(ErrorCodes.GuardianDuplicateNationalId);

        var nationalId = InputRules.CleanOrNull(s.NationalId);
        if (nationalId is not null && await Db.Students.IgnoreQueryFilters().AnyAsync(x => x.NationalId == nationalId, ct))
            return Fail(ErrorCodes.StudentDuplicateNationalId);
        var nameAr = InputRules.Clean(s.FullNameAr);
        if (!request.AllowPossibleDuplicate && await Db.Students.AnyAsync(x => x.FullNameAr == nameAr && x.DateOfBirth == s.DateOfBirth, ct))
            return Fail(ErrorCodes.StudentPossibleDuplicate);

        SchoolClass? cls = null;
        if (request.EnrollClassId is { } classId)
        {
            cls = await Db.SchoolClasses.FirstOrDefaultAsync(c => c.Id == classId, ct);
            if (cls is null) return Fail(ErrorCodes.NotFound);
            if (await Placement.CheckCapacityAsync(Db, cls, 1, ct) is { } full) return Fail(full);
        }

        await using var tx = await Db.Database.BeginTransactionAsync(ct);

        var student = new Student { Status = StudentStatus.Active };
        StudentRules.Apply(student, s);
        student.StudentNumber = await _numbers.NextAsync(SequenceNames.StudentNumber, ct);
        Db.Students.Add(student);

        var primaryAssigned = inputs.Any(l => l.IsPrimaryContact);
        var emergencyAssigned = inputs.Any(l => l.IsEmergencyContact);
        var first = true;
        var links = new List<StudentGuardian>();
        foreach (var l in inputs)
        {
            Guardian guardian;
            if (l.ExistingGuardianId is { } gid)
            {
                var found = await Db.Guardians.FirstOrDefaultAsync(g => g.Id == gid, ct);
                if (found is null) return Fail(ErrorCodes.NotFound);
                guardian = found;
            }
            else
            {
                guardian = new Guardian();
                GuardianRules.Apply(guardian, l.NewGuardian!);
                Db.Guardians.Add(guardian);
            }

            var makePrimary = l.IsPrimaryContact || (!primaryAssigned && first);
            links.Add(new StudentGuardian
            {
                Student = student, Guardian = guardian, Relationship = l.Relationship,
                RelationshipNote = InputRules.CleanOrNull(l.RelationshipNote),
                IsPrimaryContact = makePrimary,
                IsEmergencyContact = l.IsEmergencyContact || (!emergencyAssigned && makePrimary),
                IsFinancialResponsible = l.IsFinancialResponsible, CanPickUp = l.CanPickUp
            });
            first = false;
        }
        Db.StudentGuardians.AddRange(links);

        if (cls is not null)
            Db.Enrollments.Add(new Enrollment { Student = student, AcademicYearId = cls.AcademicYearId, SchoolClassId = cls.Id,
                EnrolledOn = request.EnrollDate ?? Today, Status = EnrollmentStatus.Active });

        if (await SaveAsync(ct) is { } err) return Fail(err);
        RecordAudit("Create", nameof(Student), student.Id,
            newValues: Summary(("StudentNumber", student.StudentNumber), ("FullNameAr", student.FullNameAr), ("ClassId", cls?.Id)),
            details: $"{links.Count} guardian link(s)");
        if (await SaveAsync(ct) is { } err2) return Fail(err2);
        await tx.CommitAsync(ct);
        return Result<RegisteredStudent>.Success(new RegisteredStudent(student.Id, student.StudentNumber));
    }

    // ------------------------------------------------------------------ update / read
    public async Task<Result> UpdateAsync(StudentDto student, CancellationToken ct = default)
    {
        if (!Can(M, PermissionAction.Edit)) return Forbidden();
        var e = await Db.Students.FirstOrDefaultAsync(x => x.Id == student.Id, ct);
        if (e is null) return Result.Failure(ErrorCodes.NotFound);
        if (StudentRules.Validate(student, Today) is { } bad) return Result.Failure(bad);
        var nationalId = InputRules.CleanOrNull(student.NationalId);
        if (nationalId is not null && await Db.Students.IgnoreQueryFilters().AnyAsync(x => x.NationalId == nationalId && x.Id != e.Id, ct))
            return Result.Failure(ErrorCodes.StudentDuplicateNationalId);

        ExpectVersion(e, student.Version);
        StudentRules.Apply(e, student);
        var (o, n) = Diff(e);
        if (n is not null) RecordAudit("Update", nameof(Student), e.Id, o, n);
        return await SaveAsync(ct) is { } err ? Result.Failure(err) : Result.Success();
    }

    public async Task<Result<StudentDetail>> GetAsync(long studentId, CancellationToken ct = default)
    {
        if (!Can(M, PermissionAction.View)) return Forbidden<StudentDetail>();
        var s = await Db.Students.AsNoTracking().FirstOrDefaultAsync(x => x.Id == studentId, ct);
        if (s is null) return Result<StudentDetail>.Failure(ErrorCodes.NotFound);

        var links = await Db.StudentGuardians.AsNoTracking().Where(sg => sg.StudentId == studentId)
            .OrderByDescending(sg => sg.IsPrimaryContact).ThenBy(sg => sg.Guardian.FullNameAr).Select(GuardianRules.LinkToDto).ToListAsync(ct);
        var docs = await Db.StudentDocuments.AsNoTracking().Where(d => d.StudentId == studentId).OrderByDescending(d => d.CreatedAtUtc)
            .Select(d => new StudentDocumentDto(d.Id, d.StudentId, d.Type, d.Title, d.FilePath, d.OriginalFileName, d.SizeBytes, d.CreatedAtUtc)).ToListAsync(ct);
        var current = await Db.Enrollments.AsNoTracking().Where(e => e.StudentId == studentId && e.Status == EnrollmentStatus.Active)
            .OrderByDescending(e => e.EnrolledOn)
            .Select(e => new { e.SchoolClassId, e.SchoolClass.Name, Grade = e.SchoolClass.Grade.NameAr }).FirstOrDefaultAsync(ct);

        return Result<StudentDetail>.Success(new StudentDetail(StudentRules.ToDto(s), links, docs, current?.SchoolClassId, current?.Name, current?.Grade));
    }

    // ------------------------------------------------------------------ search / export
    private sealed class Row
    {
        public Student S { get; set; } = null!;
        public Enrollment? E { get; set; }
    }

    private async Task<IQueryable<Row>> BuildQueryAsync(StudentQuery q, CancellationToken ct)
    {
        var yearId = q.YearId ?? await Db.AcademicYears.Where(y => y.IsCurrent).Select(y => (long?)y.Id).FirstOrDefaultAsync(ct) ?? 0;

        var rows = from s in Db.Students.AsNoTracking()
                   join enr in Db.Enrollments.AsNoTracking().Where(x => x.AcademicYearId == yearId && x.Status == EnrollmentStatus.Active)
                       on s.Id equals enr.StudentId into ej
                   from e in ej.DefaultIfEmpty()
                   select new Row { S = s, E = e };

        if (q.Status is { } status) rows = rows.Where(r => r.S.Status == status);
        else if (!q.IncludeArchived) rows = rows.Where(r => r.S.Status != StudentStatus.Archived);
        if (q.Gender is { } gender) rows = rows.Where(r => r.S.Gender == gender);
        if (q.ClassId is { } classId) rows = rows.Where(r => r.E != null && r.E.SchoolClassId == classId);
        if (q.GradeId is { } gradeId) rows = rows.Where(r => r.E != null && r.E.SchoolClass.GradeId == gradeId);

        var text = InputRules.Clean(q.Text);
        if (text.Length > 0)
        {
            var like = LikeContains(text);
            rows = rows.Where(r => EF.Functions.Like(r.S.StudentNumber, like, "\\") || EF.Functions.Like(r.S.FullNameAr, like, "\\")
                || (r.S.FullNameEn != null && EF.Functions.Like(r.S.FullNameEn, like, "\\"))
                || (r.S.Phone != null && EF.Functions.Like(r.S.Phone, like, "\\"))
                || (r.S.NationalId != null && EF.Functions.Like(r.S.NationalId, like, "\\"))
                || Db.StudentGuardians.Any(sg => sg.StudentId == r.S.Id
                    && (EF.Functions.Like(sg.Guardian.FullNameAr, like, "\\") || EF.Functions.Like(sg.Guardian.Phone, like, "\\"))));
        }

        return q.Sort switch
        {
            StudentSort.Name => rows.OrderBy(r => r.S.FullNameAr).ThenBy(r => r.S.Id),
            StudentSort.Newest => rows.OrderByDescending(r => r.S.Id),
            _ => rows.OrderBy(r => r.S.StudentNumber).ThenBy(r => r.S.Id)
        };
    }

    private IQueryable<StudentListItem> Project(IQueryable<Row> rows) => rows.Select(r => new StudentListItem(
        r.S.Id, r.S.StudentNumber, r.S.FullNameAr, r.S.FullNameEn, r.S.Gender, r.S.DateOfBirth, r.S.Status,
        r.E == null ? null : r.E.SchoolClass.Name,
        r.E == null ? null : r.E.SchoolClass.Grade.NameAr,
        r.E == null ? null : r.E.SchoolClass.Grade.NameEn,
        Db.StudentGuardians.Where(sg => sg.StudentId == r.S.Id && sg.IsPrimaryContact).Select(sg => sg.Guardian.FullNameAr).FirstOrDefault(),
        Db.StudentGuardians.Where(sg => sg.StudentId == r.S.Id && sg.IsPrimaryContact).Select(sg => sg.Guardian.Phone).FirstOrDefault(),
        r.S.Version));

    public async Task<Result<PagedResult<StudentListItem>>> SearchAsync(StudentQuery query, CancellationToken ct = default)
    {
        if (!Can(M, PermissionAction.View)) return Forbidden<PagedResult<StudentListItem>>();
        var page = Math.Max(1, query.Page);
        var size = Math.Clamp(query.PageSize, 1, 200);
        var rows = await BuildQueryAsync(query, ct);
        var total = await rows.CountAsync(ct);
        var items = await Project(rows.Skip((page - 1) * size).Take(size)).ToListAsync(ct);
        return Result<PagedResult<StudentListItem>>.Success(new PagedResult<StudentListItem>(items, total, page, size));
    }

    public async Task<Result<string>> ExportCsvAsync(StudentQuery query, CancellationToken ct = default)
    {
        if (!Can(M, PermissionAction.Export)) return Forbidden<string>();
        var rows = await BuildQueryAsync(query, ct);
        var items = await Project(rows).ToListAsync(ct);

        Directory.CreateDirectory(_paths.Exports);
        var path = Path.Combine(_paths.Exports, $"students-{Clock.UtcNow:yyyyMMdd-HHmmss}.csv");
        // UTF-8 with BOM so Excel shows Arabic correctly.
        await using (var writer = new StreamWriter(path, false, new UTF8Encoding(true)))
        {
            await writer.WriteLineAsync("StudentNumber,NameAr,NameEn,Gender,DateOfBirth,Status,Grade,Class,GuardianName,GuardianPhone");
            foreach (var i in items)
            {
                ct.ThrowIfCancellationRequested();
                await writer.WriteLineAsync(string.Join(',', new[]
                {
                    Csv(i.StudentNumber), Csv(i.FullNameAr), Csv(i.FullNameEn), Csv(i.Gender.ToString()),
                    Csv(i.DateOfBirth.ToString("yyyy-MM-dd")), Csv(i.Status.ToString()), Csv(i.GradeNameAr), Csv(i.ClassName),
                    Csv(i.PrimaryGuardianName), Csv(i.PrimaryGuardianPhone)
                }));
            }
        }

        RecordAudit("Export", nameof(Student), 0, details: $"CSV export of {items.Count} students");
        await Db.SaveChangesAsync(ct);
        return Result<string>.Success(path);
    }

    /// <summary>Quotes a CSV cell and neutralises spreadsheet formulas (a cell starting with = + - @ is prefixed with an apostrophe unless it is a plain phone number).</summary>
    internal static string Csv(string? value)
    {
        var v = value ?? "";
        if (v.Length > 0 && "=+-@\t\r".Contains(v[0]) && !PhoneLike.IsMatch(v)) v = "'" + v;
        return "\"" + v.Replace("\"", "\"\"") + "\"";
    }

    // ------------------------------------------------------------------ status
    public async Task<Result> ChangeStatusAsync(long studentId, StatusChange change, CancellationToken ct = default)
    {
        var e = await Db.Students.FirstOrDefaultAsync(x => x.Id == studentId, ct);
        if (e is null) return Result.Failure(ErrorCodes.NotFound);

        var archiving = change.NewStatus == StudentStatus.Archived || e.Status == StudentStatus.Archived;
        if (!Can(M, archiving ? PermissionAction.Archive : PermissionAction.Edit)) return Forbidden();
        if (!StudentStatusRules.CanTransition(e.Status, change.NewStatus)) return Result.Failure(ErrorCodes.StudentInvalidTransition);
        if (change.Date == default) return Result.Failure(ErrorCodes.StudentDateRequired);

        await using var tx = await Db.Database.BeginTransactionAsync(ct);
        var old = e.Status;

        if (old == StudentStatus.Active && change.NewStatus is StudentStatus.Withdrawn or StudentStatus.TransferredOut or StudentStatus.Graduated)
        {
            var open = await Db.Enrollments.Where(x => x.StudentId == e.Id && x.Status == EnrollmentStatus.Active).ToListAsync(ct);
            foreach (var en in open)
            {
                en.EndedOn = change.Date;
                en.EndReason = InputRules.CleanOrNull(change.Reason);
                (en.Status, en.Outcome) = change.NewStatus switch
                {
                    StudentStatus.TransferredOut => (EnrollmentStatus.TransferredOut, EnrollmentOutcome.None),
                    StudentStatus.Graduated => (EnrollmentStatus.Completed, EnrollmentOutcome.Graduated),
                    _ => (EnrollmentStatus.Withdrawn, EnrollmentOutcome.None)
                };
            }
            if (change.NewStatus == StudentStatus.TransferredOut)
                Db.StudentTransfers.Add(new StudentTransfer { StudentId = e.Id, Type = TransferType.Out, Date = change.Date,
                    FromClassId = open.FirstOrDefault()?.SchoolClassId, OtherSchool = InputRules.CleanOrNull(change.OtherSchool),
                    Reason = InputRules.CleanOrNull(change.Reason) });
        }

        e.Status = change.NewStatus;
        e.StatusChangedOn = change.Date;
        e.StatusReason = InputRules.CleanOrNull(change.Reason);
        RecordAudit("StatusChange", nameof(Student), e.Id, oldValues: Summary(("Status", old)),
            newValues: Summary(("Status", change.NewStatus), ("Date", change.Date), ("Reason", e.StatusReason)));
        if (await SaveAsync(ct) is { } err) return Result.Failure(err);
        await tx.CommitAsync(ct);
        return Result.Success();
    }

    public async Task<Result> DeleteAsync(long studentId, CancellationToken ct = default)
    {
        if (!Can(M, PermissionAction.Delete)) return Forbidden();
        var e = await Db.Students.FirstOrDefaultAsync(x => x.Id == studentId, ct);
        if (e is null) return Result.Failure(ErrorCodes.NotFound);
        if (await Db.Enrollments.AnyAsync(x => x.StudentId == studentId, ct) || await Db.StudentTransfers.AnyAsync(x => x.StudentId == studentId, ct))
            return Result.Failure(ErrorCodes.StudentHasHistory);
        RecordAudit("Delete", nameof(Student), e.Id, oldValues: Summary(("StudentNumber", e.StudentNumber), ("FullNameAr", e.FullNameAr)));
        Db.Students.Remove(e);   // soft delete
        return await SaveAsync(ct) is { } err ? Result.Failure(err) : Result.Success();
    }

    // ------------------------------------------------------------------ files
    public async Task<Result<string>> SetPhotoAsync(long studentId, string sourceFilePath, CancellationToken ct = default)
    {
        if (!Can(M, PermissionAction.Edit)) return Forbidden<string>();
        var e = await Db.Students.FirstOrDefaultAsync(x => x.Id == studentId, ct);
        if (e is null) return Result<string>.Failure(ErrorCodes.NotFound);
        if (_files.Validate(sourceFilePath, AttachmentStore.PhotoExtensions, AttachmentStore.MaxPhotoBytes) is { } bad) return Result<string>.Failure(bad);

        var oldPath = e.PhotoPath;
        var stored = await _files.SaveAsync(sourceFilePath, Path.Combine("students", e.StudentNumber), "photo", ct);
        e.PhotoPath = stored.RelativePath;
        RecordAudit("SetPhoto", nameof(Student), e.Id, details: $"{stored.SizeBytes} bytes, sha256 {stored.Sha256[..12]}");
        if (await SaveAsync(ct) is { } err)
        {
            if (!string.Equals(oldPath, stored.RelativePath, StringComparison.OrdinalIgnoreCase)) _files.TryDelete(stored.RelativePath);
            return Result<string>.Failure(err);
        }
        if (oldPath is not null && !string.Equals(oldPath, stored.RelativePath, StringComparison.OrdinalIgnoreCase)) _files.TryDelete(oldPath);
        return Result<string>.Success(stored.RelativePath);
    }

    public async Task<Result<long>> AddDocumentAsync(long studentId, DocumentType type, string title, string sourceFilePath, CancellationToken ct = default)
    {
        if (!Can(M, PermissionAction.Edit)) return Forbidden<long>();
        var e = await Db.Students.FirstOrDefaultAsync(x => x.Id == studentId, ct);
        if (e is null) return Result<long>.Failure(ErrorCodes.NotFound);
        var cleanTitle = InputRules.Clean(title);
        if (cleanTitle.Length == 0 || cleanTitle.Length > 150) return Result<long>.Failure(ErrorCodes.NameRequired);
        if (_files.Validate(sourceFilePath, AttachmentStore.DocumentExtensions, AttachmentStore.MaxDocumentBytes) is { } bad) return Result<long>.Failure(bad);

        var stored = await _files.SaveAsync(sourceFilePath, Path.Combine("students", e.StudentNumber, "documents"), Guid.NewGuid().ToString("N"), ct);
        var originalName = Path.GetFileName(sourceFilePath);
        var doc = new StudentDocument
        {
            StudentId = e.Id, Type = type, Title = cleanTitle, FilePath = stored.RelativePath,
            OriginalFileName = originalName.Length > 260 ? originalName[..260] : originalName,
            SizeBytes = stored.SizeBytes, Sha256 = stored.Sha256
        };
        Db.StudentDocuments.Add(doc);
        if (await SaveAsync(ct) is { } err)
        {
            _files.TryDelete(stored.RelativePath);
            return Result<long>.Failure(err);
        }
        RecordAudit("AddDocument", nameof(StudentDocument), doc.Id, newValues: Summary(("StudentId", e.Id), ("Type", type), ("Title", cleanTitle)));
        if (await SaveAsync(ct) is { } err2) return Result<long>.Failure(err2);
        return Result<long>.Success(doc.Id);
    }

    public async Task<Result> RemoveDocumentAsync(long documentId, CancellationToken ct = default)
    {
        if (!Can(M, PermissionAction.Edit)) return Forbidden();
        var d = await Db.StudentDocuments.FirstOrDefaultAsync(x => x.Id == documentId, ct);
        if (d is null) return Result.Failure(ErrorCodes.NotFound);
        RecordAudit("RemoveDocument", nameof(StudentDocument), d.Id, oldValues: Summary(("StudentId", d.StudentId), ("Title", d.Title)));
        Db.StudentDocuments.Remove(d);   // soft delete: the file stays on disk for the record
        return await SaveAsync(ct) is { } err ? Result.Failure(err) : Result.Success();
    }

    // ------------------------------------------------------------------ ID card
    public async Task<Result<StudentIdCardData>> GetIdCardDataAsync(long studentId, CancellationToken ct = default)
    {
        if (!Can(M, PermissionAction.Print)) return Forbidden<StudentIdCardData>();
        var s = await Db.Students.AsNoTracking().FirstOrDefaultAsync(x => x.Id == studentId, ct);
        if (s is null) return Result<StudentIdCardData>.Failure(ErrorCodes.NotFound);
        if (s.Status != StudentStatus.Active) return Result<StudentIdCardData>.Failure(ErrorCodes.StudentNotActive);

        var cls = await Db.Enrollments.AsNoTracking().Where(e => e.StudentId == studentId && e.Status == EnrollmentStatus.Active)
            .OrderByDescending(e => e.EnrolledOn)
            .Select(e => new { e.SchoolClass.Name, GradeAr = e.SchoolClass.Grade.NameAr, GradeEn = e.SchoolClass.Grade.NameEn, Year = e.AcademicYear.Name })
            .FirstOrDefaultAsync(ct);

        RecordAudit("PrintIdCard", nameof(Student), s.Id);
        await Db.SaveChangesAsync(ct);
        return Result<StudentIdCardData>.Success(new StudentIdCardData(s.StudentNumber, s.FullNameAr, s.FullNameEn, s.DateOfBirth,
            cls?.GradeAr, cls?.GradeEn, cls?.Name, cls?.Year,
            s.PhotoPath is null ? null : _files.FullPath(s.PhotoPath), StudentQr.Build(s.StudentNumber)));
    }
}
