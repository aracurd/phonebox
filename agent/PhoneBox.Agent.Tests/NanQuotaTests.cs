using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using PhoneBox.Agent;
using Xunit;

/// <summary>NaN Builders usage from fixture JSON. These tests never call the network.</summary>
public sealed class NanQuotaTests
{
    private const string Key = "fixture-nan-key";
    private const long Now = 1_800_000_000_000L;
    private const string PeriodEnd = "2026-12-16T10:00:00Z";
    private static readonly long PeriodEndMs = DateTimeOffset.Parse(PeriodEnd, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind).ToUnixTimeMilliseconds();

    private const string UsageBody = """
        {
          "object": "usage.report",
          "credits": {
            "period_start": "2026-11-16T10:00:00Z",
            "period_end": "2026-12-16T10:00:00Z",
            "allowance": 14000,
            "used": 24.3,
            "remaining": 13975.7,
            "pack_credits": 0,
            "pack_expires_at": null,
            "frozen": false
          }
        }
        """;

    private static string LocalDate(long ms) =>
        DateTimeOffset.FromUnixTimeMilliseconds(ms).ToLocalTime().ToString("d MMM", CultureInfo.InvariantCulture);

    [Fact]
    public void ThePlanCreditsGiveTheShareUsedTheRemainingCreditsAndThePeriodEnd()
    {
        var reading = NanQuota.Parse(UsageBody);
        Assert.NotNull(reading);
        Assert.Equal("NaN Builders", reading!.Value.Plan);
        var limit = Assert.Single(reading.Value.Limits);
        Assert.Equal("Plan credits", limit.Label);
        Assert.Equal(24.3 / 14000 * 100, limit.Percent, 9);
        Assert.Equal(PeriodEndMs, limit.ResetsAt);
        Assert.Null(limit.WindowSec);
        Assert.Equal("normal", limit.Severity);
        Assert.Equal("13975.7 credits left · until " + LocalDate(PeriodEndMs), reading.Value.Extra);
    }

    [Fact]
    public void UsingTheWholeAllowanceIsOneHundredPercent()
    {
        var reading = NanQuota.Parse("""
            {"credits":{"allowance":100,"used":100,"remaining":0,"period_end":"2026-12-16T10:00:00Z"}}
            """);
        Assert.NotNull(reading);
        var limit = Assert.Single(reading!.Value.Limits);
        Assert.Equal(100, limit.Percent, 9);
        Assert.Equal("critical", limit.Severity);
        Assert.Equal("0 credits left · until " + LocalDate(PeriodEndMs), reading.Value.Extra);
    }

    [Fact]
    public void UsingMoreThanTheAllowanceClampsToOneHundredPercent()
    {
        var reading = NanQuota.Parse("""
            {"credits":{"allowance":100,"used":150,"remaining":0,"period_end":"2026-12-16T10:00:00Z"}}
            """);
        Assert.NotNull(reading);
        Assert.Equal(100, Assert.Single(reading!.Value.Limits).Percent, 9);
    }

    [Theory]
    [InlineData(79.9, "normal")]
    [InlineData(80, "warning")]
    [InlineData(94.9, "warning")]
    [InlineData(95, "critical")]
    public void TheStandardSeverityThresholdsApply(double used, string severity)
    {
        var reading = NanQuota.Parse(
            "{\"credits\":{\"allowance\":100,\"used\":" + used.ToString(CultureInfo.InvariantCulture)
            + ",\"remaining\":0,\"period_end\":\"2026-12-16T10:00:00Z\"}}");
        Assert.NotNull(reading);
        Assert.Equal(severity, Assert.Single(reading!.Value.Limits).Severity);
    }

    [Fact]
    public void FrozenCreditsStillRead()
    {
        var reading = NanQuota.Parse("""
            {"credits":{"allowance":100,"used":25,"remaining":75,"period_end":"2026-12-16T10:00:00Z","frozen":true}}
            """);
        Assert.NotNull(reading);
        Assert.Equal(25, Assert.Single(reading!.Value.Limits).Percent, 9);
    }

