using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using PhoneBox.Agent;
using Xunit;

/// <summary>
/// Tests for reading both WorkBuddy editions (CN + Global) beside each other: the
/// Global edition's own root is read the same way, ids carry the edition's prefix, and
/// a projects folder both editions can see (a symlink layout) cannot make one edition
/// claim the other's chats — each edition's own workbuddy.db settles transcript ownership.
/// </summary>
[Collection("WorkBuddy names")] // ReadWorkBuddy goes through the static WorkBuddyNames cache
public sealed class WorkBuddyDualEditionTests : IDisposable
{
    private readonly string _home = Directory.CreateTempSubdirectory("phonebox-dual-").FullName;
    private readonly long _now = 1_800_000_000_000;

    public WorkBuddyDualEditionTests()
    {
        // the transcript listing is cached for half a minute in a real run; a test writes and reads at once
        SessionMonitor.ForgetWorkBuddyDiscovery();
    }

    public void Dispose()
    {
        try { Directory.Delete(_home, recursive: true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>The Global edition's root is read exactly like the CN one: same layout, own prefix.</summary>
    [Fact]
    public void GlobalEditionStatusFilesCarryTheirOwnPrefix()
    {
        var dir = Directory.CreateDirectory(Path.Combine(_home, ".workbuddy-ai", "sessions"));
        File.WriteAllText(Path.Combine(dir.FullName, "77.json"), """
            {"pid":77,"kind":"interactive","sessionId":"global-chat","cwd":"/work/global","startedAt":100,
             "lastHeartbeat":200,"model":"fixture-model"}
            """);

        var row = Assert.Single(SessionMonitor.ReadWorkBuddy(_home, _ => true, nowMs: 201, edition: WorkBuddyEdition.Global));
        Assert.Equal("workbuddy-ai:global-chat", row.Id);
        Assert.Equal("global", row.Project);
        Assert.Equal("busy", row.Status);

        // the CN read of the same home answers nothing: the chat is in the Global root alone
        Assert.Empty(SessionMonitor.ReadWorkBuddy(_home, _ => true, nowMs: 201));
    }

    /// <summary>A transcript under the Global root gets the Global prefix too.</summary>
    [Fact]
    public void GlobalEditionTranscriptsCarryTheirOwnPrefix()
    {
        var id = "e4c6ecb8-1234-5678-9abc-def012345678";
        WriteTranscript(".workbuddy-ai", "d-work-global", id, _now - 30_000);
        SessionMonitor.ForgetWorkBuddyDiscovery();

        var row = Assert.Single(SessionMonitor.ReadWorkBuddy(_home, _ => false, nowMs: _now, edition: WorkBuddyEdition.Global));
        Assert.Equal("workbuddy-ai:" + id, row.Id);
    }

    /// <summary>The layout that started this: both editions symlink their projects roots to one
    /// physical folder. A transcript is claimed only by the edition whose own workbuddy.db
    /// registers the id, so a Global chat never appears as a CN row and the other way round.</summary>
    [Fact]
    public void SharedProjectsTranscriptsAreClaimedOnlyByTheirEditionsDb()
    {
        var shared = Directory.CreateDirectory(Path.Combine(_home, "shared-projects")).FullName;
        const string cnId = "0f1e2d3c-4b5a-6978-8796-a5b4c3d2e1f0";
        const string glId = "e4c6ecb8-1234-5678-9abc-def012345678";

        // Each store registers only its own session; both transcripts live in the one shared folder.
        WriteSessionIds(Path.Combine(_home, ".workbuddy", "workbuddy.db"), cnId);
        WriteSessionIds(Path.Combine(_home, ".workbuddy-ai", "workbuddy.db"), glId);
        WriteSharedTranscript(shared, cnId, _now - 30_000);
        WriteSharedTranscript(shared, glId, _now - 30_000);
        ShareProjectsRoot(".workbuddy", shared);
        ShareProjectsRoot(".workbuddy-ai", shared);
        SessionMonitor.ForgetWorkBuddyDiscovery();

        var cnRows = SessionMonitor.ReadWorkBuddy(_home, _ => false, nowMs: _now).ToList();
        var glRows = SessionMonitor.ReadWorkBuddy(_home, _ => false, nowMs: _now, edition: WorkBuddyEdition.Global).ToList();

        Assert.Equal("workbuddy:" + cnId, Assert.Single(cnRows).Id);
        Assert.Equal("workbuddy-ai:" + glId, Assert.Single(glRows).Id);
        Assert.DoesNotContain(cnRows, r => r.Id.Contains(glId));
        Assert.DoesNotContain(glRows, r => r.Id.Contains(cnId));
    }

    /// <summary>A transcript registered only in the CN store is never claimed by the Global read,
    /// even though both reads walk the same physical folder.</summary>
    [Fact]
    public void SharedTranscriptRegisteredOnlyInCnIsNotClaimedByGlobal()
    {
        var shared = Directory.CreateDirectory(Path.Combine(_home, "shared-projects-cn")).FullName;
        const string cnId = "7af230f7-1234-5678-9abc-def012345678";

        WriteSessionIds(Path.Combine(_home, ".workbuddy", "workbuddy.db"), cnId);
        WriteSessionIds(Path.Combine(_home, ".workbuddy-ai", "workbuddy.db"), "e4c6ecb8-0000-0000-0000-000000000000");
        WriteSharedTranscript(shared, cnId, _now - 30_000);
        ShareProjectsRoot(".workbuddy", shared);
        ShareProjectsRoot(".workbuddy-ai", shared);
        SessionMonitor.ForgetWorkBuddyDiscovery();

        Assert.Single(SessionMonitor.ReadWorkBuddy(_home, _ => false, nowMs: _now));
        Assert.Empty(SessionMonitor.ReadWorkBuddy(_home, _ => false, nowMs: _now, edition: WorkBuddyEdition.Global));
    }

    /// <summary>No store for either edition: the registry is unavailable, the pre-edition
    /// behaviour stands and the transcripts are still read — a broken DB never empties the phone.</summary>
    [Fact]
    public void NoDbFallsBackToUnfilteredTranscripts()
    {
        var shared = Directory.CreateDirectory(Path.Combine(_home, "shared-projects-nodb")).FullName;
        const string id = "85d02184-1234-5678-9abc-def012345678";

        WriteSharedTranscript(shared, id, _now - 30_000);
        ShareProjectsRoot(".workbuddy", shared);
        ShareProjectsRoot(".workbuddy-ai", shared);
        SessionMonitor.ForgetWorkBuddyDiscovery();

        var cnRow = Assert.Single(SessionMonitor.ReadWorkBuddy(_home, _ => false, nowMs: _now));
        Assert.Equal("workbuddy:" + id, cnRow.Id);
        var glRow = Assert.Single(SessionMonitor.ReadWorkBuddy(_home, _ => false, nowMs: _now, edition: WorkBuddyEdition.Global));
        Assert.Equal("workbuddy-ai:" + id, glRow.Id);
    }

    /// <summary>The id-prefix split the feed and endpoints route on: a Global id names the
    /// Global edition, a CN id names the CN one, and a bare id stays with the CN default.</summary>
    [Fact]
    public void PrefixSplitRoutesEachEdition()
    {
        Assert.True(WorkFeed.TryStripWorkBuddyPrefix("workbuddy-ai:e4c6", out var glBare, out var gl));
        Assert.Equal("e4c6", glBare);
        Assert.Equal(WorkBuddyEdition.Global, gl);

        Assert.True(WorkFeed.TryStripWorkBuddyPrefix("workbuddy:0f1e", out var cnBare, out var cn));
        Assert.Equal("0f1e", cnBare);
        Assert.Equal(WorkBuddyEdition.Cn, cn);

        // a bare id (the shape the phone used before prefixes existed) is not a row
        // this feed routes: the session-list steps and changes never carried one, and the
        // usage endpoint keeps handling the bare shape on its own
        Assert.False(WorkFeed.TryStripWorkBuddyPrefix("85d0", out _, out _));

        // a bare "workbuddy" with nothing after the colon is not an id this feed carries
        Assert.False(WorkFeed.TryStripWorkBuddyPrefix("workbuddy:", out _, out _));
    }

    /// <summary>The id /api/work/usage is asked for names the edition to read under: the Global
    /// prefix reads ~/.workbuddy-ai, the CN prefix ~/.workbuddy, and a bare id (an older phone's
    /// shape) answers no edition, which the usage reader takes as the CN default.</summary>
    [Fact]
    public void UsageIdPrefixNamesTheEdition()
    {
        const string id = "0f1e2d3c-4b5a-6978-8796-a5b4c3d2e1f0";

        Assert.Equal((id, WorkBuddyEdition.Global), Program.SplitUsageId("workbuddy-ai:" + id));
        Assert.Equal((id, WorkBuddyEdition.Cn), Program.SplitUsageId("workbuddy:" + id));
        Assert.Equal((id, (WorkBuddyEdition?)null), Program.SplitUsageId(id));
        Assert.Equal(((string?)null, (WorkBuddyEdition?)null), Program.SplitUsageId(null));

        // only one prefix is stripped: an id that carries a second one is left for WorkBuddyIds.Usable to refuse
        Assert.Equal(("workbuddy:" + id, WorkBuddyEdition.Global), Program.SplitUsageId("workbuddy-ai:workbuddy:" + id));
        Assert.False(WorkBuddyIds.Usable("workbuddy:" + id));
    }

    /// <summary>A machine with only one edition installed sees exactly what it saw before:
    /// a chat whose store row lags behind its transcript is not hidden, because there is no
    /// other edition to hand it to.</summary>
    [Fact]
    public void OneEditionMachineDoesNotFilterOnItsOwnDb()
    {
        // only the CN edition exists here; its own DB is not consulted (a lagging row
        // must not hide the transcript), and the Global folder is not there at all
        const string id = "0f1e2d3c-4b5a-6978-8796-a5b4c3d2e1f0";
        WriteTranscript(".workbuddy", "d-work-only-cn", id, _now - 30_000);

        var row = Assert.Single(SessionMonitor.ReadWorkBuddy(_home, _ => false, nowMs: _now));
        Assert.Equal("workbuddy:" + id, row.Id);
    }

    /// <summary>A corrupt Global store is "no registry", not "owns nothing": the CN read
    /// keeps answering its transcripts, and the Global read stays unfiltered — a broken
    /// store never empties the phone and never duplicates rows by blanking the filter.</summary>
    [Fact]
    public void ACorruptOtherStoreDoesNotHideTranscripts()
    {
        var shared = Directory.CreateDirectory(Path.Combine(_home, "shared-corrupt")).FullName;
        const string id = "0f1e2d3c-4b5a-6978-8796-a5b4c3d2e1f0";
        WriteSharedTranscript(shared, id, _now - 30_000);
        LinkAndShare(shared, ".workbuddy", ".workbuddy-ai");

        // the Global root holds a store that is not a database at all
        Directory.CreateDirectory(Path.Combine(_home, ".workbuddy-ai"));
        File.WriteAllText(Path.Combine(_home, ".workbuddy-ai", "workbuddy.db"), "this is not sqlite");
        SessionMonitor.ForgetWorkBuddyDiscovery();

        var cnRow = Assert.Single(SessionMonitor.ReadWorkBuddy(_home, _ => false, nowMs: _now));
        Assert.Equal("workbuddy:" + id, cnRow.Id);
    }

    /// <summary>A registry read that fails — here the Global store is locked by a writer — keeps the
    /// last good set rather than dropping the filter, so the CN read never claims a Global chat it
    /// had already handed over. The failed read is not cached for good either: once the back-off has
    /// passed the store is read again, also when it did not write in between (a lock that clears
    /// leaves the stamp as it was).</summary>
    [Fact]
    public void ALockedOtherStoreKeepsTheLastGoodSetAndIsReadAgainAfterTheBackOff()
    {
        var shared = Directory.CreateDirectory(Path.Combine(_home, "shared-locked")).FullName;
        const string first = "e4c6ecb8-1111-5678-9abc-def012345678";
        const string second = "e4c6ecb8-2222-5678-9abc-def012345678";
        var glDb = Path.Combine(_home, ".workbuddy-ai", "workbuddy.db");
        WriteSessionIds(glDb, first);
        WriteSharedTranscript(shared, first, _now - 30_000);
        LinkAndShare(shared, ".workbuddy", ".workbuddy-ai");
        SessionMonitor.ForgetWorkBuddyDiscovery();

        // the good read: the Global chat is Global's, and the CN read lists nothing
        Assert.Empty(SessionMonitor.ReadWorkBuddy(_home, _ => false, nowMs: _now));

        // Global registers a second chat (the stamp moves), then a writer holds the store locked
        AddSessionId(glDb, second);
        WriteSharedTranscript(shared, second, _now - 30_000);
        LinkAndShare(shared, ".workbuddy", ".workbuddy-ai");
        SessionMonitor.ForgetWorkBuddyDiscovery();
        using (var writer = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=" + glDb + ";Pooling=false"))
        {
            writer.Open();
            using (var lockCmd = writer.CreateCommand())
            {
                lockCmd.CommandText = "BEGIN EXCLUSIVE;";
                lockCmd.ExecuteNonQuery();
            }

            // the failed read answers the last good set: the first chat stays Global's, and only the second,
            // which that set does not know yet, reads as CN's — never both, which a dropped filter would give
            var during = SessionMonitor.ReadWorkBuddy(_home, _ => false, nowMs: _now).ToList();
            Assert.Equal("workbuddy:" + second, Assert.Single(during).Id);

            using var unlock = writer.CreateCommand();
            unlock.CommandText = "ROLLBACK;";
            unlock.ExecuteNonQuery();
        }

        // the lock cleared without a write; within the back-off the store is not opened again
        SessionMonitor.ForgetWorkBuddyDiscovery();
        Assert.Single(SessionMonitor.ReadWorkBuddy(_home, _ => false, nowMs: _now + 1_000));

        // after it, the store is read again and both chats are Global's
        SessionMonitor.ForgetWorkBuddyDiscovery();
        var retryAt = _now + (long)SessionMonitor.WorkBuddyOwnedIdsRetry.TotalMilliseconds;
        Assert.Empty(SessionMonitor.ReadWorkBuddy(_home, _ => false, nowMs: retryAt));
    }

    /// <summary>A store without the sessions table is no registry either — the same
    /// "do not filter" answer a corrupt store gives.</summary>
    [Fact]
    public void AStoreWithoutTheSessionsTableFiltersNothing()
    {
        var shared = Directory.CreateDirectory(Path.Combine(_home, "shared-notable")).FullName;
        const string id = "85d02184-1234-5678-9abc-def012345678";
        WriteSharedTranscript(shared, id, _now - 30_000);
        LinkAndShare(shared, ".workbuddy", ".workbuddy-ai");

        Directory.CreateDirectory(Path.Combine(_home, ".workbuddy-ai"));
        using (var con = new Microsoft.Data.Sqlite.SqliteConnection(
            "Data Source=" + Path.Combine(_home, ".workbuddy-ai", "workbuddy.db") + ";Pooling=false"))
        {
            con.Open();
            using var cmd = con.CreateCommand();
            cmd.CommandText = "CREATE TABLE other (id TEXT);";
            cmd.ExecuteNonQuery();
        }
        SessionMonitor.ForgetWorkBuddyDiscovery();

        var glRow = Assert.Single(SessionMonitor.ReadWorkBuddy(_home, _ => false, nowMs: _now, edition: WorkBuddyEdition.Global));
        Assert.Equal("workbuddy-ai:" + id, glRow.Id);
    }

    /// <summary>The row lookup a hook card does: the input names no edition, so the
    /// lookup checks both prefixes with CN first. A CN id answers on a CN-only
    /// machine exactly as before; with both editions live, each edition's own
    /// row is the one found (the bare id is the same, the prefix decides).
    /// A non-WorkBuddy prefix (claude:) is matched as given, unchanged.</summary>
    [Fact]
    public void HookRowLookupSpansBothEditionsCnFirst()
    {
        const string id = "0f1e2d3c-4b5a-6978-8796-a5b4c3d2e1f0";
        var cnRow = new AgentSession("workbuddy:" + id, "workbuddy", "CN title", "CN title", "busy", null, 1, 1, UntitledName: "cn-ws");
        var glRow = new AgentSession("workbuddy-ai:" + id, "workbuddy", "GL title", "GL title", "busy", null, 1, 1, UntitledName: "gl-ws");

        // CN only (the single-edition machine): found exactly as before
        Assert.Equal("CN title", WorkBuddyEdition.FindSession([cnRow], id, "workbuddy:")!.Name);

        // Global only: found, where the old CN-only lookup answered nothing
        Assert.Equal("GL title", WorkBuddyEdition.FindSession([glRow], id, "workbuddy:")!.Name);

        // both editions live with the same bare id: CN wins whatever order the
        // rows arrived in — the lookup order (CN first), not the feed order, decides
        Assert.Equal("CN title", WorkBuddyEdition.FindSession([cnRow, glRow], id, "workbuddy:")!.Name);
        Assert.Equal("CN title", WorkBuddyEdition.FindSession([glRow, cnRow], id, "workbuddy:")!.Name);

        // neither edition carries the id: no row
        Assert.Null(WorkBuddyEdition.FindSession([cnRow, glRow], "other", "workbuddy:"));
        Assert.Null(WorkBuddyEdition.FindSession([], id, "workbuddy:"));

        // a non-WorkBuddy row (Claude, Codex...) is never mistaken for a WorkBuddy chat,
        // and its own prefix lookup is unchanged
        var claude = new AgentSession("claude:sess-1", "claude", "Claude title", "Claude title", "busy", null, 1, 1);
        Assert.Null(WorkBuddyEdition.FindSession([claude], id, "workbuddy:"));
        Assert.Equal("Claude title", WorkBuddyEdition.FindSession([claude], "sess-1", "claude:")!.Name);
    }

    /// <summary>The Global edition's own usage: the same bare id read through the Global
    /// read answers from the Global projects tree, not the CN one.</summary>
    [Fact]
    public void UsageReadsTheEditionThePrefixNames()
    {
        // one transcript in each tree, same id, different credit records
        const string id = "0f1e2d3c-4b5a-6978-8796-a5b4c3d2e1f0";
        WriteUsageTranscript(".workbuddy", id, credit: 1);
        WriteUsageTranscript(".workbuddy-ai", id, credit: 7);
        WorkBuddyTaskUsage.Forget();

        var cn = WorkBuddyTaskUsage.Read(id, enabled: true, homeDir: _home, day: "2026-12-18");
        var gl = WorkBuddyTaskUsage.Read(id, enabled: true, homeDir: _home, day: "2026-12-18", edition: WorkBuddyEdition.Global);
        Assert.True(cn.Found && gl.Found);
        Assert.Equal(1, cn.Usage!.AllTime.Credit);
        Assert.Equal(7, gl.Usage!.AllTime.Credit);
    }

    /// <summary>The edition list the phone's badge and filter gate on: both
    /// folders answer both ids, one folder answers one, neither answers an
    /// empty list — the "no edition UI" shape a single-edition machine reads.</summary>
    [Fact]
    public void EditionsListsTheFoldersThatExist()
    {
        // the fresh temp home has neither folder: the empty answer
        Assert.Empty(WorkFeed.Editions(_home));

        // one edition installed: exactly its id, and the single-edition
        // machine's list is the phone's signal to draw no edition UI
        Directory.CreateDirectory(Path.Combine(_home, ".workbuddy"));
        Assert.Equal(["cn"], WorkFeed.Editions(_home));

        // the Global folder beside it: both, CN first (the stable order
        // the phone's own filter labels rely on)
        Directory.CreateDirectory(Path.Combine(_home, ".workbuddy-ai"));
        Assert.Equal(["cn", "global"], WorkFeed.Editions(_home));

        // the list carries ids, never paths: the home folder stays on this computer
        Assert.DoesNotContain(WorkFeed.Editions(_home), e => e.Contains("/") || e.Contains("\\"));
    }

    /// <summary>The work feed carries the editions beside the switches: a
    /// two-edition machine's frame answers both, so the phone can show the
    /// badge and the filter only there.</summary>
    [Fact]
    public void TheWorkFeedCarriesTheEditions()
    {
        Directory.CreateDirectory(Path.Combine(_home, ".workbuddy"));
        Directory.CreateDirectory(Path.Combine(_home, ".workbuddy-ai"));
        var monitor = new SessionMonitor(NullLogger<SessionMonitor>.Instance, new ConfigStore(Path.Combine(_home, "config.json")));
        var json = JsonSerializer.Serialize(WorkFeed.Build(monitor, new GitHubMonitor(NullLogger<GitHubMonitor>.Instance),
            new WorkBuddyConfig(), hookInstalled: false, homeDir: _home),
            new JsonSerializerOptions(JsonSerializerDefaults.Web));
        var wb = JsonDocument.Parse(json).RootElement.GetProperty("workbuddy");
        Assert.Equal(["cn", "global"], wb.GetProperty("editions").EnumerateArray().Select(e => e.GetString()).ToArray());
        // and no path of either folder leaks: the ids are all the phone gets
        Assert.DoesNotContain(".workbuddy", json);
    }

    // ── fixtures ──

    /// <summary>Shares one physical projects folder between the editions named.</summary>
    private void LinkAndShare(string physical, params string[] editions)
    {
        foreach (var edition in editions) ShareProjectsRoot(edition, physical);
    }

    /// <summary>A usage fixture: one assistant turn whose providerData carries the
    /// rawUsage the panel's numbers come from. No timestamp, so the turn files
    /// under whatever day the test pins.</summary>
    private void WriteUsageTranscript(string editionFolder, string sessionId, double credit)
    {
        var dir = Directory.CreateDirectory(Path.Combine(_home, editionFolder, "projects", "d-work-usage"));
        var line = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["type"] = "message",
            ["sessionId"] = sessionId,
            ["cwd"] = "D:/work/usage",
            ["providerData"] = new Dictionary<string, object?>
            {
                ["model"] = "fixture-model",
                ["rawUsage"] = new Dictionary<string, object?> { ["total_tokens"] = 100L, ["credit"] = credit },
            },
        });
        File.WriteAllText(Path.Combine(dir.FullName, sessionId + ".jsonl"), line + "\n", new UTF8Encoding(false));
    }

    /// <summary>The transcript fixtures use forward slashes: CI runs `dotnet test` on ubuntu
    /// and macos too, where a backslash is an ordinary character of a directory name.</summary>
    private void WriteTranscript(string editionFolder, string workspace, string sessionId, long writtenAt)
    {
        var dir = Directory.CreateDirectory(Path.Combine(_home, editionFolder, "projects", workspace));
        var path = Path.Combine(dir.FullName, sessionId + ".jsonl");
        File.WriteAllText(path, Record() + "\n", new UTF8Encoding(false));
        File.SetLastWriteTimeUtc(path, DateTimeOffset.FromUnixTimeMilliseconds(writtenAt).UtcDateTime);
    }

    private static void WriteSharedTranscript(string sharedRoot, string sessionId, long writtenAt)
    {
        var dir = Directory.CreateDirectory(Path.Combine(sharedRoot, "d-work-shared"));
        var path = Path.Combine(dir.FullName, sessionId + ".jsonl");
        File.WriteAllText(path, Record() + "\n", new UTF8Encoding(false));
        File.SetLastWriteTimeUtc(path, DateTimeOffset.FromUnixTimeMilliseconds(writtenAt).UtcDateTime);
    }

    private static string Record() =>
        JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["type"] = "message",
            ["sessionId"] = "x",
            ["cwd"] = "D:/work/shared",
            ["timestamp"] = 1,
        });

