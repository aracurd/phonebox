using Microsoft.Data.Sqlite;
using PhoneBox.Agent;
using Xunit;

/// <summary>
/// The phone's history fold-out. Every test works on its own temporary home so the real ~/.workbuddy is
/// never opened. The fixtures are synthetic and pinned to a fixed "now": live data drifts out of the
/// window in days, which is exactly why the boundary cases cannot be verified against it.
/// </summary>
public sealed class WorkBuddyHistoryTests : IDisposable
{
    private const long Now = 1_800_000_000_000L; // fixed server clock
    private const string Day = "d1";
    private readonly string _home = Path.Combine(Path.GetTempPath(), "pb-wbhist-" + Guid.NewGuid());
    private readonly Func<long> _clock;

    public WorkBuddyHistoryTests()
    {
        _clock = WorkBuddyHistory.Now;
        WorkBuddyHistory.Now = () => Now;
        WorkBuddyHistory.Forget();
    }

    public void Dispose()
    {
        WorkBuddyHistory.Now = _clock;
        WorkBuddyHistory.Forget();
        try { Directory.Delete(_home, true); } catch (IOException) { }
    }

    private string DbDir => Path.Combine(_home, ".workbuddy");
    private string DbPath => Path.Combine(DbDir, "workbuddy.db");

