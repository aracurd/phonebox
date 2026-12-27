using System.Text;
using System.Text.Json;
using PhoneBox.Agent;
using Xunit;

[Collection("WorkBuddy names")] // ReadWorkBuddy goes through the static WorkBuddyNames cache (see WorkBuddyNamesTests)
public sealed class WorkBuddyOutcomeFallbackTests : IDisposable
{
    private readonly string _home = Directory.CreateTempSubdirectory("phonebox-workbuddy-outcome-").FullName;
    private readonly long _now = 1_800_000_000_000;

    public WorkBuddyOutcomeFallbackTests()
    {
        // the tail cache is shared with the transcript readers; a test writes and reads at once
        SessionMonitor.ForgetWorkBuddyDiscovery();
    }

    /// <summary>A status file names the chat, but no status/outcome field is written in it (no live
    /// file carries one, WorkBuddy 5.11.3 and 5.12 alike). The chat's own transcript settles the
    /// turn: one WorkBuddy saw through (quiet past the 90 s an append needs, ending in its
    /// terminal record) reads completed — not busy while the app runs, not unknown once the
    /// heartbeat goes quiet.</summary>
    [Fact]
    public void AStatusFileChatWithATranscriptEndTurnReadsCompleted()
    {
        var id = "aa220000-0000-0000-0000-000000000001";
        var endedAt = _now - 10 * 60 * 1000;
        WriteStatusFile(id, pid: 2201, heartbeat: _now - 30_000, field: null);
        WriteTranscript(id, _now - 10 * 60 * 1000,
            Record("message", "D:/work/done"),
            $$"""{"type":"acp-terminal-state","stopReason":"end_turn","timestamp":{{endedAt}},"cwd":"D:/work/done"}""");

        var row = Assert.Single(SessionMonitor.ReadWorkBuddy(_home, pid => pid == 2201, nowMs: _now));
        Assert.Equal("workbuddy:" + id, row.Id);
        Assert.Equal("completed", row.Status);
        Assert.Equal("completed", row.Outcome);
        Assert.Equal(2201, row.Pid);
        Assert.True(row.Recent); // the feed is fresh; only the turn is over
    }

    /// <summary>The same convergence on a heartbeat that went quiet over 90 s ago — the row the
    /// status file alone would have left at "unknown" for as long as the process lives.</summary>
    [Fact]
    public void AStaleStatusFileChatWithATranscriptEndTurnReadsCompletedNotUnknown()
    {
        var id = "aa220000-0000-0000-0000-000000000002";
        var endedAt = _now - 10 * 60 * 1000;
        WriteStatusFile(id, pid: 2202, heartbeat: _now - 10 * 60 * 1000, field: null);
        WriteTranscript(id, _now - 10 * 60 * 1000,
            Record("message", "D:/work/stale-done"),
            $$"""{"type":"acp-terminal-state","stopReason":"end_turn","timestamp":{{endedAt}},"cwd":"D:/work/stale-done"}""");

        var row = Assert.Single(SessionMonitor.ReadWorkBuddy(_home, pid => pid == 2202, nowMs: _now));
        Assert.Equal("completed", row.Status);
        Assert.Equal("completed", row.Outcome);
        Assert.False(row.Recent); // the feed itself is stale — only the transcript settles the turn
    }

    /// <summary>A turn that died on a provider error ends in a terminal record whose stopReason
    /// is "error": the row reads failed — never dressed up as success, the same word the
    /// no-status-file rows carry.</summary>
    [Fact]
    public void ATranscriptEndingInAnErrorStopReasonReadsFailed()
    {
        var id = "aa220000-0000-0000-0000-000000000003";
        var endedAt = _now - 10 * 60 * 1000;
        WriteStatusFile(id, pid: 2203, heartbeat: _now - 30_000, field: null);
        WriteTranscript(id, endedAt,
            Record("function_call", "D:/work/error"),
            $$"""{"type":"acp-terminal-state","stopReason":"error","timestamp":{{endedAt}},"cwd":"D:/work/error"}""");

        var row = Assert.Single(SessionMonitor.ReadWorkBuddy(_home, pid => pid == 2203, nowMs: _now));
        Assert.Equal("failed", row.Status);
        Assert.Equal("failed", row.Outcome);
    }

