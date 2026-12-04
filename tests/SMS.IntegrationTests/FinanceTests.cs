using Microsoft.EntityFrameworkCore;
using SMS.Application.Common;
using SMS.Application.Finance;
using SMS.Domain.Finance;
using SMS.Domain.Security;
using SMS.Persistence;
using SMS.Shared;

namespace SMS.IntegrationTests;

public class FinanceTests
{
    private static readonly DateOnly Due1 = new(2026, 9, 1);
    private static readonly DateOnly Paid1 = new(2026, 10, 15);

    private sealed record Fin(Layout L, long Year, long Tuition, long Registration, long StudentA, long StudentB);

    /// <summary>Tuition 3,000.01 SDG in 3 monthly installments (grade 1 only) + registration 500 SDG (all grades); two grade-1 students.</summary>
    private static async Task<Fin> SetupAsync(TestDb t)
    {
        var l = await Fx.BuildLayoutAsync(t);
        var a = await Fx.RegisterAsync(t, l.C1A, "طالب أ");
        var b = await Fx.RegisterAsync(t, l.C1A, "طالب ب", new DateOnly(2018, 9, 9));
        await using var s = t.Scope();
        var fin = s.Svc<IFinanceService>();
        var tuition = Fx.Ok(await fin.CreateFeeTypeAsync(new FeeTypeDto(0, "tuition", "الرسوم الدراسية", "Tuition", FeeCategory.Tuition, true, 0)));
        var reg = Fx.Ok(await fin.CreateFeeTypeAsync(new FeeTypeDto(0, "REG", "رسوم التسجيل", "Registration", FeeCategory.Registration, true, 0)));
        Fx.Ok(await fin.SaveFeeStructureItemAsync(new FeeStructureItemDto(0, l.Year1, l.G1, tuition, "", Money.FromDecimal(3000.01m), 3, Due1, 1, 0)));
        Fx.Ok(await fin.SaveFeeStructureItemAsync(new FeeStructureItemDto(0, l.Year1, null, reg, "", Money.FromDecimal(500m), 1, Due1, 1, 0)));
        return new Fin(l, l.Year1, tuition, reg, a.StudentId, b.StudentId);
    }

    private static async Task<StudentAccount> Account(TestDb t, long studentId)
    {
        await using var s = t.Scope();
        return Fx.Ok(await s.Svc<IFinanceService>().GetStudentAccountAsync(studentId));
    }

    // ------------------------------------------------------------------ assignment
    [Fact]
    public async Task AssignFees_SplitsInstallmentsExactly_AndIsSafeToRepeat()
    {
        await using var t = await TestDb.CreateAsync();
        var f = await SetupAsync(t);
        await using var s = t.Scope();
        var fin = s.Svc<IFinanceService>();

        Assert.Equal(4, Fx.Ok(await fin.AssignFeesAsync(f.StudentA, f.Year)));       // 3 tuition installments + registration
        Assert.Equal(0, Fx.Ok(await fin.AssignFeesAsync(f.StudentA, f.Year)));       // repeating creates nothing

        var acc = Fx.Ok(await fin.GetStudentAccountAsync(f.StudentA));
        Assert.Equal(4, acc.Fees.Count);
        Assert.Equal(Money.FromDecimal(3500.01m), acc.TotalNet);
        var tuition = acc.Fees.Where(x => x.FeeTypeName == "الرسوم الدراسية").OrderBy(x => x.InstallmentNo).ToList();
        Assert.Equal(new long[] { 100001, 100000, 100000 }, tuition.Select(x => x.Amount.Minor));   // 300001 split exactly, remainder on the first
        Assert.Equal(new[] { new DateOnly(2026, 9, 1), new DateOnly(2026, 10, 1), new DateOnly(2026, 11, 1) }, tuition.Select(x => x.DueDate));
        Assert.Contains("(1/3)", tuition[0].Description);
    }

