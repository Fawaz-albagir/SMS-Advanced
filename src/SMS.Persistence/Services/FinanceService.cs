using Microsoft.EntityFrameworkCore;
using SMS.Application.Abstractions;
using SMS.Application.Common;
using SMS.Application.Finance;
using SMS.Application.Security;
using SMS.Domain.Finance;
using SMS.Domain.Security;
using SMS.Domain.Settings;
using SMS.Domain.Students;
using SMS.Shared;

namespace SMS.Persistence.Services;

public sealed class FinanceService : ServiceBase, IFinanceService
{
    private const string M = Modules.Finance;
    private readonly INumberSequenceService _numbers;
    private readonly ISettingsService _settings;
    /// <summary>A second identical payment inside this window is treated as an accidental double submit.</summary>
    private static readonly TimeSpan DuplicateWindow = TimeSpan.FromSeconds(90);

    public FinanceService(AppDbContext db, ICurrentUser current, IAuditService audit, IClock clock,
        INumberSequenceService numbers, ISettingsService settings) : base(db, current, audit, clock)
    {
        _numbers = numbers;
        _settings = settings;
    }

    /// <summary>Allocations of payments that have NOT been reversed: the only ones that count as money received.</summary>
    private IQueryable<PaymentAllocation> ActiveAllocations => Db.PaymentAllocations.Where(a => !Db.PaymentReversals.Any(r => r.PaymentId == a.PaymentId));

    private async Task<Dictionary<long, long>> PaidByFeeAsync(IReadOnlyCollection<long> feeIds, CancellationToken ct) =>
        feeIds.Count == 0 ? new() :
        await ActiveAllocations.AsNoTracking().Where(a => feeIds.Contains(a.StudentFeeId))
            .GroupBy(a => a.StudentFeeId).Select(g => new { g.Key, Sum = g.Sum(x => x.AmountMinor) }).ToDictionaryAsync(x => x.Key, x => x.Sum, ct);

    private async Task<long> StudentBalanceAsync(long studentId, CancellationToken ct)
    {
        var net = await Db.StudentFees.AsNoTracking().Where(f => f.StudentId == studentId && !f.IsCancelled).SumAsync(f => (long?)(f.AmountMinor - f.DiscountMinor), ct) ?? 0;
        var paid = await ActiveAllocations.AsNoTracking().Where(a => a.StudentFee.StudentId == studentId && !a.StudentFee.IsCancelled).SumAsync(a => (long?)a.AmountMinor, ct) ?? 0;
        return net - paid;
    }

    private static string Cleaned(string? s) => InputRules.Clean(s);

    // ================================================================== setup
    public async Task<Result<IReadOnlyList<FeeTypeDto>>> GetFeeTypesAsync(CancellationToken ct = default)
    {
        if (!Can(M, PermissionAction.View)) return Forbidden<IReadOnlyList<FeeTypeDto>>();
        var list = await Db.FeeTypes.AsNoTracking().OrderBy(f => f.NameAr).Select(f => new FeeTypeDto(f.Id, f.Code, f.NameAr, f.NameEn, f.Category, f.IsActive, f.Version)).ToListAsync(ct);
        return Result<IReadOnlyList<FeeTypeDto>>.Success(list);
    }

    public async Task<Result<long>> CreateFeeTypeAsync(FeeTypeDto dto, CancellationToken ct = default)
    {
        if (!Can(M, PermissionAction.Create)) return Forbidden<long>();
        var code = Cleaned(dto.Code).ToUpperInvariant();
        if (code.Length == 0 || Cleaned(dto.NameAr).Length == 0) return Result<long>.Failure(ErrorCodes.NameRequired);
        if (await Db.FeeTypes.AnyAsync(f => f.Code == code, ct)) return Result<long>.Failure(ErrorCodes.Duplicate);

        await using var tx = await Db.Database.BeginTransactionAsync(ct);
        var e = new FeeType { Code = code, NameAr = Cleaned(dto.NameAr), NameEn = Cleaned(dto.NameEn), Category = dto.Category, IsActive = dto.IsActive };
        Db.FeeTypes.Add(e);
        if (await SaveAsync(ct) is { } err) return Result<long>.Failure(err);
        RecordAudit("Create", nameof(FeeType), e.Id, newValues: Summary(("Code", code), ("NameAr", e.NameAr)));
        if (await SaveAsync(ct) is { } err2) return Result<long>.Failure(err2);
        await tx.CommitAsync(ct);
        return Result<long>.Success(e.Id);
    }

    public async Task<Result> UpdateFeeTypeAsync(FeeTypeDto dto, CancellationToken ct = default)
    {
        if (!Can(M, PermissionAction.Edit)) return Forbidden();
        var e = await Db.FeeTypes.FirstOrDefaultAsync(f => f.Id == dto.Id, ct);
        if (e is null) return Result.Failure(ErrorCodes.NotFound);
        var code = Cleaned(dto.Code).ToUpperInvariant();
        if (code.Length == 0 || Cleaned(dto.NameAr).Length == 0) return Result.Failure(ErrorCodes.NameRequired);
        if (await Db.FeeTypes.AnyAsync(f => f.Code == code && f.Id != e.Id, ct)) return Result.Failure(ErrorCodes.Duplicate);
        ExpectVersion(e, dto.Version);
        e.Code = code;
        e.NameAr = Cleaned(dto.NameAr);
        e.NameEn = Cleaned(dto.NameEn);
        e.Category = dto.Category;
        e.IsActive = dto.IsActive;
        var (o, n) = Diff(e);
        if (n is not null) RecordAudit("Update", nameof(FeeType), e.Id, o, n);
        return await SaveAsync(ct) is { } err ? Result.Failure(err) : Result.Success();
    }

