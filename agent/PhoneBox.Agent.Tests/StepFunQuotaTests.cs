using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using PhoneBox.Agent;
using Xunit;

/// <summary>StepFun Step Plan usage from fixture JSON. These tests never call the network.</summary>
public sealed class StepFunQuotaTests
{
    private const string Key = "fixture-stepfun-key";
    private const long Now = 1_800_000_000_000L;

    private const string UsageBody = """
        {
          "schema_version": 1,
          "observed_at_ms": 1800000000000,
          "plan": {
            "state": "known", "family": "token", "name": "Token-Plus-月付-官方原价",
            "subscription": { "id": "123456", "expires_at_ms": 1900000000000 }
          },
          "quota": {
            "state": "known", "allowed": true, "reason": null, "windows": [],
            "credit_buckets": [{
              "type": "subscription",
              "total": "1600000000", "remaining": "983000000",
              "used_percent": 38.5625,
              "resets_at_ms": null, "expires_at_ms": 1900000000000
            }]
          }
        }
        """;

    private const string CountsOnlyBody = """
        {
          "plan": { "name": "Token Plan" },
          "quota": {
            "state": "known", "allowed": true,
            "credit_buckets": [{ "type": "subscription", "total": "1000", "remaining": "250" }]
          }
        }
        """;

    private static HttpResponseMessage Json(string body)
    {
        var res = new HttpResponseMessage(HttpStatusCode.OK);
        res.Content = new StringContent(body, Encoding.UTF8, "application/json");
        return res;
    }

    private sealed class Script : HttpMessageHandler
    {
        public List<string> Urls { get; } = [];
        public Func<HttpRequestMessage, HttpResponseMessage> Reply { get; set; } = static _ => new HttpResponseMessage(HttpStatusCode.NotFound);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Urls.Add(request.RequestUri!.AbsoluteUri);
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
        return (new QuotaMonitor(new ListLog()) { StepFunKeySource = () => key, HttpHandler = http }, http);
    }

    [Fact]
    public void TheCreditBucketGivesTheShareUsedThePlanAndTheRemaining()
    {
        var reading = StepFunQuota.Parse(UsageBody);
        Assert.NotNull(reading);
        Assert.Equal("Token-Plus-月付-官方原价", reading!.Value.Plan);
        var limit = Assert.Single(reading.Value.Limits);
        Assert.Equal("Subscription", limit.Label);
        Assert.Equal(38.5625, limit.Percent, 6);
        Assert.Null(limit.ResetsAt);
        Assert.Null(limit.WindowSec);
        Assert.Equal("normal", limit.Severity);
        Assert.Contains("983M credits left", reading.Value.Extra, StringComparison.Ordinal);
        Assert.Contains("until ", reading.Value.Extra, StringComparison.Ordinal);
    }

    [Fact]
    public void FallsBackToTotalAndRemainingWhenThePercentageIsMissing()
    {
        var reading = StepFunQuota.Parse(CountsOnlyBody);
        Assert.NotNull(reading);
        Assert.Equal("Token Plan", reading!.Value.Plan);
        var limit = Assert.Single(reading.Value.Limits);
        Assert.Equal(75, limit.Percent, 6);
        Assert.Contains("250 credits left", reading.Value.Extra, StringComparison.Ordinal);
    }

    [Fact]
    public void TheFallbackShareCannotOverflowLongArithmetic()
    {
        var reading = StepFunQuota.Parse("""
            {"quota":{"credit_buckets":[{"type":"subscription","total":"1","remaining":"-9223372036854775808"}]}}
            """);
        Assert.NotNull(reading);
        Assert.Equal(100, Assert.Single(reading!.Value.Limits).Percent, 6);
    }

    [Fact]
    public void TheMinimumLongRemainingCountIsMissingButTheBucketIsShown()
    {
        var reading = StepFunQuota.Parse("""
            {"quota":{"credit_buckets":[{"type":"subscription","total":"1000","remaining":"-9223372036854775808","used_percent":25}]}}
            """);
        Assert.NotNull(reading);
        Assert.Equal(25, Assert.Single(reading!.Value.Limits).Percent, 6);
        Assert.Null(reading.Value.Extra);
    }

    [Fact]
    public void CreditSuffixPromotesAfterRounding()
    {
        var reading = StepFunQuota.Parse("""
            {"quota":{"credit_buckets":[{"type":"subscription","total":"1000000000","remaining":"999960000"}]}}
            """);
        Assert.NotNull(reading);
        Assert.Contains("1.0B credits left", reading!.Value.Extra, StringComparison.Ordinal);
    }

