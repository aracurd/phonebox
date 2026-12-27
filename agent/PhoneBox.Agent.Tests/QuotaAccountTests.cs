using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using PhoneBox.Agent;
using Xunit;

/// <summary>
/// The other accounts (Z.ai, Ollama Cloud, the MiniMax Token Plan, OpenCode Go, Kimi for Coding by key; Cline and
/// Command Code by folder or file): how they are saved, how a key survives a save that does not carry it, and how each
/// of them is read. These tests never call the network: every request goes to a script of the test's own.
/// </summary>
public sealed class QuotaAccountTests : IDisposable
{
    private const long Now = 1_800_000_000_000L;
    private const string WorkKey = "fixture-work-key";
    private const string PersonalKey = "fixture-personal-key";

    // The reply Z.ai's usage endpoint gives: one window and the plan level beside it.
    private const string Body = """
        {"data":{"limits":[{"unit":3,"number":5,"usage":42.5,"currentValue":42.5,"remaining":57.5,"percentage":42.5,"nextResetTime":1764859200000}],
                   "level":"pro"}}
        """;

    private readonly string _root = Directory.CreateTempSubdirectory("phonebox-quota-accounts-").FullName;

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    private static HttpResponseMessage Json(string body)
    {
        var res = new HttpResponseMessage(HttpStatusCode.OK);
        res.Content = new StringContent(body, Encoding.UTF8, "application/json");
        return res;
    }

