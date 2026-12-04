using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SMS.Domain.Attendance;

namespace SMS.Persistence.Configurations;

internal sealed class StudentAttendanceConfiguration : IEntityTypeConfiguration<StudentAttendance>
{
    public void Configure(EntityTypeBuilder<StudentAttendance> b)
    {
        b.ToTable("StudentAttendance");
        b.Property(x => x.Note).HasMaxLength(300);
        b.HasOne(x => x.Student).WithMany().HasForeignKey(x => x.StudentId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.SchoolClass).WithMany().HasForeignKey(x => x.SchoolClassId).OnDelete(DeleteBehavior.Restrict);
        // The database itself refuses a second mark for the same student, date and session.
        b.HasIndex(x => new { x.StudentId, x.Date, x.Session }).IsUnique();
        b.HasIndex(x => new { x.SchoolClassId, x.Date });
        b.HasIndex(x => x.Date);
    }
}

internal sealed class StaffAttendanceConfiguration : IEntityTypeConfiguration<StaffAttendance>
{
    public void Configure(EntityTypeBuilder<StaffAttendance> b)
    {
        b.ToTable("StaffAttendance");
        b.Property(x => x.Note).HasMaxLength(300);
        b.HasOne(x => x.Employee).WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => new { x.EmployeeId, x.Date }).IsUnique();
        b.HasIndex(x => x.Date);
    }
}
