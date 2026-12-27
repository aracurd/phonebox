using System.Globalization;
using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Data.Sqlite;

namespace PhoneBox.Agent;

internal sealed record CopilotSessionData(string Id, string? Title, string? Cwd, string? Project, string? WorkspaceName, string? Model, long CreatedAtMs, long UpdatedAtMs, bool IsRunning, string? LastActivity, long? LastActivityAtMs, long? InputTokens, long? OutputTokens, long? ContextTokens, long? ContextLimit, bool Archived);

/// <param name="Changed">The source kept changing while it was copied, so no consistent snapshot was read; the
/// caller may keep showing what it read last.</param>
internal sealed record CopilotSourceRead(IReadOnlyList<CopilotSessionData> Rows, bool Available, bool Changed = false);

internal static class CopilotDb
{
    internal static IReadOnlyList<CopilotSessionData> ReadApp(string dbPath, bool includeTitle, bool includeArchived = false)
        => ReadDirect(dbPath, includeTitle, false, includeArchived, out _);

    internal static IReadOnlyList<CopilotSessionData> ReadStore(string dbPath, bool includeTitle)
        => ReadDirect(dbPath, includeTitle, true, false, out _);

    /// <summary>Reads the app database directly, or through a consistent snapshot if the file is a locked WAL database
    /// or sits in a WSL home (<paramref name="remote"/>, or a UNC path).</summary>
    internal static CopilotSourceRead ReadAppSource(string dbPath, string? tempRoot, bool includeTitle, bool remote = false)
    {
        if (!File.Exists(dbPath)) return new([], false);
        // SQLite's locks do not hold across the WSL share, so a database there is only read from a copy
        if (tempRoot is not null && (remote || IsUnc(dbPath))) return ReadSnapshotSource(dbPath, tempRoot, includeTitle, store: false, includeArchived: true, remote: true);
        var rows = ReadDirect(dbPath, includeTitle, false, true, out var ok);
        if (ok) return new(rows, true);
        if (tempRoot is null || !IsWal(dbPath)) return new([], false);
        return ReadSnapshotSource(dbPath, tempRoot, includeTitle, store: false, includeArchived: true, remote: false);
    }

    /// <summary>Reads a session-store database directly, or from a snapshot when it lives on a WSL share or is a locked WAL database.</summary>
    internal static CopilotSourceRead ReadStoreSource(string dbPath, string? tempRoot, bool includeTitle, bool remote = false)
    {
        if (!File.Exists(dbPath)) return new([], false);
        if (tempRoot is not null && (remote || IsUnc(dbPath))) return ReadSnapshotSource(dbPath, tempRoot, includeTitle, store: true, includeArchived: false, remote: true);
        var rows = ReadDirect(dbPath, includeTitle, true, false, out var ok);
        if (ok) return new(rows, true);
        if (tempRoot is not null && IsWal(dbPath)) return ReadSnapshotSource(dbPath, tempRoot, includeTitle, store: true, includeArchived: false, remote: false);
        return new([], false);
    }

    internal static IReadOnlyList<CopilotSessionData> ReadStoreSnapshot(string sourceDbPath, string tempRoot, bool includeTitle)
        => ReadSnapshotSource(sourceDbPath, tempRoot, includeTitle, store: true, includeArchived: false, remote: IsUnc(sourceDbPath)).Rows;

    private static CopilotSourceRead ReadSnapshotSource(string sourceDbPath, string tempRoot, bool includeTitle, bool store, bool includeArchived, bool remote)
    {
        var copy = Snapshot(sourceDbPath, tempRoot, remote, out var changed);
        if (copy is null) return new([], false, changed);
        try
        {
            using var conn = new SqliteConnection(ConnectionString(copy, SqliteOpenMode.ReadWrite));
            conn.Open();
            using (var readOnly = conn.CreateCommand())
            {
                readOnly.CommandText = "PRAGMA query_only = 1";
                readOnly.ExecuteNonQuery();
            }
            var rows = ReadConnection(conn, includeTitle, store, includeArchived, out var ok);
            return new(ok ? rows : [], ok);
        }
        catch (Exception e) when (e is SqliteException or IOException or UnauthorizedAccessException) { return new([], false); }
        finally { DeleteSnapshot(Path.GetDirectoryName(copy)!); }
    }