    [Fact]
    public async Task AssignFees_ToClass_And_NotEnrolledStudent()
    {
        await using var t = await TestDb.CreateAsync();
        var f = await SetupAsync(t);
        var outsider = await Fx.RegisterAsync(t, null, "غير مسجل", new DateOnly(2018, 1, 1));
        await using var s = t.Scope();
        var fin = s.Svc<IFinanceService>();

        Fx.Fails(await fin.AssignFeesAsync(outsider.StudentId, f.Year), ErrorCodes.EnrollmentNotEnrolled);
        Assert.Equal(8, Fx.Ok(await fin.AssignFeesToClassAsync(f.L.C1A)));            // 2 students x 4 fees
        Assert.Equal(0, Fx.Ok(await fin.AssignFeesToClassAsync(f.L.C1A)));

        // Grade-specific fees do not reach other grades, all-grade fees do.
        var g2 = await Fx.RegisterAsync(t, f.L.C2A, "طالب صف ثان", new DateOnly(2017, 1, 1));
        Assert.Equal(1, Fx.Ok(await fin.AssignFeesAsync(g2.StudentId, f.Year)));
    }

    [Fact]
    public async Task StructureValidation_And_AdHocFees()
    {
        await using var t = await TestDb.CreateAsync();
        var f = await SetupAsync(t);
        await using var s = t.Scope();
        var fin = s.Svc<IFinanceService>();
        FeeStructureItemDto Item(Money a, int n = 1, int months = 1) => new(0, f.Year, f.L.G2, f.Registration, "", a, n, Due1, months, 0);

        Fx.Fails(await fin.SaveFeeStructureItemAsync(Item(Money.Zero)), ErrorCodes.FinanceAmountInvalid);
        Fx.Fails(await fin.SaveFeeStructureItemAsync(Item(new Money(100), 0)), ErrorCodes.FinanceInstallmentsInvalid);
        Fx.Fails(await fin.SaveFeeStructureItemAsync(Item(new Money(100), 3, 13)), ErrorCodes.FinanceInstallmentsInvalid);
        Fx.Fails(await fin.SaveFeeStructureItemAsync(new FeeStructureItemDto(0, f.Year, null, f.Registration, "", new Money(100), 1, Due1, 1, 0)), ErrorCodes.Duplicate);   // same year, grade scope and fee type
        Fx.Fails(await fin.CreateFeeTypeAsync(new FeeTypeDto(0, "REG", "x", "x", FeeCategory.Other, true, 0)), ErrorCodes.Duplicate);

        // Ad-hoc fee next to a structure fee of the same type is allowed (exempt from the no-duplicate rule).
        Fx.Ok(await fin.AssignFeesAsync(f.StudentA, f.Year));
        Fx.Ok(await fin.AddFeeAsync(new AddFeeRequest(f.StudentA, f.Year, f.Registration, Money.FromDecimal(75m), Due1.AddMonths(2), "رسوم إضافية")));
        Assert.Equal(5, Fx.Ok(await fin.GetStudentAccountAsync(f.StudentA)).Fees.Count);
        Fx.Fails(await fin.AddFeeAsync(new AddFeeRequest(f.StudentA, f.Year, f.Registration, Money.Zero, Due1, null)), ErrorCodes.FinanceAmountInvalid);

        // Changing the structure afterwards does not touch fees already assigned.
        var items = Fx.Ok(await fin.GetFeeStructureAsync(f.Year));
        var tuition = items.Single(i => i.FeeTypeId == f.Tuition);
        Fx.Ok(await fin.SaveFeeStructureItemAsync(tuition with { Amount = Money.FromDecimal(9999m) }));
        Assert.Equal(Money.FromDecimal(3500.01m + 75m), Fx.Ok(await fin.GetStudentAccountAsync(f.StudentA)).TotalNet);
    }

