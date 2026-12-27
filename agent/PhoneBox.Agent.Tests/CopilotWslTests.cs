using System.Security.Cryptography;
using Microsoft.Data.Sqlite;
using PhoneBox.Agent;
using Xunit;

public sealed class CopilotWslTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "pb-copilot-wsl-" + Guid.NewGuid());
    private string DbPath => Path.Combine(_dir, "source.db");
    private string TempRoot => Path.Combine(_dir, "snapshots");

    private SqliteConnection OpenSource(string sql)
    {
        Directory.CreateDirectory(_dir);
        var conn = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = DbPath, Pooling = false }.ToString());
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
        return conn;
    }

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
    }

    [Fact]
    public void SnapshotReadsUncheckpointedWalRowsAndDeletesCopy()
    {
        using var source = OpenSource("PRAGMA journal_mode=WAL; PRAGMA wal_autocheckpoint=0; CREATE TABLE sessions (id TEXT, summary TEXT); INSERT INTO sessions VALUES ('wal', 'private');");
        using var writer = new FileStream(DbPath, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete);
        Assert.True(File.Exists(DbPath + "-wal"));
        var row = Assert.Single(CopilotDb.ReadStoreSnapshot(DbPath, TempRoot, true));
        Assert.Equal("wal", row.Id);
        Assert.Equal("private", row.Title);
        Assert.Empty(Directory.GetDirectories(TempRoot));
        Assert.Null(Assert.Single(CopilotDb.ReadStoreSnapshot(DbPath, TempRoot, false)).Title);
        Assert.Empty(Directory.GetDirectories(TempRoot));
    }

    [Fact]
    public void SnapshotDirectoryIsOwnerOnlyEvenWhenSourceFileIsReadable()
    {
        if (OperatingSystem.IsWindows()) return;
        using (OpenSource("CREATE TABLE sessions (id TEXT);")) { }
        File.SetUnixFileMode(DbPath, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead);
        var copy = CopilotDb.Snapshot(DbPath, TempRoot);
        Assert.NotNull(copy);
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(Path.GetDirectoryName(copy)!));
        Assert.Equal((UnixFileMode)0, File.GetUnixFileMode(copy!) & (UnixFileMode.GroupRead | UnixFileMode.OtherRead));
    }

    [Fact]
    public void SourceDatabaseBytesUnchangedBySnapshot()
    {
        using var source = OpenSource("PRAGMA journal_mode=WAL; PRAGMA wal_autocheckpoint=0; CREATE TABLE sessions (id TEXT); INSERT INTO sessions VALUES ('wal');");
        // A read-only WAL reader updates SQLite's ephemeral -shm shared-memory index; the database and WAL bytes stay untouched.
        var paths = new[] { DbPath, DbPath + "-wal" };
        static byte[] Hash(string path)
        {
            using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return SHA256.HashData(input);
        }
        var hashes = paths.Select(Hash).ToArray();
        Assert.Single(CopilotDb.ReadStoreSnapshot(DbPath, TempRoot, false));
        for (var i = 0; i < paths.Length; i++) Assert.True(hashes[i].SequenceEqual(Hash(paths[i])), $"snapshot changed source file {paths[i]}");
    }

    [Fact]
    public void MissingWalAndShmFilesStillSnapshot()
    {
        using (OpenSource("CREATE TABLE sessions (id TEXT); INSERT INTO sessions VALUES ('standalone');")) { }
        Assert.False(File.Exists(DbPath + "-wal"));
        Assert.False(File.Exists(DbPath + "-shm"));
        var copy = CopilotDb.Snapshot(DbPath, TempRoot);
        Assert.NotNull(copy);
        Assert.NotEqual(DbPath, copy);
        Assert.True(File.Exists(copy));
        Assert.Equal("standalone", Assert.Single(CopilotDb.ReadStore(copy, false)).Id);
        Assert.Equal("standalone", Assert.Single(CopilotDb.ReadStoreSnapshot(DbPath, TempRoot, false)).Id);
    }

    [Fact]
    public void LockedRollbackDatabaseIsNotCopied()
    {
        using var source = OpenSource("CREATE TABLE sessions (id TEXT); INSERT INTO sessions VALUES ('committed'); BEGIN EXCLUSIVE;");
        Assert.Empty(CopilotDb.ReadStore(DbPath, false));
        Assert.Null(CopilotDb.Snapshot(DbPath, TempRoot));
        Assert.Empty(CopilotDb.ReadStoreSnapshot(DbPath, TempRoot, false));
        Assert.Empty(Directory.GetDirectories(TempRoot));
    }

    [Fact]
    public void SnapshotFailureReturnsEmptyAndCleansUp()
    {
        Directory.CreateDirectory(_dir);
        Assert.Null(CopilotDb.Snapshot(DbPath, TempRoot));
        File.WriteAllText(DbPath, "not a database");
        Assert.Empty(CopilotDb.ReadStoreSnapshot(DbPath, TempRoot, false));
        Assert.Empty(Directory.GetDirectories(TempRoot));
    }

    [Fact]
    public void RunningForCopilotOnlyKeepsGivenRunningDistros()
    {
        var debian = new WslHomes.Entry("Debian", "root", "home");
        var entries = new[] { debian, new WslHomes.Entry("debian", "other", "other"), new WslHomes.Entry("Ubuntu", "root", " ") };
        Assert.Equal(debian, Assert.Single(CopilotDb.RunningForCopilot(() => entries)));
        Assert.Equal(3, entries.Length);
    }

    [Fact]
    public void RunningForCopilotCapsAtEightDistros()
    {
        var entries = Enumerable.Range(0, 10).Select(i => new WslHomes.Entry($"d{i}", "root", "home")).ToArray();
        var result = CopilotDb.RunningForCopilot(() => entries);
        Assert.Equal(entries.Take(8), result);
        Assert.Equal(10, entries.Length);
    }

    [Fact]
    public void RemoteSnapshotSkipsTheBackupAndCopiesOnce()
    {
        using (OpenSource("CREATE TABLE sessions (id TEXT); INSERT INTO sessions VALUES ('remote');")) { }
        var passes = 0;
        // a rollback-journal database is never raw-copied locally, so a copy here proves the backup was not used
        var copy = CopilotDb.Snapshot(DbPath, TempRoot, remote: true, out var changed, () => passes++);
        Assert.NotNull(copy);
        Assert.False(changed);
        Assert.Equal(1, passes);
        Assert.Equal("remote", Assert.Single(CopilotDb.ReadStore(copy!, false)).Id);
        Assert.Equal("remote", Assert.Single(CopilotDb.ReadStoreSource(DbPath, TempRoot, false, remote: true).Rows).Id);
    }

    [Fact]
    public void SnapshotOfSourceThatChangesDuringEveryCopyIsRejected()
    {
        using var source = OpenSource("PRAGMA journal_mode=WAL; CREATE TABLE sessions (id TEXT); INSERT INTO sessions VALUES ('wal');");
        var passes = 0;
        void Touch()
        {
            passes++;
            File.SetLastWriteTimeUtc(DbPath, DateTime.UtcNow.AddMinutes(passes));
        }
        Assert.Null(CopilotDb.Snapshot(DbPath, TempRoot, remote: true, out var changed, Touch));
        Assert.True(changed);
        Assert.Equal(1, passes);
        Assert.Empty(Directory.GetDirectories(TempRoot));
    }

    [Fact]
    public void LocalRawCopyRetriesAndIsRejectedOnlyWhenTheLastPassChanged()
    {
        using var source = OpenSource("PRAGMA journal_mode=WAL; PRAGMA wal_autocheckpoint=0; CREATE TABLE sessions (id TEXT); INSERT INTO sessions VALUES ('wal');");
        var passes = 0;
        void TouchFirstTwo()
        {
            if (++passes <= 2) File.SetLastWriteTimeUtc(DbPath, DateTime.UtcNow.AddMinutes(passes));
        }
        var copy = CopilotDb.Snapshot(DbPath, TempRoot, remote: false, out var changed, TouchFirstTwo, backup: false);
        Assert.NotNull(copy);
        Assert.False(changed);
        Assert.Equal(3, passes);
        Assert.Equal("wal", Assert.Single(CopilotDb.ReadStore(copy!, false)).Id);
        Directory.Delete(Path.GetDirectoryName(copy)!, true);

        passes = 0;
        void TouchAll() => File.SetLastWriteTimeUtc(DbPath, DateTime.UtcNow.AddMinutes(10 + ++passes));
        Assert.Null(CopilotDb.Snapshot(DbPath, TempRoot, remote: false, out changed, TouchAll, backup: false));
        Assert.True(changed);
        Assert.Equal(3, passes);
        Assert.Empty(Directory.GetDirectories(TempRoot));
    }

    [Fact]
    public void SnapshotDirectoryIsOwnerOnlyOnWindows()
    {
        if (!OperatingSystem.IsWindows()) return;
        using (OpenSource("CREATE TABLE sessions (id TEXT);")) { }
        var copy = CopilotDb.Snapshot(DbPath, TempRoot);
        Assert.NotNull(copy);
        var acl = new DirectoryInfo(Path.GetDirectoryName(copy)!).GetAccessControl();
        Assert.True(acl.AreAccessRulesProtected);
        using var identity = System.Security.Principal.WindowsIdentity.GetCurrent();
        var rules = acl.GetAccessRules(true, true, typeof(System.Security.Principal.SecurityIdentifier))
            .Cast<System.Security.AccessControl.FileSystemAccessRule>().ToArray();
        Assert.NotEmpty(rules);
        foreach (var rule in rules) Assert.Equal(identity.User, rule.IdentityReference);
    }
}
