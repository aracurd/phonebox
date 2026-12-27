using System.Text.Json;
using PhoneBox.Agent;
using Xunit;

public sealed class GitHubHostsTests
{
    private const string AuthStatus = """
        {"hosts":{"Example.GHE.com":[{"state":"success","active":true,"login":"alice"}],
                  "github.com":[{"state":"success","active":false,"login":"old"},{"state":"success","active":true,"login":"me"}],
                  "github.example.com":[{"state":"success","active":true,"login":"bot"}],
                  "github.example.com:8443":[{"state":"failed","active":true,"login":"x"}]}}
        """;
    private const string EmptyAuthStatus = """{"hosts":{}}""";
    private static readonly string[] NoRefresh = ["auth", "status", "--json", "hosts", "--no-refresh"];

    [Theory]
    [InlineData("2.81.0")]
    [InlineData("3.0.0")]
    public async Task SupportedGhListsActiveSuccessfulAccountsInHostOrder(string version)
    {
        var (hosts, calls) = WithResponses(new(0, $"gh version {version}", ""), new(0, AuthStatus, ""));

        var state = await hosts.RefreshAsync(CancellationToken.None);

        Assert.True(state.Supported);
        Assert.Null(state.Error);
        Assert.Equal([new GitHubHost("github.com", "me"), new("example.ghe.com", "alice"), new("github.example.com", "bot")], state.Hosts);
        Assert.Collection(calls, args => Assert.Equal(["--version"], args), args => Assert.Equal(NoRefresh, args));
    }

    [Fact]
    public async Task OlderGhChecksVersionAgainAndFallsBackToGithubCom()
    {
        var (hosts, calls) = WithResponses(new GhRun(0, "gh version 2.80.9", ""), new GhRun(0, "gh version 3.0.0", ""),
            new GhRun(0, AuthStatus, ""));

        var old = await hosts.RefreshAsync(CancellationToken.None);
        var upgraded = await hosts.RefreshAsync(CancellationToken.None);

        Assert.False(old.Supported);
        Assert.Null(old.Error);
        Assert.Equal([new GitHubHost("github.com", null)], old.Hosts);
        Assert.True(upgraded.Supported);
        Assert.Null(upgraded.Error);
        Assert.Equal(3, upgraded.Hosts.Count);
        Assert.Collection(calls, args => Assert.Equal(["--version"], args), args => Assert.Equal(["--version"], args),
            args => Assert.Equal(NoRefresh, args));
    }

    [Fact]
    public async Task UnknownFlagRetriesWithoutNoRefresh()
    {
        var (hosts, calls) = WithResponses(new(0, "gh version 2.81.0", ""),
            new(1, "", "unknown flag: --no-refresh"), new(0, AuthStatus, ""));

        var state = await hosts.RefreshAsync(CancellationToken.None);

        Assert.Null(state.Error);
        Assert.Equal(3, state.Hosts.Count);
        Assert.Collection(calls, args => Assert.Equal(["--version"], args), args => Assert.Equal(NoRefresh, args),
            args => Assert.Equal(["auth", "status", "--json", "hosts"], args));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("https://github.com")]
    [InlineData("github.com/path")]
    [InlineData("github.com\\path")]
    [InlineData("me@github.com")]
    [InlineData("github.com ")]
    [InlineData("github.com\u0000")]
    [InlineData("github.com:0")]
    [InlineData("github.com:65536")]
    [InlineData("github.com:")]
    [InlineData("github.com:abc")]
    [InlineData("github.com?x")]
    public void InvalidHostIsRejected(string? raw) => Assert.False(GitHubHosts.TryNormalizeHost(raw, out _));

    [Fact]
    public void ExplicitPortIsKeptWhenNormalizingHost()
    {
        Assert.True(GitHubHosts.TryNormalizeHost("GitHub.Example.COM:8443", out var host));
        Assert.Equal("github.example.com:8443", host);
    }

    [Fact]
    public async Task EmptySuccessReplacesPreviousHostsAndBecomesLastHealthyList()
    {
        var (hosts, calls) = WithResponses(new(0, "gh version 2.81.0", ""), new(0, AuthStatus, ""),
            new(0, EmptyAuthStatus, ""), new(1, "", "failed"));

        Assert.NotEmpty((await hosts.RefreshAsync(CancellationToken.None)).Hosts);
        var empty = await hosts.RefreshAsync(CancellationToken.None);
        var failed = await hosts.RefreshAsync(CancellationToken.None);

        Assert.True(empty.Supported);
        Assert.Empty(empty.Hosts);
        Assert.Null(empty.Error);
        Assert.Empty(failed.Hosts);
        Assert.Equal("Could not list GitHub hosts.", failed.Error);
        Assert.Equal(4, calls.Count);
    }