    // ------------------------------------------------------------------ payments
    [Fact]
    public async Task Payment_Explicit_Partial_Then_Auto_OldestFirst()
    {
        await using var t = await TestDb.CreateAsync();
        var f = await SetupAsync(t);
        await using var s = t.Scope();
        var fin = s.Svc<IFinanceService>();
        Fx.Ok(await fin.AssignFeesAsync(f.StudentA, f.Year));
        var acc = Fx.Ok(await fin.GetStudentAccountAsync(f.StudentA));
        var inst1 = acc.Fees.Single(x => x.InstallmentNo == 1 && x.FeeTypeName == "الرسوم الدراسية");

        // Partial payment of the first installment (1,000.01): pay 400.
        var r1 = Fx.Ok(await fin.RecordPaymentAsync(new RecordPaymentRequest(f.StudentA, Paid1, PaymentMethod.Cash, null, null, Money.FromDecimal(400m),
            new[] { new AllocationInput(inst1.Id, Money.FromDecimal(400m)) })));
        Assert.Equal("R-000001", r1.ReceiptNumber);
        Assert.Equal(Money.FromDecimal(3100.01m), r1.StudentBalanceAfter);
        Assert.Equal("الرسوم الدراسية (1/3)", Assert.Single(r1.Lines).Description);
        Assert.Equal("SDG", r1.Currency);

        // Auto allocation: 700 settles the rest of installment 1 (600.01) and starts the next one (99.99). Oldest due first; registration is due the same day, ordered by id.
        var r2 = Fx.Ok(await fin.RecordPaymentAsync(new RecordPaymentRequest(f.StudentA, Paid1, PaymentMethod.BankTransfer, "TRX-77", "دفعة", Money.FromDecimal(700m))));
        Assert.Equal("R-000002", r2.ReceiptNumber);
        Assert.Equal(Money.FromDecimal(700m), new Money(r2.Lines.Sum(l => l.Amount.Minor)));
        Assert.Equal(Money.FromDecimal(2400.01m), r2.StudentBalanceAfter);

        acc = Fx.Ok(await fin.GetStudentAccountAsync(f.StudentA));
        Assert.Equal(Money.FromDecimal(1100m), acc.TotalPaid);
        Assert.Equal(Money.FromDecimal(2400.01m), acc.TotalBalance);
        Assert.Equal(2, acc.Payments.Count);
        Assert.Equal(acc.Fees.Sum(x => x.Net.Minor) - acc.Fees.Sum(x => x.Paid.Minor), acc.TotalBalance.Minor);   // balance is always net - paid
        Assert.Equal(acc.TotalBalance, acc.OverdueBalance);   // every due date (1 Sep, 1 Oct, 1 Nov) is before the fake "today" (10 Nov 2026)
    }

    [Fact]
    public async Task Payment_Overpayment_And_BadInput_AreRefused_WithoutBurningReceiptNumbers()
    {
        await using var t = await TestDb.CreateAsync();
        var f = await SetupAsync(t);
        await using var s = t.Scope();
        var fin = s.Svc<IFinanceService>();
        Fx.Ok(await fin.AssignFeesAsync(f.StudentA, f.Year));
        Fx.Ok(await fin.AssignFeesAsync(f.StudentB, f.Year));
        var a = Fx.Ok(await fin.GetStudentAccountAsync(f.StudentA));
        var b = Fx.Ok(await fin.GetStudentAccountAsync(f.StudentB));
        var reg = a.Fees.Single(x => x.FeeTypeName == "رسوم التسجيل");

        RecordPaymentRequest Pay(Money m, params AllocationInput[] al) => new(f.StudentA, Paid1, PaymentMethod.Cash, null, null, m, al.Length == 0 ? null : al);

        Fx.Fails(await fin.RecordPaymentAsync(Pay(Money.FromDecimal(9999m))), ErrorCodes.FinanceOverpayment);                                        // more than everything owed
        Fx.Fails(await fin.RecordPaymentAsync(Pay(Money.FromDecimal(500.01m), new AllocationInput(reg.Id, Money.FromDecimal(500.01m)))), ErrorCodes.FinanceOverpayment);   // more than this fee
        Fx.Fails(await fin.RecordPaymentAsync(Pay(Money.FromDecimal(100m), new AllocationInput(reg.Id, Money.FromDecimal(90m)))), ErrorCodes.FinanceAllocationMismatch);
        Fx.Fails(await fin.RecordPaymentAsync(Pay(Money.FromDecimal(100m), new AllocationInput(b.Fees[0].Id, Money.FromDecimal(100m)))), ErrorCodes.NotFound);   // someone else's fee
        Fx.Fails(await fin.RecordPaymentAsync(Pay(Money.Zero)), ErrorCodes.FinanceAmountInvalid);
        Fx.Fails(await fin.RecordPaymentAsync(Pay(new Money(-5))), ErrorCodes.FinanceAmountInvalid);
        Fx.Fails(await fin.RecordPaymentAsync(Pay(Money.FromDecimal(10m)) with { Date = new DateOnly(2030, 1, 1) }), ErrorCodes.FinanceDateInvalid);
        Fx.Fails(await fin.RecordPaymentAsync(Pay(Money.FromDecimal(10m)) with { StudentId = 9999 }), ErrorCodes.NotFound);
        Fx.Fails(await fin.RecordPaymentAsync(Pay(Money.FromDecimal(10m), new AllocationInput(reg.Id, new Money(500)), new AllocationInput(reg.Id, new Money(500)))), ErrorCodes.Duplicate);

        // Nothing was written, and the next receipt is still number 1.
        Assert.Equal(0, await s.Svc<AppDbContext>().Payments.CountAsync());
        var ok = Fx.Ok(await fin.RecordPaymentAsync(Pay(Money.FromDecimal(0.01m))));
        Assert.Equal("R-000001", ok.ReceiptNumber);
        Assert.Equal(1, ok.Amount.Minor);
    }