    [Fact]
    public void PackCreditsAreLeftOut()
    {
        var reading = NanQuota.Parse("""
            {"credits":{"allowance":100,"used":25,"remaining":75,"pack_credits":500,"pack_expires_at":"2026-12-01T00:00:00Z","period_end":"2026-12-16T10:00:00Z"}}
            """);
        Assert.NotNull(reading);
        Assert.Single(reading!.Value.Limits);
        Assert.Equal("75 credits left · until " + LocalDate(PeriodEndMs), reading.Value.Extra);
    }

    [Fact]
    public void MissingOrUnusableNumbersAndPeriodEndAreNotReadings()
    {
        Assert.Null(NanQuota.Parse("""{"credits":{"used":1,"remaining":1,"period_end":"2026-12-16T10:00:00Z"}}"""));
        Assert.Null(NanQuota.Parse("""{"credits":{"allowance":0,"used":0,"remaining":0,"period_end":"2026-12-16T10:00:00Z"}}"""));
        Assert.Null(NanQuota.Parse("""{"credits":{"allowance":-5,"used":1,"remaining":1,"period_end":"2026-12-16T10:00:00Z"}}"""));
        Assert.Null(NanQuota.Parse("""{"credits":{"allowance":100,"remaining":100,"period_end":"2026-12-16T10:00:00Z"}}"""));
        Assert.Null(NanQuota.Parse("""{"credits":{"allowance":100,"used":1,"period_end":"2026-12-16T10:00:00Z"}}"""));
        Assert.Null(NanQuota.Parse("""{"credits":{"allowance":100,"used":1,"remaining":99}}"""));
        Assert.Null(NanQuota.Parse("""{"credits":{"allowance":100,"used":1,"remaining":99,"period_end":"not a date"}}"""));
        Assert.Null(NanQuota.Parse("""{"credits":{"allowance":"100","used":1,"remaining":99,"period_end":"2026-12-16T10:00:00Z"}}"""));
        Assert.Null(NanQuota.Parse("""{"credits":{"allowance":100,"used":"1","remaining":99,"period_end":"2026-12-16T10:00:00Z"}}"""));
        Assert.Null(NanQuota.Parse("""{"credits":{"allowance":100,"used":1,"remaining":"99","period_end":"2026-12-16T10:00:00Z"}}"""));
        Assert.Null(NanQuota.Parse("""{"credits":{"allowance":1e400,"used":1,"remaining":99,"period_end":"2026-12-16T10:00:00Z"}}"""));
        Assert.Null(NanQuota.Parse("""{"credits":{"allowance":100,"used":1e400,"remaining":99,"period_end":"2026-12-16T10:00:00Z"}}"""));
    }

    [Fact]
    public void BadBodiesAreNotReadings()
    {
        Assert.Null(NanQuota.Parse("not json"));
        Assert.Null(NanQuota.Parse("[]"));
        Assert.Null(NanQuota.Parse("{}"));
        Assert.Null(NanQuota.Parse("""{"credits":null}"""));
        Assert.Null(NanQuota.Parse("""{"credits":[]}"""));
    }

    [Fact]
    public void ABlankEnvironmentValueIsNoValue()
    {
        Assert.Equal("key", NanQuota.PickKey("  key  ", () => "env"));
        Assert.Equal("env", NanQuota.PickKey(null, () => "env"));
        Assert.Equal("env", NanQuota.PickKey("   ", () => "env"));
        Assert.Null(NanQuota.FirstNonBlank(" ", null, ""));
    }

    [Fact]
    public void TheSettingsPageNeverSeesTheKeyAndASaveWithoutItKeepsIt()
    {
        var stored = new AgentConfig { Nan = new NanConfig { ApiKey = "secret" } };
        var proposed = new AgentConfig { Nan = new NanConfig() };
        Assert.True(NanConfig.KeepApiKey(proposed, stored.Nan));
        Assert.Equal("secret", proposed.Nan.ApiKey);

        var root = System.Text.Json.Nodes.JsonNode.Parse("""{"nan":{"apiKey":"secret"}}""")!.AsObject();
        NanConfig.Redact(root);
        Assert.Null(root["nan"]!["apiKey"]);
        Assert.True(root["nan"]!["apiKeySet"]!.GetValue<bool>());

        Assert.False(NanConfig.KeepApiKey(new AgentConfig { Nan = new NanConfig { ApiKey = "" } }, stored.Nan));
    }

