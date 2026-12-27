using System.Net;
using System.Reflection;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using PhoneBox.Agent;
using Xunit;

/// <summary>
/// The Basalt poll (the widget's card): what one refresh reads from the engine's /health, /v1/models and
/// /metrics, what a failing part costs, that the poll loop stays asleep until a phone widget asks for the card,
/// and that an address change never shows the old engine's data as the new one's.
/// The engine is a fake handler; the settings are a real config file so the key and the address come from there.
/// </summary>
public sealed class BasaltMonitorTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("basalt-test").FullName;

    private const string Health = """{"status":"ok","model":"qwen4-35b-a3b","loaded":true,"loading":false,"max_context":32768,"images":true}""";
    private const string Models = """{"data":[{"id":"m1","status":{"value":"loaded"},"asleep":false,"meta":{"n_ctx":8192},"architecture":{"input_modalities":["text","image"]}},{"id":"m2","status":{"value":"unloaded"},"asleep":true}]}""";
    // the parts of the engine's /metrics the card shows, with numbers that expose the rounding (195.123456 -> 195.1)
    private const string MetricsJson = """
        {"engine":{"version":"0.10.0","expert_total":10240,"expert_slots":5353},
         "live":{"state":"decoding","tok_s":195.123456,
                 "slots":{"total":5,"active":1,"queue_depth":0},
                 "kv":{"used_tokens":91204,"capacity_tokens":756984}},
         "totals":{"requests":7626,"prompt":648157577,"reused":602819499},
         "history":{"tok_s":[0,12.34,56.78]},
         "experts_map":{"tier":[0,2],"routed":[10.14,3.36]}}
        """;

    [Fact(DisplayName = "One refresh reads the health answer and, with a key, the model list and the engine's numbers")]
    public async Task RefreshReadsHealthAndModels()
    {
        var engine = Engine(PathRespond);
        var mon = Monitor(engine, apiKey: "k1");
        await mon.RefreshAsync();
        var s = mon.Snapshot()!;
        Assert.True(s.Connected);
        Assert.Null(s.Error);
        Assert.Equal("ok", s.Status);
        Assert.Equal("qwen4-35b-a3b", s.Model);
        Assert.True(s.Loaded);
        Assert.False(s.Loading);
        Assert.Equal(32768, s.MaxContext);
        Assert.True(s.Images);
        Assert.Equal(2, s.Models.Count);
        Assert.Equal("m1", s.Models[0].Id);
        Assert.True(s.Models[0].Loaded);
        Assert.False(s.Models[0].Asleep);
        Assert.Equal(8192, s.Models[0].Context);
        Assert.True(s.Models[0].Image);
        Assert.Equal("m2", s.Models[1].Id);
        Assert.False(s.Models[1].Loaded);
        Assert.True(s.Models[1].Asleep);
        Assert.Null(s.Models[1].Context);
        Assert.False(s.Models[1].Image);
        // the engine's own numbers: read as given, floats rounded to a tenth
        var m = s.Metrics!;
        Assert.Equal("0.10.0", m.Version);
        Assert.Equal("decoding", m.State);
        Assert.Equal(195.1, m.TokS);
        Assert.Equal(5, m.SlotsTotal);
        Assert.Equal(1, m.SlotsActive);
        Assert.Equal(0, m.QueueDepth);
        Assert.Equal(91204, m.KvUsed);
        Assert.Equal(756984, m.KvCapacity);
        Assert.Equal(7626, m.Requests);
        Assert.Equal(648157577, m.PromptTokens);
        Assert.Equal(602819499, m.ReusedTokens);
        Assert.Equal(new double[] { 0, 12.3, 56.8 }, m.History);
        Assert.Equal(10240, m.ExpertTotal);
        Assert.Equal(5353, m.ExpertSlots);
        Assert.Equal(new int[] { 0, 2 }, m.ExpertTier);
        Assert.Equal(new double[] { 10.1, 3.4 }, m.ExpertRouted);
    }

    [Fact(DisplayName = "The key signs the model list and the metrics; /health carries none")]
    public async Task KeyGoesToTheKeyedEndpointsOnly()
    {
        var engine = Engine(PathRespond);
        var mon = Monitor(engine, apiKey: "k1");
        await mon.RefreshAsync();
        var health = Assert.Single(engine.Calls, c => c.Path.EndsWith("/health"));
        var models = Assert.Single(engine.Calls, c => c.Path.EndsWith("/v1/models"));
        var metrics = Assert.Single(engine.Calls, c => c.Path.EndsWith("/metrics"));
        Assert.Null(health.Auth); // /health needs no key, and the phone's credentials never travel here
        Assert.Equal("Bearer k1", models.Auth);
        Assert.Equal("Bearer k1", metrics.Auth);

        var noKey = Engine((path, _) => Json(HttpStatusCode.OK, Health));
        var mon2 = Monitor(noKey, apiKey: null);
        await mon2.RefreshAsync();
        Assert.Single(noKey.Calls); // no key: only /health, the 401-answering endpoints are never asked
        Assert.True(mon2.Snapshot()!.Connected);
        Assert.Empty(mon2.Snapshot()!.Models);
        Assert.Null(mon2.Snapshot()!.Metrics);
    }

    [Fact(DisplayName = "A failing model list or metrics on its own leaves the healthy engine connected")]
    public async Task PartFailureLeavesTheEngineConnected()
    {
        // a mistyped key: the keyed endpoints answer 401 - the engine runs, the status strip must say so
        var engine = Engine((path, _) => path.EndsWith("/health") ? Json(HttpStatusCode.OK, Health)
            : Json(HttpStatusCode.Unauthorized, """{"error":"bad key"}"""));
        var mon = Monitor(engine, apiKey: "k1");
        await mon.RefreshAsync();
        var s = mon.Snapshot()!;
        Assert.True(s.Connected);
        Assert.Null(s.Error);
        Assert.Equal("ok", s.Status);
        Assert.Empty(s.Models);
        Assert.Null(s.Metrics);

        // a failing metrics answer on its own: the numbers go missing, the list and the status stay
        var engine2 = Engine((path, _) => path.EndsWith("/health") ? Json(HttpStatusCode.OK, Health)
            : path.EndsWith("/metrics") ? Json(HttpStatusCode.InternalServerError, "boom")
            : Json(HttpStatusCode.OK, Models));
        var mon2 = Monitor(engine2, apiKey: "k1");
        await mon2.RefreshAsync();
        var s2 = mon2.Snapshot()!;
        Assert.True(s2.Connected);
        Assert.Equal(2, s2.Models.Count);
        Assert.Null(s2.Metrics);
    }

    [Fact(DisplayName = "A failing health answer is offline with the error kind, and nothing stale is kept")]
    public async Task HealthFailureIsOffline()
    {
        var engine = Engine((path, _) => path.EndsWith("/health") ? Json(HttpStatusCode.InternalServerError, "boom") : Json(HttpStatusCode.OK, Models));
        var mon = Monitor(engine, apiKey: "k1");
        await mon.RefreshAsync();
        var s = mon.Snapshot()!;
        Assert.False(s.Connected);
        Assert.Equal("unreachable", s.Error);
        Assert.Null(s.Model);
        Assert.Empty(s.Models);
    }

    [Fact(DisplayName = "A health call that gives up in time reports the timeout kind")]
    public async Task HealthTimeoutIsReportedAsTimeout()
    {
        var mon = new BasaltMonitor(Config(), NullLogger<BasaltMonitor>.Instance)
        {
            UrlOverride = "http://engine.test:8080",
            HttpHandler = new Hanging(),
            RestCallTimeout = TimeSpan.FromMilliseconds(150),
        };
        await mon.RefreshAsync();
        var s = mon.Snapshot()!;
        Assert.False(s.Connected);
        Assert.Equal("timeout", s.Error);
    }

    [Fact(DisplayName = "An address that is not one keeps the snapshot null and the widget told \"set the address\"")]
    public async Task NoAddressKeepsTheSnapshotNull()
    {
        foreach (var url in new[] { "", "not a url", "ftp://engine.test" })
        {
            var mon = Monitor(Engine((_, _) => Json(HttpStatusCode.OK, Health)), apiKey: "k1");
            mon.UrlOverride = url;
            Assert.False(mon.HasAddress);
            await mon.RefreshAsync(); // must not throw and must not publish
            Assert.Null(mon.Snapshot());
        }
    }

    [Fact(DisplayName = "An address change hides the old engine's snapshot until the new one is read")]
    public async Task AnAddressChangeHidesTheOldEngine()
    {
        var engine = Engine((path, _) => Json(HttpStatusCode.OK, path.EndsWith("/health") ? Health : Models));
        var mon = Monitor(engine, apiKey: "k1");
        mon.UrlOverride = "http://a.test:8080";
        await mon.RefreshAsync();
        Assert.NotNull(mon.Snapshot());
        mon.UrlOverride = "http://b.test:8081";
        // the published snapshot belongs to the old address: showing it as the new engine's would be a lie
        Assert.Null(mon.Snapshot());
        await mon.RefreshAsync();
        Assert.NotNull(mon.Snapshot());
        Assert.True(mon.Snapshot()!.Connected);
    }

    [Fact(DisplayName = "A changed address refreshes at once only while a phone widget has asked")]
    public async Task AddressChangeRefreshNeedsARecentAsk()
    {
        var engine = Engine(PathRespond);
        var mon = Monitor(engine, apiKey: "k1");
        var generation = (int)typeof(BasaltMonitor).GetField("_addressGeneration", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(mon)!;
        var refresh = typeof(BasaltMonitor).GetMethod("RefreshAfterAddressChangeAsync", BindingFlags.NonPublic | BindingFlags.Instance)!;
        // an idle panel is not watching the new engine: the change must not ask it for nobody
        await (Task)refresh.Invoke(mon, [CancellationToken.None, generation])!;
        Assert.Empty(engine.Calls);
        // a widget has asked within the idle gap: the new engine is read at once, not at the next poll
        mon.NotePhoneAsk();
        await (Task)refresh.Invoke(mon, [CancellationToken.None, generation])!;
        Assert.NotEmpty(engine.Calls);
    }

    [Fact(DisplayName = "Cancelling a refresh source its owner already disposed does not end the watcher")]
    public void CancelRefreshSurvivesADisposedSource()
    {
        // the race: CancelRefresh takes _activeRefresh just before RefreshAsync's finally disposes it.
        // Cancel on a disposed source throws ObjectDisposedException; the watcher must survive it.
        var mon = new BasaltMonitor(NullLogger<BasaltMonitor>.Instance);
        var field = typeof(BasaltMonitor).GetField("_activeRefresh", BindingFlags.NonPublic | BindingFlags.Instance)!;
        var disposed = new CancellationTokenSource();
        disposed.Cancel();
        disposed.Dispose();
        field.SetValue(mon, disposed);
        typeof(BasaltMonitor).GetMethod("CancelRefresh", BindingFlags.NonPublic | BindingFlags.Instance)!
            .Invoke(mon, null); // must not throw
        Assert.Null(field.GetValue(mon));
    }

    [Fact(DisplayName = "The metrics arrays are capped, however long the engine sends them")]
    public async Task MetricsIsCapped()
    {
        var many = string.Join(",", Enumerable.Range(0, 1500).Select(_ => "12.34"));
        var body = "{\"live\":{\"tok_s\":12.34},\"history\":{\"tok_s\":[" + many + "]},"
            + "\"experts_map\":{\"tier\":[" + many.Replace("12.34", "0") + "],\"routed\":[" + many + "]}}";
        var mon = Monitor(Engine((_, _) => Json(HttpStatusCode.OK, body)), apiKey: "k1");
        await mon.RefreshAsync();
        var m = mon.Snapshot()!.Metrics!;
        // the cap keeps a future engine from making the agent buffer more than the card can draw
        Assert.Equal(1024, m.History!.Count);
        Assert.Equal(1024, m.ExpertTier!.Count);
        Assert.Equal(1024, m.ExpertRouted!.Count);
        Assert.Equal(12.3, m.History[0]);
    }

    [Fact(DisplayName = "A number too big to hold reads as null instead of breaking the answer")]
    public async Task NonFiniteNumbersAreNotPublished()
    {
        // 1e400 parses as infinity: published as it is, it would fail the answer's JSON serialization on
        // every ask until a later refresh replaced the snapshot
        var body = """{"live":{"tok_s":1e400},"history":{"tok_s":[12.34,1e400,-1e400]},"experts_map":{"tier":[0],"routed":[3.36,1e400]}}""";
        var mon = Monitor(Engine((_, _) => Json(HttpStatusCode.OK, body)), apiKey: "k1");
        await mon.RefreshAsync();
        var m = mon.Snapshot()!.Metrics!;
        Assert.Null(m.TokS);
        Assert.Equal(new double[] { 12.3 }, m.History);
        Assert.Equal(new double[] { 3.4 }, m.ExpertRouted);
    }

    [Fact(DisplayName = "The poll loop stays asleep until a phone widget has asked for the card")]
    public void IdleGate()
    {
        var mon = new BasaltMonitor(NullLogger<BasaltMonitor>.Instance);
        Assert.False(mon.RecentlyAsked()); // an idle panel costs the engine nothing at all
        mon.NotePhoneAsk();
        Assert.True(mon.RecentlyAsked());
    }

    // --- fixtures ---

    private static HttpResponseMessage PathRespond(string path, string? _)
        => path.EndsWith("/health") ? Json(HttpStatusCode.OK, Health)
         : path.EndsWith("/metrics") ? Json(HttpStatusCode.OK, MetricsJson)
         : Json(HttpStatusCode.OK, Models);

    private BasaltMonitor Monitor(FakeEngine engine, string? apiKey)
        => new BasaltMonitor(Config(apiKey), NullLogger<BasaltMonitor>.Instance)
        {
            UrlOverride = "http://engine.test:8080",
            HttpHandler = engine,
        };

    private ConfigStore Config(string? apiKey = null)
    {
        var path = Path.Combine(_dir, $"config-{Guid.NewGuid():N}.json");
        File.WriteAllText(path, """{"basalt":{"url":"http://engine.test:8080","apiKey":""" + (apiKey is null ? "null" : "\"" + apiKey + "\"") + """}}""");
        return new ConfigStore(path);
    }

    private static FakeEngine Engine(Func<string, string?, HttpResponseMessage> respond) => new(respond);

    private static HttpResponseMessage Json(HttpStatusCode code, string body)
        => new(code) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    /// <summary>The fake engine: records what was asked (path and the key it carried) and answers as told.</summary>
    private sealed class FakeEngine(Func<string, string?, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<(string Path, string? Auth)> Calls { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var path = request.RequestUri!.AbsolutePath;
            var auth = request.Headers.Authorization?.ToString();
            Calls.Add((path, auth));
            return Task.FromResult(respond(path, auth));
        }
    }

    /// <summary>An engine that never answers: the call's own deadline ends it.</summary>
    private sealed class Hanging : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, ct);
            return new HttpResponseMessage(); // unreachable: the deadline ends the call first
        }
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }
}