    [Fact]
    public async Task Payment_FullSettlement_ThenNothingIsOwed_AndFurtherPaymentIsOverpayment()
    {
        await using var t = await TestDb.CreateAsync();
        var f = await SetupAsync(t);
        await using var s = t.Scope();
        var fin = s.Svc<IFinanceService>();
        Fx.Ok(await fin.AssignFeesAsync(f.StudentA, f.Year));
        var r = Fx.Ok(await fin.RecordPaymentAsync(new RecordPaymentRequest(f.StudentA, Paid1, PaymentMethod.Cash, null, null, Money.FromDecimal(3500.01m))));
        Assert.Equal(Money.Zero, r.StudentBalanceAfter);
        Assert.Equal(4, r.Lines.Count);
        Fx.Fails(await fin.RecordPaymentAsync(new RecordPaymentRequest(f.StudentA, Paid1, PaymentMethod.Cash, null, null, new Money(1))), ErrorCodes.FinanceOverpayment);
    }

    // ------------------------------------------------------------------ reversal and immutability
    [Fact]
    public async Task Reversal_RestoresTheBalance_KeepsTheReceipt_AndCannotRepeat()
    {
        await using var t = await TestDb.CreateAsync();
        var f = await SetupAsync(t);
        await using var s = t.Scope();
        var fin = s.Svc<IFinanceService>();
        Fx.Ok(await fin.AssignFeesAsync(f.StudentA, f.Year));
        var r = Fx.Ok(await fin.RecordPaymentAsync(new RecordPaymentRequest(f.StudentA, Paid1, PaymentMethod.Cash, null, null, Money.FromDecimal(1000m))));
        Assert.Equal(Money.FromDecimal(2500.01m), Fx.Ok(await fin.GetStudentAccountAsync(f.StudentA)).TotalBalance);

        Fx.Fails(await fin.ReversePaymentAsync(r.PaymentId, "  "), ErrorCodes.FinanceReasonRequired);
        Fx.Ok(await fin.ReversePaymentAsync(r.PaymentId, "Entered for the wrong student"));
        Fx.Fails(await fin.ReversePaymentAsync(r.PaymentId, "again"), ErrorCodes.FinanceAlreadyReversed);

        var acc = Fx.Ok(await fin.GetStudentAccountAsync(f.StudentA));
        Assert.Equal(Money.FromDecimal(3500.01m), acc.TotalBalance);                    // owed again
        Assert.Equal(Money.Zero, acc.TotalPaid);
        Assert.True(Assert.Single(acc.Payments).IsReversed);                           // the receipt stays on record

        var receipt = Fx.Ok(await fin.GetReceiptAsync(r.PaymentId));
        Assert.True(receipt.IsReversed);
        Assert.Equal("Entered for the wrong student", receipt.ReversalReason);
        Assert.Empty(Fx.Ok(await fin.GetPaymentsAsync(new PaymentQuery())).Items);                                   // hidden by default
        Assert.Single(Fx.Ok(await fin.GetPaymentsAsync(new PaymentQuery(IncludeReversed: true))).Items);

        // After a reversal the same money can be received again with a NEW receipt number; numbers are never reused.
        var again = Fx.Ok(await fin.RecordPaymentAsync(new RecordPaymentRequest(f.StudentA, Paid1, PaymentMethod.Cash, null, null, Money.FromDecimal(1000m))));
        Assert.Equal("R-000002", again.ReceiptNumber);
    }