    public async Task<Result<IReadOnlyList<FeeStructureItemDto>>> GetFeeStructureAsync(long yearId, CancellationToken ct = default)
    {
        if (!Can(M, PermissionAction.View)) return Forbidden<IReadOnlyList<FeeStructureItemDto>>();
        var list = await Db.FeeStructureItems.AsNoTracking().Where(i => i.AcademicYearId == yearId)
            .OrderBy(i => i.GradeId).ThenBy(i => i.FeeType.NameAr)
            .Select(i => new FeeStructureItemDto(i.Id, i.AcademicYearId, i.GradeId, i.FeeTypeId, i.FeeType.NameAr, new Money(i.AmountMinor),
                i.Installments, i.FirstDueDate, i.IntervalMonths, i.Version)).ToListAsync(ct);
        return Result<IReadOnlyList<FeeStructureItemDto>>.Success(list);
    }

    public async Task<Result<long>> SaveFeeStructureItemAsync(FeeStructureItemDto dto, CancellationToken ct = default)
    {
        if (!Can(M, dto.Id == 0 ? PermissionAction.Create : PermissionAction.Edit)) return Forbidden<long>();
        if (dto.Amount.Minor <= 0) return Result<long>.Failure(ErrorCodes.FinanceAmountInvalid);
        if (dto.Installments is < 1 or > 24 || dto.IntervalMonths is < 1 or > 12) return Result<long>.Failure(ErrorCodes.FinanceInstallmentsInvalid);
        if (dto.FirstDueDate == default) return Result<long>.Failure(ErrorCodes.StudentDateRequired);
        if (!await Db.AcademicYears.AnyAsync(y => y.Id == dto.AcademicYearId, ct) || !await Db.FeeTypes.AnyAsync(f => f.Id == dto.FeeTypeId, ct)) return Result<long>.Failure(ErrorCodes.NotFound);
        if (dto.GradeId is { } g && !await Db.Grades.AnyAsync(x => x.Id == g, ct)) return Result<long>.Failure(ErrorCodes.NotFound);
        if (await Db.FeeStructureItems.AnyAsync(i => i.AcademicYearId == dto.AcademicYearId && i.GradeId == dto.GradeId && i.FeeTypeId == dto.FeeTypeId && i.Id != dto.Id, ct))
            return Result<long>.Failure(ErrorCodes.Duplicate);

        await using var tx = await Db.Database.BeginTransactionAsync(ct);
        FeeStructureItem e;
        if (dto.Id == 0)
        {
            e = new FeeStructureItem { AcademicYearId = dto.AcademicYearId, GradeId = dto.GradeId, FeeTypeId = dto.FeeTypeId };
            Db.FeeStructureItems.Add(e);
        }
        else
        {
            var found = await Db.FeeStructureItems.FirstOrDefaultAsync(i => i.Id == dto.Id, ct);
            if (found is null) return Result<long>.Failure(ErrorCodes.NotFound);
            e = found;
            ExpectVersion(e, dto.Version);
            e.GradeId = dto.GradeId;
            e.FeeTypeId = dto.FeeTypeId;
        }
        e.AmountMinor = dto.Amount.Minor;
        e.Installments = dto.Installments;
        e.FirstDueDate = dto.FirstDueDate;
        e.IntervalMonths = dto.IntervalMonths;
        if (await SaveAsync(ct) is { } err) return Result<long>.Failure(err);
        RecordAudit(dto.Id == 0 ? "Create" : "Update", nameof(FeeStructureItem), e.Id,
            newValues: Summary(("YearId", e.AcademicYearId), ("GradeId", e.GradeId), ("FeeTypeId", e.FeeTypeId), ("Amount", new Money(e.AmountMinor)), ("Installments", e.Installments)));
        if (await SaveAsync(ct) is { } err2) return Result<long>.Failure(err2);
        await tx.CommitAsync(ct);
        return Result<long>.Success(e.Id);
    }

    public async Task<Result> DeleteFeeStructureItemAsync(long itemId, CancellationToken ct = default)
    {
        if (!Can(M, PermissionAction.Delete)) return Forbidden();
        var e = await Db.FeeStructureItems.FirstOrDefaultAsync(i => i.Id == itemId, ct);
        if (e is null) return Result.Failure(ErrorCodes.NotFound);
        RecordAudit("Delete", nameof(FeeStructureItem), e.Id);
        Db.FeeStructureItems.Remove(e);   // a template only: fees already assigned to students are unaffected
        return await SaveAsync(ct) is { } err ? Result.Failure(err) : Result.Success();
    }

