using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using SMS.Application.Abstractions;
using SMS.Application.Security;
using SMS.Domain.Academics;
using SMS.Domain.Attendance;
using SMS.Domain.Auditing;
using SMS.Domain.Common;
using SMS.Domain.Exams;
using SMS.Domain.Finance;
using SMS.Domain.Security;
using SMS.Domain.Settings;
using SMS.Domain.Staff;
using SMS.Domain.Students;

namespace SMS.Persistence;

public class AppDbContext : DbContext
{
    private readonly IClock _clock;
    private readonly ICurrentUser _currentUser;

    public AppDbContext(DbContextOptions<AppDbContext> options, IClock clock, ICurrentUser currentUser) : base(options)
    {
        _clock = clock;
        _currentUser = currentUser;
    }

    public DbSet<User> Users => Set<User>();
    public DbSet<Role> Roles => Set<Role>();
    public DbSet<Permission> Permissions => Set<Permission>();
    public DbSet<RolePermission> RolePermissions => Set<RolePermission>();
    public DbSet<UserRole> UserRoles => Set<UserRole>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();
    public DbSet<SystemSetting> SystemSettings => Set<SystemSetting>();
    public DbSet<NumberSequence> NumberSequences => Set<NumberSequence>();
    public DbSet<BackupHistory> BackupHistory => Set<BackupHistory>();
    public DbSet<AcademicYear> AcademicYears => Set<AcademicYear>();
    public DbSet<AcademicTerm> AcademicTerms => Set<AcademicTerm>();
    public DbSet<EducationalStage> EducationalStages => Set<EducationalStage>();
    public DbSet<Grade> Grades => Set<Grade>();
    public DbSet<Classroom> Classrooms => Set<Classroom>();
    public DbSet<SchoolClass> SchoolClasses => Set<SchoolClass>();
    public DbSet<Subject> Subjects => Set<Subject>();
    public DbSet<GradeSubject> GradeSubjects => Set<GradeSubject>();
    public DbSet<Student> Students => Set<Student>();
    public DbSet<Guardian> Guardians => Set<Guardian>();
    public DbSet<StudentGuardian> StudentGuardians => Set<StudentGuardian>();
    public DbSet<StudentDocument> StudentDocuments => Set<StudentDocument>();
    public DbSet<Enrollment> Enrollments => Set<Enrollment>();
    public DbSet<StudentTransfer> StudentTransfers => Set<StudentTransfer>();
    public DbSet<Employee> Employees => Set<Employee>();
    public DbSet<EmployeeQualification> EmployeeQualifications => Set<EmployeeQualification>();
    public DbSet<Teacher> Teachers => Set<Teacher>();
    public DbSet<TeacherSubject> TeacherSubjects => Set<TeacherSubject>();
    public DbSet<TeacherAssignment> TeacherAssignments => Set<TeacherAssignment>();
    public DbSet<StudentAttendance> StudentAttendance => Set<StudentAttendance>();
    public DbSet<StaffAttendance> StaffAttendance => Set<StaffAttendance>();
    public DbSet<Exam> Exams => Set<Exam>();
    public DbSet<ExamSubject> ExamSubjects => Set<ExamSubject>();
    public DbSet<Mark> Marks => Set<Mark>();
    public DbSet<GradeBand> GradeBands => Set<GradeBand>();
    public DbSet<ExamResult> ExamResults => Set<ExamResult>();
    public DbSet<FeeType> FeeTypes => Set<FeeType>();
    public DbSet<FeeStructureItem> FeeStructureItems => Set<FeeStructureItem>();
    public DbSet<StudentFee> StudentFees => Set<StudentFee>();
    public DbSet<Payment> Payments => Set<Payment>();
    public DbSet<PaymentAllocation> PaymentAllocations => Set<PaymentAllocation>();
    public DbSet<PaymentReversal> PaymentReversals => Set<PaymentReversal>();
    public DbSet<Expense> Expenses => Set<Expense>();
    public DbSet<ExpenseVoid> ExpenseVoids => Set<ExpenseVoid>();

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        // All timestamps are stored and read back as UTC.
        configurationBuilder.Properties<DateTime>().HaveConversion<UtcDateTimeConverter>();
        configurationBuilder.Properties<DateTime?>().HaveConversion<NullableUtcDateTimeConverter>();
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(AppDbContext).Assembly);

        // Soft-delete filters (explicit per type; avoids reflection over the model).
        modelBuilder.Entity<User>().HasQueryFilter(e => !e.IsDeleted);
        modelBuilder.Entity<Role>().HasQueryFilter(e => !e.IsDeleted);
        modelBuilder.Entity<AcademicYear>().HasQueryFilter(e => !e.IsDeleted);
        modelBuilder.Entity<Student>().HasQueryFilter(e => !e.IsDeleted);
        modelBuilder.Entity<Guardian>().HasQueryFilter(e => !e.IsDeleted);
        modelBuilder.Entity<StudentDocument>().HasQueryFilter(e => !e.IsDeleted);
        modelBuilder.Entity<Employee>().HasQueryFilter(e => !e.IsDeleted);

        // Optimistic concurrency token on every BaseEntity.
        foreach (var entityType in modelBuilder.Model.GetEntityTypes())
        {
            if (typeof(BaseEntity).IsAssignableFrom(entityType.ClrType))
                modelBuilder.Entity(entityType.ClrType).Property(nameof(BaseEntity.Version)).IsConcurrencyToken();
        }
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        ApplyRules();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        ApplyRules();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    /// <summary>
    /// Central data-integrity rules, applied to every save:
    /// append-only entities cannot change or be removed; soft-deletable entities are archived instead of deleted;
    /// audit stamps and concurrency versions are maintained.
    /// </summary>
    private void ApplyRules()
    {
        var now = _clock.UtcNow;
        var userId = _currentUser.UserId;

        foreach (var entry in ChangeTracker.Entries().ToList())
        {
            if (entry.Entity is IAppendOnly)
            {
                if (entry.State is EntityState.Modified or EntityState.Deleted)
                    throw new InvalidOperationException(
                        $"{entry.Metadata.ClrType.Name} records are append-only and cannot be modified or deleted.");
                if (entry.State == EntityState.Added && entry.Entity is BaseEntity appendOnly)
                {
                    appendOnly.CreatedAtUtc = now;
                    appendOnly.CreatedBy = userId;
                }
                continue;
            }

            if (entry.State == EntityState.Deleted && entry.Entity is ISoftDeletable soft)
            {
                entry.State = EntityState.Modified;
                soft.IsDeleted = true;
                soft.DeletedAtUtc = now;
            }

            if (entry.Entity is BaseEntity be)
            {
                if (entry.State == EntityState.Added)
                {
                    be.CreatedAtUtc = now;
                    be.CreatedBy = userId;
                }
                else if (entry.State == EntityState.Modified)
                {
                    be.UpdatedAtUtc = now;
                    be.UpdatedBy = userId;
                    entry.Property(nameof(BaseEntity.CreatedAtUtc)).IsModified = false;
                    entry.Property(nameof(BaseEntity.CreatedBy)).IsModified = false;
                    BumpVersion(entry);
                }
            }
            else if (entry.Entity is NumberSequence && entry.State == EntityState.Modified)
            {
                BumpVersion(entry);
            }
        }
    }

    private static void BumpVersion(EntityEntry entry)
    {
        var prop = entry.Property("Version");
        prop.CurrentValue = (long)prop.OriginalValue! + 1;
    }
}

internal sealed class UtcDateTimeConverter : ValueConverter<DateTime, DateTime>
{
    public UtcDateTimeConverter() : base(v => v.ToUniversalTime(), v => DateTime.SpecifyKind(v, DateTimeKind.Utc)) { }
}

internal sealed class NullableUtcDateTimeConverter : ValueConverter<DateTime?, DateTime?>
{
    public NullableUtcDateTimeConverter()
        : base(v => v.HasValue ? v.Value.ToUniversalTime() : v, v => v.HasValue ? DateTime.SpecifyKind(v.Value, DateTimeKind.Utc) : v) { }
}
