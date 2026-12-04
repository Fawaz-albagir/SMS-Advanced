using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using SMS.Application.Abstractions;
using SMS.Application.Security;

namespace SMS.Persistence;

/// <summary>Used only by "dotnet ef migrations add". Points at a throw-away file; never the production database.</summary>
public sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<AppDbContext>
{
    public AppDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(PersistenceServiceCollectionExtensions.BuildConnectionString(Path.Combine(Path.GetTempPath(), "sms-design-time.db")))
            .Options;
        return new AppDbContext(options, new DesignClock(), new AnonymousUser());
    }

    private sealed class DesignClock : IClock
    {
        public DateTime UtcNow => DateTime.UtcNow;
    }
}