    [Fact]
    public void TheSharedProviderListKeepsNanOnNormalize()
    {
        var config = new AgentConfig { CodexBar = new CodexBarConfig { Providers = ["claude", "nan"] } };
        var normalized = ConfigStore.Normalize(config);
        Assert.Contains("nan", normalized.CodexBar.Providers);
    }

    private static HttpResponseMessage Json(string body)
    {
        var res = new HttpResponseMessage(HttpStatusCode.OK);
        res.Content = new StringContent(body, Encoding.UTF8, "application/json");
        return res;
    }

    private sealed class Script : HttpMessageHandler
    {
        public List<(HttpMethod Method, string Url, string? Authorization)> Requests { get; } = [];
        public Func<HttpRequestMessage, HttpResponseMessage> Reply { get; set; } = static _ => new HttpResponseMessage(HttpStatusCode.NotFound);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add((request.Method, request.RequestUri!.AbsoluteUri, request.Headers.Authorization?.ToString()));
            return Task.FromResult(Reply(request));
        }
    }

    private sealed class ListLog : ILogger<QuotaMonitor>
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) { }
    }

    private (QuotaMonitor Agent, Script Http) Agent(string? key = Key)
    {
        var http = new Script();
        return (new QuotaMonitor(new ListLog()) { NanKeySource = () => key, HttpHandler = http }, http);
    }

    [Fact]
    public async Task AKeyPublishesTheCardAndNeverTheKey()
    {
        var (agent, http) = Agent();
        http.Reply = _ => Json(UsageBody);
        await agent.NanTickAsync(Now, default);

        var card = Assert.Single(agent.Snapshot(Now), p => p.Id == "nan");
        Assert.Equal("NaN Builders", card.Name);
        Assert.Equal("NaN Builders", card.Plan);
        Assert.Null(card.Error);
        Assert.Single(card.Limits);
        var request = Assert.Single(http.Requests);
        Assert.Equal(HttpMethod.Get, request.Method);
        Assert.Equal("https://api.nan.builders/v1/usage", request.Url);
        Assert.Equal("Bearer " + Key, request.Authorization);
        var published = JsonSerializer.Serialize(agent.Snapshot(Now), ConfigStore.WriteOpts);
        Assert.DoesNotContain(Key, published, StringComparison.Ordinal);
    }

    [Fact]
    public async Task NoKeySaysHowToSetOneAndSendsNothing()
    {
        var (agent, http) = Agent(null);
        await agent.NanTickAsync(Now, default);
        Assert.Empty(http.Requests);
        var card = Assert.Single(agent.Snapshot(Now), p => p.Id == "nan");
        Assert.Contains("API key", card.Error!, StringComparison.Ordinal);
        Assert.Contains("NAN_API_KEY", card.Error!, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ARefusedKeyIsNotSentAgainForAWhile()
    {
        var (agent, http) = Agent();
        http.Reply = _ => new HttpResponseMessage(HttpStatusCode.Unauthorized);
        await agent.NanTickAsync(Now, default);
        var card = Assert.Single(agent.Snapshot(Now), p => p.Id == "nan");
        Assert.Contains("did not accept", card.Error!, StringComparison.Ordinal);
        await agent.NanTickAsync(Now + 60_000, default);
        Assert.Single(http.Requests);
    }

    [Fact]
    public async Task ReplacingTheKeyDropsThePreviousReadingBeforeTheNextResult()
    {
        var key = Key;
        var http = new Script();
        http.Reply = _ => Json(UsageBody);
        var agent = new QuotaMonitor(new ListLog()) { NanKeySource = () => key, HttpHandler = http };
        await agent.NanTickAsync(Now, default);
        Assert.Single(Assert.Single(agent.Snapshot(Now), p => p.Id == "nan").Limits);

        key = "replacement-key";
        http.Reply = _ => new HttpResponseMessage(HttpStatusCode.Unauthorized);
        await agent.NanTickAsync(Now + 1, default);
        var card = Assert.Single(agent.Snapshot(Now + 1), p => p.Id == "nan");
        Assert.Contains("did not accept", card.Error!, StringComparison.Ordinal);
        Assert.Empty(card.Limits);
        Assert.Equal(2, http.Requests.Count);
        Assert.Equal("Bearer replacement-key", http.Requests[1].Authorization);
    }
}