    /// <summary>A turn that could not go on leaves no terminal record: its last word is an
    /// assistant message marked incomplete. That, too, is a finish that failed.</summary>
    [Fact]
    public void ATranscriptEndingInAnIncompleteAssistantMessageReadsFailed()
    {
        var id = "aa220000-0000-0000-0000-000000000004";
        var endedAt = _now - 10 * 60 * 1000;
        WriteStatusFile(id, pid: 2204, heartbeat: _now - 30_000, field: null);
        WriteTranscript(id, endedAt,
            Record("function_call", "D:/work/died"),
            $$"""{"type":"message","role":"assistant","status":"incomplete","timestamp":{{endedAt}},"cwd":"D:/work/died"}""");

        var row = Assert.Single(SessionMonitor.ReadWorkBuddy(_home, pid => pid == 2204, nowMs: _now));
        Assert.Equal("failed", row.Status);
        Assert.Equal("failed", row.Outcome);
    }

    /// <summary>The silence red line: a status file with no outcome field and no transcript to
    /// consult keeps the row at "unknown" (stale heartbeat) — no finished is invented from
    /// silence. And a quiet transcript that ends in no turn (a user message awaiting its
    /// reply, a tool call still open) says nothing either.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnUnjudgeableChatKeepsTheStatusFileWord(bool withTranscript)
    {
        var id = "aa220000-0000-0000-0000-000000000005";
        WriteStatusFile(id, pid: 2205, heartbeat: _now - 10 * 60 * 1000, field: null);
        if (withTranscript)
            WriteTranscript(id, _now - 10 * 60 * 1000, Record("user_prompt", "D:/work/quiet"), Record("function_call", "D:/work/quiet"));

        var row = Assert.Single(SessionMonitor.ReadWorkBuddy(_home, pid => pid == 2205, nowMs: _now));
        Assert.Equal("unknown", row.Status);
        Assert.Null(row.Outcome);
    }

    /// <summary>A transcript written inside the last 90 s is a chat mid-answer whatever its end
    /// already says — the next turn's records may not be flushed yet — so the row keeps the
    /// heartbeat's word (busy) and no outcome, and rings no finish chime a frame early.</summary>
    [Fact]
    public void AFreshTranscriptWriteKeepsTheRowBusy()
    {
        var id = "aa220000-0000-0000-0000-000000000006";
        WriteStatusFile(id, pid: 2206, heartbeat: _now - 30_000, field: null);
        WriteTranscript(id, _now - 30_000,
            Record("message", "D:/work/fresh"),
            """{"type":"acp-terminal-state","stopReason":"end_turn","timestamp":5,"cwd":"D:/work/fresh"}""");

        var row = Assert.Single(SessionMonitor.ReadWorkBuddy(_home, pid => pid == 2206, nowMs: _now));
        Assert.Equal("busy", row.Status);
        Assert.Null(row.Outcome);
    }

    /// <summary>A file that writes a status/outcome word at all keeps its own say — even an
    /// unrecognised word ("waiting"), which the heartbeat judges: the field's voice beats the
    /// transcript's, as it already beats it for the pid and the freshness. A future WorkBuddy
    /// that starts naming states must not have them overridden by a transcript read beside it.</summary>
    [Fact]
    public void AFileThatNamesAStateIsNotOverriddenByTheTranscript()
    {
        var id = "aa220000-0000-0000-0000-000000000007";
        var endedAt = _now - 10 * 60 * 1000;
        WriteStatusFile(id, pid: 2207, heartbeat: _now - 30_000, field: "status", value: "waiting");
        WriteTranscript(id, endedAt,
            Record("message", "D:/work/waiting"),
            $$"""{"type":"acp-terminal-state","stopReason":"end_turn","timestamp":{{endedAt}},"cwd":"D:/work/waiting"}""");

        var row = Assert.Single(SessionMonitor.ReadWorkBuddy(_home, pid => pid == 2207, nowMs: _now));
        Assert.Equal("busy", row.Status); // a fresh heartbeat behind an unrecognised word
        Assert.Null(row.Outcome);
    }

    /// <summary>A chat whose transcript names no state and a status file that carries none
    /// either, with a fresh heartbeat, stays busy — a chat in flight, unchanged by this
    /// fallback.</summary>
    [Fact]
    public void ABusyChatWithNoTranscriptEndStaysBusy()
    {
        var id = "aa220000-0000-0000-0000-000000000008";
        WriteStatusFile(id, pid: 2208, heartbeat: _now - 30_000, field: null);
        WriteTranscript(id, _now - 30_000, Record("message", "D:/work/open"), Record("function_call", "D:/work/open"));

        var row = Assert.Single(SessionMonitor.ReadWorkBuddy(_home, pid => pid == 2208, nowMs: _now));
        Assert.Equal("busy", row.Status);
        Assert.Null(row.Outcome);
        Assert.Equal(_now - 30_000, row.Since); // the status-file row's own time, untouched
    }