    // ================================================================== obligations
    private async Task<(int Created, string? Error)> AssignCoreAsync(long studentId, long yearId, CancellationToken ct)
    {
        var enrollment = await Db.Enrollments.Include(e => e.SchoolClass).FirstOrDefaultAsync(e => e.StudentId == studentId && e.AcademicYearId == yearId && e.Status == EnrollmentStatus.Active, ct);
        if (enrollment is null) return (0, ErrorCodes.EnrollmentNotEnrolled);
        var gradeId = enrollment.SchoolClass.GradeId;

        var items = await Db.FeeStructureItems.Include(i => i.FeeType)
            .Where(i => i.AcademicYearId == yearId && (i.GradeId == null || i.GradeId == gradeId) && i.FeeType.IsActive).OrderBy(i => i.Id).ToListAsync(ct);
        var existing = (await Db.StudentFees.AsNoTracking().Where(f => f.StudentId == studentId && f.AcademicYearId == yearId && !f.IsCancelled && !f.IsAdHoc)
            .Select(f => new { f.FeeTypeId, f.InstallmentNo }).ToListAsync(ct)).Select(x => (x.FeeTypeId, x.InstallmentNo)).ToHashSet();

        var created = 0;
        foreach (var item in items)
        {
            var parts = new Money(item.AmountMinor).Split(item.Installments);
            for (var k = 1; k <= item.Installments; k++)
            {
                if (!existing.Add((item.FeeTypeId, k))) continue;
                Db.StudentFees.Add(new StudentFee
                {
                    StudentId = studentId, AcademicYearId = yearId, FeeTypeId = item.FeeTypeId,
                    Description = item.Installments > 1 ? $"{item.FeeType.NameAr} ({k}/{item.Installments})" : item.FeeType.NameAr,
                    InstallmentNo = k, InstallmentCount = item.Installments, AmountMinor = parts[k - 1].Minor,
                    DueDate = item.FirstDueDate.AddMonths((k - 1) * item.IntervalMonths)
                });
                created++;
            }
        }
        return (created, null);
    }

    public async Task<Result<int>> AssignFeesAsync(long studentId, long yearId, CancellationToken ct = default)
    {
        if (!Can(M, PermissionAction.Create)) return Forbidden<int>();
        if (!await Db.Students.AnyAsync(s => s.Id == studentId, ct)) return Result<int>.Failure(ErrorCodes.NotFound);
        var (created, error) = await AssignCoreAsync(studentId, yearId, ct);
        if (error is not null) return Result<int>.Failure(error);
        if (created == 0) return Result<int>.Success(0);
        RecordAudit("AssignFees", nameof(StudentFee), studentId, details: $"{created} fee(s) for year {yearId}");
        if (await SaveAsync(ct) is { } err) return Result<int>.Failure(err);
        return Result<int>.Success(created);
    }

    public async Task<Result<int>> AssignFeesToClassAsync(long classId, CancellationToken ct = default)
    {
        if (!Can(M, PermissionAction.Create)) return Forbidden<int>();
        var cls = await Db.SchoolClasses.AsNoTracking().FirstOrDefaultAsync(c => c.Id == classId, ct);
        if (cls is null) return Result<int>.Failure(ErrorCodes.NotFound);
        var students = await Db.Enrollments.AsNoTracking().Where(e => e.SchoolClassId == classId && e.Status == EnrollmentStatus.Active).Select(e => e.StudentId).ToListAsync(ct);

        var total = 0;
        foreach (var id in students)
        {
            var (created, error) = await AssignCoreAsync(id, cls.AcademicYearId, ct);
            if (error is not null) return Result<int>.Failure(error);
            total += created;
        }
        if (total == 0) return Result<int>.Success(0);
        RecordAudit("AssignFees", nameof(StudentFee), classId, details: $"{total} fee(s) for {students.Count} student(s) of class {classId}");
        if (await SaveAsync(ct) is { } err) return Result<int>.Failure(err);   // one transaction: all students or none
        return Result<int>.Success(total);
    }

    public async Task<Result<long>> AddFeeAsync(AddFeeRequest r, CancellationToken ct = default)
    {
        if (!Can(M, PermissionAction.Create)) return Forbidden<long>();
        if (r.Amount.Minor <= 0) return Result<long>.Failure(ErrorCodes.FinanceAmountInvalid);
        if (r.DueDate == default) return Result<long>.Failure(ErrorCodes.StudentDateRequired);
        var feeType = await Db.FeeTypes.AsNoTracking().FirstOrDefaultAsync(f => f.Id == r.FeeTypeId, ct);
        if (feeType is null || !await Db.Students.AnyAsync(s => s.Id == r.StudentId, ct) || !await Db.AcademicYears.AnyAsync(y => y.Id == r.AcademicYearId, ct))
            return Result<long>.Failure(ErrorCodes.NotFound);

        await using var tx = await Db.Database.BeginTransactionAsync(ct);
        var fee = new StudentFee
        {
            StudentId = r.StudentId, AcademicYearId = r.AcademicYearId, FeeTypeId = r.FeeTypeId, IsAdHoc = true,
            Description = Cleaned(r.Description) is { Length: > 0 } d ? d : feeType.NameAr, AmountMinor = r.Amount.Minor, DueDate = r.DueDate
        };
        Db.StudentFees.Add(fee);
        if (await SaveAsync(ct) is { } err) return Result<long>.Failure(err);
        RecordAudit("AddFee", nameof(StudentFee), fee.Id, newValues: Summary(("StudentId", r.StudentId), ("Amount", r.Amount), ("Description", fee.Description)));
        if (await SaveAsync(ct) is { } err2) return Result<long>.Failure(err2);
        await tx.CommitAsync(ct);
        return Result<long>.Success(fee.Id);
    }