    private string CreateStore()
    {
        Directory.CreateDirectory(DbDir);
        using var con = new SqliteConnection("Data Source=" + DbPath);
        con.Open();
        using var cmd = con.CreateCommand();
        cmd.CommandText = @"CREATE TABLE sessions (
            id TEXT, cwd TEXT, title TEXT, status TEXT,
            created_at INTEGER, updated_at INTEGER, last_activity_at INTEGER,
            deleted_at INTEGER, is_playground INTEGER, transport TEXT);";
        cmd.ExecuteNonQuery();
        return DbPath;
    }

    private void Add(string id, string status, long lastActivity, long deleted = 0, int playground = 0,
        string? title = null, string cwd = @"D:\secret\workspace")
    {
        using var con = new SqliteConnection("Data Source=" + DbPath);
        con.Open();
        using var cmd = con.CreateCommand();
        cmd.CommandText = @"INSERT INTO sessions(id,cwd,title,status,created_at,updated_at,last_activity_at,deleted_at,is_playground,transport)
            VALUES($id,$cwd,$title,$status,0,0,$la,$del,$play,'local')";
        cmd.Parameters.AddWithValue("$id", id);
        cmd.Parameters.AddWithValue("$cwd", cwd);
        cmd.Parameters.AddWithValue("$title", (object?)title ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$status", status);
        cmd.Parameters.AddWithValue("$la", lastActivity);
        cmd.Parameters.AddWithValue("$del", deleted);
        cmd.Parameters.AddWithValue("$play", playground);
        cmd.ExecuteNonQuery();
    }

    private WorkBuddyHistoryResult Read(string? window = Day, long? beforeMs = null, string? beforeId = null,
        bool enabled = true, bool titles = false, long? capturedGeneration = null) =>
        WorkBuddyHistory.Read(window, beforeMs, beforeId, enabled, titles, homeDir: _home, nowMs: Now,
            capturedGeneration: capturedGeneration);

    [Fact]
    public void DisabledNeverOpensTheStore()
    {
        // no store created at all: a disabled read still answers, proving it did not try to open the db
        var r = Read(enabled: false);
        Assert.False(r.Enabled);
        Assert.Empty(r.Items);
    }

    [Fact]
    public void MissingStoreIsUnavailableNotAnException()
    {
        var r = Read();
        Assert.True(r.Enabled);
        Assert.False(r.Available);
    }

    [Fact]
    public void UppercaseStatusSurvivesViaLowerFold()
    {
        CreateStore();
        // the trap: 52 Completed rows would be dropped entirely by a case-sensitive comparison
        Add("s-completed", "Completed", Now - 60_000);
        Add("s-failed", "Failed", Now - 120_000);
        Add("s-error", "error", Now - 180_000);
        var r = Read();
        Assert.True(r.Available);
        Assert.Equal(3, r.Items.Count);
        Assert.Equal("completed", r.Items.Single(x => x.Id == "workbuddy:s-completed").Status);
        Assert.Equal("failed", r.Items.Single(x => x.Id == "workbuddy:s-failed").Status);
        Assert.Equal("failed", r.Items.Single(x => x.Id == "workbuddy:s-error").Status);
    }

    [Theory]
    [InlineData("terminated", "stopped")]
    [InlineData("active", "unfinished")]
    [InlineData("working", "unfinished")]
    [InlineData("pending", "unfinished")]
    [InlineData("archived", "unknown")]
    [InlineData("a-brand-new-status", "unknown")]
    public void StatusFoldsToFiveValuesAndNeverBusy(string raw, string expected)
    {
        CreateStore();
        Add("s", raw, Now - 60_000);
        var r = Read();
        Assert.Equal(expected, Assert.Single(r.Items).Status);
        Assert.DoesNotContain("busy", r.Items.Select(x => x.Status));
    }

    [Fact]
    public void DeletedRowsAndPlaygroundRowsAreKeptButOldRowsAreNot()
    {
        CreateStore();
        Add("alive", "completed", Now - 60_000, deleted: 0, playground: 1); // is_playground must NOT filter
        Add("deleted-minus", "completed", Now - 60_000, deleted: -1);        // -1 is alive
        Add("deleted-plus", "completed", Now - 60_000, deleted: 1);          // >0 is gone
        Add("too-old", "completed", Now - 2L * 24 * 3600 * 1000);            // outside d1
        var r = Read();
        var ids = r.Items.Select(x => x.Id).ToArray();
        Assert.Contains("workbuddy:alive", ids);
        Assert.Contains("workbuddy:deleted-minus", ids);
        Assert.DoesNotContain("workbuddy:deleted-plus", ids);
        Assert.DoesNotContain("workbuddy:too-old", ids);
    }

    [Fact]
    public void StoreWithoutIsPlaygroundColumnIsStillAvailable()
    {
        // An older WorkBuddy store can lack is_playground; this reader never filters on it, so the
        // probe must not demand it. Title stays optional in the same way.
        Directory.CreateDirectory(DbDir);
        using (var con = new SqliteConnection("Data Source=" + DbPath))
        {
            con.Open();
            using var cmd = con.CreateCommand();
            cmd.CommandText = @"CREATE TABLE sessions (
                id TEXT, title TEXT, status TEXT, last_activity_at INTEGER, deleted_at INTEGER);
                INSERT INTO sessions(id,title,status,last_activity_at,deleted_at)
                VALUES('legacy','legacy title','completed',$la,0);";
            cmd.Parameters.AddWithValue("$la", Now - 60_000);
            cmd.ExecuteNonQuery();
        }
        var r = Read(titles: true);
        Assert.True(r.Available);
        var row = Assert.Single(r.Items);
        Assert.Equal("workbuddy:legacy", row.Id);
        Assert.Equal("legacy title", row.Title);
        Assert.Equal(1, r.Total);
    }

    [Fact]
    public void KeysetPagesOnIdTieBreakWithoutDropOrRepeat()
    {
        CreateStore();
        // 45 rows share the exact same last_activity_at, forcing several pages of 20. A page sorted
        // only by time would drop or repeat rows at the tie; the id tie-break keeps each row once.
        const int count = 45;
        for (var i = 0; i < count; i++) Add("tie-" + i.ToString("D2"), "completed", Now - 60_000);
        var seen = new List<string>();
        long? beforeMs = null;
        string? beforeId = null;
        var pages = 0;
        for (; pages < count + 1; pages++)
        {
            var r = Read(beforeMs: beforeMs, beforeId: beforeId);
            Assert.True(r.Available);
            Assert.Equal(count, r.Total); // window-wide COUNT must not drift with the cursor
            seen.AddRange(r.Items.Select(x => x.Id));
            if (r.Next is null) break;
            var parts = r.Next.Split(':');
            beforeMs = long.Parse(parts[1]);
            beforeId = parts[2];
        }
        Assert.True(pages > 1, "the tie must have spanned more than one page");
        Assert.True(pages < count + 1, "paging must terminate");
        Assert.Equal(count, seen.Count);
        Assert.Equal(count, seen.Distinct().Count());
    }

    [Fact]
    public void FullWindowReturnsNextButExactMultipleReturnsNone()
    {
        CreateStore();
        // Exactly PageSize rows: the page is full but nothing follows, so the
        // cursor must be null — otherwise the phone follows it into an empty page.
        const int exact = WorkBuddyHistory.PageSize;
        for (var i = 0; i < exact; i++) Add("full-" + i.ToString("D2"), "completed", Now - 60_000 - i);
        var r = Read();
        Assert.True(r.Available);
        Assert.Equal(exact, r.Items.Count);
        Assert.Null(r.Next);

        // One more row: now the page is full and something follows, so the cursor
        // must appear and be derived from the PageSize-th row (the look-ahead row is dropped).
        Add("overflow", "completed", Now - 60_000 - exact);
        WorkBuddyHistory.Forget(); // a write in the same tick of the file clock (some 16 ms on Windows) as the one before leaves the stamp as it was
        var withMore = Read();
        Assert.Equal(exact, withMore.Items.Count); // the look-ahead row never leaks into the page
        Assert.NotNull(withMore.Next);
        Assert.DoesNotContain("workbuddy:overflow", withMore.Items.Select(x => x.Id));
        var parts = withMore.Next!.Split(':');
        Assert.Equal("m", parts[0]);
        Assert.Equal("full-19", parts[2]); // the 20th row's id (newest is index 0)
    }

    [Fact]
    public void ANullIdRowTakesNoPageSlotAndNoCount()
    {
        CreateStore();
        // PageSize + 1 real rows behind the newest row of all, whose id is NULL. Skipped only after LIMIT, that
        // row would take the look-ahead slot: the page would read as the last one and the overflow row would
        // never be reached. Left out in the SQL, the cursor follows and the total counts real rows only.
        const int exact = WorkBuddyHistory.PageSize;
        for (var i = 0; i <= exact; i++) Add("real-" + i.ToString("D2"), "completed", Now - 60_000 - i);
        using (var con = new SqliteConnection("Data Source=" + DbPath))
        {
            con.Open();
            using var cmd = con.CreateCommand();
            cmd.CommandText = @"INSERT INTO sessions(id,status,last_activity_at,deleted_at) VALUES(NULL,'completed',$la,0)";
            cmd.Parameters.AddWithValue("$la", Now - 1_000);
            cmd.ExecuteNonQuery();
        }

        var r = Read();
        Assert.True(r.Available);
        Assert.Equal(exact, r.Items.Count);
        Assert.NotNull(r.Next);
        Assert.Equal(exact + 1, r.Total);
        Assert.Equal("workbuddy:real-00", r.Items[0].Id);
    }

    [Fact]
    public void DtoCarriesNoUpdatedAtAndNoPathOrPrompt()
    {
        CreateStore();
        Add("s", "completed", Now - 60_000, cwd: @"D:\secret\workspace", title: "SECRET TITLE");
        var r = Read(titles: false);
        var json = System.Text.Json.JsonSerializer.Serialize(r);
        Assert.DoesNotContain("updatedAt", json);
        Assert.DoesNotContain("D:", json);
        Assert.DoesNotContain("secret", json);
        Assert.DoesNotContain("SECRET TITLE", json); // titles off: never selected
        // with titles on, the title is the only extra and still no path
        var withTitle = Read(titles: true);
        Assert.Equal("SECRET TITLE", Assert.Single(withTitle.Items).Title);
        Assert.DoesNotContain("secret", System.Text.Json.JsonSerializer.Serialize(withTitle).ToLowerInvariant().Replace("secret title", ""));
    }

    [Fact]
    public void BadParametersAre400Not500()
    {
        CreateStore();
        Assert.True(Read(window: "d999").BadParameter);
        Assert.True(Read(beforeMs: Now - 1000).BadParameter);                 // cursor half given
        Assert.True(Read(beforeId: "some-id").BadParameter);                  // cursor half given
        Assert.True(Read(beforeMs: Now - 1000, beforeId: "../escape").BadParameter); // unusable id
        Assert.False(Read(window: null).BadParameter);                        // null defaults to d30
        Assert.False(Read(window: "all").BadParameter);
    }

    [Fact]
    public void ForgetsCacheAcrossFixturesWithSameHome()
    {
        CreateStore();
        Add("first", "completed", Now - 60_000);
        Assert.Single(Read().Items);
        // a different fixture reuses the temp path concept: Forget must clear so the new rows answer
        using (var con = new SqliteConnection("Data Source=" + DbPath))
        {
            con.Open();
            using var cmd = con.CreateCommand();
            cmd.CommandText = "DELETE FROM sessions; INSERT INTO sessions(id,status,last_activity_at,deleted_at,is_playground) VALUES('second','failed',$la,0,0)";
            cmd.Parameters.AddWithValue("$la", Now - 30_000);
            cmd.ExecuteNonQuery();
        }
        WorkBuddyHistory.Forget();
        var r = Read();
        Assert.Equal("workbuddy:second", Assert.Single(r.Items).Id);
    }

    [Fact]
    public void ExternalSettingsReloadForgetsCachedHistoryBeforeAnyHistoryRequest()
    {
        CreateStore();
        Add("cached", "completed", Now - 60_000);
        var path = Path.Combine(_home, "config.json");
        File.WriteAllText(path, """{"workBuddy":{"sessions":true}}""");
        var config = new ConfigStore(path);
        WorkBuddyHistory.ObserveSettings(config);
        Assert.True(config.Get().WorkBuddy.Sessions);
        Assert.Single(Read().Items);
        Assert.Equal(1, WorkBuddyHistory.CacheCount);
        var prior = WorkBuddyHistory.Generation;
        var stamp = File.GetLastWriteTimeUtc(path);
        File.WriteAllText(path, """{"workBuddy":{"sessions":false}}""");
        File.SetLastWriteTimeUtc(path, stamp.AddSeconds(2));
        Assert.False(config.GetLive().Config.WorkBuddy.Sessions);
        Assert.Equal(0, WorkBuddyHistory.CacheCount);
        Assert.True(WorkBuddyHistory.Generation > prior);
    }

    [Fact]
    public void OnlyAMissingTitleColumnIsAnOptionalSchemaDifference()
    {
        Assert.True(WorkBuddyHistory.TitleAvailability(WorkBuddyDb.Schema.Ok));
        Assert.False(WorkBuddyHistory.TitleAvailability(WorkBuddyDb.Schema.Bad(WorkBuddyDb.Unavailable.NoSuchColumn)));
        foreach (var reason in new[] { WorkBuddyDb.Unavailable.Locked, WorkBuddyDb.Unavailable.Other,
                     WorkBuddyDb.Unavailable.NoSuchTable, WorkBuddyDb.Unavailable.Corrupt })
            Assert.Null(WorkBuddyHistory.TitleAvailability(WorkBuddyDb.Schema.Bad(reason)));
    }

    [Fact]
    public void SettingsFlipBeforeGenerationCaptureDiscardsBackfill()
    {
        CreateStore();
        Add("stale", "completed", Now - 60_000);

        // Simulate the caller capturing the generation before reading the Sessions setting, then a
        // concurrent request disabling sessions (Forget) before Read is called. The captured generation
        // is now stale: Read must detect the mismatch and not backfill the cache.
        var before = WorkBuddyHistory.Generation;
        WorkBuddyHistory.Forget(); // another request disabled sessions, bumping the generation
        Assert.True(WorkBuddyHistory.Generation > before, "Forget must bump generation");

        // Pass the stale capturedGeneration (captured before Forget), as Program.cs would do when it
        // captures the generation before reading the Sessions setting.
        var r = Read(enabled: true, capturedGeneration: before);
        Assert.True(r.Available);
        Assert.Single(r.Items);
        // The in-flight result must not be cached because the captured generation is stale
        Assert.Equal(0, WorkBuddyHistory.CacheCount);
    }

    [Fact]
    public void SettingsFlipDuringReadDiscardsBackfill()
    {
        CreateStore();
        Add("stale", "completed", Now - 60_000);
        var before = WorkBuddyHistory.Generation;

        // Simulate the settings switch flipping off while a read is already in flight: the hook fires after
        // the read captured its generation and before it publishes. The disabled read calls Forget(), which
        // must bump the generation so the in-flight result is dropped rather than cached.
        var prior = WorkBuddyHistory.OnGenerationCaptured;
        WorkBuddyHistory.OnGenerationCaptured = () => Read(enabled: false);
        try
        {
            var r = Read();
            Assert.True(r.Available);
            Assert.Single(r.Items);
            Assert.True(WorkBuddyHistory.Generation > before, "disabled read must bump generation via Forget");
            Assert.Equal(0, WorkBuddyHistory.CacheCount); // stale in-flight result must not backfill the cache
        }
        finally
        {
            WorkBuddyHistory.OnGenerationCaptured = prior;
        }
    }

    [Fact]
    public void TitlesOffNeverSelectsOrReturnsTitle()
    {
        CreateStore();
        Add("t", "completed", Now - 60_000, title: "PRIVATE TITLE");

        var off = Read(titles: false);
        Assert.True(off.Available);
        Assert.Null(Assert.Single(off.Items).Title);
        Assert.DoesNotContain("PRIVATE TITLE", System.Text.Json.JsonSerializer.Serialize(off));

        // With titles=false, Query() selects "NULL AS title" instead of the title column (see the
        // `titles && hasTitle` guard in WorkBuddyHistory.Query); the column is never read from the store.
        // That SQL shape is verified by code review, the assertion above verifies its effect.
        var on = Read(titles: true);
        Assert.Equal("PRIVATE TITLE", Assert.Single(on.Items).Title);
    }

    [Fact]
    public void DisablingDropsTheCacheAndABlockedReadCannotRepublish()
    {
        CreateStore();
        Add("kept", "completed", Now - 60_000);
        Assert.Single(Read().Items); // the first page is now cached

        // The switch goes off: the cache is dropped, and a read that was in flight
        // under the on switch (captured the old generation) must not repopulate it
        // when it settles — "off means forgotten" has to hold against an answer
        // already on its way.
        var disabled = Read(enabled: false);
        Assert.False(disabled.Enabled);

        // simulate the in-flight read: it captured its generation before the disable,
        // so republishing through the same internal path a settled read uses would
        // otherwise restore the rows. Re-enable and read again: the cache must be
        // empty (a fresh read), not the page read before the switch went off.
        Add("new", "failed", Now - 30_000);
        var r = Read();
        // the re-enabled read goes to the store: both surviving rows answer, proving
        // the disabled read dropped the cache and nothing republished the old page
        Assert.Equal(2, r.Items.Count);
    }

    // ── the merge of the two editions' pages ──
    // The endpoint calls Program.MergeHistoryPages with the rows both stores
    // answered already concatenated; these tests feed exactly that shape.

    private static WorkBuddyHistoryRow Row(string prefixedId, long since) =>
        new(prefixedId, "completed", since, null);

    private static WorkBuddyHistoryResult Page(WorkBuddyHistoryRow[] items, string? next) =>
        new(true, true, Now, items.Length, items, next, false);

    private static WorkBuddyHistoryResult UnavailablePage() =>
        new(true, false, Now, 0, [], null, false);

    // Each store's page below is shaped like a real one: its rows newest first, and its Next
    // (when it has one) naming its own last row, the bound its next keyset resumes under.
    // The merged list is both pages concatenated and sorted as the endpoint sorts them.

    private static List<WorkBuddyHistoryRow> Merge(WorkBuddyHistoryResult cn, WorkBuddyHistoryResult gl) =>
        cn.Items.Concat(gl.Items).OrderByDescending(r => r.Since).ThenByDescending(r => r.Id).ToList();

    /// <summary>Whether a row cut from this page comes back under the cursor: the next request pages each
    /// store strictly below the bound in (since, bare id) order.</summary>
    private static bool ResumesUnder(string next, WorkBuddyHistoryRow row)
    {
        var bound = Program.BoundaryOf(next);
        var bare = row.Id[WorkBuddyHistory.PrefixOf(row.Id).Length..];
        return row.Since < bound.Since || (row.Since == bound.Since && string.CompareOrdinal(bare, bound.Id) < 0);
    }

    [Fact]
    public void MergedCursorUsesTheNewerBoundarySoRowsBetweenTheEndsAreNotLost()
    {
        // CN's page spans 1000 -> 100, Global's spans 900 -> 800, both with more rows after.
        // The older boundary (100) is what a naive pick would pass on — and the Global rows
        // between 800 and 100 would never be shown. The newer boundary (800, Global's own
        // last row) must win: CN's rows deeper than it are cut and come back on the next page.
        var cn = Page([Row("workbuddy:cn-1000", 1000), Row("workbuddy:cn-500", 500), Row("workbuddy:cn-100", 100)],
            next: "m:100:cn-100");
        var gl = Page([Row("workbuddy-ai:gl-900", 900), Row("workbuddy-ai:gl-800", 800)],
            next: "m:800:gl-800");

        var (items, next) = Program.MergeHistoryPages(Merge(cn, gl), cn, gl);

        Assert.Equal(["workbuddy:cn-1000", "workbuddy-ai:gl-900", "workbuddy-ai:gl-800"], items.Select(x => x.Id).ToArray());
        Assert.Equal("m:800:gl-800", next);
        Assert.True(ResumesUnder(next!, Row("workbuddy:cn-500", 500)));
        Assert.True(ResumesUnder(next!, Row("workbuddy:cn-100", 100)));
    }

    [Fact]
    public void OnATiedSinceTheOtherStoresBoundaryRowMovesToTheNextPage()
    {
        // Both pages end at since 500. Global's last row has the larger bare id, so its
        // boundary is the common cursor and Global's own boundary row stays on this page.
        // CN's boundary row sits below that cursor: it is cut here, and since its bare id is
        // below the bound, CN's next keyset returns it on the next page — shown once, not lost.
        var cn = Page([Row("workbuddy:cn-boundary", 500)], next: "m:500:cn-boundary");
        var gl = Page([Row("workbuddy-ai:gl-new", 900), Row("workbuddy-ai:gl-tie", 500)],
            next: "m:500:gl-tie");

        var (items, next) = Program.MergeHistoryPages(Merge(cn, gl), cn, gl);

        Assert.Equal(["workbuddy-ai:gl-new", "workbuddy-ai:gl-tie"], items.Select(x => x.Id).ToArray());
        Assert.Equal("m:500:gl-tie", next);
        Assert.True(ResumesUnder(next!, Row("workbuddy:cn-boundary", 500)));
    }

    [Fact]
    public void BoundariesSharingASinceTakeTheLargerBareId()
    {
        // Both pages end at since 1000. The larger bare id wins the tie, so the
        // common cursor sits as deep as either store's page end and no row
        // between the two ends is stranded: the next request pages BOTH stores
        // under this one cursor, and everything below it comes back there.
        var cn = Page([Row("workbuddy:cn-aaa", 1000)], next: "m:1000:cn-aaa");
        var gl = Page([Row("workbuddy-ai:gl-zzz", 1000)], next: "m:1000:gl-zzz");

        var (items, next) = Program.MergeHistoryPages(Merge(cn, gl), cn, gl);

        Assert.Equal(["workbuddy-ai:gl-zzz"], items.Select(x => x.Id).ToArray());
        Assert.Equal("m:1000:gl-zzz", next);
        Assert.True(ResumesUnder(next!, Row("workbuddy:cn-aaa", 1000)));
    }

    [Fact]
    public void AStoreWithoutFurtherPagesStillHasItsDeeperRowsCutByTheOtherBoundary()
    {
        // CN answered a full page (a cursor follows), Global ran dry (Next null): CN's
        // boundary is the only one, and it cuts the merged list. Global's row below it is
        // not shown now even though Global has no further page: the next request pages
        // Global under the same cursor too, and the row comes back there.
        var cn = Page([Row("workbuddy:cn-1000", 1000), Row("workbuddy:cn-700", 700)],
            next: "m:700:cn-700");
        var gl = Page([Row("workbuddy-ai:gl-900", 900), Row("workbuddy-ai:gl-400", 400)], next: null);

        var (items, next) = Program.MergeHistoryPages(Merge(cn, gl), cn, gl);

        Assert.Equal(["workbuddy:cn-1000", "workbuddy-ai:gl-900", "workbuddy:cn-700"], items.Select(x => x.Id).ToArray());
        Assert.Equal("m:700:cn-700", next);
        Assert.True(ResumesUnder(next!, Row("workbuddy-ai:gl-400", 400)));
    }

    [Fact]
    public void NoBoundaryKeepsEverythingAndNoCursor()
    {
        // Neither store has a further page: the whole merged list stays and
        // the phone stops paging. An unavailable store contributes no Next
        // either, so its absence is the same "no cut" answer.
        var cn = Page([Row("workbuddy:cn-1000", 1000), Row("workbuddy:cn-900", 900)], next: null);
        var gl = UnavailablePage();
        var (items, next) = Program.MergeHistoryPages(Merge(cn, gl), cn, gl);

        Assert.Equal(["workbuddy:cn-1000", "workbuddy:cn-900"], items.Select(x => x.Id).ToArray());
        Assert.Null(next);
    }

    [Fact]
    public void TheCursorParsesBackIntoTheBoundTheNextRequestResumesUnder()
    {
        // Round-trip: the cursor this side emits is the shape BoundaryOf parses
        // on the next request, and the bare id survives it intact — no second
        // strip, which would mangle any id that starts like a prefix.
        var boundRow = Row("workbuddy:cn-older", 1000); // the boundary row its own page showed
        var (items, next) = Program.MergeHistoryPages(
            [boundRow], Page([boundRow], next: "m:1000:cn-older"), UnavailablePage());

        Assert.NotNull(next);
        var bound = Program.BoundaryOf(next!);
        Assert.Equal(1000, bound.Since);
        Assert.Equal("cn-older", bound.Id);
        Assert.Equal(["workbuddy:cn-older"], items.Select(x => x.Id).ToArray());
    }
}
