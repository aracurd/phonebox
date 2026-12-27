using System.Security.Cryptography;
using Microsoft.Data.Sqlite;
using PhoneBox.Agent;
using Xunit;

public sealed class CopilotDbTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "pb-copilot-db-" + Guid.NewGuid());
    private string PathName => Path.Combine(_dir, "test.db");

    private string Create(string sql)
    {
        Directory.CreateDirectory(_dir);
        using var conn = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = PathName, Pooling = false }.ToString());
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
        return PathName;
    }

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
    }

    [Fact]
    public void MissingDatabaseOrTablesReturnsEmpty()
    {
        Assert.Empty(CopilotDb.ReadApp(PathName, true));
        Assert.Empty(CopilotDb.ReadStore(PathName, true));
        Create("CREATE TABLE unrelated (id TEXT);");
        Assert.Empty(CopilotDb.ReadApp(PathName, true));
        Assert.Empty(CopilotDb.ReadStore(PathName, true));
    }

    [Fact]
    public void ReadsAppSessionWithStatusProjectContextAndAccount()
    {
        Create("""
            CREATE TABLE sessions (id TEXT, title TEXT, created_at TEXT, updated_at TEXT, model TEXT, is_running INTEGER,
                total_input_tokens INTEGER, total_output_tokens INTEGER, context_current_tokens INTEGER,
                context_input_token_limit INTEGER, execution_location TEXT, archived_at TEXT);
            INSERT INTO sessions VALUES ('s1', 'Title', '2026-01-01T00:00:00Z', '2026-01-01T01:00:00+01:00',
                'model-1', 1, 21, 12, 400, 1000, '{"kind":"remote","host_id":"wsl:Debian"}', NULL);
            CREATE TABLE workspaces (session_id TEXT, project_id TEXT, name TEXT, source_path TEXT);
            INSERT INTO workspaces VALUES ('s1', 'p1', 'Workspace', '/work/repo');
            CREATE TABLE projects (id TEXT, name TEXT, main_repo_path TEXT);
            INSERT INTO projects VALUES ('p1', 'Project', '/work/repo');
            CREATE TABLE activity_items (session_id TEXT, activity_type TEXT, created_at TEXT);
            INSERT INTO activity_items VALUES ('s1', 'agent_idle', '2026-01-01T00:01:00Z'),
                ('s1', 'agent_asking', '2026-01-01T00:02:00Z');
            """);
        var s = Assert.Single(CopilotDb.ReadApp(PathName, true));
        Assert.Equal("s1", s.Id);
        Assert.Equal("Title", s.Title);
        Assert.Equal("/work/repo", s.Cwd);
        Assert.Equal("Project", s.Project);
        Assert.Equal("Workspace", s.WorkspaceName);
        Assert.Equal("model-1", s.Model);
        Assert.Equal(1767225600000L, s.CreatedAtMs);
        Assert.Equal(1767225600000L, s.UpdatedAtMs);
        Assert.True(s.IsRunning);
        Assert.Equal("agent_asking", s.LastActivity);
        Assert.Equal(1767225720000L, s.LastActivityAtMs);
        Assert.Equal(21, s.InputTokens);
        Assert.Equal(12, s.OutputTokens);
        Assert.Equal(400, s.ContextTokens);
        Assert.Equal(1000, s.ContextLimit);
        Assert.False(s.Archived);
    }

    [Fact]
    public void PreviewColumnAbsentStillReadsActivity()
    {
        Create("""
            CREATE TABLE sessions (id TEXT);
            INSERT INTO sessions VALUES ('s');
            CREATE TABLE activity_items (session_id TEXT, activity_type TEXT, created_at TEXT);
            INSERT INTO activity_items VALUES ('s', 'agent_asking', '2026-01-01T00:00:00Z');
            """);
        Assert.Equal("agent_asking", Assert.Single(CopilotDb.ReadApp(PathName, false)).LastActivity);
    }

    [Fact]
    public void ArchivedSessionsExcluded()
    {
        Create("CREATE TABLE sessions (id TEXT, archived_at TEXT); INSERT INTO sessions VALUES ('old', '2026-01-01'), ('new', NULL);");
        Assert.Equal("new", Assert.Single(CopilotDb.ReadApp(PathName, true)).Id);
        Assert.Equal("new", Assert.Single(CopilotDb.ReadStore(PathName, true)).Id);
    }

    [Fact]
    public void TitlesNullWhenNotShared()
    {
        Create("CREATE TABLE sessions (id TEXT, title TEXT, summary TEXT); INSERT INTO sessions VALUES ('s', 'private title', 'private summary');");
        Assert.Null(Assert.Single(CopilotDb.ReadApp(PathName, false)).Title);
        Assert.Null(Assert.Single(CopilotDb.ReadStore(PathName, false)).Title);
        Assert.Equal("private summary", Assert.Single(CopilotDb.ReadStore(PathName, true)).Title);
    }

    [Fact]
    public void StoreAggregatesUsageEvents()
    {
        Create("""
            CREATE TABLE sessions (id TEXT, cwd TEXT, summary TEXT, created_at TEXT, updated_at TEXT);
            INSERT INTO sessions VALUES ('s', '/repo', 'Summary', '2026-01-01T00:00:00Z', '2026-01-01T00:01:00Z');
            CREATE TABLE assistant_usage_events (session_id TEXT, model TEXT, input_tokens INTEGER, output_tokens INTEGER, total_nano_aiu INTEGER, created_at TEXT);
            INSERT INTO assistant_usage_events VALUES
                ('s', 'old', 10, 4, 1, '2026-01-01T00:02:00Z'),
                ('s', 'new', 20, 6, 2, '2026-01-01T00:03:00Z'),
                ('s', '', 3, NULL, 3, '2026-01-01T00:04:00Z'),
                ('other', 'wrong', 500, 500, 4, '2026-01-01T00:05:00Z');
            """);
        var s = Assert.Single(CopilotDb.ReadStore(PathName, true));
        Assert.Equal("Summary", s.Title);
        Assert.Equal("/repo", s.Cwd);
        Assert.Equal("new", s.Model);
        Assert.Equal(33, s.InputTokens);
        Assert.Equal(10, s.OutputTokens);
        Assert.Equal(1767225840000L, s.UpdatedAtMs);
    }

    [Fact]
    public void StoreWithoutUsageEventsStillReturnsSession()
    {
        Create("CREATE TABLE sessions (id TEXT, updated_at TEXT); INSERT INTO sessions VALUES ('s', '2026-01-01T00:01:00Z');");
        var s = Assert.Single(CopilotDb.ReadStore(PathName, false));
        Assert.Equal(1767225660000L, s.UpdatedAtMs);
        Assert.Null(s.Model);
        Assert.Null(s.InputTokens);
        Assert.Null(s.OutputTokens);
    }

    [Fact]
    public void MissingOptionalColumnsFallsBackWithoutThrowing()
    {
        Create("""
            CREATE TABLE sessions (id TEXT);
            INSERT INTO sessions VALUES ('s');
            CREATE TABLE workspaces (name TEXT);
            CREATE TABLE projects (name TEXT);
            CREATE TABLE activity_items (activity_type TEXT);
            CREATE TABLE assistant_usage_events (session_id TEXT);
            INSERT INTO assistant_usage_events VALUES ('s');
            """);
        foreach (var s in new[] { Assert.Single(CopilotDb.ReadApp(PathName, true)), Assert.Single(CopilotDb.ReadStore(PathName, true)) })
        {
            Assert.Equal("s", s.Id);
            Assert.Null(s.Title);
            Assert.Null(s.Model);
            Assert.Null(s.ContextTokens);
            Assert.Equal(0, s.CreatedAtMs);
            Assert.Equal(0, s.UpdatedAtMs);
        }
        using var conn = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = PathName, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
        conn.Open();
        Assert.True(CopilotDb.TableExists(conn, "sessions"));
        Assert.False(CopilotDb.TableExists(conn, "missing"));
        Assert.Contains("id", CopilotDb.Columns(conn, "sessions"));
        Assert.Empty(CopilotDb.Columns(conn, "missing"));
    }

    [Fact]
    public void LargeActivityHistoryIsReadWithoutPerSessionScans()
    {
        Create("""
            CREATE TABLE sessions (id TEXT);
            WITH RECURSIVE n(i) AS (VALUES(0) UNION ALL SELECT i+1 FROM n WHERE i<999)
              INSERT INTO sessions SELECT printf('s%d', i) FROM n;
            CREATE TABLE activity_items (session_id TEXT, activity_type TEXT, created_at TEXT);
            WITH RECURSIVE n(i) AS (VALUES(0) UNION ALL SELECT i+1 FROM n WHERE i<99999)
              INSERT INTO activity_items SELECT printf('s%d', i%1000), CASE WHEN i>=99000 THEN 'agent_asking' ELSE 'agent_idle' END,
                CASE WHEN i>=99000 THEN '2026-02-01T00:00:00Z' ELSE printf('2026-01-%02dT00:00:00Z', 1+i/10000) END FROM n;
            """);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var rows = CopilotDb.ReadApp(PathName, false);
        watch.Stop();
        Assert.Equal(1000, rows.Count);
        Assert.All(rows, row => Assert.Equal("agent_asking", row.LastActivity));
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), $"Activity read took {watch.Elapsed}");
    }

    [Fact]
    public void ReadOnlyOpenDoesNotModifyDatabase()
    {
        Create("CREATE TABLE sessions (id TEXT); INSERT INTO sessions VALUES ('s');");
        var hash = SHA256.HashData(File.ReadAllBytes(PathName));
        var modified = File.GetLastWriteTimeUtc(PathName);
        Assert.Single(CopilotDb.ReadApp(PathName, true));
        Assert.Single(CopilotDb.ReadStore(PathName, true));
        Assert.Equal(hash, SHA256.HashData(File.ReadAllBytes(PathName)));
        Assert.Equal(modified, File.GetLastWriteTimeUtc(PathName));
    }
}
