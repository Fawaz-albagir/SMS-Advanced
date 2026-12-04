using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using SMS.Application.Backup;
using SMS.Application.Common;
using SMS.Domain.Settings;
using SMS.Persistence;

namespace SMS.IntegrationTests;

public class BackupTests
{
    private static async Task<Layout> SeedAsync(TestDb t)
    {
        var l = await Fx.BuildLayoutAsync(t);                       // signs in as administrator
        await Fx.RegisterAsync(t, l.C1A, "طالب أ");
        return l;
    }

    private static async Task<int> LiveStudentsAsync(TestDb t)
    {
        await using var s = t.Scope();
        return await s.Svc<AppDbContext>().Students.CountAsync();
    }

    /// <summary>Counts rows of a table inside a backup file, opened separately from the application.</summary>
    private static long InFile(string file, string table)
    {
        using var c = new SqliteConnection($"Data Source={file};Mode=ReadOnly;Pooling=False");
        c.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = $"SELECT COUNT(*) FROM \"{table}\";";
        return Convert.ToInt64(cmd.ExecuteScalar());
    }

    [Fact]
    public async Task Create_ProducesAVerifiedSingleFile_AndRecordsHistoryAndAudit()
    {
        await using var t = await TestDb.CreateAsync();
        await SeedAsync(t);
        await using var s = t.Scope();
        var svc = s.Svc<IBackupService>();

        var info = Fx.Ok(await svc.CreateBackupAsync());
        Assert.True(File.Exists(info.FilePath));
        Assert.Equal(t.Paths.Backups, Path.GetDirectoryName(info.FilePath));
        Assert.Equal(BackupKind.Manual, info.Kind);
        Assert.Equal(BackupStatus.Verified, info.Status);
        Assert.Equal(SqliteFileOps.Sha256Hex(info.FilePath), info.Sha256);
        Assert.Equal(new FileInfo(info.FilePath).Length, info.SizeBytes);
        Assert.Single(Directory.GetFiles(t.Paths.Backups));                        // no -wal / -shm / probe files left beside it
        Fx.Ok(await svc.VerifyBackupFileAsync(info.FilePath));

        var history = Fx.Ok(await svc.GetHistoryAsync());
        Assert.Equal(info.FilePath, Assert.Single(history).FilePath);
        Assert.Contains(await s.Svc<AppDbContext>().AuditLogs.Select(a => a.Operation).ToListAsync(), o => o == "Backup");
    }

    [Fact]
    public async Task Backup_HoldsTheDataAsItWasAtThatMoment()
    {
        await using var t = await TestDb.CreateAsync();
        var l = await SeedAsync(t);
        BackupInfo info;
        await using (var s = t.Scope()) info = Fx.Ok(await s.Svc<IBackupService>().CreateBackupAsync());

        await Fx.RegisterAsync(t, l.C1A, "طالب ب", new DateOnly(2018, 9, 9));
        Assert.Equal(2, await LiveStudentsAsync(t));
        Assert.Equal(1, InFile(info.FilePath, "Students"));
    }

    [Fact]
    public async Task Restore_BringsBackTheOldData_KeepsASafetyCopy_AndIsAudited()
    {
        await using var t = await TestDb.CreateAsync();
        var l = await SeedAsync(t);
        BackupInfo info;
        await using (var s = t.Scope()) info = Fx.Ok(await s.Svc<IBackupService>().CreateBackupAsync());
        await Fx.RegisterAsync(t, l.C1A, "طالب ب", new DateOnly(2018, 9, 9));
        Assert.Equal(2, await LiveStudentsAsync(t));

        await using (var s = t.Scope()) Fx.Ok(await s.Svc<IBackupService>().RestoreAsync(info.FilePath));

        Assert.Equal(1, await LiveStudentsAsync(t));                               // the student added after the backup is gone
        await using var s2 = t.Scope();
        var db = s2.Svc<AppDbContext>();
        var safety = await db.BackupHistory.SingleAsync(h => h.Kind == BackupKind.PreRestore);
        Assert.True(File.Exists(safety.FilePath));
        Assert.Equal(2, InFile(safety.FilePath, "Students"));                      // the safety copy still has everything that was replaced
        Assert.Contains(await db.AuditLogs.Select(a => a.Operation).ToListAsync(), o => o == "Restore");
    }

    [Fact]
    public async Task Restore_RefusesBadFiles_AndChangesNothing()
    {
        await using var t = await TestDb.CreateAsync();
        await SeedAsync(t);
        var dir = Path.Combine(t.Paths.Exports, "bad");
        Directory.CreateDirectory(dir);

        var garbage = Path.Combine(dir, "garbage.db");
        await File.WriteAllTextAsync(garbage, "this is not a database");

        var foreign = Path.Combine(dir, "foreign.db");                              // a valid SQLite file that is not ours
        using (var c = new SqliteConnection($"Data Source={foreign};Pooling=False"))
        {
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "CREATE TABLE Other (Id INTEGER);";
            cmd.ExecuteNonQuery();
        }

        await using var s = t.Scope();
        var svc = s.Svc<IBackupService>();
        Fx.Fails(await svc.RestoreAsync(Path.Combine(dir, "missing.db")), ErrorCodes.FileMissing);
        Fx.Fails(await svc.RestoreAsync(garbage), ErrorCodes.BackupInvalid);
        Fx.Fails(await svc.RestoreAsync(foreign), ErrorCodes.BackupInvalid);
        Fx.Fails(await svc.VerifyBackupFileAsync(garbage), ErrorCodes.BackupInvalid);

        Assert.Equal(1, await LiveStudentsAsync(t));
        Assert.Empty(await s.Svc<AppDbContext>().BackupHistory.ToListAsync());     // refused before any safety copy was needed
    }

