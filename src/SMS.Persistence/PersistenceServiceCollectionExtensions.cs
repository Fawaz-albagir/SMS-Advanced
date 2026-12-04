using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SMS.Application.Abstractions;
using SMS.Application.Academics;
using SMS.Application.Attendance;
using SMS.Application.Backup;
using SMS.Application.Exams;
using SMS.Application.Finance;
using SMS.Application.Staff;
using SMS.Application.Students;
using SMS.Persistence.Services;

namespace SMS.Persistence;

public static class PersistenceServiceCollectionExtensions
{
    public static string BuildConnectionString(string databaseFile) =>
        new SqliteConnectionStringBuilder
        {
            DataSource = databaseFile,
            Mode = SqliteOpenMode.ReadWriteCreate,
            ForeignKeys = true,          // enforce referential integrity on every connection
            Pooling = false,             // release the file handle on close so backup/restore can replace the file
            DefaultTimeout = 30
        }.ToString();

    /// <summary>Registers the DbContext and all services that need it. Requires IClock, ICurrentUser, IPasswordHasher and IAppPaths to be registered by the host.</summary>
    public static IServiceCollection AddPersistence(this IServiceCollection services, string databaseFile)
    {
        services.AddDbContext<AppDbContext>(o => o.UseSqlite(BuildConnectionString(databaseFile)));
        return services.AddPersistenceServices();
    }

    /// <summary>Registers services only (tests supply their own DbContext options).</summary>
    public static IServiceCollection AddPersistenceServices(this IServiceCollection services)
    {
        services.AddScoped<IDatabaseInitializer, DatabaseInitializer>();
        services.AddScoped<IAuditService, AuditService>();
        services.AddScoped<ISettingsService, SettingsService>();
        services.AddScoped<INumberSequenceService, NumberSequenceService>();
        services.AddScoped<IPermissionService, PermissionService>();
        services.AddScoped<IAuthService, AuthService>();
        services.AddScoped<IFirstRunService, FirstRunService>();
        services.AddScoped<ISchoolInfoService, SchoolInfoService>();
        services.AddScoped<AttachmentStore>();
        services.AddScoped<IAcademicStructureService, AcademicStructureService>();
        services.AddScoped<IStudentService, StudentService>();
        services.AddScoped<IGuardianService, GuardianService>();
        services.AddScoped<IEnrollmentService, EnrollmentService>();
        services.AddScoped<IStaffService, StaffService>();
        services.AddScoped<IBackupService, BackupService>();
        services.AddScoped<IAttendanceService, AttendanceService>();
        services.AddScoped<IFinanceService, FinanceService>();
        services.AddScoped<IExamService, ExamService>();
        return services;
    }
}