    internal static string? Snapshot(string sourceDbPath, string tempRoot) => Snapshot(sourceDbPath, tempRoot, IsUnc(sourceDbPath), out _);

    /// <summary>
    /// Copies a database to an owner-only temporary folder. A reachable local database is copied with SQLite's online
    /// backup, which gives a transactionally consistent view. A database in a WSL home (<paramref name="remote"/>) skips
    /// the backup: SQLite cannot lock across the share, so the attempt would only wait out its busy timeout. It, and a
    /// local WAL database the backup cannot open, is copied whole with its sidecars, and the copy is used only when the
    /// source files stayed unchanged during it (<paramref name="changed"/> says when they did not). A remote database
    /// gets one pass per read, so a file that keeps changing costs one copy per refresh round rather than three.
    /// </summary>
    /// <param name="afterCopy">Tests: runs after each raw copy pass, before the source is checked for changes.</param>
    /// <param name="backup">Tests: false goes straight to the raw copy, as a locked local WAL database does.</param>
    internal static string? Snapshot(string sourceDbPath, string tempRoot, bool remote, out bool changed, Action? afterCopy = null, bool backup = true)
    {
        changed = false;
        string? directory = null;
        try
        {
            if (!File.Exists(sourceDbPath)) return null;
            Directory.CreateDirectory(tempRoot);
            directory = Path.Combine(tempRoot, "pb-copilot-" + Guid.NewGuid().ToString("N"));
            CreatePrivateDirectory(directory);
            var copy = Path.Combine(directory, Path.GetFileName(sourceDbPath));
            if (!remote && backup && TrySqliteBackup(sourceDbPath, copy)) return copy;
            if (!remote && !IsWal(sourceDbPath)) { DeleteSnapshot(directory); return null; }
            var attempts = remote ? 1 : 3;
            for (var attempt = 0; attempt < attempts; attempt++)
            {
                DeleteCopiedFiles(copy);
                var before = FileStamps(sourceDbPath);
                CopySnapshotFile(sourceDbPath, copy);
                foreach (var suffix in new[] { "-wal", "-shm" })
                    if (File.Exists(sourceDbPath + suffix)) CopySnapshotFile(sourceDbPath + suffix, copy + suffix);
                afterCopy?.Invoke();
                if (FileStamps(sourceDbPath) == before) return copy;
            }
            // every pass saw the source change under it: the copy may mix two states, so it is not read
            changed = true;
            DeleteSnapshot(directory);
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or SqliteException)
        {
            if (directory is not null) DeleteSnapshot(directory);
            return null;
        }
    }

