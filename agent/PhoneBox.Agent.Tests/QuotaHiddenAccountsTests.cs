using System.Text.Json;
using System.Text.Json.Nodes;
using PhoneBox.Agent;
using Xunit;

/// <summary>
/// A widget with its own Providers list can keep single accounts of a provider out of its cards with
/// <c>hiddenAccounts</c> (#2141). The agent decides from the same lists what to fetch, so it has to match the panel's
/// <c>quotaWanted</c>: an account is fetched while any widget still shows it.
/// </summary>
public sealed class QuotaHiddenAccountsTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("phonebox-hidden-accounts-").FullName;

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    private AgentConfig Load(string widgetsJson)
    {
        var path = Path.Combine(_dir, $"{Guid.NewGuid():N}.json");
        File.WriteAllText(path, $$"""{"pages":[{"id":"p","title":"P","enabled":true,"widgets":[{{widgetsJson}}]}]}""");
        return new ConfigStore(path).Get();
    }

    private static string Quotas(string id, string providers, string? hidden = null)
    {
        var options = new JsonObject { ["providers"] = JsonNode.Parse(providers) };
        if (hidden is not null) options["hiddenAccounts"] = JsonNode.Parse(hidden);
        return new JsonObject { ["id"] = id, ["type"] = "quotas", ["enabled"] = true, ["options"] = options }.ToJsonString();
    }

    [Fact]
    public void AHiddenAccountIsNotFetchedForAWidgetThatListsItsProviderButTheOthersAre()
    {
        var c = Load(Quotas("w", """["claude"]""", """["claude@work"]"""));

        Assert.False(c.ShowsQuota("claude@work"));
        Assert.True(c.ShowsQuota("claude@home"));
        Assert.True(c.ShowsQuota("claude")); // the main account is the provider's own card
    }

    [Fact]
    public void AnAccountHiddenInOneWidgetIsStillFetchedWhileAnotherWidgetShowsIt()
    {
        var c = Load(Quotas("a", """["claude"]""", """["claude@work"]""") + "," + Quotas("b", """["claude"]"""));

        Assert.True(c.ShowsQuota("claude@work"));
    }

    [Fact]
    public void AnAccountHiddenInEveryWidgetThatShowsItStopsBeingFetched()
    {
        var c = Load(Quotas("a", """["claude"]""", """["claude@work"]""") + "," + Quotas("b", """["claude","codex"]""", """["claude@work"]"""));

        Assert.False(c.ShowsQuota("claude@work"));
    }

    [Fact]
    public void AWidgetFollowingTheSharedListIgnoresHiddenAccounts()
    {
        // no Providers list of its own: it shows what Tracked AI services lists, so there is nothing to hide from
        var c = Load("""{"id":"w","type":"quotas","enabled":true,"options":{"hiddenAccounts":["claude@work"]}}""");

        Assert.True(c.ShowsQuota("claude@work"));
    }

    [Fact]
    public void ABareProviderIdInHiddenAccountsIsIgnoredSoTheMainAccountIsNeverHiddenThisWay()
    {
        var c = Load(Quotas("w", """["claude"]""", """["claude"]"""));

        Assert.True(c.ShowsQuota("claude"));
    }

    [Fact]
    public void HiddenAccountsAreTrimmedDeduplicatedAndCappedAt32()
    {
        // 40 distinct accounts, the first one written with spaces and twice, plus entries that are not account ids
        var ids = Enumerable.Range(1, 40).Select(i => $"claude@a{i}").ToList();
        var hidden = JsonSerializer.Serialize(new object?[] { "  claude@a1  ", "claude@a1", 7, null, "", "@x", "claude@" }.Concat(ids.Skip(1)));
        var c = Load(Quotas("w", """["claude"]""", hidden));

        Assert.False(c.ShowsQuota("claude@a1"));  // trimmed
        Assert.False(c.ShowsQuota("claude@a32")); // the 32nd distinct valid id still counts
        Assert.True(c.ShowsQuota("claude@a33"));  // past the cap: ignored, so shown
        Assert.True(c.ShowsQuota("claude"));
    }

    [Fact]
    public void OnlyAsciiWhiteSpaceIsTrimmedTheWayThePanelDoes()
    {
        // tabs and line ends go; U+FEFF and U+0085 stay part of the id, as in the panel's hiddenAccountsFor
        var c = Load(Quotas("w", """["claude"]""", """["\tclaude@tab\r\n", "\uFEFFclaude@bom", "claude@nel\u0085"]"""));

        Assert.False(c.ShowsQuota("claude@tab"));
        Assert.True(c.ShowsQuota("claude@bom"));
        Assert.True(c.ShowsQuota("claude@nel"));
    }

    [Fact]
    public void AClockStatusLineWithItsOwnListHonoursHiddenAccountsToo()
    {
        var c = Load("""{"id":"c","type":"clock","enabled":true,"options":{"status":true,"providers":["claude"],"hiddenAccounts":["claude@work"]}}""");

        Assert.False(c.ShowsQuota("claude@work"));
        Assert.True(c.ShowsQuota("claude@home"));
    }

    [Fact]
    public void ProviderPollingIsOffOnlyWhenEveryAccountTheWidgetNamesIsHidden()
    {
        // Kiro has no bare entry here: its only listed account is hidden, so nothing shows it and nothing polls it
        Assert.False(Load(Quotas("w", """["kiro@work"]""", """["kiro@work"]""")).ShowKiroQuota());
        // with the provider itself listed, the main account still shows
        Assert.True(Load(Quotas("w", """["kiro","kiro@work"]""", """["kiro@work"]""")).ShowKiroQuota());
        // another account of the provider is still shown
        Assert.True(Load(Quotas("w", """["kiro@work","kiro@home"]""", """["kiro@work"]""")).ShowKiroQuota());
    }
}
