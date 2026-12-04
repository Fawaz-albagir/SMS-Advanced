using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SMS.Domain.Students;

namespace SMS.Persistence.Configurations;

internal sealed class StudentConfiguration : IEntityTypeConfiguration<Student>
{
    public void Configure(EntityTypeBuilder<Student> b)
    {
        b.ToTable("Students");
        b.Property(x => x.StudentNumber).HasMaxLength(30).IsRequired();
        b.Property(x => x.FullNameAr).HasMaxLength(200).IsRequired();
        b.Property(x => x.FullNameEn).HasMaxLength(200);
        b.Property(x => x.PlaceOfBirth).HasMaxLength(100);
        b.Property(x => x.Nationality).HasMaxLength(60);
        b.Property(x => x.NationalId).HasMaxLength(30);
        b.Property(x => x.Address).HasMaxLength(300);
        b.Property(x => x.Phone).HasMaxLength(30);
        b.Property(x => x.Email).HasMaxLength(150);
        b.Property(x => x.BloodType).HasMaxLength(10);
        b.Property(x => x.MedicalNotes).HasMaxLength(1000);
        b.Property(x => x.PreviousSchool).HasMaxLength(200);
        b.Property(x => x.PhotoPath).HasMaxLength(300);
        b.Property(x => x.StatusReason).HasMaxLength(500);
        b.HasIndex(x => x.StudentNumber).IsUnique();
        b.HasIndex(x => x.NationalId).IsUnique().HasFilter("\"NationalId\" IS NOT NULL");
        b.HasIndex(x => x.FullNameAr);
        b.HasIndex(x => x.Status);
    }
}

internal sealed class GuardianConfiguration : IEntityTypeConfiguration<Guardian>
{
    public void Configure(EntityTypeBuilder<Guardian> b)
    {
        b.ToTable("Guardians");
        b.Property(x => x.FullNameAr).HasMaxLength(200).IsRequired();
        b.Property(x => x.FullNameEn).HasMaxLength(200);
        b.Property(x => x.NationalId).HasMaxLength(30);
        b.Property(x => x.Phone).HasMaxLength(30).IsRequired();
        b.Property(x => x.AlternatePhone).HasMaxLength(30);
        b.Property(x => x.Email).HasMaxLength(150);
        b.Property(x => x.Address).HasMaxLength(300);
        b.Property(x => x.Occupation).HasMaxLength(100);
        b.HasIndex(x => x.NationalId).IsUnique().HasFilter("\"NationalId\" IS NOT NULL");
        b.HasIndex(x => x.Phone);
        b.HasIndex(x => x.FullNameAr);
    }
}

internal sealed class StudentGuardianConfiguration : IEntityTypeConfiguration<StudentGuardian>
{
    public void Configure(EntityTypeBuilder<StudentGuardian> b)
    {
        b.ToTable("StudentGuardians");
        b.HasKey(x => new { x.StudentId, x.GuardianId });
        b.Property(x => x.RelationshipNote).HasMaxLength(100);
        b.HasOne(x => x.Student).WithMany(s => s.Guardians).HasForeignKey(x => x.StudentId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Guardian).WithMany(g => g.Students).HasForeignKey(x => x.GuardianId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => x.GuardianId);
        // The database itself guarantees at most one primary contact per student.
        b.HasIndex(x => x.StudentId, "UX_StudentGuardians_OnePrimary").IsUnique().HasFilter("\"IsPrimaryContact\" = 1");
    }
}

internal sealed class StudentDocumentConfiguration : IEntityTypeConfiguration<StudentDocument>
{
    public void Configure(EntityTypeBuilder<StudentDocument> b)
    {
        b.ToTable("StudentDocuments");
        b.Property(x => x.Title).HasMaxLength(150).IsRequired();
        b.Property(x => x.FilePath).HasMaxLength(300).IsRequired();
        b.Property(x => x.OriginalFileName).HasMaxLength(260).IsRequired();
        b.Property(x => x.Sha256).HasMaxLength(64).IsRequired();
        b.HasOne(x => x.Student).WithMany(s => s.Documents).HasForeignKey(x => x.StudentId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => x.StudentId);
    }
}

internal sealed class EnrollmentConfiguration : IEntityTypeConfiguration<Enrollment>
{
    public void Configure(EntityTypeBuilder<Enrollment> b)
    {
        b.ToTable("Enrollments");
        b.Property(x => x.EndReason).HasMaxLength(500);
        b.HasOne(x => x.Student).WithMany(s => s.Enrollments).HasForeignKey(x => x.StudentId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.AcademicYear).WithMany().HasForeignKey(x => x.AcademicYearId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.SchoolClass).WithMany().HasForeignKey(x => x.SchoolClassId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => x.SchoolClassId);
        b.HasIndex(x => x.AcademicYearId);
        // One ACTIVE enrollment per student per academic year (history rows are not Active, so they do not conflict).
        b.HasIndex(x => new { x.StudentId, x.AcademicYearId }, "UX_Enrollments_OneActivePerYear").IsUnique().HasFilter("\"Status\" = 0");
    }
}

internal sealed class StudentTransferConfiguration : IEntityTypeConfiguration<StudentTransfer>
{
    public void Configure(EntityTypeBuilder<StudentTransfer> b)
    {
        b.ToTable("Transfers");
        b.Property(x => x.OtherSchool).HasMaxLength(200);
        b.Property(x => x.Reason).HasMaxLength(500);
        b.HasOne(x => x.Student).WithMany().HasForeignKey(x => x.StudentId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => x.StudentId);
    }
}
