using System.Text;
using System.Text.Json;
using PhoneBox.Agent;
using Xunit;

/// <summary>FR-10, narrowed: the newest <c>context-usage</c> record's token count rides on a
/// WorkBuddy session row as <see cref="AgentSession.LastInputTokens"/>, gated by Show usage.
/// There is no window size, percentage, warning or category to check — only that count.</summary>
public sealed class WorkBuddyContextMonitorTests : IDisposable
{
    private readonly string _home = Directory.CreateTempSubdirectory("phonebox-wb-context-").FullName;
    private readonly long _now = 1_800_000_000_000;

    public WorkBuddyContextMonitorTests()
    {
        SessionMonitor.ForgetWorkBuddyDiscovery();
    }

    private string Write(string workspace, string sessionId, long writtenAt, params string[] records)
    {
        var dir = Directory.CreateDirectory(Path.Combine(_home, ".workbuddy", "projects", workspace));
        var path = Path.Combine(dir.FullName, sessionId + ".jsonl");
        File.WriteAllText(path, string.Join('\n', records) + "\n", new UTF8Encoding(false));
        File.SetLastWriteTimeUtc(path, DateTimeOffset.FromUnixTimeMilliseconds(writtenAt).UtcDateTime);
        return path;
    }

    private static string Record(string type, string? cwd) =>
        JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["type"] = type,
            ["sessionId"] = "x",
            ["cwd"] = cwd,
            ["timestamp"] = 1,
        });

    private static string ContextUsage(long tokens, long timestamp) =>
        $$"""{"type":"context-usage","sessionId":"x","cwd":"D:/work","timestamp":{{timestamp}},"contextTokens":{{tokens}}}""";

    private const string WorkspacePath = "D:/work/2026-12-04-22-14-07";

    /// <summary>With Show usage off, no context number reaches the row: the transcript tail is
    /// read for the name exactly as before this feature existed.</summary>
    [Fact]
    public void ShowUsageOffReadsNoTokens()
    {
        Write("d-work", "aaaa0000-0000-0000-0000-000000000001", _now - 5_000,
            Record("message", WorkspacePath),
            ContextUsage(50_000, _now - 5_000));

        var row = Assert.Single(SessionMonitor.ReadWorkBuddy(_home, _ => false, nowMs: _now));
        Assert.Null(row.LastInputTokens);
        Assert.Null(row.TotalTokens);
        Assert.Null(row.ContextPercent);
    }

    /// <summary>With Show usage on, the row carries the count as Context — the same field Pi
    /// fills — and no invented window, percentage or total.</summary>
    [Fact]
    public void ContextMonitorOnReadsContextTokens()
    {
        Write("d-work", "aaaa0000-0000-0000-0000-000000000002", _now - 5_000,
            Record("message", WorkspacePath),
            ContextUsage(65_536, _now - 5_000));

        var row = Assert.Single(SessionMonitor.ReadWorkBuddy(_home, _ => false, nowMs: _now, showUsage: true));
        Assert.Equal(65_536, row.LastInputTokens);
        Assert.Null(row.ContextPercent);
        Assert.Null(row.ContextWindow);
        Assert.Null(row.TotalTokens);
    }

    /// <summary>A transcript with no context-usage record leaves the token field null even with
    /// the switch on: nothing was found, nothing is claimed.</summary>
    [Fact]
    public void NoContextUsageRecordReadsNothing()
    {
        Write("d-work", "aaaa0000-0000-0000-0000-000000000003", _now - 5_000,
            Record("message", WorkspacePath),
            Record("function_call", WorkspacePath));

        var row = Assert.Single(SessionMonitor.ReadWorkBuddy(_home, _ => false, nowMs: _now, showUsage: true));
        Assert.Null(row.LastInputTokens);
        Assert.Null(row.TotalTokens);
        Assert.Null(row.ContextPercent);
    }

    /// <summary>The newest context-usage record wins: an older record's smaller count must not
    /// mask the newer, larger one.</summary>
    [Fact]
    public void NewestContextUsageRecordWins()
    {
        Write("d-work", "aaaa0000-0000-0000-0000-000000000004", _now - 5_000,
            Record("message", WorkspacePath),
            ContextUsage(20_000, _now - 60_000),
            ContextUsage(90_000, _now - 5_000));

        var row = Assert.Single(SessionMonitor.ReadWorkBuddy(_home, _ => false, nowMs: _now, showUsage: true));
        Assert.Equal(90_000, row.LastInputTokens);
    }

    /// <summary>A corrupt line is walked past: one bad record must not cost the good one its read.</summary>
    [Fact]
    public void BadLineIsSkipped()
    {
        Write("d-work", "aaaa0000-0000-0000-0000-000000000005", _now - 5_000,
            "{ not json",
            Record("message", WorkspacePath),
            ContextUsage(40_000, _now - 5_000));

        var row = Assert.Single(SessionMonitor.ReadWorkBuddy(_home, _ => false, nowMs: _now, showUsage: true));
        Assert.Equal(40_000, row.LastInputTokens);
    }

    /// <summary>No transcript means no row and no count; the helper reads only text it is given.</summary>
    [Fact]
    public void MissingFileReadsNothing()
    {
        Assert.Empty(SessionMonitor.ReadWorkBuddy(_home, _ => false, nowMs: _now, showUsage: true));
        Assert.Null(WorkBuddyContextMonitor.NewestContextTokens(null));
    }

    /// <summary>An empty transcript makes no row and offers no count.</summary>
    [Fact]
    public void EmptyFileReadsNothing()
    {
        Write("d-work", "aaaa0000-0000-0000-0000-000000000006", _now - 5_000);
        Assert.Empty(SessionMonitor.ReadWorkBuddy(_home, _ => false, nowMs: _now, showUsage: true));
        Assert.Null(WorkBuddyContextMonitor.NewestContextTokens(""));
    }

    /// <summary>The count comes from the row's own 64 KiB tail, never from widening the window:
    /// a context-usage record pushed out of that tail is not reported, even though the row still
    /// finds its name at the end of the file.</summary>
    [Fact]
    public void OnlyTheRowTailIsReadNoWindowExpansion()
    {
        Write("d-work", "aaaa0000-0000-0000-0000-000000000007", _now - 5_000,
            ContextUsage(90_000, _now - 5_000),
            new string('x', 70 * 1024),
            Record("message", WorkspacePath));

        var row = Assert.Single(SessionMonitor.ReadWorkBuddy(_home, _ => false, nowMs: _now, showUsage: true));
        Assert.Null(row.LastInputTokens);
    }

    // ---- status-file row tests (FR-10, narrowed) ----

    private void WriteStatus(int pid, string sessionId, long heartbeat)
    {
        var dir = Directory.CreateDirectory(Path.Combine(_home, ".workbuddy", "sessions"));
        File.WriteAllText(Path.Combine(dir.FullName, $"{pid}.json"), $$"""
            {"pid":{{pid}},"kind":"interactive","sessionId":"{{sessionId}}","cwd":"D:/work","startedAt":100,
             "lastHeartbeat":{{heartbeat}}}
            """);
    }

    /// <summary>A status-file row replaces the transcript row for the same chat, so it carries
    /// the same Context count — read through the same tail and cache, with the switch on.</summary>
    [Fact]
    public void StatusFileRowCarriesTheContextCountWithTheSwitchOn()
    {
        var sessionId = "aaaa0000-0000-0000-0000-000000000010";
        WriteStatus(37, sessionId, _now - 5_000);
        // the transcript beside it carries the record
        Write("d-work", sessionId, _now - 120_000,
            Record("message", WorkspacePath),
            ContextUsage(70_000, _now - 120_000));

        var row = Assert.Single(SessionMonitor.ReadWorkBuddy(_home, pid => true, nowMs: _now, showUsage: true));
        Assert.Equal(37, row.Pid); // the status file's row, not the transcript's
        Assert.Equal(70_000, row.LastInputTokens);
    }

    /// <summary>With the switch off, the status-file row carries no Context count even though the
    /// transcript tail has a record — the number is not put on the row.</summary>
    [Fact]
    public void StatusFileRowCarriesNoCountWithTheSwitchOff()
    {
        var sessionId = "aaaa0000-0000-0000-0000-000000000011";
        WriteStatus(38, sessionId, _now - 5_000);
        Write("d-work", sessionId, _now - 120_000,
            Record("message", WorkspacePath),
            ContextUsage(70_000, _now - 120_000));

        var row = Assert.Single(SessionMonitor.ReadWorkBuddy(_home, pid => true, nowMs: _now));
        Assert.Equal(38, row.Pid); // the status file's row, not the transcript's
        Assert.Null(row.LastInputTokens);
    }

    /// <summary>A turn still running (a transcript written seconds ago) shows the count too, as a
    /// transcript row does: the 90 s WorkBuddyTranscriptTurn waits are for the turn word only.</summary>
    [Fact]
    public void StatusFileRowCarriesTheCountWhileTheTranscriptIsStillBeingWritten()
    {
        var sessionId = "aaaa0000-0000-0000-0000-000000000012";
        WriteStatus(39, sessionId, _now - 5_000);
        Write("d-work", sessionId, _now - 5_000,
            Record("message", WorkspacePath),
            ContextUsage(70_000, _now - 5_000));

        var row = Assert.Single(SessionMonitor.ReadWorkBuddy(_home, pid => true, nowMs: _now, showUsage: true));
        Assert.Equal(39, row.Pid); // the status file's row, not the transcript's
        Assert.Equal(70_000, row.LastInputTokens);
    }

    public void Dispose()
    {
        try { Directory.Delete(_home, recursive: true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