    [Fact]
    public void BadBodiesAreNotReadings()
    {
        Assert.Null(StepFunQuota.Parse("not json"));
        Assert.Null(StepFunQuota.Parse("[]"));
        Assert.Null(StepFunQuota.Parse("{}"));
        Assert.Null(StepFunQuota.Parse("""{"quota":{}}"""));
        Assert.Null(StepFunQuota.Parse("""{"quota":{"credit_buckets":[]}}"""));
        Assert.Null(StepFunQuota.Parse("""{"quota":{"credit_buckets":[{"total":"0","remaining":"0"}]}}"""));
    }

    [Fact]
    public void SeveralBucketsAreShownSeparatelyUpToFour()
    {
        var reading = StepFunQuota.Parse("""
            {"quota":{"credit_buckets":[
              {"type":"subscription","total":"1000","remaining":"900","used_percent":10},
              {"type":"bonus","total":"500","remaining":"250","used_percent":50},
              {"type":"promotional","total":"200","remaining":"100","used_percent":50},
              {"type":"addon","total":"100","remaining":"25","used_percent":75},
              {"type":"extra","total":"1000","remaining":"500","used_percent":50}
            ]}}
            """);
        Assert.NotNull(reading);
        Assert.Collection(reading!.Value.Limits,
            l => { Assert.Equal("Subscription", l.Label); Assert.Equal(10, l.Percent, 6); },
            l => { Assert.Equal("Bonus", l.Label); Assert.Equal(50, l.Percent, 6); },
            l => { Assert.Equal("Promotional", l.Label); Assert.Equal(50, l.Percent, 6); },
            l => { Assert.Equal("Addon", l.Label); Assert.Equal(75, l.Percent, 6); });
    }

