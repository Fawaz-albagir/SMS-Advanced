using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using SMS.Domain.Exams;

namespace SMS.Persistence.Configurations;

/// <summary>
/// Marks and percentages are stored as whole hundredths (12.5 is stored as 1250). SQLite has no decimal type;
/// this keeps comparisons and sums exact, the same idea as Money.
/// </summary>
internal static class MarkStorage
{
    public static readonly ValueConverter<decimal, long> Converter =
        new(v => (long)Math.Round(v * 100m, 0, MidpointRounding.AwayFromZero), v => v / 100m);

    public static readonly ValueConverter<decimal?, long?> NullableConverter =
        new(v => v.HasValue ? (long?)Math.Round(v.Value * 100m, 0, MidpointRounding.AwayFromZero) : null,
            v => v.HasValue ? v.Value / 100m : null);
}

internal sealed class ExamConfiguration : IEntityTypeConfiguration<Exam>
{
    public void Configure(EntityTypeBuilder<Exam> b)
    {
        b.ToTable("Exams");
        b.Property(x => x.Name).HasMaxLength(150).IsRequired();
        b.HasOne(x => x.AcademicYear).WithMany().HasForeignKey(x => x.AcademicYearId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Term).WithMany().HasForeignKey(x => x.AcademicTermId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Grade).WithMany().HasForeignKey(x => x.GradeId).OnDelete(DeleteBehavior.Restrict);
        b.HasMany(x => x.Subjects).WithOne(x => x.Exam).HasForeignKey(x => x.ExamId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => new { x.AcademicYearId, x.GradeId });
    }
}

internal sealed class ExamSubjectConfiguration : IEntityTypeConfiguration<ExamSubject>
{
    public void Configure(EntityTypeBuilder<ExamSubject> b)
    {
        b.ToTable("ExamSubjects");
        b.Property(x => x.MaxMarks).HasConversion(MarkStorage.Converter);
        b.Property(x => x.PassMarks).HasConversion(MarkStorage.Converter);
        b.HasOne(x => x.Subject).WithMany().HasForeignKey(x => x.SubjectId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => new { x.ExamId, x.SubjectId }).IsUnique();
    }
}

internal sealed class MarkConfiguration : IEntityTypeConfiguration<Mark>
{
    public void Configure(EntityTypeBuilder<Mark> b)
    {
        b.ToTable("Marks");
        b.Property(x => x.MarksObtained).HasConversion(MarkStorage.NullableConverter);
        b.HasOne(x => x.ExamSubject).WithMany().HasForeignKey(x => x.ExamSubjectId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Student).WithMany().HasForeignKey(x => x.StudentId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => new { x.ExamSubjectId, x.StudentId }).IsUnique();
    }
}

internal sealed class GradeBandConfiguration : IEntityTypeConfiguration<GradeBand>
{
    public void Configure(EntityTypeBuilder<GradeBand> b)
    {
        b.ToTable("GradeBands");
        b.Property(x => x.MinPercent).HasConversion(MarkStorage.Converter);
        b.Property(x => x.Letter).HasMaxLength(10).IsRequired();
        b.Property(x => x.DescriptionAr).HasMaxLength(100);
        b.Property(x => x.DescriptionEn).HasMaxLength(100);
        b.HasIndex(x => x.MinPercent).IsUnique();
    }
}

internal sealed class ExamResultConfiguration : IEntityTypeConfiguration<ExamResult>
{
    public void Configure(EntityTypeBuilder<ExamResult> b)
    {
        b.ToTable("ExamResults");
        b.Property(x => x.TotalMarks).HasConversion(MarkStorage.Converter);
        b.Property(x => x.MaxTotal).HasConversion(MarkStorage.Converter);
        b.Property(x => x.Percentage).HasConversion(MarkStorage.Converter);
        b.Property(x => x.Letter).HasMaxLength(10);
        b.HasOne(x => x.Exam).WithMany().HasForeignKey(x => x.ExamId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Student).WithMany().HasForeignKey(x => x.StudentId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.SchoolClass).WithMany().HasForeignKey(x => x.SchoolClassId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => new { x.ExamId, x.StudentId }).IsUnique();
    }
}