    public async Task<Result> ApplyDiscountAsync(long studentFeeId, Money discount, string? reason, long version, CancellationToken ct = default)
    {
        if (!Can(M, PermissionAction.Approve)) return Forbidden();
        await using var tx = await Db.Database.BeginTransactionAsync(ct);
        var fee = await Db.StudentFees.FirstOrDefaultAsync(f => f.Id == studentFeeId, ct);
        if (fee is null) return Result.Failure(ErrorCodes.NotFound);
        if (fee.IsCancelled) return Result.Failure(ErrorCodes.FinanceFeeCancelled);
        if (discount.Minor < 0 || discount.Minor > fee.AmountMinor) return Result.Failure(ErrorCodes.FinanceDiscountInvalid);
        var paid = (await PaidByFeeAsync(new[] { fee.Id }, ct)).GetValueOrDefault(fee.Id);
        if (fee.AmountMinor - discount.Minor < paid) return Result.Failure(ErrorCodes.FinanceDiscountBelowPaid);   // the fee cannot drop below what has been paid

        ExpectVersion(fee, version);
        var before = fee.DiscountMinor;
        fee.DiscountMinor = discount.Minor;
        fee.DiscountReason = InputRules.CleanOrNull(reason);
        RecordAudit("Discount", nameof(StudentFee), fee.Id, Summary(("Discount", new Money(before))), Summary(("Discount", discount), ("Reason", fee.DiscountReason)));
        if (await SaveAsync(ct) is { } err) return Result.Failure(err);
        await tx.CommitAsync(ct);
        return Result.Success();
    }

    public async Task<Result> CancelFeeAsync(long studentFeeId, string reason, CancellationToken ct = default)
    {
        if (!Can(M, PermissionAction.Approve)) return Forbidden();
        if (Cleaned(reason).Length == 0) return Result.Failure(ErrorCodes.FinanceReasonRequired);
        await using var tx = await Db.Database.BeginTransactionAsync(ct);
        var fee = await Db.StudentFees.FirstOrDefaultAsync(f => f.Id == studentFeeId, ct);
        if (fee is null) return Result.Failure(ErrorCodes.NotFound);
        if (fee.IsCancelled) return Result.Failure(ErrorCodes.FinanceFeeCancelled);
        if ((await PaidByFeeAsync(new[] { fee.Id }, ct)).GetValueOrDefault(fee.Id) > 0) return Result.Failure(ErrorCodes.FinanceFeeHasPayments);
        fee.IsCancelled = true;
        fee.CancelReason = Cleaned(reason);
        RecordAudit("CancelFee", nameof(StudentFee), fee.Id, details: fee.CancelReason);
        if (await SaveAsync(ct) is { } err) return Result.Failure(err);
        await tx.CommitAsync(ct);
        return Result.Success();
    }

    public async Task<Result<StudentAccount>> GetStudentAccountAsync(long studentId, long? yearId = null, CancellationToken ct = default)
    {
        if (!Can(M, PermissionAction.View)) return Forbidden<StudentAccount>();
        var s = await Db.Students.AsNoTracking().FirstOrDefaultAsync(x => x.Id == studentId, ct);
        if (s is null) return Result<StudentAccount>.Failure(ErrorCodes.NotFound);

        var feeQuery = Db.StudentFees.AsNoTracking().Where(f => f.StudentId == studentId);
        if (yearId is { } y) feeQuery = feeQuery.Where(f => f.AcademicYearId == y);
        var fees = await feeQuery.OrderBy(f => f.DueDate).ThenBy(f => f.Id).Select(f => new { f.Id, f.Description, TypeName = f.FeeType.NameAr, f.InstallmentNo, f.InstallmentCount,
            f.DueDate, f.AmountMinor, f.DiscountMinor, f.IsCancelled, f.Version }).ToListAsync(ct);
        var paid = await PaidByFeeAsync(fees.Select(f => f.Id).ToList(), ct);
        var today = Today;

        var lines = fees.Select(f =>
        {
            var net = f.AmountMinor - f.DiscountMinor;
            var p = paid.GetValueOrDefault(f.Id);
            var balance = f.IsCancelled ? 0 : net - p;
            return new StudentFeeLine(f.Id, f.Description, f.TypeName, f.InstallmentNo, f.InstallmentCount, f.DueDate, new Money(f.AmountMinor), new Money(f.DiscountMinor),
                new Money(net), new Money(p), new Money(balance), !f.IsCancelled && balance > 0 && f.DueDate < today, f.IsCancelled, f.Version);
        }).ToList();

        var payments = await Db.Payments.AsNoTracking().Where(p => p.StudentId == studentId).OrderByDescending(p => p.PaymentDate).ThenByDescending(p => p.Id)
            .Select(p => new PaymentLine(p.Id, p.ReceiptNumber, p.PaymentDate, p.StudentId, s.StudentNumber, s.FullNameAr, p.Method, new Money(p.AmountMinor),
                Db.PaymentReversals.Any(r => r.PaymentId == p.Id))).ToListAsync(ct);

        var className = await Db.Enrollments.AsNoTracking().Where(e => e.StudentId == studentId).OrderByDescending(e => e.EnrolledOn).Select(e => e.SchoolClass.Grade.NameAr + " - " + e.SchoolClass.Name).FirstOrDefaultAsync(ct);
        var live = lines.Where(l => !l.IsCancelled).ToList();
        return Result<StudentAccount>.Success(new StudentAccount(s.Id, s.StudentNumber, s.FullNameAr, className, lines, payments,
            new Money(live.Sum(l => l.Net.Minor)), new Money(live.Sum(l => l.Paid.Minor)), new Money(live.Sum(l => l.Balance.Minor)),
            new Money(live.Where(l => l.IsOverdue).Sum(l => l.Balance.Minor))));
    }