    [Fact]
    public void SeveralBucketsUseThePlanExpiryAndNoCredits()
    {
        var reading = StepFunQuota.Parse("""
            {"plan":{"name":"Token Plan","subscription":{"expires_at_ms":1900000000000}},
             "quota":{"credit_buckets":[
               {"type":"subscription","total":"1000","remaining":"900","used_percent":10},
               {"type":"bonus","total":"500","remaining":"100","used_percent":80}
             ]}}
            """);
        Assert.NotNull(reading);
        Assert.Equal(2, reading!.Value.Limits.Count);
        Assert.Contains("until ", reading.Value.Extra, StringComparison.Ordinal);
        Assert.DoesNotContain("credits", reading.Value.Extra, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void AnOutOfRangeResetIsMissing()
    {
        var reading = StepFunQuota.Parse("""
            {"quota":{"credit_buckets":[{"type":"subscription","total":"1000","remaining":"750","used_percent":25,"resets_at_ms":1e30}]}}
            """);
        Assert.NotNull(reading);
        Assert.Null(Assert.Single(reading!.Value.Limits).ResetsAt);
    }

    [Fact]
    public void AnOutOfRangeExpiryIsMissing()
    {
        var reading = StepFunQuota.Parse("""
            {"plan":{"name":"Token Plan","subscription":{"expires_at_ms":1e30}},
             "quota":{"credit_buckets":[{"type":"subscription","total":"1000","remaining":"750","used_percent":25,"expires_at_ms":1e30}]}}
            """);
        Assert.NotNull(reading);
        Assert.Equal("750 credits left", reading!.Value.Extra);
    }

    [Fact]
    public void ABucketWithoutANumberIsLeftOut()
    {
        var reading = StepFunQuota.Parse("""
            {"quota":{"credit_buckets":[
              {"type":"empty"},
              {"type":"subscription","total":"1000","remaining":"750","used_percent":25}
            ]}}
            """);
        Assert.NotNull(reading);
        var limit = Assert.Single(reading!.Value.Limits);
        Assert.Equal("Subscription", limit.Label);
        Assert.Equal(25, limit.Percent, 6);
    }

    [Fact]
    public void ExpiryIsShownInWordsAndIsNotAReset()
    {
        var reading = StepFunQuota.Parse(UsageBody);
        Assert.NotNull(reading);
        var limit = Assert.Single(reading!.Value.Limits);
        Assert.Null(limit.ResetsAt);
        Assert.Null(limit.WindowSec);
        Assert.Contains("until ", reading.Value.Extra, StringComparison.Ordinal);
    }

    [Fact]
    public void TheSharedProviderListKeepsStepFunOnNormalize()
    {
        var config = new AgentConfig { CodexBar = new CodexBarConfig { Providers = ["claude", "stepfun"] } };
        var normalized = ConfigStore.Normalize(config);
        Assert.Contains("stepfun", normalized.CodexBar.Providers);
    }

    [Fact]
    public async Task ReplacingTheKeyDropsThePreviousReadingBeforeTheNextResult()
    {
        var key = Key;
        var http = new Script();
        http.Reply = _ => Json(UsageBody);
        var agent = new QuotaMonitor(new ListLog()) { StepFunKeySource = () => key, HttpHandler = http };
        await agent.StepFunTickAsync(Now, default);
        Assert.Single(Assert.Single(agent.Snapshot(Now), p => p.Id == "stepfun").Limits);

        key = "replacement-key";
        http.Reply = _ => new HttpResponseMessage(HttpStatusCode.Unauthorized);
        await agent.StepFunTickAsync(Now + 1, default);
        var card = Assert.Single(agent.Snapshot(Now + 1), p => p.Id == "stepfun");
        Assert.Contains("did not accept", card.Error!, StringComparison.Ordinal);
        Assert.Empty(card.Limits);
    }

    [Fact]
    public void TheSettingsPageNeverSeesTheKeyAndASaveWithoutItKeepsIt()
    {
        var stored = new AgentConfig { StepFun = new StepFunConfig { ApiKey = "secret" } };
        var proposed = new AgentConfig { StepFun = new StepFunConfig() };
        Assert.True(StepFunConfig.KeepApiKey(proposed, stored.StepFun));
        Assert.Equal("secret", proposed.StepFun.ApiKey);

        var root = System.Text.Json.Nodes.JsonNode.Parse("""{"stepfun":{"apiKey":"secret"}}""")!.AsObject();
        StepFunConfig.Redact(root);
        Assert.Null(root["stepfun"]!["apiKey"]);
        Assert.True(root["stepfun"]!["apiKeySet"]!.GetValue<bool>());

        Assert.False(StepFunConfig.KeepApiKey(new AgentConfig { StepFun = new StepFunConfig { ApiKey = "" } }, stored.StepFun));
    }

    [Fact]
    public async Task AKeyPublishesTheCardAndNeverTheKey()
    {
        var (agent, http) = Agent();
        http.Reply = _ => Json(UsageBody);
        await agent.StepFunTickAsync(Now, default);

        var card = Assert.Single(agent.Snapshot(Now), p => p.Id == "stepfun");
        Assert.Equal("StepFun", card.Name);
        Assert.Equal("Token-Plus-月付-官方原价", card.Plan);
        Assert.Null(card.Error);
        Assert.Single(card.Limits);
        Assert.Equal(["https://api.stepfun.com/step_plan/v1/usage"], http.Urls);
        var published = JsonSerializer.Serialize(agent.Snapshot(Now), ConfigStore.WriteOpts);
        Assert.DoesNotContain(Key, published, StringComparison.Ordinal);
    }

    [Fact]
    public void ABlankEnvironmentValueIsNoValue()
    {
        Assert.Equal("key", StepFunQuota.FirstNonBlank("   ", "", " key "));
        Assert.Null(StepFunQuota.FirstNonBlank(" ", null, ""));
    }

    [Fact]
    public async Task A429WaitsForItsRetryAfter()
    {
        var (agent, http) = Agent();
        http.Reply = _ =>
        {
            var res = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
            res.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromSeconds(120));
            return res;
        };
        await agent.StepFunTickAsync(Now, default);
        await agent.StepFunTickAsync(Now + 60_000, default);
        Assert.Single(http.Urls);
        await agent.StepFunTickAsync(Now + 121_000, default);
        Assert.Equal(2, http.Urls.Count);
    }

    [Fact]
    public async Task NoKeySaysHowToSetOneAndSendsNothing()
    {
        var (agent, http) = Agent(null);
        await agent.StepFunTickAsync(Now, default);
        Assert.Empty(http.Urls);
        var card = Assert.Single(agent.Snapshot(Now), p => p.Id == "stepfun");
        Assert.Contains("API key", card.Error!, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ARefusedKeyIsNotSentAgainForAWhile()
    {
        var (agent, http) = Agent();
        http.Reply = _ => new HttpResponseMessage(HttpStatusCode.Unauthorized);
        await agent.StepFunTickAsync(Now, default);
        var card = Assert.Single(agent.Snapshot(Now), p => p.Id == "stepfun");
        Assert.Contains("did not accept", card.Error!, StringComparison.Ordinal);
        await agent.StepFunTickAsync(Now + 60_000, default);
        Assert.Single(http.Urls);
    }

    [Fact]
    public async Task ClearingAndRestoringARefusedKeyKeepsThePause()
    {
        var key = Key;
        var http = new Script();
        http.Reply = _ => new HttpResponseMessage(HttpStatusCode.Unauthorized);
        var agent = new QuotaMonitor(new ListLog()) { StepFunKeySource = () => key, HttpHandler = http };
        await agent.StepFunTickAsync(Now, default);
        Assert.Single(http.Urls);

        key = null;
        await agent.StepFunTickAsync(Now + 1_000, default);
        Assert.Single(http.Urls);

        key = Key;
        await agent.StepFunTickAsync(Now + 2_000, default);
        Assert.Single(http.Urls);
        var card = Assert.Single(agent.Snapshot(Now + 2_000), p => p.Id == "stepfun");
        Assert.Contains("did not accept", card.Error!, StringComparison.Ordinal);
    }
}
