using Microsoft.Extensions.Logging.Abstractions;
using PhoneBox.Agent;
using Xunit;

/// <summary>
/// The CodexBar CLI runs only while something reads the quotas (a widget, a rule, or a GET /api/quotas a moment ago),
/// drops what it read when nothing does, and never runs sooner than its own schedule when reading starts again. The
/// CLI, its reading and the clock are the test's: nothing here starts a program or reaches a network.
/// </summary>
public sealed class CodexBarGateTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"phonebox-codexbar-gate-{Guid.NewGuid():N}.json");
    private long _now = 1_000_000;
    private int _runs;

    private const string Clock = """{"id":"c","title":"C","widgets":[{"id":"k","type":"clock","x":0,"y":0,"w":4,"h":3,"options":{"status":false}}]}""";
    private const string QuotasPage = """{"id":"q","title":"Q","widgets":[{"id":"w","type":"quotas","x":0,"y":0,"w":6,"h":4}]}""";

    public void Dispose() { File.Delete(_path); File.Delete(_path + ".bak"); }

    private ConfigStore Store(string pages)
    {
        File.WriteAllText(_path, "{\"pages\":[" + pages + "]}");
        return new ConfigStore(_path);
    }

    private void Pages(ConfigStore store, string pages) => Assert.Null(store.Save("{\"pages\":[" + pages + "]}"));

    private QuotaMonitor Monitor(ConfigStore store) => new(store, NullLogger<QuotaMonitor>.Instance)
    {
        Ticks = () => _now,
        FindCodexBar = () => "codexbar",
        ReadCodexBar = (_, _) =>
        {
            _runs++;
            IReadOnlyList<QuotaProvider> read = [new("cursor", "Cursor", "", [new QuotaLimit("Month", 40, null, null, "ok")], null, 1, null, Source: "codexbar")];
            return Task.FromResult(read);
        },
    };

    private static bool HasCursor(QuotaMonitor m) => m.Snapshot().Any(p => p.Id == "cursor");

    [Theory]
    [InlineData("""{"pages":[{"id":"q","title":"Q","widgets":[{"id":"w","type":"quotas","x":0,"y":0,"w":6,"h":4}]}]}""", true)]
    [InlineData("""{"pages":[{"id":"q","title":"Q","widgets":[{"id":"w","type":"codexbar","x":0,"y":0,"w":6,"h":4}]}]}""", true)]
    [InlineData("""{"pages":[{"id":"q","title":"Q","widgets":[{"id":"w","type":"quotaring","x":0,"y":0,"w":2,"h":2}]}]}""", true)]
    [InlineData("""{"pages":[{"id":"q","title":"Q","widgets":[{"id":"w","type":"clock","x":0,"y":0,"w":4,"h":3}]}]}""", true)]
    [InlineData("""{"pages":[{"id":"q","title":"Q","widgets":[{"id":"w","type":"pet","x":0,"y":0,"w":4,"h":3}]}]}""", true)]
    [InlineData("""{"pages":[{"id":"q","title":"Q","widgets":[{"id":"w","type":"html","x":0,"y":0,"w":4,"h":3}]}]}""", true)]
    [InlineData("""{"pages":[{"id":"q","title":"Q","widgets":[{"id":"s","type":"stack","x":0,"y":0,"w":6,"h":4,"options":{"widgets":[{"id":"c1","type":"quotas","enabled":true}]}}]}]}""", true)]
    [InlineData("""{"pages":[{"id":"c","title":"C","widgets":[{"id":"k","type":"clock","x":0,"y":0,"w":4,"h":3,"options":{"status":false}}]}],"rules":[{"id":"r","when":"quota-above","then":"shortcut","enabled":true}]}""", true)]
    [InlineData("""{"pages":[{"id":"c","title":"C","widgets":[{"id":"k","type":"clock","x":0,"y":0,"w":4,"h":3,"options":{"status":false}}]}],"rules":[{"id":"r","when":"quota-stale","then":"shortcut","enabled":true}]}""", true)]
    [InlineData("""{"pages":[{"id":"c","title":"C","widgets":[{"id":"k","type":"clock","x":0,"y":0,"w":4,"h":3,"options":{"status":false}}]}]}""", false)]
    [InlineData("""{"pages":[{"id":"q","title":"Q","widgets":[{"id":"w","type":"pet","x":0,"y":0,"w":4,"h":3,"options":{"reactQuota":false}}]}]}""", false)]
    [InlineData("""{"pages":[{"id":"c","title":"C","widgets":[{"id":"k","type":"clock","x":0,"y":0,"w":4,"h":3,"options":{"status":false}}]},{"id":"q","title":"Q","enabled":false,"widgets":[{"id":"w","type":"quotas","x":0,"y":0,"w":6,"h":4}]}]}""", false)]
    [InlineData("""{"pages":[{"id":"c","title":"C","widgets":[{"id":"k","type":"clock","x":0,"y":0,"w":4,"h":3,"options":{"status":false}}]}],"rules":[{"id":"r","when":"quota-above","then":"shortcut","enabled":false}]}""", false)]
    public void OnlyWhatShowsOrWatchesTheQuotasReadsThem(string json, bool reads)
    {
        File.WriteAllText(_path, json);
        Assert.Equal(reads, new ConfigStore(_path).Get().ReadsQuotas());
    }

    [Fact]
    public async Task NothingReadsThemNoRunAndWhatWasReadIsDropped()
    {
        var m = Monitor(Store(Clock));
        m.SetStateForTest(external: [new("cursor", "Cursor", "", [], null, 1, null, Source: "codexbar")]);
        await m.CodexBarTickAsync(default);
        Assert.Equal(0, _runs);
        Assert.False(HasCursor(m));
    }

    [Fact]
    public async Task ReadingAgainNeverRunsTheCliSoonerThanItsSchedule()
    {
        var store = Store(QuotasPage);
        var m = Monitor(store);
        await m.CodexBarTickAsync(default);
        Assert.Equal(1, _runs);
        Assert.True(HasCursor(m));

        // the widget goes: what was read goes with it
        Pages(store, Clock);
        await m.CodexBarTickAsync(default);
        Assert.False(HasCursor(m));

        // back a minute later, and again and again: not before the 3 minutes since the last run
        _now += 60_000;
        Pages(store, QuotasPage);
        await m.CodexBarTickAsync(default);
        Pages(store, Clock);
        await m.CodexBarTickAsync(default);
        Pages(store, QuotasPage);
        await m.CodexBarTickAsync(default);
        Assert.Equal(1, _runs);

        _now += 120_001;
        await m.CodexBarTickAsync(default);
        Assert.Equal(2, _runs);
        Assert.True(HasCursor(m));
    }

    [Fact]
    public async Task ARefreshWhileNothingReadsThemDoesNotRunTheCliWhenAWidgetComesBack()
    {
        var store = Store(QuotasPage);
        var m = Monitor(store);
        await m.CodexBarTickAsync(default);
        Assert.Equal(1, _runs);
        Pages(store, Clock);
        _now += 30_000;
        m.RefreshRequested(); // /api/refresh while nothing reads them
        Pages(store, QuotasPage);
        m.CodexBarRefreshAsked(); // the loop takes it after the widget came back
        await m.CodexBarTickAsync(default);
        Assert.Equal(1, _runs); // within the 3 minutes: no run

        // the same with a GET /api/quotas between the refresh and the loop
        Pages(store, Clock);
        m.RefreshRequested();
        m.Asked();
        m.CodexBarRefreshAsked();
        await m.CodexBarTickAsync(default);
        Assert.Equal(1, _runs);

        // a refresh while a widget shows them runs it at once, as before
        Pages(store, QuotasPage);
        m.RefreshRequested();
        m.CodexBarRefreshAsked();
        await m.CodexBarTickAsync(default);
        Assert.Equal(2, _runs);
    }

    [Fact]
    public async Task AReadingThatEndsAfterTheLastReaderWentIsNotKept()
    {
        var store = Store(QuotasPage);
        var m = new QuotaMonitor(store, NullLogger<QuotaMonitor>.Instance)
        {
            Ticks = () => _now,
            FindCodexBar = () => "codexbar",
            ReadCodexBar = (_, _) =>
            {
                _runs++;
                Pages(store, Clock); // the widget goes while the CLI runs
                IReadOnlyList<QuotaProvider> read = [new("cursor", "Cursor", "", [new QuotaLimit("Month", 40, null, null, "ok")], null, 1, null, Source: "codexbar")];
                return Task.FromResult(read);
            },
        };
        await m.CodexBarTickAsync(default);
        Assert.Equal(1, _runs);
        Assert.False(HasCursor(m));
        // and its schedule stands: back within the 3 minutes, no run
        _now += 60_000;
        Pages(store, QuotasPage);
        await m.CodexBarTickAsync(default);
        Assert.Equal(1, _runs);
    }

    [Fact]
    public async Task ARequestForTheQuotasKeepsThemReadForTenMinutes()
    {
        var m = Monitor(Store(Clock));
        Assert.False(m.QuotasRead());
        m.Asked();
        Assert.True(m.QuotasRead());
        await m.CodexBarTickAsync(default);
        Assert.Equal(1, _runs);

        _now += QuotaMonitor.AskedKeepsMs - 1;
        Assert.True(m.QuotasRead());
        _now += 2;
        Assert.False(m.QuotasRead());
        await m.CodexBarTickAsync(default);
        Assert.False(HasCursor(m));
        Assert.Equal(1, _runs);
    }
}