    // ================================================================== payments
    public async Task<Result<Receipt>> RecordPaymentAsync(RecordPaymentRequest r, CancellationToken ct = default)
    {
        if (!Can(M, PermissionAction.Create)) return Forbidden<Receipt>();
        static Result<Receipt> Fail(string code) => Result<Receipt>.Failure(code);

        if (r.Amount.Minor <= 0) return Fail(ErrorCodes.FinanceAmountInvalid);
        if (r.Date == default || r.Date > Today) return Fail(ErrorCodes.FinanceDateInvalid);
        if (!Enum.IsDefined(r.Method)) return Fail(ErrorCodes.FinanceAmountInvalid);
        if (!await Db.Students.AnyAsync(s => s.Id == r.StudentId, ct)) return Fail(ErrorCodes.NotFound);

        // Everything that decides the allocation is read inside the transaction, so a payment or discount committed
        // by someone else in between cannot leave the balances we validated against stale.
        await using var tx = await Db.Database.BeginTransactionAsync(ct);

        if (!r.ConfirmDuplicate)
        {
            var since = Clock.UtcNow - DuplicateWindow;
            var duplicate = await Db.Payments.AsNoTracking().AnyAsync(p => p.StudentId == r.StudentId && p.AmountMinor == r.Amount.Minor && p.Method == r.Method
                && p.PaymentDate == r.Date && p.CreatedAtUtc >= since && !Db.PaymentReversals.Any(x => x.PaymentId == p.Id), ct);
            if (duplicate) return Fail(ErrorCodes.FinanceDuplicatePayment);
        }

        var openFees = await Db.StudentFees.AsNoTracking().Where(f => f.StudentId == r.StudentId && !f.IsCancelled).OrderBy(f => f.DueDate).ThenBy(f => f.Id)
            .Select(f => new { f.Id, Net = f.AmountMinor - f.DiscountMinor }).ToListAsync(ct);
        var paid = await PaidByFeeAsync(openFees.Select(f => f.Id).ToList(), ct);
        var balance = openFees.ToDictionary(f => f.Id, f => f.Net - paid.GetValueOrDefault(f.Id));

        var allocations = new List<(long FeeId, long Amount)>();
        if (r.Allocations is { Count: > 0 })
        {
            if (r.Allocations.Select(a => a.StudentFeeId).Distinct().Count() != r.Allocations.Count) return Fail(ErrorCodes.Duplicate);
            foreach (var a in r.Allocations)
            {
                if (a.Amount.Minor <= 0) return Fail(ErrorCodes.FinanceAmountInvalid);
                if (!balance.TryGetValue(a.StudentFeeId, out var open)) return Fail(ErrorCodes.NotFound);          // another student's fee, or a cancelled one
                if (a.Amount.Minor > open) return Fail(ErrorCodes.FinanceOverpayment);
                allocations.Add((a.StudentFeeId, a.Amount.Minor));
            }
            if (allocations.Sum(a => a.Amount) != r.Amount.Minor) return Fail(ErrorCodes.FinanceAllocationMismatch);
        }
        else
        {
            var left = r.Amount.Minor;
            foreach (var fee in openFees)
            {
                if (left == 0) break;
                var open = balance[fee.Id];
                if (open <= 0) continue;
                var take = Math.Min(open, left);
                allocations.Add((fee.Id, take));
                left -= take;
            }
            if (left > 0) return Fail(ErrorCodes.FinanceOverpayment);   // no credit balances: paying more than is owed is refused
        }

        var payment = new Payment
        {
            StudentId = r.StudentId, PaymentDate = r.Date, AmountMinor = r.Amount.Minor, Method = r.Method,
            Reference = InputRules.CleanOrNull(r.Reference), Notes = InputRules.CleanOrNull(r.Notes),
            ReceiptNumber = await _numbers.NextAsync(SequenceNames.ReceiptNumber, ct)    // inside the same transaction: no gaps, no duplicates
        };
        foreach (var (feeId, amount) in allocations) payment.Allocations.Add(new PaymentAllocation { StudentFeeId = feeId, AmountMinor = amount });
        Db.Payments.Add(payment);
        if (await SaveAsync(ct) is { } err) return Fail(err);
        RecordAudit("Payment", nameof(Payment), payment.Id, newValues: Summary(("Receipt", payment.ReceiptNumber), ("StudentId", r.StudentId), ("Amount", r.Amount), ("Method", r.Method)));
        if (await SaveAsync(ct) is { } err2) return Fail(err2);
        await tx.CommitAsync(ct);
        return await GetReceiptCoreAsync(payment.Id, ct);
    }

