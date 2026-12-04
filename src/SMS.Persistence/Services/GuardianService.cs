using Microsoft.EntityFrameworkCore;
using SMS.Application.Abstractions;
using SMS.Application.Common;
using SMS.Application.Security;
using SMS.Application.Students;
using SMS.Domain.Security;
using SMS.Domain.Settings;
using SMS.Domain.Students;
using SMS.Shared;

namespace SMS.Persistence.Services;

public sealed class GuardianService : ServiceBase, IGuardianService
{
    private const string M = Modules.Students;   // guardians are part of student management
    private readonly ISettingsService _settings;

    public GuardianService(AppDbContext db, ICurrentUser current, IAuditService audit, IClock clock, ISettingsService settings)
        : base(db, current, audit, clock) => _settings = settings;

    // ------------------------------------------------------------------ guardians
    public async Task<Result<long>> CreateAsync(GuardianDto guardian, CancellationToken ct = default)
    {
        if (!Can(M, PermissionAction.Create)) return Forbidden<long>();
        if (GuardianRules.Validate(guardian) is { } bad) return Result<long>.Failure(bad);
        var nid = InputRules.CleanOrNull(guardian.NationalId);
        if (nid is not null && await Db.Guardians.IgnoreQueryFilters().AnyAsync(g => g.NationalId == nid, ct))
            return Result<long>.Failure(ErrorCodes.GuardianDuplicateNationalId);

        await using var tx = await Db.Database.BeginTransactionAsync(ct);
        var e = new Guardian();
        GuardianRules.Apply(e, guardian);
        Db.Guardians.Add(e);
        if (await SaveAsync(ct) is { } err) return Result<long>.Failure(err);
        RecordAudit("Create", nameof(Guardian), e.Id, newValues: Summary(("FullNameAr", e.FullNameAr)));
        if (await SaveAsync(ct) is { } err2) return Result<long>.Failure(err2);
        await tx.CommitAsync(ct);
        return Result<long>.Success(e.Id);
    }

    public async Task<Result> UpdateAsync(GuardianDto guardian, CancellationToken ct = default)
    {
        if (!Can(M, PermissionAction.Edit)) return Forbidden();
        var e = await Db.Guardians.FirstOrDefaultAsync(g => g.Id == guardian.Id, ct);
        if (e is null) return Result.Failure(ErrorCodes.NotFound);
        if (GuardianRules.Validate(guardian) is { } bad) return Result.Failure(bad);
        var nid = InputRules.CleanOrNull(guardian.NationalId);
        if (nid is not null && await Db.Guardians.IgnoreQueryFilters().AnyAsync(g => g.NationalId == nid && g.Id != e.Id, ct))
            return Result.Failure(ErrorCodes.GuardianDuplicateNationalId);

        ExpectVersion(e, guardian.Version);
        GuardianRules.Apply(e, guardian);
        var (o, n) = Diff(e);
        if (n is not null) RecordAudit("Update", nameof(Guardian), e.Id, o, n);
        return await SaveAsync(ct) is { } err ? Result.Failure(err) : Result.Success();
    }

    public async Task<Result<GuardianDto>> GetAsync(long guardianId, CancellationToken ct = default)
    {
        if (!Can(M, PermissionAction.View)) return Forbidden<GuardianDto>();
        var dto = await Db.Guardians.AsNoTracking().Where(g => g.Id == guardianId).Select(GuardianRules.ToDto).FirstOrDefaultAsync(ct);
        return dto is null ? Result<GuardianDto>.Failure(ErrorCodes.NotFound) : Result<GuardianDto>.Success(dto);
    }