    /// <summary>A file without a sessionId names its chat by the pid alone and
    /// keeps the heartbeat's word: there is no transcript of its own to consult.
    /// The projects root beside it may hold another chat's transcript, and that
    /// chat gets its own row — the two never meet.</summary>
    [Fact]
    public void AStatusFileWithoutASessionIdKeepsItsWord()
    {
        var dir = Directory.CreateDirectory(Path.Combine(_home, ".workbuddy", "sessions"));
        File.WriteAllText(Path.Combine(dir.FullName, "2209.json"),
            $$"""{"pid":2209,"kind":"interactive","cwd":"D:/work/nosid","startedAt":1,"lastHeartbeat":{{_now - 30_000}}}""");
        var endedAt = _now - 10 * 60 * 1000;
        // a transcript for some other chat sits in the projects root: it answers for itself alone
        WriteTranscript("aa220000-0000-0000-0000-000000000009", endedAt,
            Record("message", "D:/work/nosid"),
            $$"""{"type":"acp-terminal-state","stopReason":"end_turn","timestamp":{{endedAt}},"cwd":"D:/work/nosid"}""");

        var rows = SessionMonitor.ReadWorkBuddy(_home, pid => pid == 2209, nowMs: _now).ToDictionary(s => s.Id);
        Assert.Equal("busy", rows["workbuddy:2209"].Status);
        Assert.Null(rows["workbuddy:2209"].Outcome);
        Assert.Equal("completed", rows["workbuddy:aa220000-0000-0000-0000-000000000009"].Status);
    }

    /// <summary>The stopped word a future file may write is still the file's own: taken as it
    /// is, with no transcript read beside it.</summary>
    [Fact]
    public void AStoppedOutcomeIsTakenAsItIs()
    {
        var id = "aa220000-0000-0000-0000-00000000000a";
        WriteStatusFile(id, pid: 2210, heartbeat: _now - 30_000, field: "outcome", value: "stopped");
        WriteTranscript(id, _now - 10 * 60 * 1000,
            Record("message", "D:/work/stopped"),
            $$"""{"type":"acp-terminal-state","stopReason":"end_turn","timestamp":{{_now - 10 * 60 * 1000}},"cwd":"D:/work/stopped"}""");

        var row = Assert.Single(SessionMonitor.ReadWorkBuddy(_home, pid => pid == 2210, nowMs: _now));
        Assert.Equal("stopped", row.Status);
        Assert.Equal("stopped", row.Outcome);
    }

    // ---- the fixtures ----

    /// <summary>A status file as WorkBuddy writes them today: pid, sessionId, cwd, startedAt,
    /// lastHeartbeat — and, when <paramref name="field"/> is set, one future outcome field.</summary>
    private void WriteStatusFile(string sessionId, int pid, long heartbeat, string? field, string? value = null)
    {
        var dir = Directory.CreateDirectory(Path.Combine(_home, ".workbuddy", "sessions"));
        // built without nested raw-string interpolation: a quote inside the
        // interpolated hole of a $$""" string closes that string, and a broken
        // status file would drop its row silently
        var extra = field is null ? "" : ",\"" + field + "\":\"" + value + "\"";
        File.WriteAllText(Path.Combine(dir.FullName, pid + ".json"),
            $$"""{"pid":{{pid}},"kind":"interactive","sessionId":"{{sessionId}}","cwd":"D:/work/outcome","startedAt":1,"lastHeartbeat":{{heartbeat}}{{extra}}}""");
    }

    /// <summary>The chat's transcript under its workspace folder, moved to
    /// <paramref name="writtenAt"/> so the reader's injected clock agrees with the file.</summary>
    private string WriteTranscript(string sessionId, long writtenAt, params string[] records)
    {
        var dir = Directory.CreateDirectory(Path.Combine(_home, ".workbuddy", "projects", "d-work-outcome"));
        var path = Path.Combine(dir.FullName, sessionId + ".jsonl");
        File.WriteAllText(path, string.Join('\n', records) + "\n", new UTF8Encoding(false));
        File.SetLastWriteTimeUtc(path, DateTimeOffset.FromUnixTimeMilliseconds(writtenAt).UtcDateTime);
        return path;
    }

    private static string Record(string type, string? cwd, string extra = "") =>
        JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["type"] = type,
            ["sessionId"] = "x",
            ["cwd"] = cwd,
            ["timestamp"] = 1,
        }).TrimEnd('}') + extra + "}";

    public void Dispose()
    {
        try { Directory.Delete(_home, recursive: true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