    [Theory]
    [InlineData(1, AuthStatus)]
    [InlineData(0, "not JSON")]
    [InlineData(0, "{}")] // Missing hosts is different from an empty hosts object.
    [InlineData(0, null)] // Simulate the runner timing out.
    public async Task DiscoveryFailureReportsStalenessToSettingsAndKeepsHealthyList(int exitCode, string? output)
    {
        var responses = new Queue<GhRun?>([new(0, "gh version 2.81.0", ""), Failure(), new(0, AuthStatus, ""), Failure()]);
        var hosts = new GitHubHosts { Run = (_, _) => Task.FromResult(responses.Dequeue() ?? throw new TimeoutException()) };

        var initial = await hosts.RefreshAsync(CancellationToken.None);
        var healthy = await hosts.RefreshAsync(CancellationToken.None);
        var failed = await hosts.RefreshAsync(CancellationToken.None);

        Assert.True(initial.Supported);
        Assert.Empty(initial.Hosts);
        Assert.Equal("Could not list GitHub hosts.", initial.Error);
        Assert.Equal(3, healthy.Hosts.Count);
        Assert.Equal(initial.Error, GitHubHostsResponse.From(failed, new AgentConfig()).Error);
        Assert.Equal(healthy.Hosts, failed.Hosts);

        GhRun? Failure() => output is null ? null : new(exitCode, output, "failed");
    }

    [Theory]
    [InlineData(1, "gh version 2.81.0")]
    [InlineData(0, "not a version")]
    public async Task FailedVersionCheckDoesNotCacheAFallback(int exitCode, string output)
    {
        var (hosts, calls) = WithResponses(new(exitCode, output, "failed"), new(0, "gh version 2.81.0", ""),
            new(0, AuthStatus, ""));

        var failed = await hosts.RefreshAsync(CancellationToken.None);
        var recovered = await hosts.RefreshAsync(CancellationToken.None);

        Assert.Empty(failed.Hosts);
        Assert.Equal("Could not list GitHub hosts.", failed.Error);
        Assert.True(recovered.Supported);
        Assert.Null(recovered.Error);
        Assert.Collection(calls, args => Assert.Equal(["--version"], args), args => Assert.Equal(["--version"], args),
            args => Assert.Equal(NoRefresh, args));
    }