    [Fact]
    public async Task Destination_MustNotBeTheDatabaseOrProgramFolder_ButAnotherFolderWorks()
    {
        await using var t = await TestDb.CreateAsync();
        await SeedAsync(t);
        await using var s = t.Scope();
        var svc = s.Svc<IBackupService>();

        Fx.Fails(await svc.CreateBackupAsync(t.Paths.Database), ErrorCodes.BackupDestinationInvalid);
        var insideProgram = Path.Combine(AppContext.BaseDirectory, "sms-backup-test-" + Guid.NewGuid().ToString("N"));
        Fx.Fails(await svc.CreateBackupAsync(insideProgram), ErrorCodes.BackupDestinationInvalid);
        Assert.False(Directory.Exists(insideProgram));                              // refused before anything was created

        var other = Path.Combine(Path.GetTempPath(), "sms-it-usb-" + Guid.NewGuid().ToString("N"));
        try
        {
            var info = Fx.Ok(await svc.CreateBackupAsync(other));
            Assert.Equal(other, Path.GetDirectoryName(info.FilePath));
        }
        finally { if (Directory.Exists(other)) Directory.Delete(other, true); }
    }

    [Fact]
    public async Task Settings_RoundTrip_AreClamped_AndValidateTheDestination()
    {
        await using var t = await TestDb.CreateAsync();
        await SeedAsync(t);
        await using var s = t.Scope();
        var svc = s.Svc<IBackupService>();

        Fx.Ok(await svc.SaveSettingsAsync(new BackupSettings(true, 1000, 0, "")));
        var got = Fx.Ok(await svc.GetSettingsAsync());
        Assert.Equal((true, 168, 1, ""), (got.AutoEnabled, got.IntervalHours, got.KeepAutomatic, got.Destination));

        Fx.Fails(await svc.SaveSettingsAsync(new BackupSettings(true, 24, 14, t.Paths.Database)), ErrorCodes.BackupDestinationInvalid);
        Assert.Equal(168, Fx.Ok(await svc.GetSettingsAsync()).IntervalHours);       // the refused save changed nothing
    }

    [Fact]
    public async Task Automatic_RunsWhenDue_SkipsWhenNot_AndKeepsOnlyTheNewest()
    {
        await using var t = await TestDb.CreateAsync();
        await SeedAsync(t);
        await using var s = t.Scope();
        var svc = s.Svc<IBackupService>();
        Fx.Ok(await svc.SaveSettingsAsync(new BackupSettings(true, 24, 2, "")));

        var first = Fx.Ok(await svc.RunAutomaticIfDueAsync());
        Assert.NotNull(first);
        Assert.Equal(BackupKind.Automatic, first!.Kind);
        Assert.Null(Fx.Ok(await svc.RunAutomaticIfDueAsync()));                     // just done: not due

        t.Clock.Advance(TimeSpan.FromHours(25));
        var second = Fx.Ok(await svc.RunAutomaticIfDueAsync());
        Assert.NotNull(second);
        t.Clock.Advance(TimeSpan.FromHours(25));
        var third = Fx.Ok(await svc.RunAutomaticIfDueAsync());
        Assert.NotNull(third);

        var kept = (await s.Svc<AppDbContext>().BackupHistory.Where(h => h.Kind == BackupKind.Automatic).ToListAsync());
        Assert.Equal(2, kept.Count);                                                // keep limit = 2
        Assert.False(File.Exists(first.FilePath));                                  // the oldest file was removed
        Assert.True(File.Exists(second!.FilePath));
        Assert.True(File.Exists(third!.FilePath));

        Fx.Ok(await svc.SaveSettingsAsync(new BackupSettings(false, 24, 2, "")));
        t.Clock.Advance(TimeSpan.FromHours(48));
        Assert.Null(Fx.Ok(await svc.RunAutomaticIfDueAsync()));                     // disabled
    }

    [Fact]
    public async Task Permissions_ViewListsOnly_CreateDoesNotRestore_OnlyManageSettingsRestores()
    {
        await using var t = await TestDb.CreateAsync();
        await SeedAsync(t);
        BackupInfo info;
        await using (var s0 = t.Scope()) info = Fx.Ok(await s0.Svc<IBackupService>().CreateBackupAsync());

        t.SignIn("Backup.View");
        await using (var s = t.Scope())
        {
            var svc = s.Svc<IBackupService>();
            Assert.Single(Fx.Ok(await svc.GetHistoryAsync()));
            Fx.Ok(await svc.GetSettingsAsync());
            Fx.Fails(await svc.CreateBackupAsync(), ErrorCodes.Forbidden);
            Fx.Fails(await svc.RestoreAsync(info.FilePath), ErrorCodes.Forbidden);
            Fx.Fails(await svc.SaveSettingsAsync(new BackupSettings(true, 24, 14, "")), ErrorCodes.Forbidden);
        }

        t.SignIn("Backup.View", "Backup.Create");
        await using (var s = t.Scope())
        {
            Fx.Ok(await s.Svc<IBackupService>().CreateBackupAsync());
            Fx.Fails(await s.Svc<IBackupService>().RestoreAsync(info.FilePath), ErrorCodes.Forbidden);
        }

        t.SignIn();
        await using (var s = t.Scope()) Fx.Fails(await s.Svc<IBackupService>().GetHistoryAsync(), ErrorCodes.Forbidden);
    }
}
