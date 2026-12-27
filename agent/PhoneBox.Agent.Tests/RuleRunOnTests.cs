using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using PhoneBox.Agent;
using Xunit;

/// <summary>A rule's "Run on" (#1800): its page switch, notification and night screen for chosen phones only.</summary>
public sealed class RuleRunOnTests : IDisposable
{
    private const string Tablet = "tablet01", Desk = "phone02";
    private readonly string _dir = Directory.CreateTempSubdirectory("phonebox-runon-").FullName;
    private readonly List<PushStore> _stores = [];

    public void Dispose()
    {
        foreach (var s in _stores) s.Dispose();
        Directory.Delete(_dir, true);
    }

    private ConfigStore Config(string rules)
    {
        var path = Path.Combine(_dir, Guid.NewGuid().ToString("N") + ".json");
        File.WriteAllText(path, $$"""{ "pages":[{ "id":"live", "title":"Live", "enabled":true, "widgets":[] }], "rules":[{{rules}}] }""");
        return new ConfigStore(path);
    }

    private (RuleEngine Rules, PushStore Push) Engine(ConfigStore cfg)
    {
        var push = new PushStore(NullLogger<PushStore>.Instance, Path.Combine(_dir, Guid.NewGuid().ToString("N") + ".push.json"));
        _stores.Add(push);
        return (new RuleEngine(cfg, push, new SessionMonitor(NullLogger<SessionMonitor>.Instance), new MediaMonitor(NullLogger<MediaMonitor>.Instance),
            new SystemMonitor(NullLogger<SystemMonitor>.Instance), new PrivacyMonitor(NullLogger<PrivacyMonitor>.Instance),
            new CalendarMonitor(cfg, NullLogger<CalendarMonitor>.Instance), new ObsMonitor(cfg, NullLogger<ObsMonitor>.Instance),
            new QuotaMonitor(NullLogger<QuotaMonitor>.Instance), new GitHubMonitor(NullLogger<GitHubMonitor>.Instance),
            new BatteryMonitor(NullLogger<BatteryMonitor>.Instance), new PingMonitor(), new AudioControl(), NullLogger<RuleEngine>.Instance), push);
    }

    private static string[] Kinds(PushStore push, string? device) => [.. push.Since(0).Where(e => e.Reaches(device)).Select(e => e.Kind)];

    [Fact]
    public void ThePageSwitchAndItsReturnReachOnlyTheChosenPhones()
    {
        var (rules, push) = Engine(Config("""{ "id":"live", "when":"always", "then":"goto", "page":"live", "phones":["tablet01"] }"""));
        rules.Evaluate();
        rules.Pause(5);
        rules.Evaluate(); // the pause takes the page back
        Assert.Equal(["goto", "back"], Kinds(push, Tablet));
        Assert.Empty(Kinds(push, Desk));
        Assert.Empty(Kinds(push, null)); // a client that does not say which phone it is
    }

    [Fact]
    public void ANotificationReachesOnlyTheChosenPhonesAndSaysNothingOfThem()
    {
        var (rules, push) = Engine(Config("""{ "id":"n", "name":"Live", "when":"always", "then":"notify", "text":"on air", "phones":["tablet01"] }"""));
        rules.Evaluate();
        Assert.Equal(["notify"], Kinds(push, Tablet));
        Assert.Empty(Kinds(push, Desk));
        Assert.DoesNotContain(Tablet, JsonSerializer.Serialize(push.Since(0)), StringComparison.Ordinal);
    }

    [Fact]
    public void WithoutAListEveryPhoneTakesPart()
    {
        var (rules, push) = Engine(Config("""{ "id":"n", "when":"always", "then":"notify", "text":"x" }"""));
        rules.Evaluate();
        Assert.All(new[] { Tablet, Desk, null }, d => Assert.Equal(["notify"], Kinds(push, d)));
    }

    [Fact]
    public void ANightRuleIsOnlyToldToItsPhones()
    {
        var cfg = Config("""
            { "id":"some", "when":"always", "then":"night", "phones":["tablet01"] }, { "id":"all", "when":"always", "then":"night" }
            """).Get();
        string[] Rules(string? device) =>
            [.. JsonSerializer.SerializeToElement(cfg.ToPublic(device)).GetProperty("rules").EnumerateArray().Select(r => r.GetProperty("Id").GetString()!)];
        Assert.Equal(["some", "all"], Rules(Tablet));
        Assert.Equal(["all"], Rules(Desk));
        Assert.Equal(["all"], Rules(null));
    }

    [Fact]
    public void TheScreenOffKeyIsNotSentForChosenPhones()
    {
        // it goes to the phone of "Phone to use", which the rule may leave alone
        AgentConfig Cfg(List<string>? phones) => new() { Rules = [new RuleConfig { Id = "r", Then = "night", ScreenOff = true, Phones = phones }] };
        Assert.True(RuleScreenOff.Wanted(Cfg(null), ["r"]));
        Assert.False(RuleScreenOff.Wanted(Cfg([Tablet]), ["r"]));
    }

    [Theory]
    [InlineData("goto", """["tablet01","tablet01","gone03","../etc",7]""", "tablet01,gone03")] // an unknown phone stays
    [InlineData("notify", "[]", null)]
    [InlineData("notify", "\"tablet01\"", null)] // not a list: the settings still load
    [InlineData("push", """["tablet01"]""", null)] // happens on the computer
    [InlineData("shortcut", """["tablet01"]""", null)]
    public void TheListIsCleaned(string then, string phones, string? expected)
    {
        var rule = Assert.Single(Config($$"""{ "id":"r", "when":"always", "then":"{{then}}", "phones":{{phones}} }""").Get().Rules);
        Assert.Equal(expected, rule.Phones is null ? null : string.Join(',', rule.Phones));
    }

    [Fact]
    public void TheListSurvivesASaveAndAnOldRuleIsWrittenAsBefore()
    {
        var cfg = Config("""{ "id":"a", "when":"always", "then":"goto", "page":"live", "phones":["tablet01"] }, { "id":"b", "when":"always", "then":"notify" }""");
        var json = JsonSerializer.Serialize(cfg.Get(), ConfigStore.WriteOpts);
        Assert.Null(cfg.Save(json, cfg.Version, out _));
        Assert.Equal([Tablet], cfg.Get().Rules[0].Phones);
        Assert.False(JsonDocument.Parse(json).RootElement.GetProperty("rules")[1].TryGetProperty("phones", out _));
    }
}