    public async Task<Result> ReversePaymentAsync(long paymentId, string reason, CancellationToken ct = default)
    {
        if (!Can(M, PermissionAction.ReverseTransactions)) return Forbidden();
        if (Cleaned(reason).Length == 0) return Result.Failure(ErrorCodes.FinanceReasonRequired);
        var p = await Db.Payments.AsNoTracking().FirstOrDefaultAsync(x => x.Id == paymentId, ct);
        if (p is null) return Result.Failure(ErrorCodes.NotFound);
        if (await Db.PaymentReversals.AnyAsync(x => x.PaymentId == paymentId, ct)) return Result.Failure(ErrorCodes.FinanceAlreadyReversed);

        Db.PaymentReversals.Add(new PaymentReversal { PaymentId = paymentId, Date = Today, Reason = Cleaned(reason) });
        RecordAudit("ReversePayment", nameof(Payment), paymentId, details: $"Receipt {p.ReceiptNumber}, {new Money(p.AmountMinor)}: {Cleaned(reason)}");
        return await SaveAsync(ct) is { } err ? Result.Failure(err) : Result.Success();
    }

    public async Task<Result<Receipt>> GetReceiptAsync(long paymentId, CancellationToken ct = default)
    {
        if (!Can(M, PermissionAction.View) && !Can(M, PermissionAction.Print)) return Forbidden<Receipt>();
        return await GetReceiptCoreAsync(paymentId, ct);
    }

    private async Task<Result<Receipt>> GetReceiptCoreAsync(long paymentId, CancellationToken ct)
    {
        var p = await Db.Payments.AsNoTracking().Include(x => x.Student).FirstOrDefaultAsync(x => x.Id == paymentId, ct);
        if (p is null) return Result<Receipt>.Failure(ErrorCodes.NotFound);
        var lines = await Db.PaymentAllocations.AsNoTracking().Where(a => a.PaymentId == paymentId).OrderBy(a => a.StudentFee.DueDate).ThenBy(a => a.Id)
            .Select(a => new ReceiptLine(a.StudentFee.Description, new Money(a.AmountMinor))).ToListAsync(ct);
        var reversal = await Db.PaymentReversals.AsNoTracking().FirstOrDefaultAsync(x => x.PaymentId == paymentId, ct);
        var cls = await Db.Enrollments.AsNoTracking().Where(e => e.StudentId == p.StudentId).OrderByDescending(e => e.EnrolledOn)
            .Select(e => e.SchoolClass.Grade.NameAr + " - " + e.SchoolClass.Name).FirstOrDefaultAsync(ct);
        var issuer = p.CreatedBy is { } uid ? await Db.Users.IgnoreQueryFilters().AsNoTracking().Where(u => u.Id == uid).Select(u => u.FullName).FirstOrDefaultAsync(ct) : null;
        var balance = await StudentBalanceAsync(p.StudentId, ct);

        return Result<Receipt>.Success(new Receipt(p.Id, p.ReceiptNumber, p.PaymentDate, p.StudentId, p.Student.StudentNumber, p.Student.FullNameAr, cls, p.Method,
            p.Reference, p.Notes, new Money(p.AmountMinor), lines, new Money(balance),
            await _settings.GetAsync(SettingKeys.SchoolName, "", ct), InputRules.CleanOrNull(await _settings.GetAsync(SettingKeys.SchoolAddress, "", ct)),
            InputRules.CleanOrNull(await _settings.GetAsync(SettingKeys.SchoolPhone, "", ct)), await _settings.GetAsync(SettingKeys.CurrencyCode, "SDG", ct),
            issuer, reversal is not null, reversal?.Date, reversal?.Reason));
    }

    public async Task<Result<PagedResult<PaymentLine>>> GetPaymentsAsync(PaymentQuery q, CancellationToken ct = default)
    {
        if (!Can(M, PermissionAction.View)) return Forbidden<PagedResult<PaymentLine>>();
        var page = Math.Max(1, q.Page);
        var size = Math.Clamp(q.PageSize, 1, 200);
        var query = Db.Payments.AsNoTracking().AsQueryable();
        if (q.From is { } f) query = query.Where(p => p.PaymentDate >= f);
        if (q.To is { } t) query = query.Where(p => p.PaymentDate <= t);
        if (q.StudentId is { } sid) query = query.Where(p => p.StudentId == sid);
        if (q.Method is { } m) query = query.Where(p => p.Method == m);
        if (!q.IncludeReversed) query = query.Where(p => !Db.PaymentReversals.Any(r => r.PaymentId == p.Id));

        var total = await query.CountAsync(ct);
        var items = await query.OrderByDescending(p => p.PaymentDate).ThenByDescending(p => p.Id).Skip((page - 1) * size).Take(size)
            .Select(p => new PaymentLine(p.Id, p.ReceiptNumber, p.PaymentDate, p.StudentId, p.Student.StudentNumber, p.Student.FullNameAr, p.Method,
                new Money(p.AmountMinor), Db.PaymentReversals.Any(r => r.PaymentId == p.Id))).ToListAsync(ct);
        return Result<PagedResult<PaymentLine>>.Success(new PagedResult<PaymentLine>(items, total, page, size));
    }

