using SMS.Application.Common;
using SMS.Domain.Finance;
using SMS.Shared;

namespace SMS.Application.Finance;

public sealed record FeeTypeDto(long Id, string Code, string NameAr, string NameEn, FeeCategory Category, bool IsActive, long Version);
public sealed record FeeStructureItemDto(long Id, long AcademicYearId, long? GradeId, long FeeTypeId, string FeeTypeName, Money Amount,
    int Installments, DateOnly FirstDueDate, int IntervalMonths, long Version);

public sealed record AddFeeRequest(long StudentId, long AcademicYearId, long FeeTypeId, Money Amount, DateOnly DueDate, string? Description);

public sealed record StudentFeeLine(long Id, string Description, string FeeTypeName, int InstallmentNo, int InstallmentCount, DateOnly DueDate,
    Money Amount, Money Discount, Money Net, Money Paid, Money Balance, bool IsOverdue, bool IsCancelled, long Version);
public sealed record PaymentLine(long Id, string ReceiptNumber, DateOnly Date, long StudentId, string StudentNumber, string StudentNameAr,
    PaymentMethod Method, Money Amount, bool IsReversed);
public sealed record StudentAccount(long StudentId, string StudentNumber, string StudentNameAr, string? ClassName,
    IReadOnlyList<StudentFeeLine> Fees, IReadOnlyList<PaymentLine> Payments, Money TotalNet, Money TotalPaid, Money TotalBalance, Money OverdueBalance);

public sealed record AllocationInput(long StudentFeeId, Money Amount);
/// <summary>Either list explicit Allocations, or leave it empty and give Amount to settle the oldest dues first. An identical payment for the same student within 90 seconds is refused as a double submit unless ConfirmDuplicate is true.</summary>
public sealed record RecordPaymentRequest(long StudentId, DateOnly Date, PaymentMethod Method, string? Reference, string? Notes,
    Money Amount, IReadOnlyList<AllocationInput>? Allocations = null, bool ConfirmDuplicate = false);

public sealed record ReceiptLine(string Description, Money Amount);
public sealed record Receipt(long PaymentId, string ReceiptNumber, DateOnly Date, long StudentId, string StudentNumber, string StudentNameAr,
    string? ClassName, PaymentMethod Method, string? Reference, string? Notes, Money Amount, IReadOnlyList<ReceiptLine> Lines,
    Money StudentBalanceAfter, string SchoolName, string? SchoolAddress, string? SchoolPhone, string Currency, string? IssuedBy,
    bool IsReversed, DateOnly? ReversedOn, string? ReversalReason);

public sealed record PaymentQuery(DateOnly? From = null, DateOnly? To = null, long? StudentId = null, PaymentMethod? Method = null,
    bool IncludeReversed = false, int Page = 1, int PageSize = 25);

public sealed record RecordExpenseRequest(DateOnly Date, string Category, string Description, string? Payee, Money Amount, PaymentMethod Method, string? Reference);
public sealed record ExpenseLine(long Id, string ExpenseNumber, DateOnly Date, string Category, string Description, string? Payee,
    Money Amount, PaymentMethod Method, string? Reference, bool IsVoided);

public sealed record OutstandingQuery(long YearId, long? GradeId = null, long? ClassId = null, bool OverdueOnly = false);
public sealed record OutstandingRow(long StudentId, string StudentNumber, string StudentNameAr, string? ClassName, Money TotalNet, Money Paid, Money Balance, Money Overdue);

public sealed record AmountByKey(string Key, Money Amount);
public sealed record FinancialSummary(DateOnly From, DateOnly To, Money Collected, Money Expenses, Money Net, int PaymentCount, int ExpenseCount,
    IReadOnlyList<AmountByKey> CollectedByMethod, IReadOnlyList<AmountByKey> ExpensesByCategory, Money OutstandingTotal);
public sealed record DailyCashReport(DateOnly Date, IReadOnlyList<PaymentLine> Payments, IReadOnlyList<ExpenseLine> Expenses,
    Money CashIn, Money CashOut, Money NetCash, Money TotalCollectedAllMethods);

public interface IFinanceService
{
    // --- setup (Finance.*)
    Task<Result<IReadOnlyList<FeeTypeDto>>> GetFeeTypesAsync(CancellationToken ct = default);
    Task<Result<long>> CreateFeeTypeAsync(FeeTypeDto feeType, CancellationToken ct = default);
    Task<Result> UpdateFeeTypeAsync(FeeTypeDto feeType, CancellationToken ct = default);
    Task<Result<IReadOnlyList<FeeStructureItemDto>>> GetFeeStructureAsync(long yearId, CancellationToken ct = default);
    /// <summary>Id 0 creates, otherwise updates. Changing the structure never alters fees already assigned to students.</summary>
    Task<Result<long>> SaveFeeStructureItemAsync(FeeStructureItemDto item, CancellationToken ct = default);
    Task<Result> DeleteFeeStructureItemAsync(long itemId, CancellationToken ct = default);

    // --- obligations
    /// <summary>Creates the student's fees from the structure of the grade he is enrolled in. Safe to repeat: fees already created are skipped. Returns how many were created.</summary>
    Task<Result<int>> AssignFeesAsync(long studentId, long yearId, CancellationToken ct = default);
    Task<Result<int>> AssignFeesToClassAsync(long classId, CancellationToken ct = default);
    Task<Result<long>> AddFeeAsync(AddFeeRequest request, CancellationToken ct = default);
    /// <summary>Sets the discount or scholarship on a fee (Finance.Approve). It can never push the fee below what was already paid.</summary>
    Task<Result> ApplyDiscountAsync(long studentFeeId, Money discount, string? reason, long version, CancellationToken ct = default);
    /// <summary>Cancels an unpaid fee (Finance.Approve). A fee with payments must have those payments reversed first.</summary>
    Task<Result> CancelFeeAsync(long studentFeeId, string reason, CancellationToken ct = default);
    Task<Result<StudentAccount>> GetStudentAccountAsync(long studentId, long? yearId = null, CancellationToken ct = default);

    // --- payments (Finance.Create / ReverseTransactions)
    Task<Result<Receipt>> RecordPaymentAsync(RecordPaymentRequest request, CancellationToken ct = default);
    /// <summary>Cancels a payment by adding a reversal. The original receipt stays on record, marked reversed (Finance.ReverseTransactions).</summary>
    Task<Result> ReversePaymentAsync(long paymentId, string reason, CancellationToken ct = default);
    Task<Result<Receipt>> GetReceiptAsync(long paymentId, CancellationToken ct = default);
    Task<Result<PagedResult<PaymentLine>>> GetPaymentsAsync(PaymentQuery query, CancellationToken ct = default);

    // --- expenses
    Task<Result<ExpenseLine>> RecordExpenseAsync(RecordExpenseRequest request, CancellationToken ct = default);
    Task<Result> VoidExpenseAsync(long expenseId, string reason, CancellationToken ct = default);
    Task<Result<IReadOnlyList<ExpenseLine>>> GetExpensesAsync(DateOnly from, DateOnly to, string? category = null, bool includeVoided = false, CancellationToken ct = default);

    // --- reports
    Task<Result<IReadOnlyList<OutstandingRow>>> GetOutstandingAsync(OutstandingQuery query, CancellationToken ct = default);
    Task<Result<FinancialSummary>> GetFinancialSummaryAsync(DateOnly from, DateOnly to, CancellationToken ct = default);
    Task<Result<DailyCashReport>> GetDailyCashReportAsync(DateOnly date, CancellationToken ct = default);
}
