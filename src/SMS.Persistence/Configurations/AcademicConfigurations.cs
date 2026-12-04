using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SMS.Domain.Academics;

namespace SMS.Persistence.Configurations;

// Foreign keys are RESTRICT everywhere: historical rows are never removed by a cascade. Services delete dependants explicitly.

internal sealed class AcademicTermConfiguration : IEntityTypeConfiguration<AcademicTerm>
{
    public void Configure(EntityTypeBuilder<AcademicTerm> b)
    {
        b.ToTable("AcademicTerms");
        b.Property(x => x.Name).HasMaxLength(60).IsRequired();
        b.HasOne(x => x.AcademicYear).WithMany().HasForeignKey(x => x.AcademicYearId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => new { x.AcademicYearId, x.Name }).IsUnique();
    }
}

internal sealed class EducationalStageConfiguration : IEntityTypeConfiguration<EducationalStage>
{
    public void Configure(EntityTypeBuilder<EducationalStage> b)
    {
        b.ToTable("EducationalStages");
        b.Property(x => x.NameAr).HasMaxLength(100).IsRequired();
        b.Property(x => x.NameEn).HasMaxLength(100).IsRequired();
        b.HasIndex(x => x.NameAr).IsUnique();
    }
}

internal sealed class GradeConfiguration : IEntityTypeConfiguration<Grade>
{
    public void Configure(EntityTypeBuilder<Grade> b)
    {
        b.ToTable("Grades");
        b.Property(x => x.NameAr).HasMaxLength(100).IsRequired();
        b.Property(x => x.NameEn).HasMaxLength(100).IsRequired();
        b.HasOne(x => x.Stage).WithMany(s => s.Grades).HasForeignKey(x => x.EducationalStageId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.NextGrade).WithMany().HasForeignKey(x => x.NextGradeId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => new { x.EducationalStageId, x.NameAr }).IsUnique();
        b.HasIndex(x => x.NextGradeId);
    }
}

internal sealed class ClassroomConfiguration : IEntityTypeConfiguration<Classroom>
{
    public void Configure(EntityTypeBuilder<Classroom> b)
    {
        b.ToTable("Classrooms");
        b.Property(x => x.Name).HasMaxLength(60).IsRequired();
        b.Property(x => x.Location).HasMaxLength(120);
        b.HasIndex(x => x.Name).IsUnique();
    }
}

internal sealed class SchoolClassConfiguration : IEntityTypeConfiguration<SchoolClass>
{
    public void Configure(EntityTypeBuilder<SchoolClass> b)
    {
        b.ToTable("Classes");
        b.Property(x => x.Name).HasMaxLength(60).IsRequired();
        b.HasOne(x => x.AcademicYear).WithMany().HasForeignKey(x => x.AcademicYearId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Grade).WithMany().HasForeignKey(x => x.GradeId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Classroom).WithMany().HasForeignKey(x => x.ClassroomId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.HomeroomTeacher).WithMany().HasForeignKey(x => x.HomeroomTeacherId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => new { x.AcademicYearId, x.GradeId, x.Name }).IsUnique();
        b.HasIndex(x => x.GradeId);
        b.HasIndex(x => x.ClassroomId);
        b.HasIndex(x => x.HomeroomTeacherId);
    }
}

internal sealed class SubjectConfiguration : IEntityTypeConfiguration<Subject>
{
    public void Configure(EntityTypeBuilder<Subject> b)
    {
        b.ToTable("Subjects");
        b.Property(x => x.Code).HasMaxLength(30).IsRequired();
        b.Property(x => x.NameAr).HasMaxLength(100).IsRequired();
        b.Property(x => x.NameEn).HasMaxLength(100).IsRequired();
        b.HasIndex(x => x.Code).IsUnique();
    }
}

internal sealed class GradeSubjectConfiguration : IEntityTypeConfiguration<GradeSubject>
{
    public void Configure(EntityTypeBuilder<GradeSubject> b)
    {
        b.ToTable("GradeSubjects");
        b.HasKey(x => new { x.GradeId, x.SubjectId });
        b.HasOne(x => x.Grade).WithMany().HasForeignKey(x => x.GradeId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Subject).WithMany().HasForeignKey(x => x.SubjectId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => x.SubjectId);
    }
}