    [Fact]
    public async Task PostedPayments_CanNeverBeEditedOrDeleted()
    {
        await using var t = await TestDb.CreateAsync();
        var f = await SetupAsync(t);
        await using var s = t.Scope();
        var fin = s.Svc<IFinanceService>();
        Fx.Ok(await fin.AssignFeesAsync(f.StudentA, f.Year));
        var r = Fx.Ok(await fin.RecordPaymentAsync(new RecordPaymentRequest(f.StudentA, Paid1, PaymentMethod.Cash, null, null, Money.FromDecimal(100m))));

        var db = s.Svc<AppDbContext>();
        var payment = await db.Payments.Include(p => p.Allocations).SingleAsync(p => p.Id == r.PaymentId);
        payment.AmountMinor = 1;
        await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
        db.ChangeTracker.Clear();

        db.Payments.Remove(await db.Payments.SingleAsync());
        await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
        db.ChangeTracker.Clear();

        var alloc = await db.PaymentAllocations.FirstAsync();
        alloc.AmountMinor = 5;
        await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
        db.ChangeTracker.Clear();

        // Even a duplicate receipt number is refused by the database.
        db.Payments.Add(new Payment { ReceiptNumber = r.ReceiptNumber, StudentId = f.StudentA, PaymentDate = Paid1, AmountMinor = 10, Method = PaymentMethod.Cash });
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }

    // ------------------------------------------------------------------ discounts and cancellation
    [Fact]
    public async Task Discount_And_Cancel_Rules()
    {
        await using var t = await TestDb.CreateAsync();
        var f = await SetupAsync(t);
        await using var s = t.Scope();
        var fin = s.Svc<IFinanceService>();
        Fx.Ok(await fin.AssignFeesAsync(f.StudentA, f.Year));
        var reg = Fx.Ok(await fin.GetStudentAccountAsync(f.StudentA)).Fees.Single(x => x.FeeTypeName == "رسوم التسجيل");   // 500.00

        Fx.Fails(await fin.ApplyDiscountAsync(reg.Id, Money.FromDecimal(500.01m), "x", reg.Version), ErrorCodes.FinanceDiscountInvalid);
        Fx.Fails(await fin.ApplyDiscountAsync(reg.Id, new Money(-1), "x", reg.Version), ErrorCodes.FinanceDiscountInvalid);
        Fx.Ok(await fin.ApplyDiscountAsync(reg.Id, Money.FromDecimal(100m), "منحة", reg.Version));
        var acc = Fx.Ok(await fin.GetStudentAccountAsync(f.StudentA));
        Assert.Equal(Money.FromDecimal(3400.01m), acc.TotalNet);
        Assert.Equal("منحة", await s.Svc<AppDbContext>().StudentFees.Where(x => x.Id == reg.Id).Select(x => x.DiscountReason).SingleAsync());
        Fx.Fails(await fin.ApplyDiscountAsync(reg.Id, Money.FromDecimal(50m), "stale", reg.Version), ErrorCodes.Conflict);   // stale version

        // Pay the (discounted) fee in full: it is 400.00 now. A deeper discount cannot go below what was paid.
        var pay = Fx.Ok(await fin.RecordPaymentAsync(new RecordPaymentRequest(f.StudentA, Paid1, PaymentMethod.Cash, null, null, Money.FromDecimal(400m),
            new[] { new AllocationInput(reg.Id, Money.FromDecimal(400m)) })));
        var fresh = Fx.Ok(await fin.GetStudentAccountAsync(f.StudentA)).Fees.Single(x => x.Id == reg.Id);
        Fx.Fails(await fin.ApplyDiscountAsync(reg.Id, Money.FromDecimal(200m), "too much", fresh.Version), ErrorCodes.FinanceDiscountBelowPaid);
        Fx.Fails(await fin.CancelFeeAsync(reg.Id, "no"), ErrorCodes.FinanceFeeHasPayments);

        // Once the payment is reversed the fee may be cancelled; cancelled fees leave the totals.
        Fx.Ok(await fin.ReversePaymentAsync(pay.PaymentId, "mistake"));
        Fx.Fails(await fin.CancelFeeAsync(reg.Id, " "), ErrorCodes.FinanceReasonRequired);
        Fx.Ok(await fin.CancelFeeAsync(reg.Id, "Fee waived"));
        Fx.Fails(await fin.CancelFeeAsync(reg.Id, "again"), ErrorCodes.FinanceFeeCancelled);
        Fx.Fails(await fin.ApplyDiscountAsync(reg.Id, Money.Zero, null, fresh.Version), ErrorCodes.FinanceFeeCancelled);
        acc = Fx.Ok(await fin.GetStudentAccountAsync(f.StudentA));
        Assert.Equal(Money.FromDecimal(3000.01m), acc.TotalNet);
        Assert.True(acc.Fees.Single(x => x.Id == reg.Id).IsCancelled);

        // A cancelled fee can't be paid.
        Fx.Fails(await fin.RecordPaymentAsync(new RecordPaymentRequest(f.StudentA, Paid1, PaymentMethod.Cash, null, null, new Money(100), new[] { new AllocationInput(reg.Id, new Money(100)) })), ErrorCodes.NotFound);
    }

