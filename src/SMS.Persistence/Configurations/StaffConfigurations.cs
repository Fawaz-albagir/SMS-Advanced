using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SMS.Domain.Staff;

namespace SMS.Persistence.Configurations;

internal sealed class EmployeeConfiguration : IEntityTypeConfiguration<Employee>
{
    public void Configure(EntityTypeBuilder<Employee> b)
    {
        b.ToTable("Employees");
        b.Property(x => x.EmployeeNumber).HasMaxLength(30).IsRequired();
        b.Property(x => x.FullNameAr).HasMaxLength(200).IsRequired();
        b.Property(x => x.FullNameEn).HasMaxLength(200);
        b.Property(x => x.NationalId).HasMaxLength(30);
        b.Property(x => x.Phone).HasMaxLength(30);
        b.Property(x => x.Email).HasMaxLength(150);
        b.Property(x => x.Address).HasMaxLength(300);
        b.Property(x => x.JobTitle).HasMaxLength(100).IsRequired();
        b.Property(x => x.Department).HasMaxLength(100);
        b.Property(x => x.EmergencyContactName).HasMaxLength(150);
        b.Property(x => x.EmergencyContactPhone).HasMaxLength(30);
        b.Property(x => x.StatusReason).HasMaxLength(500);
        b.HasIndex(x => x.EmployeeNumber).IsUnique();
        b.HasIndex(x => x.NationalId).IsUnique().HasFilter("\"NationalId\" IS NOT NULL");
        b.HasIndex(x => x.FullNameAr);
        b.HasIndex(x => x.Status);
    }
}

internal sealed class EmployeeQualificationConfiguration : IEntityTypeConfiguration<EmployeeQualification>
{
    public void Configure(EntityTypeBuilder<EmployeeQualification> b)
    {
        b.ToTable("EmployeeQualifications");
        b.Property(x => x.Degree).HasMaxLength(150).IsRequired();
        b.Property(x => x.Field).HasMaxLength(150);
        b.Property(x => x.Institution).HasMaxLength(200);
        b.Property(x => x.Notes).HasMaxLength(500);
        b.HasOne(x => x.Employee).WithMany(e => e.Qualifications).HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => x.EmployeeId);
    }
}

internal sealed class TeacherConfiguration : IEntityTypeConfiguration<Teacher>
{
    public void Configure(EntityTypeBuilder<Teacher> b)
    {
        b.ToTable("Teachers");
        b.Property(x => x.Specialization).HasMaxLength(150);
        b.HasOne(x => x.Employee).WithOne(e => e.Teacher).HasForeignKey<Teacher>(x => x.EmployeeId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => x.EmployeeId).IsUnique();
    }
}

internal sealed class TeacherSubjectConfiguration : IEntityTypeConfiguration<TeacherSubject>
{
    public void Configure(EntityTypeBuilder<TeacherSubject> b)
    {
        b.ToTable("TeacherSubjects");
        b.HasKey(x => new { x.TeacherId, x.SubjectId });
        b.HasOne(x => x.Teacher).WithMany(t => t.Subjects).HasForeignKey(x => x.TeacherId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Subject).WithMany().HasForeignKey(x => x.SubjectId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => x.SubjectId);
    }
}

internal sealed class TeacherAssignmentConfiguration : IEntityTypeConfiguration<TeacherAssignment>
{
    public void Configure(EntityTypeBuilder<TeacherAssignment> b)
    {
        b.ToTable("TeacherAssignments");
        b.HasOne(x => x.Teacher).WithMany().HasForeignKey(x => x.TeacherId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.SchoolClass).WithMany().HasForeignKey(x => x.SchoolClassId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Subject).WithMany().HasForeignKey(x => x.SubjectId).OnDelete(DeleteBehavior.Restrict);
        // One teacher per subject per class.
        b.HasIndex(x => new { x.SchoolClassId, x.SubjectId }).IsUnique();
        b.HasIndex(x => x.TeacherId);
        b.HasIndex(x => x.SubjectId);
    }
}