    [Fact]
    public async Task DiscoveryPropagatesCancellation()
    {
        var hosts = new GitHubHosts { Run = (_, _) => throw new OperationCanceledException() };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => hosts.RefreshAsync(CancellationToken.None));
    }

    [Fact]
    public async Task CliHonorsCancellationBeforeStartingGh()
    {
        var ct = new CancellationToken(canceled: true);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => GitHubCli.RunAsync(["--version"], ct));
    }

    [Fact]
    public void ImplicitSelectionOnlyChoosesGithubComWhenDiscovered()
    {
        var state = new GitHubHostsSnapshot(true, GitHubHosts.ParseAuthStatus(AuthStatus), null);
        var withoutDefault = state with { Hosts = [new("example.ghe.com", "alice")] };

        Assert.Equal(new GitHubHost("github.com", "me"), Assert.Single(GitHubHosts.Select(state, null)));
        Assert.Equal(new GitHubHost("github.com", "me"), Assert.Single(GitHubHosts.Select(state, new AgentConfig())));
        Assert.Empty(GitHubHosts.Select(withoutDefault, null));
    }

    [Fact]
    public void ExplicitSelectionIntersectsWithDiscoveredHostsInDiscoveryOrder()
    {
        var state = new GitHubHostsSnapshot(true, GitHubHosts.ParseAuthStatus(AuthStatus), null);
        var cfg = new AgentConfig { GitHub = new() { Hosts = ["Example.GHE.com", "github.example.com:8443", "github.com", "example.ghe.com"] } };

        Assert.Equal([new GitHubHost("github.com", "me"), new("example.ghe.com", "alice")], GitHubHosts.Select(state, cfg));
    }

    [Fact]
    public void SelectedNamesUseDefaultOnlyWhenHostsIsNull()
    {
        Assert.Equal(["github.com"], GitHubHosts.SelectedHostNames(null));
        Assert.Equal(["github.com"], GitHubHosts.SelectedHostNames(new AgentConfig()));
        Assert.Empty(GitHubHosts.SelectedHostNames(new AgentConfig { GitHub = new() { Hosts = [] } }));
        Assert.Equal(["example.ghe.com", "github.com"], GitHubHosts.SelectedHostNames(new AgentConfig
            { GitHub = new() { Hosts = ["Example.GHE.com", "GitHub.com", "bad/host", "example.ghe.com"] } }));
    }

    [Fact]
    public void TargetsKeepSelectedHostsMissingFromDiscoveryAsSignedOut()
    {
        var state = new GitHubHostsSnapshot(true, [new("github.com", "me")], null);
        var cfg = new AgentConfig { GitHub = new() { Hosts = ["example.ghe.com", "github.com"] } };

        var targets = GitHubHosts.Targets(state, cfg);

        Assert.Equal([
            new GitHubHostTarget("github.com", "me", true),
            new GitHubHostTarget("example.ghe.com", null, false),
        ], targets);
    }

    [Fact]
    public void TargetsPreserveLegacySingleHostForOldGh()
    {
        var state = new GitHubHostsSnapshot(false, [new("github.com", null)], null);
        var cfg = new AgentConfig { GitHub = new() { Hosts = ["example.ghe.com"] } };

        Assert.Empty(GitHubHosts.Targets(state, cfg));
        Assert.Equal([new GitHubHostTarget("github.com", null, true)],
            GitHubHosts.Targets(state, new AgentConfig()));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("https://github.com")]
    public void ExplicitSelectionWithoutAValidHostSelectsNothing(string? raw)
    {
        var state = new GitHubHostsSnapshot(true, GitHubHosts.ParseAuthStatus(AuthStatus), null);
        var cfg = new AgentConfig { GitHub = new() { Hosts = raw is null ? [] : [raw] } };

        Assert.Empty(GitHubHosts.Select(state, cfg));
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"github":{}}""")]
    [InlineData("""{"github":{"hosts":null}}""")]
    public void MissingOrNullHostsKeepsImplicitSelection(string json)
    {
        Assert.Null(ReadConfig(json).GitHub.Hosts);
    }

    [Theory]
    [InlineData("""{"github":{"hosts":[]}}""")]
    [InlineData("""{"github":"oops"}""")]
    [InlineData("""{"github":null}""")]
    [InlineData("""{"github":[]}""")]
    [InlineData("""{"github":{"hosts":"oops"}}""")]
    [InlineData("""{"github":{"hosts":{"host":"github.com"}}}""")]
    [InlineData("""{"github":{"hosts":["bad/host",null,17]}}""")]
    public void EmptyOrMalformedSelectionDoesNotEnableDefaultHost(string json)
    {
        Assert.Empty(ReadConfig(json).GitHub.Hosts!);
    }

    [Fact]
    public void HostLengthExcludesTrailingDotAndPort()
    {
        var name = string.Concat(Enumerable.Repeat(new string('a', 63) + ".", 3)) + new string('b', 61);
        foreach (var suffix in new[] { "", ".", ":8443", ".:8443" })
        {
            Assert.True(GitHubHosts.TryNormalizeHost(name + suffix, out _));
            Assert.False(GitHubHosts.TryNormalizeHost(name + "b" + suffix, out _));
        }
    }

    [Theory]
    [InlineData("""{"github":{"hosts":["github.com","Example.GHE.com","bad/host","example.ghe.com"]}}""")]
    [InlineData("""{"github":{"hosts":["github.com","Example.GHE.com",null,17,false,{"host":"github.example.com"},["github.example.com"]]}}""")]
    public void ConfigKeepsFirstValidHostOccurrencesInInputOrder(string json)
    {
        Assert.Equal(["github.com", "example.ghe.com"], ReadConfig(json).GitHub.Hosts);
    }

    [Theory]
    [InlineData("{}", null)]
    [InlineData("""{"github":{"hosts":[]}}""", new string[0])]
    [InlineData("""{"github":{"hosts":["Example.GHE.com"]}}""", new[] { "example.ghe.com" })]
    [InlineData("""{"github":"oops"}""", new string[0])]
    public void ConfigSaveAndReloadPreservesHostSelection(string json, string[]? expected)
    {
        var directory = Directory.CreateTempSubdirectory("phonebox-github-hosts-");
        try
        {
            var path = Path.Combine(directory.FullName, "config.json");
            File.WriteAllText(path, json);
            var store = new ConfigStore(path);
            Assert.Equal(expected, store.Get().GitHub.Hosts?.ToArray());

            Assert.Null(store.Save(JsonSerializer.Serialize(store.Get(), ConfigStore.WriteOpts)));

            using var saved = JsonDocument.Parse(File.ReadAllText(path));
            Assert.Equal(expected is not null, saved.RootElement.GetProperty("github").TryGetProperty("hosts", out _));
            Assert.Equal(expected, new ConfigStore(path).Get().GitHub.Hosts?.ToArray());
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public void MalformedGitHubSectionPreservesOtherSettingsAndSecrets()
    {
        var config = ReadConfig("""
            {"github":"oops","night":{"start":"01:11"},"slack":{"enabled":true,"token":"test-secret"}}
            """);

        Assert.Empty(config.GitHub.Hosts!);
        Assert.Equal("01:11", config.Night.Start);
        Assert.True(config.Slack.Enabled);
        Assert.Equal("test-secret", config.Slack.Token);
    }

    [Fact]
    public void ResponseListsDiscoveredAccountsAndKeepsImplicitSelectionNull()
    {
        var state = new GitHubHostsSnapshot(true, GitHubHosts.ParseAuthStatus(AuthStatus), null);

        var response = GitHubHostsResponse.From(state, new AgentConfig());

        Assert.True(response.Supported);
        Assert.Equal("github.com", response.DefaultHost);
        Assert.Equal([new GitHubHostView("github.com", "me"), new("example.ghe.com", "alice"), new("github.example.com", "bot")], response.Hosts);
        Assert.Null(response.Selected);
    }

    [Fact]
    public void ResponseKeepsSuccessfulEmptyDiscoveryAndExplicitEmptySelection()
    {
        var state = new GitHubHostsSnapshot(true, [], null);
        var cfg = ReadConfig("""{"github":{"hosts":[]}}""");

        var response = GitHubHostsResponse.From(state, cfg);

        Assert.True(response.Supported);
        Assert.Empty(response.Hosts);
        Assert.NotNull(response.Selected);
        Assert.Empty(response.Selected);
        Assert.Null(response.Error);
    }

    [Fact]
    public void ResponseKeepsLegacyFallbackSeparateFromConfiguredSelection()
    {
        var state = new GitHubHostsSnapshot(false, [new("github.com", null)], null);
        var cfg = ReadConfig("""{"github":{"hosts":["example.ghe.com"]}}""");

        var response = GitHubHostsResponse.From(state, cfg);

        Assert.False(response.Supported);
        Assert.Equal(new GitHubHostView("github.com", null), Assert.Single(response.Hosts));
        Assert.Equal(["example.ghe.com"], response.Selected);
        Assert.Null(response.Error);
    }

    [Fact]
    public void ResponseSurfacesDiscoveryErrorWithoutInventingHosts()
    {
        var state = new GitHubHostsSnapshot(false, [], "Could not list GitHub hosts.");

        var response = GitHubHostsResponse.From(state, new AgentConfig());

        Assert.False(response.Supported);
        Assert.Empty(response.Hosts);
        Assert.Null(response.Selected);
        Assert.Equal("Could not list GitHub hosts.", response.Error);
    }

    [Fact]
    public void ResponseJsonContainsOnlyPublicHostDiscoveryFields()
    {
        const string authStatus = """
            {"hosts":{"github.com":[{"state":"success","active":true,"login":"me","token":"test-gh-secret"}]}}
            """;
        var state = new GitHubHostsSnapshot(true, GitHubHosts.ParseAuthStatus(authStatus), null);
        var cfg = ReadConfig("""{"slack":{"enabled":true,"token":"test-config-secret"}}""");
        var response = GitHubHostsResponse.From(state, cfg);

        var json = JsonSerializer.Serialize(response, new JsonSerializerOptions(JsonSerializerDefaults.Web));

        Assert.DoesNotContain("test-gh-secret", json);
        Assert.DoesNotContain("test-config-secret", json);
        using var doc = JsonDocument.Parse(json);
        Assert.Equal(["defaultHost", "error", "hosts", "selected", "supported"],
            doc.RootElement.EnumerateObject().Select(property => property.Name).Order(StringComparer.Ordinal));
        Assert.Equal(JsonValueKind.Null, doc.RootElement.GetProperty("selected").ValueKind);
        var host = Assert.Single(doc.RootElement.GetProperty("hosts").EnumerateArray());
        Assert.Equal(["host", "user"], host.EnumerateObject().Select(property => property.Name).Order(StringComparer.Ordinal));
    }

    private static AgentConfig ReadConfig(string json) =>
        ConfigStore.Normalize(JsonSerializer.Deserialize<AgentConfig>(json, ConfigStore.ReadOpts)!);

    private static (GitHubHosts Hosts, List<string[]> Calls) WithResponses(params GhRun[] responses)
    {
        var queue = new Queue<GhRun>(responses);
        var calls = new List<string[]>();
        return (new GitHubHosts { Run = (args, _) =>
        {
            calls.Add(args);
            return Task.FromResult(queue.Dequeue());
        } }, calls);
    }
}