    [Fact]
    public async Task DatabaseRefusesNegativeOrOversizedMoney()
    {
        await using var t = await TestDb.CreateAsync();
        var f = await SetupAsync(t);
        await using var s = t.Scope();
        var db = s.Svc<AppDbContext>();
        StudentFee Fee(long amount, long discount) => new() { StudentId = f.StudentA, AcademicYearId = f.Year, FeeTypeId = f.Tuition, Description = "x", AmountMinor = amount, DiscountMinor = discount, DueDate = Due1, IsAdHoc = true };

        db.StudentFees.Add(Fee(-5, 0));
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        db.ChangeTracker.Clear();
        db.StudentFees.Add(Fee(100, 101));                                           // discount larger than the fee
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        db.ChangeTracker.Clear();
        db.Payments.Add(new Payment { ReceiptNumber = "R-X", StudentId = f.StudentA, PaymentDate = Paid1, AmountMinor = 0, Method = PaymentMethod.Cash });
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }

    // ------------------------------------------------------------------ expenses
    [Fact]
    public async Task Expenses_Record_Void_AndAreExcludedFromTotalsWhenVoided()
    {
        await using var t = await TestDb.CreateAsync();
        t.SignInAdmin();
        await using var s = t.Scope();
        var fin = s.Svc<IFinanceService>();
        RecordExpenseRequest Exp(decimal amount, string cat = "كهرباء", PaymentMethod m = PaymentMethod.Cash) => new(Paid1, cat, "فاتورة", "الشركة", Money.FromDecimal(amount), m, null);

        var e1 = Fx.Ok(await fin.RecordExpenseAsync(Exp(250m)));
        var e2 = Fx.Ok(await fin.RecordExpenseAsync(Exp(100m, "قرطاسية", PaymentMethod.BankTransfer)));
        Assert.Equal(("X-000001", "X-000002"), (e1.ExpenseNumber, e2.ExpenseNumber));
        Fx.Fails(await fin.RecordExpenseAsync(Exp(0m)), ErrorCodes.FinanceAmountInvalid);
        Fx.Fails(await fin.RecordExpenseAsync(Exp(5m, " ")), ErrorCodes.NameRequired);
        Fx.Fails(await fin.RecordExpenseAsync(Exp(5m) with { Date = new DateOnly(2031, 1, 1) }), ErrorCodes.FinanceDateInvalid);

        var from = new DateOnly(2026, 10, 1); var to = new DateOnly(2026, 10, 31);
        Assert.Equal(2, Fx.Ok(await fin.GetExpensesAsync(from, to)).Count);
        Assert.Equal(Money.FromDecimal(350m), Fx.Ok(await fin.GetFinancialSummaryAsync(from, to)).Expenses);

        Fx.Ok(await fin.VoidExpenseAsync(e1.Id, "Duplicate entry"));
        Fx.Fails(await fin.VoidExpenseAsync(e1.Id, "again"), ErrorCodes.FinanceAlreadyReversed);
        Assert.Single(Fx.Ok(await fin.GetExpensesAsync(from, to)));
        Assert.Equal(2, Fx.Ok(await fin.GetExpensesAsync(from, to, includeVoided: true)).Count);
        var summary = Fx.Ok(await fin.GetFinancialSummaryAsync(from, to));
        Assert.Equal(Money.FromDecimal(100m), summary.Expenses);
        Assert.Equal("قرطاسية", Assert.Single(summary.ExpensesByCategory).Key);

        var db = s.Svc<AppDbContext>();
        (await db.Expenses.FirstAsync()).Description = "tampered";
        await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
    }