    // ================================================================== expenses
    public async Task<Result<ExpenseLine>> RecordExpenseAsync(RecordExpenseRequest r, CancellationToken ct = default)
    {
        if (!Can(M, PermissionAction.Create)) return Forbidden<ExpenseLine>();
        if (r.Amount.Minor <= 0) return Result<ExpenseLine>.Failure(ErrorCodes.FinanceAmountInvalid);
        if (r.Date == default || r.Date > Today) return Result<ExpenseLine>.Failure(ErrorCodes.FinanceDateInvalid);
        if (Cleaned(r.Category).Length == 0 || Cleaned(r.Description).Length == 0) return Result<ExpenseLine>.Failure(ErrorCodes.NameRequired);
        if (!Enum.IsDefined(r.Method)) return Result<ExpenseLine>.Failure(ErrorCodes.FinanceAmountInvalid);

        await using var tx = await Db.Database.BeginTransactionAsync(ct);
        var e = new Expense
        {
            ExpenseNumber = await _numbers.NextAsync(SequenceNames.ExpenseNumber, ct), Date = r.Date, Category = Cleaned(r.Category), Description = Cleaned(r.Description),
            Payee = InputRules.CleanOrNull(r.Payee), AmountMinor = r.Amount.Minor, Method = r.Method, Reference = InputRules.CleanOrNull(r.Reference)
        };
        Db.Expenses.Add(e);
        if (await SaveAsync(ct) is { } err) return Result<ExpenseLine>.Failure(err);
        RecordAudit("Expense", nameof(Expense), e.Id, newValues: Summary(("Number", e.ExpenseNumber), ("Category", e.Category), ("Amount", r.Amount)));
        if (await SaveAsync(ct) is { } err2) return Result<ExpenseLine>.Failure(err2);
        await tx.CommitAsync(ct);
        return Result<ExpenseLine>.Success(new ExpenseLine(e.Id, e.ExpenseNumber, e.Date, e.Category, e.Description, e.Payee, r.Amount, e.Method, e.Reference, false));
    }

    public async Task<Result> VoidExpenseAsync(long expenseId, string reason, CancellationToken ct = default)
    {
        if (!Can(M, PermissionAction.ReverseTransactions)) return Forbidden();
        if (Cleaned(reason).Length == 0) return Result.Failure(ErrorCodes.FinanceReasonRequired);
        var e = await Db.Expenses.AsNoTracking().FirstOrDefaultAsync(x => x.Id == expenseId, ct);
        if (e is null) return Result.Failure(ErrorCodes.NotFound);
        if (await Db.ExpenseVoids.AnyAsync(x => x.ExpenseId == expenseId, ct)) return Result.Failure(ErrorCodes.FinanceAlreadyReversed);
        Db.ExpenseVoids.Add(new ExpenseVoid { ExpenseId = expenseId, Date = Today, Reason = Cleaned(reason) });
        RecordAudit("VoidExpense", nameof(Expense), expenseId, details: $"{e.ExpenseNumber}, {new Money(e.AmountMinor)}: {Cleaned(reason)}");
        return await SaveAsync(ct) is { } err ? Result.Failure(err) : Result.Success();
    }

    public async Task<Result<IReadOnlyList<ExpenseLine>>> GetExpensesAsync(DateOnly from, DateOnly to, string? category = null, bool includeVoided = false, CancellationToken ct = default)
    {
        if (!Can(M, PermissionAction.View)) return Forbidden<IReadOnlyList<ExpenseLine>>();
        var q = Db.Expenses.AsNoTracking().Where(e => e.Date >= from && e.Date <= to);
        if (InputRules.CleanOrNull(category) is { } c) q = q.Where(e => e.Category == c);
        if (!includeVoided) q = q.Where(e => !Db.ExpenseVoids.Any(v => v.ExpenseId == e.Id));
        var list = await q.OrderByDescending(e => e.Date).ThenByDescending(e => e.Id)
            .Select(e => new ExpenseLine(e.Id, e.ExpenseNumber, e.Date, e.Category, e.Description, e.Payee, new Money(e.AmountMinor), e.Method, e.Reference,
                Db.ExpenseVoids.Any(v => v.ExpenseId == e.Id))).ToListAsync(ct);
        return Result<IReadOnlyList<ExpenseLine>>.Success(list);
    }

