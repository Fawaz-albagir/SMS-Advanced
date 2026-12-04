using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SMS.Domain.Finance;

namespace SMS.Persistence.Configurations;

internal sealed class FeeTypeConfiguration : IEntityTypeConfiguration<FeeType>
{
    public void Configure(EntityTypeBuilder<FeeType> b)
    {
        b.ToTable("FeeTypes");
        b.Property(x => x.Code).HasMaxLength(30).IsRequired();
        b.Property(x => x.NameAr).HasMaxLength(100).IsRequired();
        b.Property(x => x.NameEn).HasMaxLength(100).IsRequired();
        b.HasIndex(x => x.Code).IsUnique();
    }
}

internal sealed class FeeStructureItemConfiguration : IEntityTypeConfiguration<FeeStructureItem>
{
    public void Configure(EntityTypeBuilder<FeeStructureItem> b)
    {
        b.ToTable("FeeStructureItems");
        b.HasOne(x => x.AcademicYear).WithMany().HasForeignKey(x => x.AcademicYearId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Grade).WithMany().HasForeignKey(x => x.GradeId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.FeeType).WithMany().HasForeignKey(x => x.FeeTypeId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => new { x.AcademicYearId, x.GradeId, x.FeeTypeId });
        b.ToTable(t => t.HasCheckConstraint("CK_FeeStructureItems_Amount", "\"AmountMinor\" > 0 AND \"Installments\" BETWEEN 1 AND 24"));
    }
}

internal sealed class StudentFeeConfiguration : IEntityTypeConfiguration<StudentFee>
{
    public void Configure(EntityTypeBuilder<StudentFee> b)
    {
        b.ToTable("StudentFees");
        b.Property(x => x.Description).HasMaxLength(200).IsRequired();
        b.Property(x => x.DiscountReason).HasMaxLength(300);
        b.Property(x => x.CancelReason).HasMaxLength(300);
        b.Ignore(x => x.NetMinor);
        b.HasOne(x => x.Student).WithMany().HasForeignKey(x => x.StudentId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.AcademicYear).WithMany().HasForeignKey(x => x.AcademicYearId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.FeeType).WithMany().HasForeignKey(x => x.FeeTypeId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => new { x.StudentId, x.AcademicYearId });
        b.HasIndex(x => x.DueDate);
        // The same installment of the same fee type cannot be assigned twice (cancelled rows are excluded so it can be reissued).
        b.HasIndex(x => new { x.StudentId, x.AcademicYearId, x.FeeTypeId, x.InstallmentNo }, "UX_StudentFees_NoDuplicate").IsUnique().HasFilter("\"IsCancelled\" = 0 AND \"IsAdHoc\" = 0");
        // Money rules enforced by the database: no negative amounts, a discount never exceeds the amount.
        b.ToTable(t => t.HasCheckConstraint("CK_StudentFees_Amounts", "\"AmountMinor\" > 0 AND \"DiscountMinor\" >= 0 AND \"DiscountMinor\" <= \"AmountMinor\""));
    }
}

internal sealed class PaymentConfiguration : IEntityTypeConfiguration<Payment>
{
    public void Configure(EntityTypeBuilder<Payment> b)
    {
        b.ToTable("Payments");
        b.Property(x => x.ReceiptNumber).HasMaxLength(30).IsRequired();
        b.Property(x => x.Reference).HasMaxLength(100);
        b.Property(x => x.Notes).HasMaxLength(500);
        b.HasOne(x => x.Student).WithMany().HasForeignKey(x => x.StudentId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => x.ReceiptNumber).IsUnique();      // a receipt number can never repeat
        b.HasIndex(x => x.PaymentDate);
        b.HasIndex(x => x.StudentId);
        b.ToTable(t => t.HasCheckConstraint("CK_Payments_Amount", "\"AmountMinor\" > 0"));
    }
}

internal sealed class PaymentAllocationConfiguration : IEntityTypeConfiguration<PaymentAllocation>
{
    public void Configure(EntityTypeBuilder<PaymentAllocation> b)
    {
        b.ToTable("PaymentAllocations");
        b.HasOne(x => x.Payment).WithMany(p => p.Allocations).HasForeignKey(x => x.PaymentId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.StudentFee).WithMany().HasForeignKey(x => x.StudentFeeId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => x.StudentFeeId);
        b.HasIndex(x => x.PaymentId);
        b.ToTable(t => t.HasCheckConstraint("CK_PaymentAllocations_Amount", "\"AmountMinor\" > 0"));
    }
}

internal sealed class PaymentReversalConfiguration : IEntityTypeConfiguration<PaymentReversal>
{
    public void Configure(EntityTypeBuilder<PaymentReversal> b)
    {
        b.ToTable("PaymentReversals");
        b.Property(x => x.Reason).HasMaxLength(300).IsRequired();
        b.HasOne(x => x.Payment).WithMany().HasForeignKey(x => x.PaymentId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => x.PaymentId).IsUnique();          // a payment can be reversed only once
    }
}

internal sealed class ExpenseConfiguration : IEntityTypeConfiguration<Expense>
{
    public void Configure(EntityTypeBuilder<Expense> b)
    {
        b.ToTable("Expenses");
        b.Property(x => x.ExpenseNumber).HasMaxLength(30).IsRequired();
        b.Property(x => x.Category).HasMaxLength(100).IsRequired();
        b.Property(x => x.Description).HasMaxLength(300).IsRequired();
        b.Property(x => x.Payee).HasMaxLength(150);
        b.Property(x => x.Reference).HasMaxLength(100);
        b.HasIndex(x => x.ExpenseNumber).IsUnique();
        b.HasIndex(x => x.Date);
        b.ToTable(t => t.HasCheckConstraint("CK_Expenses_Amount", "\"AmountMinor\" > 0"));
    }
}

internal sealed class ExpenseVoidConfiguration : IEntityTypeConfiguration<ExpenseVoid>
{
    public void Configure(EntityTypeBuilder<ExpenseVoid> b)
    {
        b.ToTable("ExpenseVoids");
        b.Property(x => x.Reason).HasMaxLength(300).IsRequired();
        b.HasOne(x => x.Expense).WithMany().HasForeignKey(x => x.ExpenseId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => x.ExpenseId).IsUnique();
    }
}