    // ------------------------------------------------------------------ reports
    [Fact]
    public async Task Outstanding_Summary_And_DailyCash()
    {
        await using var t = await TestDb.CreateAsync();
        var f = await SetupAsync(t);
        await using var s = t.Scope();
        var fin = s.Svc<IFinanceService>();
        Fx.Ok(await fin.AssignFeesToClassAsync(f.L.C1A));
        Fx.Ok(await fin.RecordPaymentAsync(new RecordPaymentRequest(f.StudentA, Paid1, PaymentMethod.Cash, null, null, Money.FromDecimal(1000m))));
        Fx.Ok(await fin.RecordPaymentAsync(new RecordPaymentRequest(f.StudentB, Paid1, PaymentMethod.BankTransfer, "T1", null, Money.FromDecimal(3500.01m))));   // fully paid
        var cancelled = Fx.Ok(await fin.RecordPaymentAsync(new RecordPaymentRequest(f.StudentA, Paid1, PaymentMethod.Cash, null, null, Money.FromDecimal(50m))));
        Fx.Ok(await fin.ReversePaymentAsync(cancelled.PaymentId, "wrong"));
        Fx.Ok(await fin.RecordExpenseAsync(new RecordExpenseRequest(Paid1, "صيانة", "إصلاح", null, Money.FromDecimal(300m), PaymentMethod.Cash, null)));

        var rows = Fx.Ok(await fin.GetOutstandingAsync(new OutstandingQuery(f.Year)));
        var row = Assert.Single(rows);                                               // student B owes nothing and is not listed
        Assert.Equal(f.StudentA, row.StudentId);
        Assert.Equal(Money.FromDecimal(2500.01m), row.Balance);
        Assert.Equal(Money.FromDecimal(3500.01m), row.TotalNet);
        Assert.Equal(Money.FromDecimal(1000m), row.Paid);
        Assert.Contains("الصف الأول", row.ClassName);
        Assert.Single(Fx.Ok(await fin.GetOutstandingAsync(new OutstandingQuery(f.Year, ClassId: f.L.C1A))));
        Assert.Empty(Fx.Ok(await fin.GetOutstandingAsync(new OutstandingQuery(f.Year, GradeId: f.L.G2))));
        Assert.Equal(row.Balance, row.Overdue);                                      // every installment fell due before the fake "today" (10 Nov 2026)

        var summary = Fx.Ok(await fin.GetFinancialSummaryAsync(new DateOnly(2026, 10, 1), new DateOnly(2026, 10, 31)));
        Assert.Equal(Money.FromDecimal(4500.01m), summary.Collected);                // the reversed 50 is excluded
        Assert.Equal(2, summary.PaymentCount);
        Assert.Equal(Money.FromDecimal(300m), summary.Expenses);
        Assert.Equal(Money.FromDecimal(4200.01m), summary.Net);
        Assert.Equal(Money.FromDecimal(2500.01m), summary.OutstandingTotal);
        Assert.Equal(new[] { "BankTransfer", "Cash" }, summary.CollectedByMethod.Select(x => x.Key).OrderBy(x => x));

        var day = Fx.Ok(await fin.GetDailyCashReportAsync(Paid1));
        Assert.Equal(Money.FromDecimal(1000m), day.CashIn);                          // bank transfer is not cash
        Assert.Equal(Money.FromDecimal(300m), day.CashOut);
        Assert.Equal(Money.FromDecimal(700m), day.NetCash);
        Assert.Equal(Money.FromDecimal(4500.01m), day.TotalCollectedAllMethods);
        Fx.Fails(await fin.GetFinancialSummaryAsync(new DateOnly(2026, 11, 1), new DateOnly(2026, 10, 1)), ErrorCodes.YearDatesInvalid);
    }

