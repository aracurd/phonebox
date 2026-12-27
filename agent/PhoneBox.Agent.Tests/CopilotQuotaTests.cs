using Microsoft.Extensions.Logging.Abstractions;
using PhoneBox.Agent;
using Xunit;

[Collection("Process deadline")]
public sealed class CopilotQuotaTests : IDisposable
{
    private const string Both = """["github.com","example.ghe.com"]""";
    private const string Enterprise = "copilot@example.ghe.com";
    private const string Auth = "Run gh auth login to sign in to GitHub.";
    private const string Invalid = "GitHub did not report usable Copilot quotas.";
    private const string Refused = "GitHub refused the Copilot quota request.";
    private const string Network = "Could not reach GitHub for Copilot quotas.";
    private static long NowMs => Now.ToUnixTimeMilliseconds();
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "pb-copilot-" + Guid.NewGuid());
    private static readonly DateTimeOffset Now = new(2026, 12, 17, 12, 0, 0, TimeSpan.Zero);

    // Quota-only excerpts of responses recorded in junhoyeo/tokscale#947 and stablyai/orca#56769.
    private const string Paid = """
        {"copilot_plan":"business","token_based_billing":true,"quota_snapshots":{
          "premium_interactions":{"percent_remaining":59.9,"remaining":5996,"entitlement":10000}
        }}
        """;
    private const string Free = """
        {"access_type_sku":"free_limited_copilot","copilot_plan":"individual","quota_reset_date":"2027-01-01",
         "quota_snapshots":{
          "premium_interactions":{"has_quota":false,"entitlement":0,"remaining":0,"percent_remaining":0},
          "chat":{"entitlement":200,"remaining":200},
          "completions":{"entitlement":2000,"remaining":2000}
        }}
        """;

    [Fact]
    public void ARecordedPaidReadingUsesGitHubsPercentageAheadOfTheCounts()
    {
        var reading = QuotaMonitor.ParseCopilotQuota(Paid, Now.ToUnixTimeMilliseconds());
        Assert.NotNull(reading);
        var premium = Assert.Single(reading.Limits);
        Assert.Equal("Premium requests", premium.Label);
        Assert.Equal(40.1, premium.Percent, precision: 6);
    }

    [Fact]
    public void ARecordedFreeReadingShowsTheLimitedWindowsAndTheirResetButNoPremiumAllowance()
    {
        var reading = QuotaMonitor.ParseCopilotQuota(Free, Now.ToUnixTimeMilliseconds());
        Assert.NotNull(reading);
        Assert.Equal(["Chat", "Completions"], reading.Limits.Select(l => l.Label));
        Assert.All(reading.Limits, limit =>
        {
            Assert.Equal(0, limit.Percent);
            Assert.Equal(new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds(), limit.ResetsAt);
        });
    }

    [Fact]
    public void OverageIsFullUsageAndAnUnlimitedWindowIsNotShown()
    {
        const string json = """
            {"quota_reset_date":"2027-01-01T00:00:00Z","quota_snapshots":{
              "premium_interactions":{"entitlement":20000,"remaining":-6,"percent_remaining":0,"unlimited":false},
              "chat":{"unlimited":true,"percent_remaining":100}
            }}
            """;
        var reading = QuotaMonitor.ParseCopilotQuota(json, Now.ToUnixTimeMilliseconds());
        Assert.NotNull(reading);
        var premium = Assert.Single(reading.Limits);
        Assert.Equal(100, premium.Percent);
        Assert.Equal(new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds(), premium.ResetsAt);
    }

    [Theory]
    [InlineData(null, true, "quotaring", """{"provider":"copilot"}""", false)]
    [InlineData("""["claude"]""", true, "quotas", """{"providers":["copilot"]}""", false)]
    [InlineData("""["copilot"]""", false, "codexbar", """{}""", false)]
    [InlineData("""["copilot"]""", true, "clock", """{"status":false}""", false)]
    [InlineData("""["copilot"]""", true, "quotas", """{"providers":["claude"]}""", false)]
    [InlineData("""["copilot"]""", true, "quotas", """{}""", true)]
    [InlineData("""["copilot"]""", true, "quotaring", """{"provider":"copilot"}""", true)]
    public async Task OnlyAnOptedInVisibleProviderRunsGh(string? providers, bool pageEnabled, string widget, string options, bool wanted)
    {
        var store = Store();
        Configure(store, providers, options, pageEnabled, widget);
        var gh = new Gh();
        using var monitor = gh.Monitor(store);
        await monitor.CopilotTickAsync(default);
        Assert.Equal(wanted ? 3 : 0, gh.Commands);
        Assert.Equal(wanted ? 1 : 0, monitor.Snapshot().Count);
    }

    [Fact]
    public void ParserAcceptsHostIdentity()
    {
        var reading = QuotaMonitor.ParseCopilotQuota(Paid, NowMs, Enterprise, "GitHub Copilot · example.ghe.com");
        Assert.Equal(Enterprise, reading?.Id);
        Assert.Equal("GitHub Copilot · example.ghe.com", reading?.Name);
        Assert.True(QuotaMonitor.IsCopilotHost("EXAMPLE.GHE.COM"));
        Assert.False(QuotaMonitor.IsCopilotHost(".ghe.com"));
    }

    [Theory]
    [InlineData(null, "github.com", "copilot")]
    [InlineData("[]", null, null)]
    [InlineData("""["github.example.com"]""", null, null)]
    [InlineData("""["example.ghe.com"]""", "example.ghe.com", Enterprise)]
    public async Task OnlySelectedCloudHostsArePolled(string? hosts, string? host, string? id)
    {
        var store = Store();
        Configure(store, hosts: hosts);
        var gh = new Gh();
        using var monitor = gh.Monitor(store);
        await monitor.CopilotTickAsync(default);
        if (host is null)
        {
            Assert.Empty(gh.Calls);
            Assert.Empty(monitor.Snapshot());
            return;
        }
        Assert.Equal(host, Assert.Single(gh.Calls));
        var card = Assert.Single(monitor.Snapshot());
        Assert.Equal(id, card.Id);
        Assert.Equal("GitHub Copilot", card.Name);
        Assert.Single(card.Limits);
        Configure(store, hosts: "[]");
        await monitor.CopilotTickAsync(default);
        Assert.Empty(monitor.Snapshot());
        Assert.Single(gh.Calls);
    }

    [Theory]
    [InlineData(200, Paid, null)]
    [InlineData(200, "{}", Invalid)]
    [InlineData(200, "<html>", Invalid)]
    [InlineData(200, "oversize", Invalid)]
    [InlineData(401, "", Auth)]
    [InlineData(403, "Resource not accessible by integration", Refused)]
    [InlineData(403, "unauthorized: not licensed to use Copilot here", Refused)]
    [InlineData(429, "", Refused)]
    [InlineData(500, "", Refused)]
    [InlineData(0, "io", Network)]
    [InlineData(0, "timeout", Network)]
    [InlineData(0, "offline", Network)]
    [InlineData(0, "GH AUTH LOGIN", Auth)]
    [InlineData(0, "no OAuth token", Auth)]
    [InlineData(0, "Not logged in", Auth)]
    public async Task VisibleResultsWaitFiveMinutes(int status, string body, string? error)
    {
        var store = Store();
        Configure(store);
        var gh = new Gh { Reply = (_, _) => body switch
        {
            "io" => throw new IOException(),
            "timeout" => throw new TimeoutException(),
            "oversize" => Result(200, new string('x', 65537)),
            _ => Result(status, body)
        }};
        using var monitor = gh.Monitor(store);
        await monitor.CopilotTickAsync(default);
        var card = Assert.Single(monitor.Snapshot(NowMs));
        Assert.Equal(error, card.Error);
        Assert.Equal(error is null ? 1 : 0, card.Limits.Count);
        gh.Clock.Elapsed = TimeSpan.FromMinutes(5) - TimeSpan.FromMilliseconds(1);
        await monitor.CopilotTickAsync(default);
        Assert.Single(gh.Calls);
        gh.Clock.Elapsed += TimeSpan.FromMilliseconds(1);
        await monitor.CopilotTickAsync(default);
        Assert.Equal(2, gh.Calls.Count);
    }

    [Theory]
    [InlineData("unauthorized: not licensed to use Copilot", true)]
    [InlineData("unauthorized: not licensed to use Copilot here", false)]
    [InlineData("{\"message\":\"unauthorized: not licensed to use Copilot\"}\nHTTP 403", true)]
    [InlineData("{\"message\":\"Forbidden\"}", false)]
    public void OnlyExactNoSeat403IsSilent(string body, bool silent)
    {
        Assert.Equal(silent, QuotaMonitor.IsNoSeatCopilot403(new(403, body, null)));
        Assert.False(QuotaMonitor.IsNoSeatCopilot403(new(401, body, null)));
    }

    [Theory]
    [InlineData(404)]
    [InlineData(403)]
    public async Task LostSeatDisappearsUntilRestartOrNextDay(int status)
    {
        var store = Store();
        Configure(store);
        var gh = new Gh();
        using var monitor = gh.Monitor(store);
        await monitor.CopilotTickAsync(default);
        Assert.Single(monitor.Snapshot());
        var fixture = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "copilot-no-seat-403.json"));
        gh.Reply = (_, _) => Result(status, fixture);
        gh.Clock.Elapsed = TimeSpan.FromMinutes(5);
        await monitor.CopilotTickAsync(default);
        Assert.Empty(monitor.Snapshot());
        gh.Reply = (_, _) => Result(200, Paid);
        foreach (var minutes in new[] { 5, 1439 })
        {
            gh.Clock.Elapsed = TimeSpan.FromMinutes(5 + minutes);
            await monitor.CopilotTickAsync(default);
            Assert.Equal(2, gh.Calls.Count);
        }
        using var restarted = gh.Monitor(store);
        await restarted.CopilotTickAsync(default);
        Assert.Single(restarted.Snapshot());
        gh.Clock.Elapsed += TimeSpan.FromMinutes(1);
        await monitor.CopilotTickAsync(default);
        Assert.Single(monitor.Snapshot());
        Assert.Equal(4, gh.Calls.Count);
    }

    [Theory]
    [InlineData("""{"access_type_sku":"no_access"}""", true)]
    [InlineData("""{"access_type_sku":"NO_ACCESS"}""", true)]
    [InlineData("""{"access_type_sku":"free_limited_copilot"}""", false)]
    [InlineData("""{"copilot_plan":"individual"}""", false)]
    [InlineData("""[]""", false)]
    [InlineData("<html>", false)]
    public void ExplicitNoCopilotAccessIsRecognized(string json, bool expected) =>
        Assert.Equal(expected, QuotaMonitor.IsNoCopilotAccess(json));

    [Fact]
    public async Task ExplicitNoAccessHostStaysHiddenWhileAnotherHostShowsQuota()
    {
        var store = Store();
        Configure(store, hosts: Both);
        var noAccess = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "copilot-no-access-200.json"));
        var gh = new Gh
        {
            Reply = (host, _) => host == "github.com" ? Result(200, noAccess) : Result(200, Paid)
        };
        using var monitor = gh.Monitor(store);
        await monitor.CopilotTickAsync(default);
        Assert.Equal(2, gh.Calls.Count);
        Assert.Contains("github.com", gh.Calls);
        Assert.Contains("example.ghe.com", gh.Calls);
        var card = Assert.Single(monitor.Snapshot(NowMs));
        Assert.Equal(Enterprise, card.Id);
        Assert.Null(card.Error);

        gh.Reply = (_, _) => Result(200, Paid);
        foreach (var minutes in new[] { 5, 1439 })
        {
            gh.Clock.Elapsed = TimeSpan.FromMinutes(minutes);
            await monitor.CopilotTickAsync(default);
            Assert.Single(monitor.Snapshot(NowMs));
            Assert.Equal(1, gh.Calls.Count(host => host == "github.com"));
        }
        gh.Clock.Elapsed = TimeSpan.FromHours(24);
        await monitor.CopilotTickAsync(default);
        Assert.Equal(2, monitor.Snapshot(NowMs).Count());
        Assert.Equal(2, gh.Calls.Count(host => host == "github.com"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UnsupportedHostRetainsCooldownWhenDeselected(bool duringPeerPoll)
    {
        var store = Store();
        Configure(store, hosts: Both);
        var gh = new Gh { Reply = (host, _) => host == "github.com" ? Result(200, Paid) : Result(404, "") };
        using var monitor = gh.Monitor(store);
        await monitor.CopilotTickAsync(default);
        Assert.Equal(["github.com", "example.ghe.com"], gh.Calls);
        Assert.Equal("copilot", Assert.Single(monitor.Snapshot()).Id);

        gh.Clock.Elapsed = TimeSpan.FromMinutes(5);
        if (!duringPeerPoll) Configure(store, hosts: """["github.com"]""");
        gh.Reply = (host, _) =>
        {
            if (duringPeerPoll && host == "github.com") Configure(store, hosts: """["github.com"]""");
            return Result(200, Paid);
        };
        await monitor.CopilotTickAsync(default);
        Assert.Equal(["github.com", "example.ghe.com", "github.com"], gh.Calls);
        Assert.Equal("copilot", Assert.Single(monitor.Snapshot()).Id);
        gh.Reply = (_, _) => Result(200, Paid);

        Configure(store, hosts: Both);
        gh.Clock.Elapsed = TimeSpan.FromHours(24) - TimeSpan.FromMinutes(5);
        await monitor.CopilotTickAsync(default);
        Assert.Equal(["github.com", "example.ghe.com", "github.com", "github.com"], gh.Calls);
        Assert.Equal("copilot", Assert.Single(monitor.Snapshot()).Id);

        using var restarted = gh.Monitor(store);
        await restarted.CopilotTickAsync(default);
        Assert.Equal(["github.com", "example.ghe.com"], gh.Calls.Skip(4));
        Assert.Equal(["copilot", Enterprise], restarted.Snapshot().Select(card => card.Id));

        gh.Clock.Elapsed = TimeSpan.FromHours(24);
        await monitor.CopilotTickAsync(default);
        Assert.Equal(["github.com", "example.ghe.com"], gh.Calls.Skip(6));
        Assert.Equal(["copilot", Enterprise], monitor.Snapshot().Select(card => card.Id));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SlowHostCannotDelayOrClearOtherCard(bool timeout)
    {
        var store = Store();
        Configure(store, hosts: Both);
        var blocked = new TaskCompletionSource<GhRun>(TaskCreationOptions.RunContinuationsAsynchronously);
        var gh = new Gh { Reply = (host, _) => host == "github.com" ? Result(200, Paid) : blocked.Task };
        using var monitor = gh.Monitor(store, timeout ? 50 : 15000);
        var tick = monitor.CopilotTickAsync(default);
        Assert.False(tick.IsCompleted);
        var first = Assert.Single(monitor.Snapshot(NowMs));
        Assert.Equal("copilot", first.Id);
        Assert.Equal("GitHub Copilot · github.com", first.Name);
        if (!timeout) blocked.SetResult(new(1, "", "gh: error (HTTP 500)"));
        await tick.WaitAsync(TimeSpan.FromSeconds(3));
        var cards = monitor.Snapshot(NowMs);
        Assert.Equal(first, cards[0]);
        Assert.Equal(Enterprise, cards[1].Id);
        Assert.Equal("GitHub Copilot · example.ghe.com", cards[1].Name);
        Assert.Equal(timeout ? Network : Refused, cards[1].Error);
    }

    [Fact]
    public async Task BaseWidgetAndRuleMatchEnterpriseCard()
    {
        var store = Store();
        Configure(store, options: """{"providers":["copilot"]}""", type: "quotas", hosts: """["example.ghe.com"]""");
        using var monitor = new Gh().Monitor(store);
        await monitor.CopilotTickAsync(default);
        var rulesPath = Path.Combine(_dir, "rules.json");
        File.WriteAllText(rulesPath, """
            {"rules":[{"id":"usage","name":"Usage","when":"quota-above","match":"copilot","value":40,
            "then":"push","key":"usage","pushValue":"{detail}","whileActive":true}]}
            """);
        var rules = new ConfigStore(rulesPath);
        var push = new PushStore(NullLogger<PushStore>.Instance, Path.Combine(_dir, "push.json"));
        var engine = new RuleEngine(rules, push, new SessionMonitor(NullLogger<SessionMonitor>.Instance),
            new MediaMonitor(NullLogger<MediaMonitor>.Instance), new SystemMonitor(NullLogger<SystemMonitor>.Instance),
            new PrivacyMonitor(NullLogger<PrivacyMonitor>.Instance), new CalendarMonitor(rules, NullLogger<CalendarMonitor>.Instance),
            new ObsMonitor(rules, NullLogger<ObsMonitor>.Instance), monitor, new GitHubMonitor(NullLogger<GitHubMonitor>.Instance),
            new BatteryMonitor(NullLogger<BatteryMonitor>.Instance), new PingMonitor(), new AudioControl(), NullLogger<RuleEngine>.Instance);
        engine.Evaluate();
        Assert.Contains("usage", engine.Active());
        Configure(store, options: """{"providers":["copilot@example.ghe.com"]}""", type: "quotas");
        Assert.True(store.Get().ShowProviderQuota("copilot"));
        Assert.True(store.Get().ShowsQuota(Enterprise));
    }

    [Fact]
    public async Task ReenableRestoresReadingWithoutAnotherCommand()
    {
        var store = Store();
        Configure(store);
        var gh = new Gh();
        using var monitor = gh.Monitor(store);
        await monitor.CopilotTickAsync(default);
        var card = Assert.Single(monitor.Snapshot(NowMs));
        Configure(store, "[]");
        await monitor.CopilotTickAsync(default);
        Assert.Empty(monitor.Snapshot());
        Configure(store);
        await monitor.CopilotTickAsync(default);
        Assert.Equal(card, Assert.Single(monitor.Snapshot(NowMs)));
        Assert.Equal(3, gh.Commands);
    }

    [Fact]
    public async Task QuickOffOnDuringDiscoveryPreventsRequestAndAllowsImmediateRetry()
    {
        var store = Store();
        Configure(store);
        var gh = new Gh { OnDiscovery = () => { Configure(store, "[]"); Configure(store); } };
        using var monitor = gh.Monitor(store);
        await monitor.CopilotTickAsync(default);
        Assert.Empty(gh.Calls);
        Assert.Empty(monitor.Snapshot());
        gh.OnDiscovery = null;
        await monitor.CopilotTickAsync(default);
        Assert.Single(gh.Calls);
    }

    [Fact]
    public async Task WithdrawalDuringFirstLaunchPreventsRemainingLaunches()
    {
        var store = Store();
        Configure(store, hosts: Both);
        var gh = new Gh { Reply = (_, _) =>
        {
            Configure(store, "[]", hosts: Both);
            return Result(200, Paid);
        }};
        using var monitor = gh.Monitor(store);
        await monitor.CopilotTickAsync(default);
        Assert.Single(gh.Calls);
        Assert.Empty(monitor.Snapshot());
    }

    [Fact]
    public async Task DiscoveryRemovalBetweenLaunchesSkipsEnterpriseCommand()
    {
        var store = Store();
        Configure(store, hosts: Both);
        var gh = new Gh();
        using var monitor = gh.Monitor(store);
        gh.Reply = async (host, ct) =>
        {
            if (host == "github.com")
            {
                gh.EnterprisePresent = false;
                await gh.Hosts.RefreshAsync(ct);
            }
            return new GhRun(0, Paid, "");
        };
        await monitor.CopilotTickAsync(default);
        Assert.Equal("github.com", Assert.Single(gh.Calls));
        Assert.Equal("copilot", Assert.Single(monitor.Snapshot()).Id);
    }

    [Fact]
    public async Task DiscoveryRemovalDuringProbeDiscardsReadingAndCooldown()
    {
        var store = Store();
        Configure(store, hosts: Both);
        var gh = new Gh();
        using var monitor = gh.Monitor(store);
        await monitor.CopilotTickAsync(default);
        gh.Clock.Elapsed = TimeSpan.FromMinutes(5);
        var blocked = new TaskCompletionSource<GhRun>(TaskCreationOptions.RunContinuationsAsynchronously);
        gh.Reply = (host, _) => host == "github.com" ? Result(200, Paid) : blocked.Task;
        var tick = monitor.CopilotTickAsync(default);
        Assert.False(tick.IsCompleted);
        gh.EnterprisePresent = false;
        await gh.Hosts.RefreshAsync(default);
        blocked.SetResult(new(0, Free, ""));
        await tick;
        gh.EnterprisePresent = true;
        await gh.Hosts.RefreshAsync(default);
        Assert.Equal("copilot", Assert.Single(monitor.Snapshot(NowMs)).Id);
        gh.Reply = (_, _) => Result(200, Paid);
        await monitor.CopilotTickAsync(default);
        Assert.Equal(5, gh.Calls.Count);
        Assert.Single(monitor.Snapshot(NowMs)[1].Limits);
    }

    [Fact]
    public async Task DeselectingBlockedHostKeepsCompletedHostAndItsCooldown()
    {
        var store = Store();
        Configure(store, hosts: Both);
        var blocked = new TaskCompletionSource<GhRun>();
        var gh = new Gh { Reply = (host, _) => host == "github.com" ? Result(200, Paid) : blocked.Task };
        using var monitor = gh.Monitor(store);
        var tick = monitor.CopilotTickAsync(default);
        var first = Assert.Single(monitor.Snapshot(NowMs));
        Configure(store);
        await tick.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Equal(first with { Name = "GitHub Copilot" }, Assert.Single(monitor.Snapshot(NowMs)));
        await monitor.CopilotTickAsync(default);
        Assert.Equal(2, gh.Calls.Count);
    }

    [Fact]
    public async Task WithdrawalRollsBackFastHostAndCancelsSlowHostWithoutDelayingRetry()
    {
        var store = Store();
        Configure(store, hosts: Both);
        var gh = new Gh();
        using var monitor = gh.Monitor(store);
        await monitor.CopilotTickAsync(default);
        var before = monitor.Snapshot(NowMs);
        gh.Clock.Elapsed = TimeSpan.FromMinutes(5);
        var started = new TaskCompletionSource<CancellationToken>();
        gh.Reply = (host, token) =>
        {
            if (host == "github.com") return Result(200, Free);
            started.SetResult(token);
            return new TaskCompletionSource<GhRun>().Task;
        };
        var tick = monitor.CopilotTickAsync(default);
        var request = await started.Task.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Equal(2, monitor.Snapshot(NowMs)[0].Limits.Count);
        Configure(store, "[]", hosts: Both);
        Configure(store, hosts: Both);
        await tick.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.True(request.IsCancellationRequested);
        Assert.Equal(before, monitor.Snapshot(NowMs));
        gh.Reply = (_, _) => Result(200, Free);
        await monitor.CopilotTickAsync(default);
        Assert.Equal(6, gh.Calls.Count);
        Assert.All(monitor.Snapshot(NowMs), p => Assert.Equal(2, p.Limits.Count));
    }

    [Fact]
    public async Task QuickOffOnAtPublicationDiscardsAnswer()
    {
        var store = Store();
        Configure(store);
        var gh = new Gh();
        using var monitor = gh.Monitor(store);
        await monitor.CopilotTickAsync(default);
        var before = Assert.Single(monitor.Snapshot(NowMs));
        gh.Clock.Elapsed = TimeSpan.FromMinutes(5);
        gh.Reply = (_, _) =>
        {
            gh.Clock.OnNextTimestamp = () => { Configure(store, "[]"); Configure(store); };
            return Result(200, Free);
        };
        await monitor.CopilotTickAsync(default);
        Assert.Null(gh.Clock.OnNextTimestamp);
        Assert.Equal(2, gh.Calls.Count);
        Assert.Equal(before, Assert.Single(monitor.Snapshot(NowMs)));
    }

    [Theory]
    [InlineData(404)]
    [InlineData(403)]
    public async Task UnsupportedBaseSuppressesFreshAndStaleCodexBarOnlyWhileOptedIn(int status)
    {
        var store = Store();
        Configure(store, hosts: Both);
        var gh = new Gh();
        using var monitor = gh.Monitor(store);
        await monitor.CopilotTickAsync(default);
        var external = monitor.Snapshot(NowMs)[0] with { Source = "codexbar" };
        monitor.SetStateForTest(external: [external]);
        var fixture = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "copilot-no-seat-403.json"));
        gh.Clock.Elapsed = TimeSpan.FromMinutes(5);
        gh.Reply = (host, _) => host == "github.com" ? Result(status, fixture) : Result(200, Paid);
        await monitor.CopilotTickAsync(default);
        var peer = Assert.Single(monitor.Snapshot(NowMs));
        Assert.Equal(Enterprise, peer.Id);
        Assert.Single(peer.Limits);
        Assert.Equal(peer, Assert.Single(monitor.Snapshot(NowMs + CodexBar.FreshExternalMs + 1)));
        Configure(store, "[]", hosts: Both);
        Assert.Equal(external, Assert.Single(monitor.Snapshot(NowMs)));
    }

    [Theory]
    [InlineData(200)]
    [InlineData(401)]
    public async Task OnlyBaseCardMergesFreshCodexBar(int status)
    {
        var store = Store();
        Configure(store, options: """{"providers":["copilot"]}""", type: "quotas", hosts: Both);
        Assert.True(store.Get().ShowsQuota("copilot"));
        Assert.True(store.Get().ShowsQuota(Enterprise));
        Assert.True(store.Get().ShowProviderQuota("copilot"));
        var gh = new Gh { Reply = (_, _) => Result(status, Paid) };
        using var monitor = gh.Monitor(store);
        await monitor.CopilotTickAsync(default);
        var local = monitor.Snapshot(NowMs);
        var external = new QuotaProvider("copilot", "Copilot", "", [new("Premium requests", 25, null, null, "normal")],
            null, NowMs, null, Source: "codexbar");
        monitor.SetStateForTest(external: [external, external with { Id = Enterprise }]);
        var merged = monitor.Snapshot(NowMs);
        Assert.Equal([external with { Name = "GitHub Copilot · github.com" }, local[1]], merged);
        Assert.Equal("GitHub Copilot · example.ghe.com", merged[1].Name);
        Assert.Equal(local, monitor.Snapshot(NowMs + CodexBar.FreshExternalMs + 1));
        Configure(store, "[]");
        Assert.Equal(external, Assert.Single(monitor.Snapshot(NowMs)));
    }

    [Theory]
    [InlineData("quotas", """{"providers":["copilot@example.ghe.com"]}""")]
    [InlineData("quotaring", """{"provider":"copilot@example.ghe.com"}""")]
    public async Task HostSpecificWidgetReadsOnlyThatHost(string type, string options)
    {
        var store = Store();
        Configure(store, options: options, type: type, hosts: Both);
        Assert.True(store.Get().ShowCopilotQuota());
        var gh = new Gh();
        using var monitor = gh.Monitor(store);
        await monitor.CopilotTickAsync(default);
        Assert.Equal(["example.ghe.com"], gh.Calls);
        var card = Assert.Single(monitor.Snapshot(NowMs));
        Assert.Equal(Enterprise, card.Id);
        Assert.Equal("GitHub Copilot", card.Name);
    }

    [Fact]
    public async Task HostHiddenInWidgetIsNotRead()
    {
        var store = Store();
        Configure(store, options: """{"providers":["copilot"],"hiddenAccounts":["copilot@example.ghe.com"]}""",
            type: "quotas", hosts: Both);
        Assert.True(store.Get().ShowCopilotQuota());
        var gh = new Gh();
        using var monitor = gh.Monitor(store);
        await monitor.CopilotTickAsync(default);
        Assert.Equal(["github.com"], gh.Calls);
        Assert.Equal("copilot", Assert.Single(monitor.Snapshot(NowMs)).Id);
    }

    [Fact]
    public async Task HidingHostDuringProbeCancelsItAndRemovesItsCard()
    {
        var store = Store();
        Configure(store, options: """{"providers":["copilot"]}""", type: "quotas", hosts: Both);
        var started = new TaskCompletionSource<CancellationToken>(TaskCreationOptions.RunContinuationsAsynchronously);
        var blocked = new TaskCompletionSource<GhRun>(TaskCreationOptions.RunContinuationsAsynchronously);
        var gh = new Gh
        {
            Reply = (host, token) =>
            {
                if (host == "github.com") return Result(200, Paid);
                started.SetResult(token);
                return blocked.Task;
            }
        };
        using var monitor = gh.Monitor(store);
        var tick = monitor.CopilotTickAsync(default);
        var request = await started.Task.WaitAsync(TimeSpan.FromSeconds(3));
        Configure(store, options: """{"providers":["copilot"],"hiddenAccounts":["copilot@example.ghe.com"]}""",
            type: "quotas", hosts: Both);
        await tick.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.True(request.IsCancellationRequested);
        var card = Assert.Single(monitor.Snapshot(NowMs));
        Assert.Equal("copilot", card.Id);
        Assert.Equal("GitHub Copilot", card.Name);
    }

    [Fact]
    public async Task FailedFirstDiscoveryShowsErrorForRequestedHosts()
    {
        var store = Store();
        Configure(store, options: """{"providers":["copilot"]}""", type: "quotas", hosts: Both);
        var gh = new Gh { DiscoveryFails = true };
        using var monitor = gh.Monitor(store);
        await monitor.CopilotTickAsync(default);
        var cards = monitor.Snapshot(NowMs);
        Assert.Equal(["copilot", Enterprise], cards.Select(c => c.Id));
        Assert.Equal("GitHub Copilot · github.com", cards[0].Name);
        Assert.Equal("GitHub Copilot · example.ghe.com", cards[1].Name);
        Assert.All(cards, card => Assert.Equal(Network, card.Error));
        Assert.Empty(gh.Calls);
    }

    [Fact]
    public async Task FailedFirstDiscoveryWithEmptySelectionStaysSilent()
    {
        var store = Store();
        Configure(store, options: """{"providers":["copilot"]}""", type: "quotas", hosts: "[]");
        var gh = new Gh { DiscoveryFails = true };
        using var monitor = gh.Monitor(store);
        await monitor.CopilotTickAsync(default);
        Assert.Empty(monitor.Snapshot(NowMs));
    }

    [Fact]
    public async Task ChangingAccountDropsPreviousCardAndReadsNewAccount()
    {
        var store = Store();
        Configure(store);
        var gh = new Gh { Login = "first" };
        using var monitor = gh.Monitor(store);
        await monitor.CopilotTickAsync(default);
        Assert.Single(gh.Calls);
        Assert.Single(monitor.Snapshot(NowMs));
        gh.Login = "second";
        gh.Reply = (_, _) => Result(200, Free);
        await gh.Hosts.RefreshAsync(default);
        await monitor.CopilotTickAsync(default);
        Assert.Equal(2, gh.Calls.Count);
        Assert.Equal(["Chat", "Completions"], Assert.Single(monitor.Snapshot(NowMs)).Limits.Select(limit => limit.Label));
    }

    [Fact]
    public async Task ChangingAccountDropsUnsupportedCooldown()
    {
        var store = Store();
        Configure(store);
        var gh = new Gh { Login = "first", Reply = (_, _) => Result(404, "") };
        using var monitor = gh.Monitor(store);
        await monitor.CopilotTickAsync(default);
        Assert.Empty(monitor.Snapshot(NowMs));
        Assert.Single(gh.Calls);
        gh.Login = "second";
        gh.Reply = (_, _) => Result(200, Paid);
        await gh.Hosts.RefreshAsync(default);
        await monitor.CopilotTickAsync(default);
        Assert.Equal(2, gh.Calls.Count);
        Assert.Single(monitor.Snapshot(NowMs));
    }

    [Theory]
    [InlineData("""["github.com","example.ghe.com"]""")]
    [InlineData("""["example.ghe.com","github.com"]""")]
    public async Task CodexBarReplacesCopilotCardInItsOwnPosition(string hosts)
    {
        var store = Store();
        Configure(store, options: """{"providers":["copilot"]}""", type: "quotas", hosts: hosts);
        var gh = new Gh { DiscoveryFails = true };
        using var monitor = gh.Monitor(store);
        await monitor.CopilotTickAsync(default);
        var before = monitor.Snapshot(NowMs);
        Assert.Collection(before, _ => { }, _ => { });
        var external = new QuotaProvider("copilot", "Copilot", "", [new("Premium requests", 25, null, null, "normal")],
            null, NowMs, null, Source: "codexbar");
        monitor.SetStateForTest(external: [external]);
        var expected = before.Select(card => card).ToArray();
        var index = Array.FindIndex(expected, card => card.Id == "copilot");
        expected[index] = external with { Name = before[index].Name };
        Assert.Equal(expected, monitor.Snapshot(NowMs));
    }

    [Fact]
    public async Task NoSignedInHostsShowsLoginMessage()
    {
        var store = Store();
        Configure(store, options: """{"providers":["copilot"]}""", type: "quotas", hosts: Both);
        var gh = new Gh { EmptyHosts = true };
        using var monitor = gh.Monitor(store);
        await monitor.CopilotTickAsync(default);
        var cards = monitor.Snapshot(NowMs);
        Assert.Equal(["copilot", Enterprise], cards.Select(card => card.Id));
        Assert.Equal("GitHub Copilot · github.com", cards[0].Name);
        Assert.Equal("GitHub Copilot · example.ghe.com", cards[1].Name);
        Assert.All(cards, card => Assert.Equal(Auth, card.Error));
        Assert.Empty(gh.Calls);
    }

    private static Task<GhRun> Result(int status, string body) => Task.FromResult(status switch
    {
        200 => new GhRun(0, body, ""),
        0 => new GhRun(1, "", body),
        _ => new GhRun(1, body, $"gh: error (HTTP {status})")
    });

    private sealed class Gh
    {
        public Gh() => Hosts = new GitHubHosts { Run = Run };
        public GitHubHosts Hosts { get; }
        public bool EnterprisePresent { get; set; } = true;
        public bool DiscoveryFails { get; set; }
        public bool EmptyHosts { get; set; }
        public string? Login { get; set; }
        public Clock Clock { get; } = new();
        public int Commands;
        public List<string> Calls { get; } = [];
        public Action? OnDiscovery { get; set; }
        public Func<string, CancellationToken, Task<GhRun>> Reply { get; set; } = (_, _) => Result(200, Paid);

        public QuotaMonitor Monitor(ConfigStore store, int timeout = 15000) =>
            new(store, NullLogger<QuotaMonitor>.Instance, Hosts)
            { CopilotClock = Clock, CopilotTimeout = TimeSpan.FromMilliseconds(timeout) };

        private Task<GhRun> Run(string[] args, CancellationToken token)
        {
            Commands++;
            if (args is ["--version"]) return Result(200, "gh version 2.107.0");
            if (args is ["auth", "status", "--json", "hosts", "--no-refresh"])
            {
                OnDiscovery?.Invoke();
                if (DiscoveryFails) return Result(500, "");
                if (EmptyHosts) return Result(200, """{"hosts":{}}""");
                var account = Login is null
                    ? "{\"state\":\"success\",\"active\":true}"
                    : $"{{\"state\":\"success\",\"active\":true,\"login\":\"{Login}\"}}";
                if (!EnterprisePresent)
                    return Result(200, "{\"hosts\":{\"github.com\":[" + account + "]}}");
                return Result(200, "{\"hosts\":{\"github.com\":[" + account + "],\"example.ghe.com\":[" + account + "],\"github.example.com\":[" + account + "]}}");
            }
            Assert.Equal(["api", "--hostname", args[2], "copilot_internal/user"], args);
            Calls.Add(args[2]);
            return Reply(args[2], token);
        }
    }

    private ConfigStore Store()
    {
        Directory.CreateDirectory(_dir);
        return new ConfigStore(Path.Combine(_dir, "config.json"));
    }

    private static void Configure(ConfigStore store, string? providers = """["copilot"]""", string options = """{"provider":"copilot"}""",
        bool enabled = true, string type = "quotaring", string? hosts = null)
    {
        var codexBar = providers is null ? "{}" : $$"""{"providers":{{providers}} }""";
        Assert.Null(store.Save($$$"""
            {"github":{"hosts":{{{hosts ?? "null"}}}},"codexBar":{{{codexBar}}},"pages":[
              {"id":"home","title":"Home","enabled":true,"widgets":[]},
              {"id":"p","title":"P","enabled":{{{(enabled ? "true" : "false")}}},
               "widgets":[{"id":"w","type":"{{{type}}}","x":0,"y":0,"w":4,"h":4,"options":{{{options}}}}]}
            ]}
            """));
    }

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
    }

    private sealed class Clock : TimeProvider
    {
        public TimeSpan Elapsed { get; set; }
        // Runs once, at the next timestamp read; the tick reads one while it publishes its answer.
        public Action? OnNextTimestamp { get; set; }
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp()
        {
            var hook = OnNextTimestamp;
            OnNextTimestamp = null;
            hook?.Invoke();
            return Elapsed.Ticks;
        }
        public override DateTimeOffset GetUtcNow() => Now;
    }

}