    public async Task<Result<PagedResult<GuardianDto>>> SearchAsync(string? text, int page = 1, int pageSize = 25, CancellationToken ct = default)
    {
        if (!Can(M, PermissionAction.View)) return Forbidden<PagedResult<GuardianDto>>();
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 200);
        var q = Db.Guardians.AsNoTracking().AsQueryable();
        var t = InputRules.Clean(text);
        if (t.Length > 0)
        {
            var like = LikeContains(t);
            q = q.Where(g => EF.Functions.Like(g.FullNameAr, like, "\\") || (g.FullNameEn != null && EF.Functions.Like(g.FullNameEn, like, "\\"))
                || EF.Functions.Like(g.Phone, like, "\\") || (g.AlternatePhone != null && EF.Functions.Like(g.AlternatePhone, like, "\\"))
                || (g.NationalId != null && EF.Functions.Like(g.NationalId, like, "\\")));
        }
        var total = await q.CountAsync(ct);
        var items = await q.OrderBy(g => g.FullNameAr).ThenBy(g => g.Id).Skip((page - 1) * pageSize).Take(pageSize).Select(GuardianRules.ToDto).ToListAsync(ct);
        return Result<PagedResult<GuardianDto>>.Success(new PagedResult<GuardianDto>(items, total, page, pageSize));
    }

    public async Task<Result> DeleteAsync(long guardianId, CancellationToken ct = default)
    {
        if (!Can(M, PermissionAction.Delete)) return Forbidden();
        var e = await Db.Guardians.FirstOrDefaultAsync(g => g.Id == guardianId, ct);
        if (e is null) return Result.Failure(ErrorCodes.NotFound);
        if (await Db.StudentGuardians.AnyAsync(sg => sg.GuardianId == guardianId, ct)) return Result.Failure(ErrorCodes.GuardianHasStudents);
        RecordAudit("Delete", nameof(Guardian), e.Id, oldValues: Summary(("FullNameAr", e.FullNameAr)));
        Db.Guardians.Remove(e);   // soft delete
        return await SaveAsync(ct) is { } err ? Result.Failure(err) : Result.Success();
    }

    // ------------------------------------------------------------------ links
    public async Task<Result<IReadOnlyList<GuardianLinkDto>>> GetLinksForStudentAsync(long studentId, CancellationToken ct = default)
    {
        if (!Can(M, PermissionAction.View)) return Forbidden<IReadOnlyList<GuardianLinkDto>>();
        var list = await Db.StudentGuardians.AsNoTracking().Where(sg => sg.StudentId == studentId)
            .OrderByDescending(sg => sg.IsPrimaryContact).ThenBy(sg => sg.Guardian.FullNameAr).Select(GuardianRules.LinkToDto).ToListAsync(ct);
        return Result<IReadOnlyList<GuardianLinkDto>>.Success(list);
    }

    public async Task<Result<IReadOnlyList<GuardianLinkDto>>> GetLinksForGuardianAsync(long guardianId, CancellationToken ct = default)
    {
        if (!Can(M, PermissionAction.View)) return Forbidden<IReadOnlyList<GuardianLinkDto>>();
        var list = await Db.StudentGuardians.AsNoTracking().Where(sg => sg.GuardianId == guardianId)
            .OrderBy(sg => sg.Student.FullNameAr).Select(GuardianRules.LinkToDto).ToListAsync(ct);
        return Result<IReadOnlyList<GuardianLinkDto>>.Success(list);
    }

    public async Task<Result> LinkAsync(long studentId, GuardianLinkInput link, CancellationToken ct = default)
    {
        if (!Can(M, PermissionAction.Edit)) return Forbidden();
        if (!await Db.Students.AnyAsync(s => s.Id == studentId, ct)) return Result.Failure(ErrorCodes.NotFound);
        if ((link.ExistingGuardianId is null) == (link.NewGuardian is null)) return Result.Failure(ErrorCodes.GuardianNameRequired);

        Guardian guardian;
        if (link.ExistingGuardianId is { } gid)
        {
            var found = await Db.Guardians.FirstOrDefaultAsync(g => g.Id == gid, ct);
            if (found is null) return Result.Failure(ErrorCodes.NotFound);
            if (await Db.StudentGuardians.AnyAsync(sg => sg.StudentId == studentId && sg.GuardianId == gid, ct))
                return Result.Failure(ErrorCodes.GuardianDuplicateLink);
            guardian = found;
        }
        else
        {
            if (GuardianRules.Validate(link.NewGuardian!) is { } bad) return Result.Failure(bad);
            var nid = InputRules.CleanOrNull(link.NewGuardian!.NationalId);
            if (nid is not null && await Db.Guardians.IgnoreQueryFilters().AnyAsync(g => g.NationalId == nid, ct))
                return Result.Failure(ErrorCodes.GuardianDuplicateNationalId);
            guardian = new Guardian();
            GuardianRules.Apply(guardian, link.NewGuardian!);
            Db.Guardians.Add(guardian);
        }

        await using var tx = await Db.Database.BeginTransactionAsync(ct);
        var currentPrimary = await Db.StudentGuardians.FirstOrDefaultAsync(sg => sg.StudentId == studentId && sg.IsPrimaryContact, ct);
        var makePrimary = link.IsPrimaryContact || currentPrimary is null;
        if (makePrimary && currentPrimary is not null)
        {
            currentPrimary.IsPrimaryContact = false;   // saved first: the database allows only one primary at a time
            if (await SaveAsync(ct) is { } e0) return Result.Failure(e0);
        }

        var entity = new StudentGuardian
        {
            StudentId = studentId, Guardian = guardian, Relationship = link.Relationship,
            RelationshipNote = InputRules.CleanOrNull(link.RelationshipNote), IsPrimaryContact = makePrimary,
            IsEmergencyContact = link.IsEmergencyContact, IsFinancialResponsible = link.IsFinancialResponsible, CanPickUp = link.CanPickUp
        };
        Db.StudentGuardians.Add(entity);
        if (await SaveAsync(ct) is { } err) return Result.Failure(err);
        RecordAudit("LinkGuardian", nameof(StudentGuardian), studentId, newValues: Summary(("GuardianId", guardian.Id), ("Relationship", link.Relationship), ("Primary", makePrimary)));
        if (await SaveAsync(ct) is { } err2) return Result.Failure(err2);
        await tx.CommitAsync(ct);
        return Result.Success();
    }

    public async Task<Result> UpdateLinkAsync(long studentId, long guardianId, GuardianLinkInput link, CancellationToken ct = default)
    {
        if (!Can(M, PermissionAction.Edit)) return Forbidden();
        var e = await Db.StudentGuardians.FirstOrDefaultAsync(sg => sg.StudentId == studentId && sg.GuardianId == guardianId, ct);
        if (e is null) return Result.Failure(ErrorCodes.GuardianNotLinked);

        await using var tx = await Db.Database.BeginTransactionAsync(ct);
        if (link.IsPrimaryContact && !e.IsPrimaryContact)
        {
            var other = await Db.StudentGuardians.FirstOrDefaultAsync(sg => sg.StudentId == studentId && sg.IsPrimaryContact, ct);
            if (other is not null)
            {
                other.IsPrimaryContact = false;
                if (await SaveAsync(ct) is { } e0) return Result.Failure(e0);
            }
            e.IsPrimaryContact = true;
        }
        // The primary contact cannot be unset here; use SetPrimaryAsync to move the role to someone else.
        e.Relationship = link.Relationship;
        e.RelationshipNote = InputRules.CleanOrNull(link.RelationshipNote);
        e.IsEmergencyContact = link.IsEmergencyContact;
        e.IsFinancialResponsible = link.IsFinancialResponsible;
        e.CanPickUp = link.CanPickUp;

        var (o, n) = Diff(e);
        if (n is not null) RecordAudit("UpdateGuardianLink", nameof(StudentGuardian), studentId, o, n, $"GuardianId {guardianId}");
        if (await SaveAsync(ct) is { } err) return Result.Failure(err);
        await tx.CommitAsync(ct);
        return Result.Success();
    }

    public async Task<Result> SetPrimaryAsync(long studentId, long guardianId, CancellationToken ct = default)
    {
        if (!Can(M, PermissionAction.Edit)) return Forbidden();
        var target = await Db.StudentGuardians.FirstOrDefaultAsync(sg => sg.StudentId == studentId && sg.GuardianId == guardianId, ct);
        if (target is null) return Result.Failure(ErrorCodes.GuardianNotLinked);
        if (target.IsPrimaryContact) return Result.Success();

        await using var tx = await Db.Database.BeginTransactionAsync(ct);
        var current = await Db.StudentGuardians.FirstOrDefaultAsync(sg => sg.StudentId == studentId && sg.IsPrimaryContact, ct);
        if (current is not null)
        {
            current.IsPrimaryContact = false;
            if (await SaveAsync(ct) is { } e0) return Result.Failure(e0);
        }
        target.IsPrimaryContact = true;
        RecordAudit("SetPrimaryGuardian", nameof(StudentGuardian), studentId, newValues: Summary(("GuardianId", guardianId)));
        if (await SaveAsync(ct) is { } err) return Result.Failure(err);
        await tx.CommitAsync(ct);
        return Result.Success();
    }

    public async Task<Result> UnlinkAsync(long studentId, long guardianId, CancellationToken ct = default)
    {
        if (!Can(M, PermissionAction.Edit)) return Forbidden();
        var links = await Db.StudentGuardians.Where(sg => sg.StudentId == studentId).ToListAsync(ct);
        var e = links.FirstOrDefault(sg => sg.GuardianId == guardianId);
        if (e is null) return Result.Failure(ErrorCodes.GuardianNotLinked);

        var requireGuardian = !string.Equals(await _settings.GetAsync(SettingKeys.RequireGuardian, "true", ct), "false", StringComparison.OrdinalIgnoreCase);
        if (links.Count == 1 && requireGuardian) return Result.Failure(ErrorCodes.GuardianLastGuardian);

        await using var tx = await Db.Database.BeginTransactionAsync(ct);
        var wasPrimary = e.IsPrimaryContact;
        Db.StudentGuardians.Remove(e);
        RecordAudit("UnlinkGuardian", nameof(StudentGuardian), studentId, oldValues: Summary(("GuardianId", guardianId), ("WasPrimary", wasPrimary)));
        if (await SaveAsync(ct) is { } err) return Result.Failure(err);

        if (wasPrimary)
        {
            // Someone must stay primary: prefer an emergency contact, otherwise the first remaining link.
            var heir = links.Where(l => l.GuardianId != guardianId).OrderByDescending(l => l.IsEmergencyContact).ThenBy(l => l.GuardianId).FirstOrDefault();
            if (heir is not null)
            {
                heir.IsPrimaryContact = true;
                if (await SaveAsync(ct) is { } err2) return Result.Failure(err2);
            }
        }
        await tx.CommitAsync(ct);
        return Result.Success();
    }
}