    /// <summary>Creates the snapshot folder so only the current user can open it: 0700 on Unix, and on Windows an ACL
    /// that grants the owner alone and is inherited by everything in it, SQLite's own journal files included.</summary>
    private static void CreatePrivateDirectory(string directory)
    {
        if (!OperatingSystem.IsWindows())
        {
            Directory.CreateDirectory(directory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            return;
        }
        using var identity = WindowsIdentity.GetCurrent();
        var owner = identity.User ?? throw new UnauthorizedAccessException();
        var acl = new DirectorySecurity();
        acl.SetOwner(owner);
        acl.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        acl.AddAccessRule(new FileSystemAccessRule(owner, FileSystemRights.FullControl,
            InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
        new DirectoryInfo(directory).Create(acl);
    }

    private static bool TrySqliteBackup(string source, string destination)
    {
        try
        {
            using var src = new SqliteConnection(ConnectionString(source, SqliteOpenMode.ReadOnly));
            src.Open();
            using (AppPaths.CreateNewPrivate(destination)) { }
            using var dst = new SqliteConnection(ConnectionString(destination, SqliteOpenMode.ReadWrite));
            dst.Open();
            src.BackupDatabase(dst);
            return true;
        }
        catch (Exception e) when (e is SqliteException or IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            try { if (File.Exists(destination)) File.Delete(destination); }
            catch (Exception inner) when (inner is IOException or UnauthorizedAccessException) { }
            return false;
        }
    }

    private static void CopySnapshotFile(string source, string destination)
    {
        using var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var output = AppPaths.CreateNewPrivate(destination);
        input.CopyTo(output);
    }

    private static string FileStamps(string sourceDbPath)
    {
        static string One(string path)
        {
            if (!File.Exists(path)) return "-";
            var info = new FileInfo(path);
            return $"{info.Length}:{info.LastWriteTimeUtc.Ticks}";
        }
        return One(sourceDbPath) + "|" + One(sourceDbPath + "-wal") + "|" + One(sourceDbPath + "-shm");
    }

    private static void DeleteCopiedFiles(string copy)
    {
        foreach (var path in new[] { copy, copy + "-wal", copy + "-shm" })
        {
            try { if (File.Exists(path)) File.Delete(path); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    private static bool IsWal(string sourceDbPath)
    {
        try
        {
            using var input = new FileStream(sourceDbPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var header = new byte[20];
            return input.Read(header, 0, header.Length) == header.Length && header[18] == 2 && header[19] == 2;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    private static bool IsUnc(string path) =>
        path.StartsWith(@"\\", StringComparison.Ordinal) || path.StartsWith("//", StringComparison.Ordinal);

    private static void DeleteSnapshot(string directory)
    {
        try { Directory.Delete(directory, true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    internal static IReadOnlyList<WslHomes.Entry> RunningForCopilot(Func<IReadOnlyList<WslHomes.Entry>> running) =>
        running().Where(entry => !string.IsNullOrWhiteSpace(entry.Home))
            .DistinctBy(entry => entry.Distro, StringComparer.OrdinalIgnoreCase).Take(8).ToArray();

    internal static bool TableExists(SqliteConnection conn, string table)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT 1 FROM sqlite_master WHERE type='table' AND name=$table LIMIT 1";
        cmd.Parameters.AddWithValue("$table", table);
        return cmd.ExecuteScalar() is not null;
    }

    internal static IReadOnlySet<string> Columns(SqliteConnection conn, string table)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT name FROM pragma_table_info($table)";
        cmd.Parameters.AddWithValue("$table", table);
        using var reader = cmd.ExecuteReader();
        var columns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        while (reader.Read()) columns.Add(reader.GetString(0));
        return columns;
    }

    private static string ConnectionString(string path, SqliteOpenMode mode) => new SqliteConnectionStringBuilder
    {
        DataSource = path, Mode = mode,
        Cache = mode == SqliteOpenMode.ReadOnly ? SqliteCacheMode.Private : SqliteCacheMode.Default,
        Pooling = false, DefaultTimeout = 2,
    }.ToString();

    private static IReadOnlyList<CopilotSessionData> ReadDirect(string path, bool includeTitle, bool store, bool includeArchived, out bool ok)
    {
        ok = false;
        if (!File.Exists(path)) return [];
        try
        {
            using var conn = new SqliteConnection(ConnectionString(path, SqliteOpenMode.ReadOnly));
            conn.Open();
            using (var readOnly = conn.CreateCommand())
            {
                readOnly.CommandText = "PRAGMA query_only = 1";
                readOnly.ExecuteNonQuery();
            }
            return ReadConnection(conn, includeTitle, store, includeArchived, out ok);
        }
        catch (Exception e) when (e is SqliteException or IOException or UnauthorizedAccessException) { return []; }
    }

    private static IReadOnlyList<CopilotSessionData> ReadConnection(SqliteConnection conn, bool includeTitle, bool store, bool includeArchived, out bool ok)
    {
        ok = false;
        if (!TableExists(conn, "sessions")) return [];
        var sessions = Columns(conn, "sessions");
        if (!sessions.Contains("id")) return [];
        string Session(string name) => sessions.Contains(name) ? $"s.\"{name}\"" : "NULL";
        var workspace = !store && TableExists(conn, "workspaces") ? Columns(conn, "workspaces") : new HashSet<string>();
        var projects = !store && TableExists(conn, "projects") ? Columns(conn, "projects") : new HashSet<string>();
        var activity = !store && TableExists(conn, "activity_items") ? Columns(conn, "activity_items") : new HashSet<string>();
        var usage = store && TableExists(conn, "assistant_usage_events") ? Columns(conn, "assistant_usage_events") : new HashSet<string>();

        string Workspace(string expression) => workspace.Contains("session_id")
            ? $"(SELECT {expression} FROM workspaces w WHERE w.session_id=s.id LIMIT 1)" : "NULL";
        var workspaceName = workspace.Contains("name") ? Workspace("w.name") : "NULL";
        var workspacePath = workspace.Contains("source_path") ? Workspace("w.source_path") : "NULL";
        var projectJoin = workspace.Contains("project_id") && projects.Contains("id");
        string Project(string column) => projectJoin && projects.Contains(column)
            ? Workspace($"(SELECT p.\"{column}\" FROM projects p WHERE p.id=w.project_id LIMIT 1)") : "NULL";
        var hasActivity = activity.Contains("session_id") && (activity.Contains("activity_type") || activity.Contains("created_at"));
        string Activity(string column) => hasActivity && activity.Contains(column) ? $"a.\"{column}\"" : "NULL";
        string UsageSum(string column) => usage.Contains("session_id") && usage.Contains(column)
            ? $"(SELECT SUM(u.\"{column}\") FROM assistant_usage_events u WHERE u.session_id=s.id)" : "NULL";
        var usageModel = usage.Contains("session_id") && usage.Contains("model")
            ? "(SELECT u.model FROM assistant_usage_events u WHERE u.session_id=s.id AND u.model IS NOT NULL AND trim(u.model) <> ''" +
              (usage.Contains("created_at") ? " ORDER BY julianday(u.created_at) DESC" : "") + " LIMIT 1)" : "NULL";
        var usageTime = usage.Contains("session_id") && usage.Contains("created_at")
            ? "(SELECT u.created_at FROM assistant_usage_events u WHERE u.session_id=s.id ORDER BY julianday(u.created_at) DESC LIMIT 1)" : "NULL";
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"""
            {(hasActivity ? $"WITH latest_activity AS (SELECT session_id, {(activity.Contains("activity_type") ? "activity_type" : "NULL AS activity_type")}, {(activity.Contains("created_at") ? "created_at" : "NULL AS created_at")}, ROW_NUMBER() OVER (PARTITION BY session_id ORDER BY {(activity.Contains("created_at") ? "julianday(created_at) DESC" : "1")}) AS rn FROM activity_items)" : "")}
            SELECT s.id, {(includeTitle ? Session(store ? "summary" : "title") : "NULL")},
                COALESCE({Session("cwd")}, {workspacePath}, {Project("main_repo_path")}),
                {Project("name")}, {workspaceName}, {(store ? usageModel : Session("model"))},
                {Session("created_at")}, {Session("updated_at")}, {Session("is_running")},
                {Activity("activity_type")}, {Activity("created_at")},
                {(store ? UsageSum("input_tokens") : Session("total_input_tokens"))},
                {(store ? UsageSum("output_tokens") : Session("total_output_tokens"))},
                {Session("context_current_tokens")}, {Session("context_input_token_limit")},
                {(store ? usageTime : "NULL")}, ({Session("archived_at")} IS NOT NULL)
            FROM sessions s {(hasActivity ? "LEFT JOIN latest_activity a ON a.session_id=s.id AND a.rn=1" : "")} {(!includeArchived && sessions.Contains("archived_at") ? "WHERE s.archived_at IS NULL" : "")}
            """;
        using var r = cmd.ExecuteReader();
        var rows = new List<CopilotSessionData>();
        while (r.Read())
        {
            if (Text(r, 0) is not { Length: > 0 } id) continue;
            var updated = Time(Text(r, 7)) ?? 0;
            if (Time(Text(r, 15)) is { } usageUpdated) updated = Math.Max(updated, usageUpdated);
            rows.Add(new CopilotSessionData(id, Text(r, 1), Text(r, 2), Text(r, 3), Text(r, 4), Text(r, 5),
                Time(Text(r, 6)) ?? 0, updated, Number(r, 8) == 1, Text(r, 9), Time(Text(r, 10)),
                Number(r, 11), Number(r, 12), Number(r, 13), Number(r, 14), Number(r, 16) == 1));
        }
        ok = true;
        return rows;
    }

    private static string? Text(SqliteDataReader reader, int ordinal) => reader.IsDBNull(ordinal) ? null : reader.GetValue(ordinal).ToString();
    private static long? Number(SqliteDataReader reader, int ordinal) => reader.IsDBNull(ordinal) ? null
        : long.TryParse(reader.GetValue(ordinal).ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : null;
    private static long? Time(string? value) => DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var date)
        ? date.ToUnixTimeMilliseconds() : null;
}
