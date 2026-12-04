using SMS.Domain.Academics;
using SMS.Domain.Common;
using SMS.Domain.Students;

namespace SMS.Domain.Finance;

public enum FeeCategory { Tuition = 0, Registration = 1, Examination = 2, Activity = 3, Transportation = 4, Other = 5 }
public enum PaymentMethod { Cash = 0, BankTransfer = 1, Cheque = 2, Mobile = 3 }

public class FeeType : BaseEntity
{
    public string Code { get; set; } = "";
    public string NameAr { get; set; } = "";
    public string NameEn { get; set; } = "";
    public FeeCategory Category { get; set; }
    public bool IsActive { get; set; } = true;
}

/// <summary>Template: this fee applies to every student of the grade (or of all grades when GradeId is null) in the year.</summary>
public class FeeStructureItem : BaseEntity
{
    public long AcademicYearId { get; set; }
    public AcademicYear AcademicYear { get; set; } = null!;
    public long? GradeId { get; set; }
    public Grade? Grade { get; set; }
    public long FeeTypeId { get; set; }
    public FeeType FeeType { get; set; } = null!;
    /// <summary>Amount in piastres (minor units). 100 = 1 SDG.</summary>
    public long AmountMinor { get; set; }
    public int Installments { get; set; } = 1;
    public DateOnly FirstDueDate { get; set; }
    public int IntervalMonths { get; set; } = 1;
}

/// <summary>An amount a student owes. Not a posted transaction: discounts and cancellation are audited changes.</summary>
public class StudentFee : BaseEntity
{
    public long StudentId { get; set; }
    public Student Student { get; set; } = null!;
    public long AcademicYearId { get; set; }
    public AcademicYear AcademicYear { get; set; } = null!;
    public long FeeTypeId { get; set; }
    public FeeType FeeType { get; set; } = null!;
    public string Description { get; set; } = "";
    public int InstallmentNo { get; set; } = 1;
    public int InstallmentCount { get; set; } = 1;
    public long AmountMinor { get; set; }
    public long DiscountMinor { get; set; }
    public string? DiscountReason { get; set; }
    public DateOnly DueDate { get; set; }
    /// <summary>Added by hand rather than generated from the fee structure; exempt from the no-duplicate rule.</summary>
    public bool IsAdHoc { get; set; }
    public bool IsCancelled { get; set; }
    public string? CancelReason { get; set; }
    public long NetMinor => AmountMinor - DiscountMinor;
}

/// <summary>A receipt. Posted payments can never be edited or deleted; a mistake is corrected by a <see cref="PaymentReversal"/>.</summary>
public class Payment : BaseEntity, IAppendOnly
{
    public string ReceiptNumber { get; set; } = "";
    public long StudentId { get; set; }
    public Student Student { get; set; } = null!;
    public DateOnly PaymentDate { get; set; }
    public long AmountMinor { get; set; }
    public PaymentMethod Method { get; set; }
    public string? Reference { get; set; }
    public string? Notes { get; set; }
    public List<PaymentAllocation> Allocations { get; set; } = new();
}

public class PaymentAllocation : BaseEntity, IAppendOnly
{
    public long PaymentId { get; set; }
    public Payment Payment { get; set; } = null!;
    public long StudentFeeId { get; set; }
    public StudentFee StudentFee { get; set; } = null!;
    public long AmountMinor { get; set; }
}

public class PaymentReversal : BaseEntity, IAppendOnly
{
    public long PaymentId { get; set; }
    public Payment Payment { get; set; } = null!;
    public DateOnly Date { get; set; }
    public string Reason { get; set; } = "";
}

public class Expense : BaseEntity, IAppendOnly
{
    public string ExpenseNumber { get; set; } = "";
    public DateOnly Date { get; set; }
    public string Category { get; set; } = "";
    public string Description { get; set; } = "";
    public string? Payee { get; set; }
    public long AmountMinor { get; set; }
    public PaymentMethod Method { get; set; }
    public string? Reference { get; set; }
}

public class ExpenseVoid : BaseEntity, IAppendOnly
{
    public long ExpenseId { get; set; }
    public Expense Expense { get; set; } = null!;
    public DateOnly Date { get; set; }
    public string Reason { get; set; } = "";
}