    /// <summary>Points an edition's projects root at one physical folder, the shared layout
    /// both editions were found using on the machine that started this work. A symlink is
    /// made when the filesystem allows one; where it does not (some CI runners), the shared
    /// folder's own files are copied across — the read-side assertions hold either way,
    /// because what the test needs is "both roots name the same transcripts".</summary>
    private void ShareProjectsRoot(string editionFolder, string physical)
    {
        var root = Path.Combine(_home, editionFolder, "projects");
        Directory.CreateDirectory(root);
        try
        {
            Directory.Delete(root);
            Directory.CreateSymbolicLink(root, physical);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            foreach (var file in Directory.GetFiles(physical, "*", SearchOption.AllDirectories))
            {
                var target = Path.Combine(root, Path.GetRelativePath(physical, file));
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(file, target, overwrite: true);
            }
        }
    }

    private static void AddSessionId(string dbPath, string id)
    {
        using var con = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=" + dbPath + ";Pooling=false");
        con.Open();
        using var ins = con.CreateCommand();
        ins.CommandText = "INSERT INTO sessions (id) VALUES ($id);";
        ins.Parameters.AddWithValue("$id", id);
        ins.ExecuteNonQuery();
    }

    private static void WriteSessionIds(string dbPath, params string[] ids)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(dbPath)!);
        using var con = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=" + dbPath);
        con.Open();
        using (var create = con.CreateCommand())
        {
            create.CommandText = "CREATE TABLE sessions (id TEXT);";
            create.ExecuteNonQuery();
        }
        foreach (var id in ids)
        {
            using var ins = con.CreateCommand();
            ins.CommandText = "INSERT INTO sessions (id) VALUES ($id);";
            ins.Parameters.AddWithValue("$id", id);
            ins.ExecuteNonQuery();
        }
    }
}
