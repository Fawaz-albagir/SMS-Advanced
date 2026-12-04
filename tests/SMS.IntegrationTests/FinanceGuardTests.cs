using Microsoft.EntityFrameworkCore;
using SMS.Application.Common;
using SMS.Application.Finance;
using SMS.Domain.Finance;
using SMS.Persistence;
using SMS.Shared;

namespace SMS.IntegrationTests;

/// <summary>Covers the double-submit guard on payments and the daily cash report on a busy day.</summary>
public class FinanceGuardTests
{
    private static readonly DateOnly Due1 = new(2026, 9, 1);
    private static readonly DateOnly Paid1 = new(2026, 10, 15);

    /// <summary>One student owing tuition 3,000.01 SDG (3 installments) plus registration 500 SDG.</summary>
    private static async Task<(Layout L, long Student)> SetupAsync(TestDb t)
    {
        var l = await Fx.BuildLayoutAsync(t);
        var a = await Fx.RegisterAsync(t, l.C1A, "طالب أ");
        await using var s = t.Scope();
        var fin = s.Svc<IFinanceService>();
        var tuition = Fx.Ok(await fin.CreateFeeTypeAsync(new FeeTypeDto(0, "tuition", "الرسوم الدراسية", "Tuition", FeeCategory.Tuition, true, 0)));
        var reg = Fx.Ok(await fin.CreateFeeTypeAsync(new FeeTypeDto(0, "REG", "رسوم التسجيل", "Registration", FeeCategory.Registration, true, 0)));
        Fx.Ok(await fin.SaveFeeStructureItemAsync(new FeeStructureItemDto(0, l.Year1, l.G1, tuition, "", Money.FromDecimal(3000.01m), 3, Due1, 1, 0)));
        Fx.Ok(await fin.SaveFeeStructureItemAsync(new FeeStructureItemDto(0, l.Year1, null, reg, "", Money.FromDecimal(500m), 1, Due1, 1, 0)));
        Fx.Ok(await fin.AssignFeesAsync(a.StudentId, l.Year1));
        return (l, a.StudentId);
    }

    [Fact]
    public async Task IdenticalPaymentSecondsApart_IsRefused_UnlessConfirmed_OrLaterOrDifferent()
    {
        await using var t = await TestDb.CreateAsync();
        var (_, student) = await SetupAsync(t);
        await using var s = t.Scope();
        var fin = s.Svc<IFinanceService>();
        var pay = new RecordPaymentRequest(student, Paid1, PaymentMethod.Cash, null, null, Money.FromDecimal(100m));

        Assert.Equal("R-000001", Fx.Ok(await fin.RecordPaymentAsync(pay)).ReceiptNumber);
        Fx.Fails(await fin.RecordPaymentAsync(pay), ErrorCodes.FinanceDuplicatePayment);               // double click
        Assert.Equal(1, await s.Svc<AppDbContext>().Payments.CountAsync());

        // Refusing it did not use up a receipt number; confirming it records a genuinely new payment.
        Assert.Equal("R-000002", Fx.Ok(await fin.RecordPaymentAsync(pay with { ConfirmDuplicate = true })).ReceiptNumber);

        // A different amount or method is not a duplicate.
        Fx.Ok(await fin.RecordPaymentAsync(pay with { Amount = Money.FromDecimal(100.01m) }));
        Fx.Ok(await fin.RecordPaymentAsync(pay with { Method = PaymentMethod.BankTransfer, Reference = "T-1" }));

        // The same payment after the 90-second window is allowed.
        t.Clock.Advance(TimeSpan.FromMinutes(2));
        Fx.Ok(await fin.RecordPaymentAsync(pay));
        Assert.Equal(5, await s.Svc<AppDbContext>().Payments.CountAsync());
    }

    [Fact]
    public async Task DailyCashReport_IncludesEveryPayment_EvenBeyondOnePage()
    {
        await using var t = await TestDb.CreateAsync();
        var (_, student) = await SetupAsync(t);
        await using var s = t.Scope();
        var fin = s.Svc<IFinanceService>();

        const int count = 205;                                                                          // more than the 200-row page size
        var onePiaster = new RecordPaymentRequest(student, Paid1, PaymentMethod.Cash, null, null, new Money(1), ConfirmDuplicate: true);
        for (var i = 0; i < count; i++) Fx.Ok(await fin.RecordPaymentAsync(onePiaster));

        var day = Fx.Ok(await fin.GetDailyCashReportAsync(Paid1));
        Assert.Equal(count, day.Payments.Count);
        Assert.Equal(new Money(count), day.CashIn);
        Assert.Equal(new Money(count), day.TotalCollectedAllMethods);
    }
}