    [Fact]
    public async Task Receipt_CarriesSchoolDetails_AndTheIssuer()
    {
        await using var t = await TestDb.CreateAsync();
        var f = await SetupAsync(t);

        long issuerId;
        await using (var s0 = t.Scope())
        {
            var db = s0.Svc<AppDbContext>();
            var settings = s0.Svc<SMS.Application.Abstractions.ISettingsService>();
            await settings.SetAsync(SMS.Domain.Settings.SettingKeys.SchoolName, "مدرسة النيل الخاصة");
            await settings.SetAsync(SMS.Domain.Settings.SettingKeys.SchoolAddress, "Khartoum");
            await settings.SetAsync(SMS.Domain.Settings.SettingKeys.SchoolPhone, "0183000000");
            var user = new SMS.Domain.Security.User { Username = "cashier", NormalizedUsername = "cashier", FullName = "أمين الصندوق", PasswordHash = "x" };
            db.Users.Add(user);
            await db.SaveChangesAsync();
            issuerId = user.Id;
        }
        t.Session.SignIn(new SMS.Application.Security.AuthenticatedUser(issuerId, "cashier", "أمين الصندوق", "ar", PermissionCatalog.AllCodes));

        await using var s = t.Scope();
        var fin = s.Svc<IFinanceService>();
        Fx.Ok(await fin.AssignFeesAsync(f.StudentA, f.Year));
        var r = Fx.Ok(await fin.RecordPaymentAsync(new RecordPaymentRequest(f.StudentA, Paid1, PaymentMethod.Cash, null, null, Money.FromDecimal(100m))));
        Assert.Equal("مدرسة النيل الخاصة", r.SchoolName);
        Assert.Equal("Khartoum", r.SchoolAddress);
        Assert.Equal("0183000000", r.SchoolPhone);
        Assert.Equal("أمين الصندوق", r.IssuedBy);
        Assert.Contains("الصف الأول", r.ClassName);
    }

    // ------------------------------------------------------------------ permissions
    [Fact]
    public async Task Permissions_AccountantRecords_PrincipalApprovesAndReverses()
    {
        await using var t = await TestDb.CreateAsync();
        var f = await SetupAsync(t);
        await using (var s0 = t.Scope()) Fx.Ok(await s0.Svc<IFinanceService>().AssignFeesAsync(f.StudentA, f.Year));
        var reg = (await Account(t, f.StudentA)).Fees.First();

        t.SignInAsRole(RoleTemplates.Accountant);
        long paymentId;
        await using (var s = t.Scope())
        {
            var fin = s.Svc<IFinanceService>();
            var r = Fx.Ok(await fin.RecordPaymentAsync(new RecordPaymentRequest(f.StudentA, Paid1, PaymentMethod.Cash, null, null, Money.FromDecimal(100m))));
            paymentId = r.PaymentId;
            Fx.Ok(await fin.RecordExpenseAsync(new RecordExpenseRequest(Paid1, "x", "y", null, new Money(100), PaymentMethod.Cash, null)));
            Fx.Fails(await fin.ReversePaymentAsync(paymentId, "oops"), ErrorCodes.Forbidden);
            Fx.Fails(await fin.ApplyDiscountAsync(reg.Id, new Money(100), "x", reg.Version), ErrorCodes.Forbidden);
            Fx.Fails(await fin.CancelFeeAsync(reg.Id, "x"), ErrorCodes.Forbidden);
            Fx.Fails(await fin.VoidExpenseAsync(1, "x"), ErrorCodes.Forbidden);
        }

        t.SignInAsRole(RoleTemplates.Principal);
        await using (var s = t.Scope())
        {
            var fin = s.Svc<IFinanceService>();
            Assert.NotEmpty(Fx.Ok(await fin.GetPaymentsAsync(new PaymentQuery())).Items);                       // principal can view
            Fx.Fails(await fin.RecordPaymentAsync(new RecordPaymentRequest(f.StudentA, Paid1, PaymentMethod.Cash, null, null, new Money(100))), ErrorCodes.Forbidden);
            Fx.Ok(await fin.ReversePaymentAsync(paymentId, "Principal approved reversal"));
            Fx.Ok(await fin.ApplyDiscountAsync(reg.Id, new Money(100), "منحة", reg.Version));
        }

        t.SignInAsRole(RoleTemplates.Teacher);                                                                   // teachers see no finance data at all
        await using (var s = t.Scope())
        {
            var fin = s.Svc<IFinanceService>();
            Fx.Fails(await fin.GetStudentAccountAsync(f.StudentA), ErrorCodes.Forbidden);
            Fx.Fails(await fin.GetOutstandingAsync(new OutstandingQuery(f.Year)), ErrorCodes.Forbidden);
            Fx.Fails(await fin.GetReceiptAsync(paymentId), ErrorCodes.Forbidden);
            Fx.Fails(await fin.GetFinancialSummaryAsync(Paid1, Paid1), ErrorCodes.Forbidden);
        }
    }
}