    // ================================================================== reports
    public async Task<Result<IReadOnlyList<OutstandingRow>>> GetOutstandingAsync(OutstandingQuery q, CancellationToken ct = default)
    {
        if (!Can(M, PermissionAction.View)) return Forbidden<IReadOnlyList<OutstandingRow>>();
        var today = Today;

        var fees = Db.StudentFees.AsNoTracking().Where(f => f.AcademicYearId == q.YearId && !f.IsCancelled);
        if (q.ClassId is not null || q.GradeId is not null)
        {
            var enr = Db.Enrollments.AsNoTracking().Where(e => e.AcademicYearId == q.YearId);
            if (q.ClassId is { } cid) enr = enr.Where(e => e.SchoolClassId == cid);
            if (q.GradeId is { } gid) enr = enr.Where(e => e.SchoolClass.GradeId == gid);
            fees = fees.Where(f => enr.Any(e => e.StudentId == f.StudentId));
        }
        var rows = await fees.Select(f => new { f.Id, f.StudentId, Net = f.AmountMinor - f.DiscountMinor, f.DueDate }).ToListAsync(ct);
        var paid = await ActiveAllocations.AsNoTracking().Where(a => a.StudentFee.AcademicYearId == q.YearId && !a.StudentFee.IsCancelled)
            .GroupBy(a => a.StudentFeeId).Select(g => new { g.Key, Sum = g.Sum(x => x.AmountMinor) }).ToDictionaryAsync(x => x.Key, x => x.Sum, ct);

        var perStudent = rows.GroupBy(r => r.StudentId).Select(g =>
        {
            long net = g.Sum(x => x.Net), pd = g.Sum(x => paid.GetValueOrDefault(x.Id));
            long overdue = g.Where(x => x.DueDate < today).Sum(x => Math.Max(0, x.Net - paid.GetValueOrDefault(x.Id)));
            return new { StudentId = g.Key, Net = net, Paid = pd, Overdue = overdue };
        }).Where(x => q.OverdueOnly ? x.Overdue > 0 : x.Net - x.Paid > 0).ToList();

        var ids = perStudent.Select(x => x.StudentId).ToList();
        var students = await Db.Students.AsNoTracking().Where(s => ids.Contains(s.Id)).ToDictionaryAsync(s => s.Id, ct);
        var classes = (await Db.Enrollments.AsNoTracking().Where(e => e.AcademicYearId == q.YearId && ids.Contains(e.StudentId)).OrderBy(e => e.EnrolledOn)
            .Select(e => new { e.StudentId, Name = e.SchoolClass.Grade.NameAr + " - " + e.SchoolClass.Name }).ToListAsync(ct))
            .GroupBy(x => x.StudentId).ToDictionary(g => g.Key, g => g.Last().Name);

        var list = perStudent.Where(x => students.ContainsKey(x.StudentId))
            .Select(x => new OutstandingRow(x.StudentId, students[x.StudentId].StudentNumber, students[x.StudentId].FullNameAr, classes.GetValueOrDefault(x.StudentId),
                new Money(x.Net), new Money(x.Paid), new Money(x.Net - x.Paid), new Money(x.Overdue)))
            .OrderByDescending(r => r.Balance.Minor).ThenBy(r => r.StudentNumber).ToList();
        return Result<IReadOnlyList<OutstandingRow>>.Success(list);
    }

    public async Task<Result<FinancialSummary>> GetFinancialSummaryAsync(DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        if (!Can(M, PermissionAction.View)) return Forbidden<FinancialSummary>();
        if (to < from) return Result<FinancialSummary>.Failure(ErrorCodes.YearDatesInvalid);

        var payments = await Db.Payments.AsNoTracking().Where(p => p.PaymentDate >= from && p.PaymentDate <= to && !Db.PaymentReversals.Any(r => r.PaymentId == p.Id))
            .Select(p => new { p.Method, p.AmountMinor }).ToListAsync(ct);
        var expenses = await Db.Expenses.AsNoTracking().Where(e => e.Date >= from && e.Date <= to && !Db.ExpenseVoids.Any(v => v.ExpenseId == e.Id))
            .Select(e => new { e.Category, e.AmountMinor }).ToListAsync(ct);

        long collected = payments.Sum(p => p.AmountMinor), spent = expenses.Sum(e => e.AmountMinor);
        var net = await Db.StudentFees.AsNoTracking().Where(f => !f.IsCancelled).SumAsync(f => (long?)(f.AmountMinor - f.DiscountMinor), ct) ?? 0;
        var paidAll = await ActiveAllocations.AsNoTracking().Where(a => !a.StudentFee.IsCancelled).SumAsync(a => (long?)a.AmountMinor, ct) ?? 0;

        return Result<FinancialSummary>.Success(new FinancialSummary(from, to, new Money(collected), new Money(spent), new Money(collected - spent), payments.Count, expenses.Count,
            payments.GroupBy(p => p.Method.ToString()).Select(g => new AmountByKey(g.Key, new Money(g.Sum(x => x.AmountMinor)))).OrderByDescending(x => x.Amount.Minor).ToList(),
            expenses.GroupBy(e => e.Category).Select(g => new AmountByKey(g.Key, new Money(g.Sum(x => x.AmountMinor)))).OrderByDescending(x => x.Amount.Minor).ToList(),
            new Money(net - paidAll)));
    }

    public async Task<Result<DailyCashReport>> GetDailyCashReportAsync(DateOnly date, CancellationToken ct = default)
    {
        if (!Can(M, PermissionAction.View)) return Forbidden<DailyCashReport>();
        // A cash report must contain every payment of the day: page through the list instead of stopping at the first 200.
        var paymentItems = new List<PaymentLine>();
        for (var page = 1; ; page++)
        {
            var chunk = await GetPaymentsAsync(new PaymentQuery(date, date, Page: page, PageSize: 200), ct);
            if (chunk.IsFailure) return Result<DailyCashReport>.Failure(chunk.ErrorCode!);
            paymentItems.AddRange(chunk.Value!.Items);
            if (chunk.Value.Items.Count < 200) break;
        }
        var expenses = await GetExpensesAsync(date, date, null, false, ct);
        if (expenses.IsFailure) return Result<DailyCashReport>.Failure(expenses.ErrorCode!);

        long cashIn = paymentItems.Where(p => p.Method == PaymentMethod.Cash).Sum(p => p.Amount.Minor);
        long cashOut = expenses.Value!.Where(e => e.Method == PaymentMethod.Cash).Sum(e => e.Amount.Minor);
        return Result<DailyCashReport>.Success(new DailyCashReport(date, paymentItems, expenses.Value, new Money(cashIn), new Money(cashOut),
            new Money(cashIn - cashOut), new Money(paymentItems.Sum(p => p.Amount.Minor))));
    }
}
