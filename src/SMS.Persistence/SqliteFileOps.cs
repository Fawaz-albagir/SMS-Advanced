using System.Security.Cryptography;
using Microsoft.Data.Sqlite;

namespace SMS.Persistence;

/// <summary>File-level SQLite helpers used for safety copies, backup and restore. All use the SQLite online backup API, never a raw file copy, so a database in WAL mode is copied consistently.</summary>
public static class SqliteFileOps
{
    /// <summary>Copies the database <paramref name="source"/> into a new file <paramref name="destination"/> (replacing it if present).</summary>
    public static void Backup(string source, string destination)
    {
        if (File.Exists(destination)) File.Delete(destination);
        using var from = new SqliteConnection(PersistenceServiceCollectionExtensions.BuildConnectionString(source));
        using var to = new SqliteConnection(PersistenceServiceCollectionExtensions.BuildConnectionString(destination));
        from.Open();
        to.Open();
        from.BackupDatabase(to);
        MakeSingleFile(to);
    }

    /// <summary>
    /// Snapshots an already-open connection (a file or an in-memory database) into <paramref name="destination"/>. This is what backups use,
    /// so the copy is always of the database the application is actually connected to.
    /// </summary>
    public static void BackupFrom(SqliteConnection source, string destination)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(destination));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        if (File.Exists(destination)) File.Delete(destination);
        using var to = new SqliteConnection(PersistenceServiceCollectionExtensions.BuildConnectionString(destination));
        to.Open();
        source.BackupDatabase(to);
        MakeSingleFile(to);
    }

    /// <summary>
    /// Overwrites the database behind <paramref name="live"/> with a backup file. SQLite performs the copy atomically:
    /// if it fails part-way the live database is left exactly as it was.
    /// </summary>
    public static void RestoreInto(string backupFile, SqliteConnection live)
    {
        using var from = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = backupFile, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
        from.Open();
        from.BackupDatabase(live);
    }

    /// <summary>A backup of a WAL-mode database would itself be flagged WAL and leave -wal/-shm files beside it; switch it to a self-contained single file.</summary>
    private static void MakeSingleFile(SqliteConnection c)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = "PRAGMA journal_mode=DELETE;";
        cmd.ExecuteNonQuery();
    }

    /// <summary>Migration ids recorded in a backup file; empty when it has no migration history.</summary>
    public static IReadOnlyList<string> AppliedMigrations(string file)
    {
        using var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = file, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
        c.Open();
        var has = Convert.ToInt64(Scalar(c, "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='__EFMigrationsHistory';"));
        if (has == 0) return Array.Empty<string>();
        var list = new List<string>();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT \"MigrationId\" FROM \"__EFMigrationsHistory\";";
        using var r = cmd.ExecuteReader();
        while (r.Read()) list.Add(r.GetString(0));
        return list;
    }

    /// <summary>Overwrites the live database with the contents of a backup file.</summary>
    public static void Restore(string backupFile, string liveDatabase)
    {
        using var from = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = backupFile, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
        using var to = new SqliteConnection(PersistenceServiceCollectionExtensions.BuildConnectionString(liveDatabase));
        from.Open();
        to.Open();
        from.BackupDatabase(to);
    }

    /// <summary>Runs SQLite integrity and foreign-key checks on a file and confirms it is a School Management System database.</summary>
    public static (bool Ok, bool IsOurs, string Detail) Inspect(string file)
    {
        try
        {
            using var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = file, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
            c.Open();
            return Inspect(c);
        }
        catch (SqliteException ex)
        {
            return (false, false, ex.Message);   // not a database at all, or unreadable
        }
    }

    /// <summary>The same checks on an open connection (used to verify the live database right after a restore).</summary>
    public static (bool Ok, bool IsOurs, string Detail) Inspect(SqliteConnection c)
    {
        try
        {
            var integrity = Scalar(c, "PRAGMA integrity_check;");
            if (!string.Equals(integrity, "ok", StringComparison.OrdinalIgnoreCase)) return (false, true, integrity ?? "integrity_check failed");
            var ours = Scalar(c, "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name IN ('SystemSettings','Students','AuditLogs');") == "3";
            if (!ours) return (true, false, "not a School Management System database");
            using var fk = c.CreateCommand();
            fk.CommandText = "PRAGMA foreign_key_check;";
            using var r = fk.ExecuteReader();
            return r.Read() ? (false, true, "foreign key violations") : (true, true, "ok");
        }
        catch (SqliteException ex)
        {
            return (false, false, ex.Message);   // not a database at all, or unreadable
        }
    }

    public static string Sha256Hex(string file)
    {
        using var s = File.OpenRead(file);
        return Convert.ToHexString(SHA256.HashData(s)).ToLowerInvariant();
    }

    private static string? Scalar(SqliteConnection c, string sql)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        return Convert.ToString(cmd.ExecuteScalar());
    }
}