    private sealed class Script : HttpMessageHandler
    {
        public List<string> Urls { get; } = [];
        public List<string> Tokens { get; } = [];
        public Func<HttpRequestMessage, HttpResponseMessage> Reply { get; set; } = static _ => new HttpResponseMessage(HttpStatusCode.NotFound);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Urls.Add(request.RequestUri!.AbsoluteUri);
            Tokens.Add(request.Headers.Authorization?.Parameter ?? "");
            return Task.FromResult(Reply(request));
        }
    }

    private sealed class ListLog : ILogger<QuotaMonitor>
    {
        public List<string> Lines { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => Lines.Add(formatter(state, exception));
    }

    private (QuotaMonitor Agent, Script Http, ListLog Log) Agent()
    {
        var http = new Script();
        var log = new ListLog();
        return (new QuotaMonitor(log) { HttpHandler = http }, http, log);
    }

    private static AgentConfig SavedConfig(string json)
    {
        var path = Path.Combine(Path.GetTempPath(), $"phonebox-quota-accounts-{Guid.NewGuid():N}.json");
        try
        {
            File.WriteAllText(path, "{}");
            var store = new ConfigStore(path);
            Assert.Null(store.Save(json));
            return store.Get();
        }
        finally
        {
            File.Delete(path);
            File.Delete(path + ".bak");
        }
    }

    [Fact]
    public void AnUnknownProviderIsNotAnAccount()
    {
        var c = SavedConfig("""{"quotaAccounts":[{"provider":"bogus","label":"work","apiKey":"k"}]}""");
        Assert.Empty(c.QuotaAccounts);
    }

    [Fact]
    public void AProviderIsLowercasedAndTheLabelIsTrimmed()
    {
        var c = SavedConfig("""{"quotaAccounts":[{"provider":" ZAI ","label":"  work  ","apiKey":" k "}]}""");
        var a = Assert.Single(c.QuotaAccounts);
        Assert.Equal("zai", a.Provider);
        Assert.Equal("work", a.Label);
        Assert.Equal("k", a.ApiKey);
    }

    [Fact]
    public void ALabelIsShortEnoughToBePartOfTheCardId()
    {
        var c = SavedConfig("""{"quotaAccounts":[{"provider":"zai","label":"a-label-longer-than-twenty"}]}""");
        Assert.Equal(QuotaAccount.MaxLabel, Assert.Single(c.QuotaAccounts).Label.Length);
    }

    [Fact]
    public void AnAccountWithoutALabelIsNamedAfterItsProvider()
    {
        var c = SavedConfig("""{"quotaAccounts":[{"provider":"zai"},{"provider":"zai"},{"provider":"ollama"}]}""");
        Assert.Equal(["Z.ai 2", "Z.ai 3", "Ollama 2"], c.QuotaAccounts.Select(a => a.Label));
    }

    [Fact]
    public void TheSameAccountIsKeptOnceWhenTheFileIsHandEdited()
    {
        var path = Path.Combine(_root, "hand-edited.json");
        File.WriteAllText(path, """{"quotaAccounts":[{"provider":"zai","label":"work","apiKey":"k"},{"provider":"ZAI","label":"Work"}]}""");
        var c = new ConfigStore(path).Get();
        Assert.Single(c.QuotaAccounts);
    }

    [Fact]
    public void TwoRowsWithTheSameLabelAreRefusedOnSave()
    {
        var path = Path.Combine(_root, "duplicate-labels.json");
        File.WriteAllText(path, "{}");
        var store = new ConfigStore(path);

        var error = store.Save("""{"quotaAccounts":[{"provider":"zai","label":"work","apiKey":"k"},{"provider":"zai","label":"Work","apiKey":"k2"}]}""");

        Assert.NotNull(error);
        Assert.Contains("another label", error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void TwoRowsThatShareAnIdGetTheirOwn()
    {
        var c = SavedConfig("""{"quotaAccounts":[{"provider":"zai","label":"work","id":"same"},{"provider":"zai","label":"personal","id":"same"}]}""");
        Assert.Equal("same", c.QuotaAccounts[0].Id);
        Assert.NotEqual(c.QuotaAccounts[0].Id, c.QuotaAccounts[1].Id);
    }

    [Fact]
    public void AQuotaRingSetToAnAccountKeepsItsProviderPolled()
    {
        var c = SavedConfig("""{"pages":[{"id":"p","title":"P","enabled":true,"widgets":[{"id":"w","type":"quotaring","enabled":true,"options":{"provider":"zai@work"}}]}]}""");
        Assert.True(c.ShowZaiQuota());
        Assert.False(c.ShowOllamaQuota());
    }

    [Fact]
    public void AtMostTenAccountsAreKept()
    {
        var many = string.Join(",", Enumerable.Range(1, 14).Select(i => $$"""{"provider":"zai","label":"account-{{i}}"}"""));
        var c = SavedConfig($$"""{"quotaAccounts":[{{many}}]}""");
        Assert.Equal(QuotaAccountsConfig.MaxAccounts, c.QuotaAccounts.Length);
    }

    [Fact]
    public void AKeyStaysWhenTheSaveDoesNotCarryIt()
    {
        var stored = new AgentConfig { QuotaAccounts = [new QuotaAccount { Provider = "zai", Label = "work", ApiKey = "secret" }] };
        var proposed = new AgentConfig { QuotaAccounts = [new QuotaAccount { Provider = "zai", Label = "work" }] };

        Assert.True(QuotaAccountsConfig.KeepApiKeys(proposed, stored));
        Assert.Equal("secret", proposed.QuotaAccounts[0].ApiKey);
    }

    [Fact]
    public void AKeyThePageDoesCarryIsTheOneThatCounts()
    {
        var stored = new AgentConfig { QuotaAccounts = [new QuotaAccount { Provider = "zai", Label = "work", ApiKey = "secret" }] };
        var proposed = new AgentConfig { QuotaAccounts = [new QuotaAccount { Provider = "zai", Label = "work", ApiKey = "new-key" }] };

        Assert.False(QuotaAccountsConfig.KeepApiKeys(proposed, stored));
        Assert.Equal("new-key", proposed.QuotaAccounts[0].ApiKey);
    }

    [Fact]
    public void AKeyOfAnotherAccountIsNeverGivenToThisOne()
    {
        var stored = new AgentConfig { QuotaAccounts = [new QuotaAccount { Provider = "zai", Label = "work", ApiKey = "secret" }] };
        var proposed = new AgentConfig { QuotaAccounts = [new QuotaAccount { Provider = "zai", Label = "personal" }] };

        Assert.False(QuotaAccountsConfig.KeepApiKeys(proposed, stored));
        Assert.Null(proposed.QuotaAccounts[0].ApiKey);
    }

    [Fact]
    public void EveryAccountGetsAnIdOfItsOwn()
    {
        var c = SavedConfig("""{"quotaAccounts":[{"provider":"zai","label":"work"},{"provider":"zai","label":"personal"}]}""");
        Assert.All(c.QuotaAccounts, a => Assert.NotEmpty(a.Id));
        Assert.NotEqual(c.QuotaAccounts[0].Id, c.QuotaAccounts[1].Id);
    }

    [Fact]
    public void AKeyDoesNotFollowARowToAnotherProvider()
    {
        var stored = new AgentConfig { QuotaAccounts = [new QuotaAccount { Id = "abcdef123456", Provider = "zai", Label = "work", ApiKey = "secret" }] };
        var proposed = new AgentConfig { QuotaAccounts = [new QuotaAccount { Id = "abcdef123456", Provider = "ollama", Label = "work" }] };

        Assert.False(QuotaAccountsConfig.KeepApiKeys(proposed, stored));
        Assert.Null(proposed.QuotaAccounts[0].ApiKey);
    }

    [Fact]
    public void TwoRowsThatShareAnIdDoNotBothTakeTheFirstKey()
    {
        var stored = new AgentConfig
        {
            QuotaAccounts =
            [
                new QuotaAccount { Id = "same", Provider = "zai", Label = "work", ApiKey = "a" },
                new QuotaAccount { Id = "same", Provider = "zai", Label = "personal", ApiKey = "b" },
            ],
        };
        var proposed = new AgentConfig
        {
            QuotaAccounts =
            [
                new QuotaAccount { Id = "same", Provider = "zai", Label = "work" },
                new QuotaAccount { Id = "same", Provider = "zai", Label = "personal" },
            ],
        };

        Assert.True(QuotaAccountsConfig.KeepApiKeys(proposed, stored));
        Assert.Equal("a", proposed.QuotaAccounts[0].ApiKey);
        Assert.Equal("b", proposed.QuotaAccounts[1].ApiKey);
    }

    [Fact]
    public void ANullRowDoesNotStopTheOtherAccountsFromKeepingTheirKeys()
    {
        var stored = new AgentConfig { QuotaAccounts = [new QuotaAccount { Id = "abcdef123456", Provider = "zai", Label = "work", ApiKey = "secret" }] };
        var proposed = new AgentConfig { QuotaAccounts = [null!, new QuotaAccount { Id = "abcdef123456", Provider = "zai", Label = "work" }] };

        Assert.True(QuotaAccountsConfig.KeepApiKeys(proposed, stored));
        Assert.Equal("secret", proposed.QuotaAccounts[1]!.ApiKey);
    }

    [Fact]
    public void ARenamedAccountKeepsItsKey()
    {
        var stored = new AgentConfig { QuotaAccounts = [new QuotaAccount { Id = "abcdef123456", Provider = "zai", Label = "work", ApiKey = "secret" }] };
        var proposed = new AgentConfig { QuotaAccounts = [new QuotaAccount { Id = "abcdef123456", Provider = "zai", Label = "office" }] };

        Assert.True(QuotaAccountsConfig.KeepApiKeys(proposed, stored));
        Assert.Equal("secret", proposed.QuotaAccounts[0].ApiKey);
    }

    [Fact]
    public void AChangedProviderDoesNotTakeTheKeyOfAnotherAccountRenamedInTheSameSave()
    {
        var stored = new AgentConfig
        {
            QuotaAccounts =
            [
                new QuotaAccount { Id = "id-a", Provider = "zai", Label = "work", ApiKey = "ka" },
                new QuotaAccount { Id = "id-b", Provider = "ollama", Label = "personal", ApiKey = "kb" },
            ],
        };
        var proposed = new AgentConfig
        {
            QuotaAccounts =
            [
                new QuotaAccount { Id = "id-a", Provider = "ollama", Label = "personal" }, // changed provider
                new QuotaAccount { Id = "id-b", Provider = "ollama", Label = "renamed" },
            ],
        };

        Assert.True(QuotaAccountsConfig.KeepApiKeys(proposed, stored));
        Assert.Null(proposed.QuotaAccounts[0].ApiKey);
        Assert.Equal("kb", proposed.QuotaAccounts[1].ApiKey);
    }

    [Fact]
    public void TheSettingsPageNeverSeesTheKeys()
    {
        var root = JsonNode.Parse("""{"quotaAccounts":[{"provider":"zai","label":"work","apiKey":"secret"}]}""")!.AsObject();

        QuotaAccountsConfig.Redact(root);

        var account = root["quotaAccounts"]!.AsArray()[0]!.AsObject();
        Assert.Null(account["apiKey"]);
        Assert.True(account["apiKeySet"]!.GetValue<bool>());
    }

    [Fact]
    public async Task EachAccountIsAskedWithItsOwnKeyAndGetsACardOfItsOwn()
    {
        var (agent, http, log) = Agent();
        http.Reply = _ => Json(Body);

        await agent.ExtraAccountsTickAsync(
        [
            new QuotaAccount { Provider = "zai", Label = "work", ApiKey = WorkKey },
            new QuotaAccount { Provider = "zai", Label = "personal", ApiKey = PersonalKey },
        ], Now, default);

        var cards = agent.Snapshot(Now).Where(p => p.Id.Contains('@')).ToList();
        Assert.Equal(2, cards.Count);
        Assert.Contains(cards, c => c.Id == "zai@work" && c.Name == "Z.ai · work");
        Assert.Contains(cards, c => c.Id == "zai@personal" && c.Name == "Z.ai · personal");
        Assert.All(cards, c => Assert.Null(c.Error));
        Assert.Equal([WorkKey, PersonalKey], http.Tokens);

        var published = JsonSerializer.Serialize(agent.Snapshot(Now), ConfigStore.WriteOpts);
        Assert.DoesNotContain(WorkKey, published, StringComparison.Ordinal);
        Assert.DoesNotContain(PersonalKey, published, StringComparison.Ordinal);
        Assert.DoesNotContain(log.Lines, line => line.Contains(WorkKey, StringComparison.Ordinal));
    }

    [Fact]
    public async Task ARenamedAccountKeepsItsReaderAndItsRetryWindow()
    {
        var (agent, http, log) = Agent();
        http.Reply = _ => new HttpResponseMessage(HttpStatusCode.Unauthorized);

        await agent.ExtraAccountsTickAsync([new QuotaAccount { Id = "abcdef123456", Provider = "zai", Label = "work", ApiKey = WorkKey }], Now, default);
        Assert.Single(http.Urls);
        // the same account, renamed: its reader is the same one, so the refused key is not sent again at once
        await agent.ExtraAccountsTickAsync([new QuotaAccount { Id = "abcdef123456", Provider = "zai", Label = "office", ApiKey = WorkKey }], Now + 60_000, default);

        Assert.Single(http.Urls);
        var card = Assert.Single(agent.Snapshot(Now + 60_000), p => p.Id == "zai@office");
        Assert.NotNull(card.Error);
    }

    [Fact]
    public async Task AnAccountWithoutAKeyIsAskedNothingAndSaysSo()
    {
        var (agent, http, log) = Agent();

        await agent.ExtraAccountsTickAsync([new QuotaAccount { Provider = "zai", Label = "work" }], Now, default);

        Assert.Empty(http.Urls);
        var card = Assert.Single(agent.Snapshot(Now), p => p.Id == "zai@work");
        Assert.Equal("Z.ai · work", card.Name);
        Assert.Contains("no API key", card.Error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task AnAccountOfAProviderThatNoPageShowsIsNotAsked()
    {
        var path = Path.Combine(_root, "config.json");
        // a page with a Quotas widget that shows Claude only: nothing asks Z.ai, not even its other accounts
        await File.WriteAllTextAsync(path, """{"pages":[{"id":"p","title":"P","enabled":true,"widgets":[{"id":"w","type":"quotas","enabled":true,"options":{"providers":["claude"]}}]}]}""");
        var store = new ConfigStore(path);
        var http = new Script();
        var agent = new QuotaMonitor(store, new ListLog()) { HttpHandler = http };

        await agent.ExtraAccountsTickAsync([new QuotaAccount { Provider = "zai", Label = "work", ApiKey = WorkKey }], Now, default);

        Assert.Empty(http.Urls);
        Assert.DoesNotContain(agent.Snapshot(Now), p => p.Id == "zai@work");
    }

    [Fact]
    public async Task AnAccountRemovedWhileThePassWaitsOnAnEarlierOneIsNotAsked()
    {
        var path = Path.Combine(_root, "removed-mid-pass.json");
        var both = $$$"""{"pages":[{"id":"p","title":"P","enabled":true,"widgets":[{"id":"w","type":"quotas","enabled":true,"options":{"providers":["zai"]}}]}],"quotaAccounts":[{"provider":"zai","label":"work","id":"acct-work","apiKey":"{{{WorkKey}}}"},{"provider":"zai","label":"personal","id":"acct-personal","apiKey":"{{{PersonalKey}}}"}]}""";
        await File.WriteAllTextAsync(path, both);
        var store = new ConfigStore(path);
        var accounts = store.Get().QuotaAccounts;
        var http = new Script();
        var agent = new QuotaMonitor(store, new ListLog()) { HttpHandler = http };
        http.Reply = _ =>
        {
            // while the first account's request is out, the second account is removed in Settings
            File.WriteAllText(path, $$$"""{"pages":[{"id":"p","title":"P","enabled":true,"widgets":[{"id":"w","type":"quotas","enabled":true,"options":{"providers":["zai"]}}]}],"quotaAccounts":[{"provider":"zai","label":"work","id":"acct-work","apiKey":"{{{WorkKey}}}"}]}""");
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(1));
            return Json(Body);
        };

        await agent.ExtraAccountsTickAsync(accounts, Now, default);

        Assert.Equal([WorkKey], http.Tokens);
    }

    [Fact]
    public async Task AnUnrelatedEditOfAFileWithoutAccountIdsDoesNotSkipAnAccount()
    {
        var path = Path.Combine(_root, "no-ids.json");
        // hand-edited rows without an id: each reload of the file generates new ids
        var rows = $$$"""{"provider":"zai","label":"work","apiKey":"{{{WorkKey}}}"},{"provider":"zai","label":"personal","apiKey":"{{{PersonalKey}}}"}""";
        await File.WriteAllTextAsync(path, $$$"""{"pages":[{"id":"p","title":"P","enabled":true,"widgets":[{"id":"w","type":"quotas","enabled":true,"options":{"providers":["zai"]}}]}],"quotaAccounts":[{{{rows}}}]}""");
        var store = new ConfigStore(path);
        var accounts = store.Get().QuotaAccounts;
        var http = new Script();
        var agent = new QuotaMonitor(store, new ListLog()) { HttpHandler = http };
        http.Reply = _ =>
        {
            // an edit that has nothing to do with the accounts
            File.WriteAllText(path, $$$"""{"display":{"theme":"dark"},"pages":[{"id":"p","title":"P","enabled":true,"widgets":[{"id":"w","type":"quotas","enabled":true,"options":{"providers":["zai"]}}]}],"quotaAccounts":[{{{rows}}}]}""");
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(1));
            return Json(Body);
        };

        await agent.ExtraAccountsTickAsync(accounts, Now, default);

        Assert.Equal([WorkKey, PersonalKey], http.Tokens);
    }

    [Fact]
    public void AChangedProviderRowWithAnIdDoesNotGetTheStoredKeyBack()
    {
        var path = Path.Combine(_root, "changed-provider.json");
        File.WriteAllText(path, """{"quotaAccounts":[{"provider":"zai","label":"work","id":"acct-work","apiKey":"secret"}]}""");
        var store = new ConfigStore(path);
        var id = Assert.Single(store.Get().QuotaAccounts).Id;
        Assert.Equal("acct-work", id);

        // the page leaves the key out after the provider was switched: the row has the id, so it is a new row
        Assert.Null(store.Save("{\"quotaAccounts\":[{\"provider\":\"ollama\",\"label\":\"work\",\"id\":\"" + id + "\"}]}"));

        var saved = Assert.Single(store.Get().QuotaAccounts);
        Assert.Equal("ollama", saved.Provider);
        Assert.Null(saved.ApiKey);
    }

    [Fact]
    public void ANullIdIsTreatedAsNoIdAndDoesNotThrow()
    {
        var c = SavedConfig("""{"quotaAccounts":[{"provider":"zai","label":"work","id":null}]}""");
        Assert.Equal("work", Assert.Single(c.QuotaAccounts).Label);

        // with no id the label still restores the key of the same provider and label
        var stored = new AgentConfig { QuotaAccounts = [new QuotaAccount { Id = "acct-work", Provider = "zai", Label = "work", ApiKey = "secret" }] };
        var proposed = new AgentConfig { QuotaAccounts = [new QuotaAccount { Id = null!, Provider = "zai", Label = "work" }] };
        Assert.True(QuotaAccountsConfig.KeepApiKeys(proposed, stored));
        Assert.Equal("secret", proposed.QuotaAccounts[0].ApiKey);
    }

    [Fact]
    public void AWidgetThatPicksOnlyAnAccountKeepsItsProviderPolled()
    {
        var c = SavedConfig("""{"pages":[{"id":"p","title":"P","enabled":true,"widgets":[{"id":"w","type":"quotas","enabled":true,"options":{"providers":["zai@work"]}}]}]}""");
        Assert.True(c.ShowZaiQuota());
        Assert.False(c.ShowOllamaQuota());
    }

    [Fact]
    public async Task AnOpenCodeGoAccountIsAskedWithItsOwnKeyAndGetsACardOfItsOwn()
    {
        var (agent, http, log) = Agent();
        http.Reply = _ => Json("""{"usage":{"rolling":{"status":"ok","percent":5,"resetsAt":"2026-12-14T17:00:00Z"}}}""");

        await agent.ExtraAccountsTickAsync([new QuotaAccount { Provider = "opencodego", Label = "work", ApiKey = WorkKey }], Now, default);

        var card = Assert.Single(agent.Snapshot(Now), p => p.Id == "opencodego@work");
        Assert.Equal("OpenCode Go · work", card.Name);
        Assert.Single(card.Limits);
        Assert.Equal([WorkKey], http.Tokens);
    }

    [Fact]
    public async Task AKimiAccountIsAskedWithItsOwnKeyAndGetsACardOfItsOwn()
    {
        var (agent, http, log) = Agent();
        http.Reply = _ => Json("""{"usages":{"limit_5h":{"used_ratio":0.25,"reset_time":"2026-12-14T17:00:00Z"}}}""");

        await agent.ExtraAccountsTickAsync([new QuotaAccount { Provider = "kimi", Label = "work", ApiKey = WorkKey }], Now, default);

        var card = Assert.Single(agent.Snapshot(Now), p => p.Id == "kimi@work");
        Assert.Equal("Kimi · work", card.Name);
        Assert.Single(card.Limits);
        Assert.Equal([WorkKey], http.Tokens);
        Assert.Contains("kimi.com", Assert.Single(http.Urls));
    }

    [Fact]
    public async Task AStepFunAccountIsAskedWithItsOwnKeyAndGetsACardOfItsOwn()
    {
        var (agent, http, log) = Agent();
        http.Reply = _ => Json("""{"plan":{"name":"Token Plan"},"quota":{"credit_buckets":[{"type":"subscription","total":"1000","remaining":"750","used_percent":25}]}}""");

        await agent.ExtraAccountsTickAsync([new QuotaAccount { Provider = "stepfun", Label = "work", ApiKey = WorkKey }], Now, default);

        var card = Assert.Single(agent.Snapshot(Now), p => p.Id == "stepfun@work");
        Assert.Equal("StepFun · work", card.Name);
        Assert.Single(card.Limits);
        Assert.Equal([WorkKey], http.Tokens);
        Assert.Contains("api.stepfun.com", Assert.Single(http.Urls));
    }

    [Fact]
    public async Task ARefusedStepFunAccountKeyStaysRefusedAfterItIsClearedAndRestored()
    {
        var (agent, http, log) = Agent();
        http.Reply = _ => new HttpResponseMessage(HttpStatusCode.Unauthorized);
        var id = "acct-work";

        await agent.ExtraAccountsTickAsync([new QuotaAccount { Id = id, Provider = "stepfun", Label = "work", ApiKey = WorkKey }], Now, default);
        Assert.Single(http.Urls);
        await agent.ExtraAccountsTickAsync([new QuotaAccount { Id = id, Provider = "stepfun", Label = "work", ApiKey = null }], Now + 1, default);
        Assert.Single(http.Urls);
        await agent.ExtraAccountsTickAsync([new QuotaAccount { Id = id, Provider = "stepfun", Label = "work", ApiKey = WorkKey }], Now + 60_000, default);

        Assert.Single(http.Urls);
        var card = Assert.Single(agent.Snapshot(Now + 60_000), p => p.Id == "stepfun@work");
        Assert.Contains("did not accept", card.Error!, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AReplacementStepFunAccountKeyIsTriedAtOnce()
    {
        var (agent, http, log) = Agent();
        http.Reply = _ => new HttpResponseMessage(HttpStatusCode.Unauthorized);
        var id = "acct-work";

        await agent.ExtraAccountsTickAsync([new QuotaAccount { Id = id, Provider = "stepfun", Label = "work", ApiKey = WorkKey }], Now, default);
        await agent.ExtraAccountsTickAsync([new QuotaAccount { Id = id, Provider = "stepfun", Label = "work", ApiKey = PersonalKey }], Now + 1, default);

        Assert.Equal([WorkKey, PersonalKey], http.Tokens);
    }

    [Fact]
    public async Task ANanAccountIsAskedWithItsOwnKeyAndGetsACardOfItsOwn()
    {
        var (agent, http, log) = Agent();
        http.Reply = _ => Json("""{"credits":{"allowance":14000,"used":24.3,"remaining":13975.7,"period_end":"2026-12-16T10:00:00Z"}}""");

        await agent.ExtraAccountsTickAsync([new QuotaAccount { Provider = "nan", Label = "work", ApiKey = WorkKey }], Now, default);

        var card = Assert.Single(agent.Snapshot(Now), p => p.Id == "nan@work");
        Assert.Equal("NaN Builders · work", card.Name);
        Assert.Single(card.Limits);
        Assert.Equal([WorkKey], http.Tokens);
        Assert.Contains("api.nan.builders", Assert.Single(http.Urls));
    }

    [Fact]
    public async Task ARefusedNanAccountKeyStaysRefusedAfterItIsClearedAndRestored()
    {
        var (agent, http, log) = Agent();
        http.Reply = _ => new HttpResponseMessage(HttpStatusCode.Unauthorized);
        var id = "acct-work";

        await agent.ExtraAccountsTickAsync([new QuotaAccount { Id = id, Provider = "nan", Label = "work", ApiKey = WorkKey }], Now, default);
        Assert.Single(http.Urls);
        await agent.ExtraAccountsTickAsync([new QuotaAccount { Id = id, Provider = "nan", Label = "work", ApiKey = null }], Now + 1, default);
        Assert.Single(http.Urls);
        await agent.ExtraAccountsTickAsync([new QuotaAccount { Id = id, Provider = "nan", Label = "work", ApiKey = WorkKey }], Now + 60_000, default);

        Assert.Single(http.Urls);
        var card = Assert.Single(agent.Snapshot(Now + 60_000), p => p.Id == "nan@work");
        Assert.Contains("did not accept", card.Error!, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AReplacementNanAccountKeyIsTriedAtOnce()
    {
        var (agent, http, log) = Agent();
        http.Reply = _ => new HttpResponseMessage(HttpStatusCode.Unauthorized);
        var id = "acct-work";

        await agent.ExtraAccountsTickAsync([new QuotaAccount { Id = id, Provider = "nan", Label = "work", ApiKey = WorkKey }], Now, default);
        await agent.ExtraAccountsTickAsync([new QuotaAccount { Id = id, Provider = "nan", Label = "work", ApiKey = PersonalKey }], Now + 1, default);

        Assert.Equal([WorkKey, PersonalKey], http.Tokens);
    }

    [Fact]
    public async Task OnlyTheSelectedNanAccountIsAsked()
    {
        var path = Path.Combine(_root, "nan-scope.json");
        await File.WriteAllTextAsync(path, """
            {"pages":[{"id":"p","title":"P","enabled":true,"widgets":[{"id":"w","type":"quotas","enabled":true,"options":{"providers":["nan@work"]}}]}],
             "quotaAccounts":[{"provider":"nan","label":"work","apiKey":"fixture-work-key"},{"provider":"nan","label":"personal","apiKey":"fixture-personal-key"}]}
            """);
        var store = new ConfigStore(path);
        var http = new Script();
        http.Reply = _ => Json("""{"credits":{"allowance":14000,"used":24.3,"remaining":13975.7,"period_end":"2026-12-16T10:00:00Z"}}""");
        var agent = new QuotaMonitor(store, new ListLog()) { HttpHandler = http };

        await agent.ExtraAccountsTickAsync(store.Get().QuotaAccounts, Now, default);

        Assert.Equal([WorkKey], http.Tokens);
        Assert.Single(agent.Snapshot(Now), p => p.Id == "nan@work");
        Assert.DoesNotContain(agent.Snapshot(Now), p => p.Id == "nan@personal");
    }

    [Fact]
    public async Task OnlyTheSelectedStepFunAccountIsAsked()
    {
        var path = Path.Combine(_root, "stepfun-scope.json");
        await File.WriteAllTextAsync(path, """
            {"pages":[{"id":"p","title":"P","enabled":true,"widgets":[{"id":"w","type":"quotas","enabled":true,"options":{"providers":["stepfun@work"]}}]}],
             "quotaAccounts":[{"provider":"stepfun","label":"work","apiKey":"fixture-work-key"},{"provider":"stepfun","label":"personal","apiKey":"fixture-personal-key"}]}
            """);
        var store = new ConfigStore(path);
        var http = new Script();
        http.Reply = _ => Json("""{"plan":{"name":"Token Plan"},"quota":{"credit_buckets":[{"type":"subscription","total":"1000","remaining":"750","used_percent":25}]}}""");
        var agent = new QuotaMonitor(store, new ListLog()) { HttpHandler = http };

        await agent.ExtraAccountsTickAsync(store.Get().QuotaAccounts, Now, default);

        Assert.Equal([WorkKey], http.Tokens);
        Assert.Single(agent.Snapshot(Now), p => p.Id == "stepfun@work");
        Assert.DoesNotContain(agent.Snapshot(Now), p => p.Id == "stepfun@personal");
    }

    [Fact]
    public async Task AClineAccountReadsTheSignInAtItsOwnFolder()
    {
        var dir = Directory.CreateDirectory(Path.Combine(_root, "cline-work", "settings")).FullName;
        var file = Path.Combine(dir, "providers.json");
        await File.WriteAllTextAsync(file, """
            {"version":1,"providers":{"cline":{"settings":{"provider":"cline","auth":{
              "accessToken":"workos:fixture-cline-work-key","refreshToken":"fixture-refresh","accountId":"usr-01TEST"}},
              "tokenSource":"oauth"}}}
            """);
        var (agent, http, log) = Agent();
        http.Reply = r => r.RequestUri!.AbsolutePath.EndsWith("/balance")
            ? Json("""{"success":true,"data":{"balance":12400000,"userId":"usr-01TEST"}}""")
            : new HttpResponseMessage(HttpStatusCode.NotFound);

        await agent.ExtraAccountsTickAsync([new QuotaAccount { Provider = "cline", Label = "work", Path = Path.Combine(_root, "cline-work") }], Now, default);

        var card = Assert.Single(agent.Snapshot(Now), p => p.Id == "cline@work");
        Assert.Equal("Cline · work", card.Name);
        Assert.Equal("$12.40 left", card.Plan);
        Assert.Null(card.Error);
        Assert.Contains("fixture-cline-work-key", http.Tokens);
        Assert.Contains(http.Urls, url => url.EndsWith("/users/usr-01TEST/balance", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ACommandCodeAccountReadsItsOwnStateFile()
    {
        var dir = Directory.CreateDirectory(Path.Combine(_root, "cc-work")).FullName;
        var file = Path.Combine(dir, "app-state.json");
        await File.WriteAllTextAsync(file, """
            {"accountCache":{"fetchedAt":1797267600000,"result":{"overview":{
              "windowLimits":{"fiveHour":{"used":20,"cap":100,"resetAt":1797267600000},"weekly":{"used":300,"cap":1000,"resetAt":1797811200000}},
              "credits":{"monthlyCredits":50},"subscription":{"planId":"individual-goat","currentPeriodEnd":"2027-01-01T00:00:00Z"}}}}}
            """);
        var (agent, http, log) = Agent();

        await agent.ExtraAccountsTickAsync([new QuotaAccount { Provider = "commandcode", Label = "work", Path = file }], Now, default);

        var card = Assert.Single(agent.Snapshot(Now), p => p.Id == "commandcode@work");
        Assert.Equal("Command Code · work", card.Name);
        Assert.Equal(2, card.Limits.Count);
        Assert.Null(card.Error);
        Assert.Empty(http.Urls);
    }

    [Fact]
    public async Task AnAccountWithoutAFolderSaysSoAndIsNotRead()
    {
        var (agent, http, log) = Agent();

        await agent.ExtraAccountsTickAsync([new QuotaAccount { Provider = "cline", Label = "work" }], Now, default);

        Assert.Empty(http.Urls);
        var card = Assert.Single(agent.Snapshot(Now), p => p.Id == "cline@work");
        Assert.Contains("folder", card.Error!, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void APathAccountKeepsNoKeyAndAKeyAccountKeepsNoPath()
    {
        var c = SavedConfig("""{"quotaAccounts":[{"provider":"cline","label":"work","apiKey":"k","path":"C:/cline"},{"provider":"zai","label":"work","apiKey":"k","path":"C:/x"}]}""");
        Assert.Equal("C:/cline", c.QuotaAccounts[0].Path);
        Assert.Null(c.QuotaAccounts[0].ApiKey);
        Assert.Equal("k", c.QuotaAccounts[1].ApiKey);
        Assert.Equal("", c.QuotaAccounts[1].Path);
    }

    [Fact]
    public void AKeyForAFolderAccountIsNotRestoredByKeepApiKeys()
    {
        var stored = new AgentConfig { QuotaAccounts = [new QuotaAccount { Id = "abcdef123456", Provider = "cline", Label = "work", ApiKey = "secret", Path = "C:/cline" }] };
        var proposed = new AgentConfig { QuotaAccounts = [new QuotaAccount { Id = "abcdef123456", Provider = "cline", Label = "work", Path = "C:/cline" }] };

        Assert.False(QuotaAccountsConfig.KeepApiKeys(proposed, stored));
        Assert.Null(proposed.QuotaAccounts[0].ApiKey);
    }

    [Fact]
    public void PathHelpersResolveTheFolderOrTheFile()
    {
        Assert.Equal(Path.Combine("tmp", "cline-work", "settings", "providers.json"), ClineQuota.ResolveSettingsPath(Path.Combine("tmp", "cline-work")));
        Assert.Equal(Path.Combine("tmp", "cline-work", "providers.json"), ClineQuota.ResolveSettingsPath(Path.Combine("tmp", "cline-work", "providers.json")));
        Assert.Equal(Path.Combine("tmp", "cc-work", "app-state.json"), CommandCodeQuota.ResolveStatePath(Path.Combine("tmp", "cc-work")));
        Assert.Equal(Path.Combine("tmp", "cc-work", "app-state.json"), CommandCodeQuota.ResolveStatePath(Path.Combine("tmp", "cc-work", "app-state.json")));
    }

    private const string ClineSignIn = """
        {"version":1,"providers":{"cline":{"settings":{"provider":"cline","auth":{
          "accessToken":"workos:fixture-cline-work-key","refreshToken":"fixture-refresh","accountId":"usr-01TEST"}},
          "tokenSource":"oauth"}}}
        """;

    [Fact]
    public async Task AClineFolderWhoseNameEndsInJsonIsReadAsAFolder()
    {
        var folder = Path.Combine(_root, "cline.json");
        var settings = Directory.CreateDirectory(Path.Combine(folder, "settings")).FullName;
        await File.WriteAllTextAsync(Path.Combine(settings, "providers.json"), ClineSignIn);
        var (agent, http, log) = Agent();
        http.Reply = r => r.RequestUri!.AbsolutePath.EndsWith("/balance")
            ? Json("""{"success":true,"data":{"balance":12400000,"userId":"usr-01TEST"}}""")
            : new HttpResponseMessage(HttpStatusCode.NotFound);

        await agent.ExtraAccountsTickAsync([new QuotaAccount { Provider = "cline", Label = "work", Path = folder }], Now, default);

        Assert.Equal(Path.Combine(folder, "settings", "providers.json"), ClineQuota.ResolveSettingsPath(folder));
        var card = Assert.Single(agent.Snapshot(Now), p => p.Id == "cline@work");
        Assert.Null(card.Error);
        Assert.Contains("fixture-cline-work-key", http.Tokens);
    }

    [Fact]
    public void ACommandCodeFolderWhoseNameEndsInJsonIsReadAsAFolder()
    {
        var folder = Directory.CreateDirectory(Path.Combine(_root, "command-code.json")).FullName;
        Assert.Equal(Path.Combine(folder, "app-state.json"), CommandCodeQuota.ResolveStatePath(folder));
        Assert.Equal(Path.Combine(folder, "app-state.json"), CommandCodeQuota.ResolveStatePath(" " + folder + " "));
    }

    [Theory]
    [InlineData("cline", "work")]
    [InlineData("cline", @".cline\data")]
    [InlineData("commandcode", "app-state.json")]
    [InlineData("commandcode", @"Command Code\app-state.json")]
    [InlineData("cline", @"C:data")] // rooted on a drive, but relative to that drive's current folder
    [InlineData("commandcode", @"\data\app-state.json")] // rooted, but on whichever drive is current
    public async Task ARelativePathGetsACardAndIsNeverRead(string provider, string path)
    {
        // not resolved against the agent's working directory: nothing is read and nothing is asked, whatever that folder holds
        var (agent, http, log) = Agent();

        await agent.ExtraAccountsTickAsync([new QuotaAccount { Provider = provider, Label = "work", Path = path }], Now, default);

        Assert.Empty(http.Urls);
        var card = Assert.Single(agent.Snapshot(Now), p => p.Id == provider + "@work");
        Assert.Contains("full folder or file path", card.Error!, StringComparison.Ordinal);
        Assert.Empty(card.Limits);
    }

    [Fact]
    public void ARelativePathStaysInTheSettingsSoItCanBeFixed()
    {
        var c = SavedConfig("""{"quotaAccounts":[{"provider":"cline","label":"work","path":".cline/data"}]}""");
        Assert.Equal(".cline/data", Assert.Single(c.QuotaAccounts).Path);
    }

    [Fact]
    public async Task AClineAccountMovedToAnotherFolderWhileItsBalanceIsAskedDoesNotAskTheOldPlan()
    {
        var folder = Path.Combine(_root, "cline-moved");
        var settings = Directory.CreateDirectory(Path.Combine(folder, "settings")).FullName;
        await File.WriteAllTextAsync(Path.Combine(settings, "providers.json"), ClineSignIn);
        var replacement = Path.Combine(_root, "cline-replacement");
        var path = Path.Combine(_root, "cline-moved.json");
        const string page = """{"id":"p","title":"P","enabled":true,"widgets":[{"id":"w","type":"quotas","enabled":true,"options":{"providers":["cline"]}}]}""";
        await File.WriteAllTextAsync(path, $$$"""{"pages":[{{{page}}}],"quotaAccounts":[{"provider":"cline","label":"work","id":"acct-work","path":{{{JsonSerializer.Serialize(folder)}}}}]}""");
        var store = new ConfigStore(path);
        var account = Assert.Single(store.GetLive().Config.QuotaAccounts);
        Assert.Equal(folder, account.Path);
        var http = new Script();
        var agent = new QuotaMonitor(store, new ListLog()) { HttpHandler = http };
        http.Reply = r =>
        {
            if (!r.RequestUri!.AbsolutePath.EndsWith("/balance")) return new HttpResponseMessage(HttpStatusCode.NotFound);
            // the same row now points at another folder: the old reader must not use its token for the plan lookup
            File.WriteAllText(path, $$$"""{"pages":[{{{page}}}],"quotaAccounts":[{"provider":"cline","label":"work","id":"acct-work","path":{{{JsonSerializer.Serialize(replacement)}}}}]}""");
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(1));
            return Json("""{"success":true,"data":{"balance":12400000,"userId":"usr-01TEST"}}""");
        };

        await agent.ExtraAccountsTickAsync([account], Now, default);

        Assert.DoesNotContain(agent.Snapshot(Now), p => p.Id == "cline@work");
        var url = Assert.Single(http.Urls);
        Assert.EndsWith("/users/usr-01TEST/balance", url, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AClineAccountRemovedWhileItsBalanceIsAskedDoesNotAskThePlan()
    {
        var folder = Path.Combine(_root, "cline-removed");
        var settings = Directory.CreateDirectory(Path.Combine(folder, "settings")).FullName;
        await File.WriteAllTextAsync(Path.Combine(settings, "providers.json"), ClineSignIn);
        var path = Path.Combine(_root, "cline-removed.json");
        const string page = """{"id":"p","title":"P","enabled":true,"widgets":[{"id":"w","type":"quotas","enabled":true,"options":{"providers":["cline"]}}]}""";
        await File.WriteAllTextAsync(path, $$$"""{"pages":[{{{page}}}],"quotaAccounts":[{"provider":"cline","label":"work","id":"acct-work","path":{{{JsonSerializer.Serialize(folder)}}}}]}""");
        var store = new ConfigStore(path);
        var accounts = store.Get().QuotaAccounts;
        var http = new Script();
        var agent = new QuotaMonitor(store, new ListLog()) { HttpHandler = http };
        http.Reply = r =>
        {
            if (!r.RequestUri!.AbsolutePath.EndsWith("/balance")) return new HttpResponseMessage(HttpStatusCode.NotFound);
            // while the balance request is out, the account is removed in Settings
            File.WriteAllText(path, $$$"""{"pages":[{{{page}}}]}""");
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(1));
            return Json("""{"success":true,"data":{"balance":12400000,"userId":"usr-01TEST"}}""");
        };

        await agent.ExtraAccountsTickAsync(accounts, Now, default);

        var url = Assert.Single(http.Urls);
        Assert.EndsWith("/users/usr-01TEST/balance", url, StringComparison.Ordinal);
    }

    // ---------------------------------------------------------------- hiddenAccounts (#2141): an account no widget shows is not read

    private static string HiddenConfig(string widgets) =>
        $$$"""{"pages":[{"id":"p","title":"P","enabled":true,"widgets":[{{{widgets}}}]}],"quotaAccounts":[{"provider":"zai","label":"work","id":"acct-work","apiKey":"{{{WorkKey}}}"},{"provider":"zai","label":"personal","id":"acct-personal","apiKey":"{{{PersonalKey}}}"}]}""";

    private const string HidesWork = """{"id":"a","type":"quotas","enabled":true,"options":{"providers":["zai"],"hiddenAccounts":["zai@work"]}}""";

    private (QuotaMonitor Agent, Script Http, ConfigStore Store, string Path) HiddenAgent(string widgets)
    {
        var path = Path.Combine(_root, $"hidden-{Guid.NewGuid():N}.json");
        File.WriteAllText(path, HiddenConfig(widgets));
        var store = new ConfigStore(path);
        var http = new Script { Reply = _ => Json(Body) };
        return (new QuotaMonitor(store, new ListLog()) { HttpHandler = http }, http, store, path);
    }

    private static void Rewrite(string path, string widgets, int minutes)
    {
        File.WriteAllText(path, HiddenConfig(widgets));
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(minutes));
    }

    [Theory] // 0.12.0 read every account of a shown provider, so a rule could watch one that no widget picks
    [InlineData("""{"id":"r","enabled":true,"when":"quota-above","match":"zai@work"}""", """["zai@personal"]""", true)]
    [InlineData("""{"id":"r","enabled":true,"when":"any","conditions":[{"when":"idle"},{"when":"quota-error"}]}""", """["zai@personal"]""", true)]
    [InlineData("""{"id":"r","enabled":false,"when":"quota-above","match":"zai@work"}""", """["zai@personal"]""", false)] // off
    [InlineData("""{"id":"r","enabled":true,"when":"idle"}""", """["zai@personal"]""", false)]                                  // another rule
    [InlineData("""{"id":"r","enabled":true,"when":"quota-above","match":"zai@work"}""", """["claude"]""", false)]               // the provider isn't shown
    [InlineData("""{"id":"r","enabled":true,"when":"quota-above","match":"zai@work"}""", """["zai"],"hiddenAccounts":["zai@work"]""", false)] // hidden
    public async Task AQuotaRuleKeepsAnAccountNoWidgetPicksRead(string rule, string providers, bool read)
    {
        var path = Path.Combine(_root, $"rule-{Guid.NewGuid():N}.json");
        await File.WriteAllTextAsync(path, HiddenConfig($$$"""{"id":"a","type":"quotas","enabled":true,"options":{"providers":{{{providers}}}}}""")[..^1] + $$""","rules":[{{rule}}]}""");
        var store = new ConfigStore(path);
        Assert.Single(store.Get().Rules);
        var http = new Script { Reply = _ => Json(Body) };
        var agent = new QuotaMonitor(store, new ListLog()) { HttpHandler = http };

        await agent.ExtraAccountsTickAsync(store.Get().QuotaAccounts, Now, default);

        Assert.Equal(read, http.Tokens.Contains(WorkKey));
        Assert.Equal(read, agent.Snapshot(Now).Any(p => p.Id == "zai@work"));
    }

    [Fact]
    public async Task AnAccountHiddenInEveryWidgetIsNotRead()
    {
        // the provider stays shown (its own card and the other account), so a provider-level check would still read it
        var (agent, http, store, _) = HiddenAgent(HidesWork);

        await agent.ExtraAccountsTickAsync(store.Get().QuotaAccounts, Now, default);

        Assert.Equal([PersonalKey], http.Tokens);
        Assert.DoesNotContain(agent.Snapshot(Now), p => p.Id == "zai@work");
        Assert.Contains(agent.Snapshot(Now), p => p.Id == "zai@personal");
    }

    [Theory]
    [InlineData("""{"id":"b","type":"quotas","enabled":true,"options":{"providers":["zai"]}}""")]          // another widget shows the provider
    [InlineData("""{"id":"b","type":"codexbar","enabled":true,"options":{"providers":["zai@work"]}}""")]   // or names the account
    [InlineData("""{"id":"b","type":"quotaring","enabled":true,"options":{"provider":"zai@work"}}""")]     // or a ring is set to it
    public async Task AnAccountHiddenInOneWidgetIsReadWhileAnotherShowsIt(string other)
    {
        var (agent, http, store, _) = HiddenAgent(HidesWork + "," + other);

        await agent.ExtraAccountsTickAsync(store.Get().QuotaAccounts, Now, default);

        Assert.Equal([WorkKey, PersonalKey], http.Tokens);
        Assert.Contains(agent.Snapshot(Now), p => p.Id == "zai@work");
    }

    [Fact]
    public async Task AHiddenAccountKeepsItsReaderAndItsRetryWindow()
    {
        var (agent, http, store, path) = HiddenAgent("""{"id":"a","type":"quotas","enabled":true,"options":{"providers":["zai"]}}""");
        http.Reply = r => r.Headers.Authorization?.Parameter == WorkKey ? new HttpResponseMessage(HttpStatusCode.Unauthorized) : Json(Body);
        await agent.ExtraAccountsTickAsync(store.Get().QuotaAccounts, Now, default);
        Assert.Equal([WorkKey, PersonalKey], http.Tokens);

        // hidden for a while: nothing is asked for it, and its reader is kept
        Rewrite(path, HidesWork, 1);
        await agent.ExtraAccountsTickAsync(store.Get().QuotaAccounts, Now + 30_000, default);
        Assert.Equal([WorkKey, PersonalKey], http.Tokens.Take(2));
        Assert.DoesNotContain(WorkKey, http.Tokens.Skip(2));

        // shown again within the refused key's back-off: the same reader, so the key is not sent again at once
        Rewrite(path, """{"id":"a","type":"quotas","enabled":true,"options":{"providers":["zai"]}}""", 2);
        await agent.ExtraAccountsTickAsync(store.Get().QuotaAccounts, Now + 60_000, default);
        Assert.Single(http.Tokens, WorkKey);
        Assert.NotNull(Assert.Single(agent.Snapshot(Now + 60_000), p => p.Id == "zai@work").Error);
    }
}
