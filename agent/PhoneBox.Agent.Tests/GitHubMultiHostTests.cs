using System.Collections.Concurrent;
using System.Reflection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using PhoneBox.Agent;
using Xunit;

public sealed class GitHubMultiHostTests : IDisposable
{
    private readonly DirectoryInfo _dir = Directory.CreateTempSubdirectory("pb-gh-hosts-");
    private readonly ConcurrentQueue<string[]> _apiCalls = new();
    private string _auth = """
        {"hosts":{
          "github.com":[{"state":"success","active":true,"login":"public-user"}],
          "example.ghe.com":[{"state":"success","active":true,"login":"enterprise-user"}]
        }}
        """;
    private string _version = "gh version 2.81.0";
    private const string BothHosts = "[\"github.com\",\"example.ghe.com\"]";

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PollMergesSelectedHostsAndHonorsNotificationOptIn(bool withNotes)
    {
        var (monitor, config) = Create("[\"github.com\",\"example.ghe.com\"]", withNotes);

        await monitor.PollAsync(default);

        AssertCalls("github.com", "example.ghe.com");
        var snap = Assert.IsType<GhSnapshot>(monitor.Snapshot());
        Assert.Equal([new GhHostView("github.com", "public-user"), new GhHostView("example.ghe.com", "enterprise-user")], snap.Hosts);
        Assert.Null(snap.User);
        Assert.Null(snap.Error);
        Assert.Empty(snap.Errors);
        Assert.True(snap.UpdatedAt > 0);
        Assert.Equal(3, snap.Notifications);
        Assert.Equal([("example.ghe.com", "owner/repo", 42), ("github.com", "owner/repo", 42)],
            snap.MyPrs.Select(pr => (pr.Host, pr.Repo, pr.Number)));
        Assert.Equal([("github.com", "owner/repo", 43), ("example.ghe.com", "owner/repo", 43)],
            snap.ReviewRequests.Select(pr => (pr.Host, pr.Repo, pr.Number)));

        if (withNotes)
        {
            Assert.Equal([("example.ghe.com", "Enterprise note"), ("github.com", "Public note")],
                snap.NotificationItems.Select(note => (note.Host, note.Title)));
            Assert.Null(config.Save(ConfigJson("[\"github.com\",\"example.ghe.com\"]", false)));
            Assert.Empty(monitor.Snapshot()!.NotificationItems);
        }
        else
        {
            Assert.Empty(snap.NotificationItems);
            Assert.Null(config.Save(ConfigJson("[\"github.com\",\"example.ghe.com\"]", true)));
            Assert.Empty(monitor.Snapshot()!.NotificationItems);
        }
    }

    [Fact]
    public async Task PollKeepsOptedInCountersWithMultipleHosts()
    {
        const string selected = "[\"github.com\",\"example.ghe.com\"]";
        var (monitor, config) = Create(selected, withNotes: false);
        Assert.Null(config.Save(ConfigJson(selected, false).Replace("\"notifications\":false", "\"countMentions\":true")));

        await monitor.PollAsync(default);

        var counters = Assert.IsType<GhCounters>(monitor.Snapshot()!.Counters);
        Assert.Equal(2, counters.Mentions);
        Assert.Null(counters.CiFailed); // missing aliases remain unavailable
        Assert.Empty(monitor.Snapshot()!.NotificationItems);
    }

    [Fact]
    public async Task SnapshotDropsDeselectedHostsBeforeNextPoll()
    {
        var (monitor, config) = Create(BothHosts, withNotes: true);
        await monitor.PollAsync(default);
        Assert.Equal(2, monitor.Snapshot()!.MyPrs.Count);

        Assert.Null(config.Save(ConfigJson("[\"github.com\"]", true)));

        var snap = monitor.Snapshot()!;
        Assert.Equal("github.com", Assert.Single(snap.Hosts).Host);
        Assert.Equal("github.com", Assert.Single(snap.MyPrs).Host);
        Assert.Equal("github.com", Assert.Single(snap.ReviewRequests).Host);
        Assert.Equal("github.com", Assert.Single(snap.NotificationItems).Host);
    }

    [Fact]
    public async Task ReEnablingDemandDoesNotRestoreRetainedHostRows()
    {
        const string noDemand = """
            {"github":{"hosts":["github.com","example.ghe.com"]},"pages":[{"id":"p","title":"p","enabled":true,"widgets":[
              {"id":"w","type":"clock","x":0,"y":0,"w":4,"h":3}]}]}
            """;
        var pause = false;
        var release = new TaskCompletionSource<GhRun>(TaskCreationOptions.RunContinuationsAsynchronously);
        var (monitor, config) = Create(BothHosts, withNotes: true, run: (args, ct) =>
            pause && args is ["api", "--hostname", "github.com", "graphql", ..]
                ? release.Task.WaitAsync(ct) : Task.FromResult(Run(args)),
            startDelay: TimeSpan.Zero, demandCheck: TimeSpan.FromMilliseconds(20));
        await monitor.StartAsync(CancellationToken.None);
        try
        {
            await WaitFor(() => monitor.Snapshot()?.MyPrs.Count == 2);
            pause = true;
            Assert.Null(config.Save(noDemand));
            await WaitFor(() => !monitor.HoldsSummary);
            _apiCalls.Clear();

            Assert.Null(config.Save(ConfigJson(BothHosts, true)));
            await WaitFor(() => monitor.Snapshot() is not null);
            var snap = monitor.Snapshot()!;
            Assert.DoesNotContain(snap.MyPrs, pr => pr.Host == "github.com");
            Assert.DoesNotContain(snap.NotificationItems, note => note.Title == "Public note");
        }
        finally
        {
            release.TrySetResult(new GhRun(0, GraphQl("Public", "public-user", 1, 2), ""));
            await monitor.StopAsync(CancellationToken.None);
        }
    }

    private static async Task WaitFor(Func<bool> condition)
    {
        for (var i = 0; i < 400 && !condition(); i++) await Task.Delay(25);
        Assert.True(condition());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FastHostPublishesRowsAndCountersBeforeSlowHostFails(bool timesOut)
    {
        const string marker = "PRIVATE-CLI-MARKER";
        var logger = new CallbackLogger(() => { });
        var publicQuery = new TaskCompletionSource<GhRun>(TaskCreationOptions.RunContinuationsAsynchronously);
        var (monitor, config) = Create(BothHosts, withNotes: true, run: (args, ct) =>
            args is ["api", "--hostname", "github.com", "graphql", ..]
                ? publicQuery.Task.WaitAsync(ct) : Task.FromResult(Run(args)), log: logger);
        Assert.Null(config.Save(ConfigJson(BothHosts, true).Replace("\"notifications\":true", "\"notifications\":true,\"countMentions\":true")));

        var poll = monitor.PollAsync(default);
        try
        {
            Assert.False(poll.IsCompleted);
            var partial = Assert.IsType<GhSnapshot>(monitor.Snapshot());
            AssertEnterpriseRows(partial);
            Assert.Equal(1, partial.Counters!.Mentions);
            Assert.Empty(partial.Errors);
            Assert.Null(partial.Error);
        }
        finally
        {
            if (timesOut) publicQuery.SetException(new TimeoutException(marker));
            else publicQuery.SetResult(new GhRun(1, marker, marker));
            await poll.WaitAsync(TestTimeout);
        }

        var snap = monitor.Snapshot()!;
        AssertEnterpriseRows(snap);
        Assert.Equal(1, snap.Counters!.Mentions);
        Assert.DoesNotContain(marker, System.Text.Json.JsonSerializer.Serialize(snap));
        Assert.Equal(2, logger.Messages.Count);
        Assert.All(logger.Messages, message => Assert.DoesNotContain(marker, message));
        Assert.Equal(new GhHostError("github.com", "GitHub request failed."), Assert.Single(snap.Errors));
        Assert.Null(snap.Error);
    }

    [Fact]
    public async Task PollAggregatesErrorsOnlyAfterAllSelectedHostsFail()
    {
        var enterpriseQuery = new TaskCompletionSource<GhRun>(TaskCreationOptions.RunContinuationsAsynchronously);
        var (monitor, _) = Create(BothHosts, withNotes: true, run: (args, ct) => args switch
        {
            ["api", "--hostname", "github.com", "graphql", ..] => Task.FromResult(new GhRun(1, "", "public query failed")),
            ["api", "--hostname", "example.ghe.com", "graphql", ..] => enterpriseQuery.Task.WaitAsync(ct),
            _ => Task.FromResult(Run(args))
        });

        var poll = monitor.PollAsync(default);
        try
        {
            Assert.False(poll.IsCompleted);
            var partial = Assert.IsType<GhSnapshot>(monitor.Snapshot());
            Assert.Equal(new GhHostError("github.com", "GitHub request failed."), Assert.Single(partial.Errors));
            Assert.Null(partial.Error);
        }
        finally
        {
            enterpriseQuery.SetResult(new GhRun(1, "", "enterprise query failed"));
            await poll.WaitAsync(TestTimeout);
        }

        var snap = monitor.Snapshot()!;
        Assert.Equal("GitHub request failed.", snap.Error);
        Assert.Equal([new GhHostView("github.com", "public-user"), new GhHostView("example.ghe.com", "enterprise-user")], snap.Hosts);
        Assert.Equal([new GhHostError("github.com", "GitHub request failed."),
            new GhHostError("example.ghe.com", "GitHub request failed.")], snap.Errors);
        Assert.Empty(snap.MyPrs);
        Assert.Empty(snap.ReviewRequests);
        Assert.Empty(snap.NotificationItems);
        Assert.Equal(0, snap.Notifications);
    }

    [Fact]
    public async Task FailureKeepsPreviouslySuccessfulHostRowsWithError()
    {
        var failPublicQuery = false;
        var (monitor, _) = Create(BothHosts, withNotes: true, run: (args, _) => Task.FromResult(
            failPublicQuery && args is ["api", "--hostname", "github.com", "graphql", ..]
                ? new GhRun(1, "", "public query failed") : Run(args)));
        await monitor.PollAsync(default);
        Assert.Equal(2, monitor.Snapshot()!.MyPrs.Count);

        failPublicQuery = true;
        await monitor.PollAsync(default);

        var snap = monitor.Snapshot()!;
        Assert.Equal(2, snap.MyPrs.Count);
        Assert.Contains(snap.MyPrs, pr => pr.Host == "github.com" && pr.Title == "Public PR");
        Assert.Equal(new GhHostError("github.com", "GitHub request failed."), Assert.Single(snap.Errors));
        Assert.Null(snap.Error);
    }

    [Fact]
    public async Task DeselectingHostLosesItsAccountAndPreviousResult()
    {
        var (monitor, config) = Create(BothHosts, withNotes: true);
        await monitor.PollAsync(default);
        Assert.Equal(2, monitor.Snapshot()!.Hosts.Count);
        _apiCalls.Clear();

        Assert.Null(config.Save(ConfigJson("[\"example.ghe.com\"]", true)));
        await monitor.PollAsync(default);

        AssertCalls("example.ghe.com");
        var snap = monitor.Snapshot()!;
        Assert.Equal(new GhHostView("example.ghe.com", "enterprise-user"), Assert.Single(snap.Hosts));
        Assert.Equal("enterprise-user", snap.User);
        AssertEnterpriseRows(snap);
        Assert.Empty(snap.Errors);
        Assert.Null(snap.Error);
    }

    [Fact]
    public async Task DiscoveryOmittingSelectedHostKeepsItsRowsAndReportsSignInNeeded()
    {
        var (monitor, _) = Create(BothHosts, withNotes: true);
        await monitor.PollAsync(default);
        Assert.Equal(2, monitor.Snapshot()!.Hosts.Count);
        _apiCalls.Clear();

        _auth = """{"hosts":{"example.ghe.com":[{"state":"success","active":true,"login":"enterprise-user"}]}}""";
        await monitor.PollAsync(default);

        AssertCalls("example.ghe.com");
        var snap = monitor.Snapshot()!;
        Assert.Equal(2, snap.Hosts.Count);
        Assert.Equal(2, snap.MyPrs.Count);
        Assert.Contains(snap.MyPrs, pr => pr.Host == "github.com" && pr.Title == "Public PR");
        Assert.Equal(new GhHostError("github.com", GitHubMonitor.SignInNeeded), Assert.Single(snap.Errors));
        Assert.Null(snap.Error);
    }

    [Fact]
    public async Task ReturningAccountClearsSignInNeededWhileKeepingRows()
    {
        var (monitor, _) = Create(BothHosts, withNotes: true);
        await monitor.PollAsync(default);
        Assert.Equal(2, monitor.Snapshot()!.MyPrs.Count);

        _auth = """{"hosts":{"example.ghe.com":[{"state":"success","active":true,"login":"enterprise-user"}]}}""";
        await monitor.PollAsync(default);
        Assert.Contains(monitor.Snapshot()!.Errors, error => error == new GhHostError("github.com", GitHubMonitor.SignInNeeded));

        _auth = """
            {"hosts":{
              "github.com":[{"state":"success","active":true,"login":"public-user"}],
              "example.ghe.com":[{"state":"success","active":true,"login":"enterprise-user"}]
            }}
            """;
        await _hosts.RefreshAsync(default);

        var snap = monitor.Snapshot()!;
        Assert.Empty(snap.Errors);
        Assert.Null(snap.Error);
        Assert.Equal(2, snap.MyPrs.Count);
    }

    [Fact]
    public async Task SnapshotStillRevalidatesSelectionAfterDiscoveryFailure()
    {
        var (monitor, config) = Create("[\"github.com\"]", withNotes: true);
        await monitor.PollAsync(default);
        Assert.Single(monitor.Snapshot()!.MyPrs);

        _auth = """{"hosts":{}}""";
        await _hosts.RefreshAsync(default);
        Assert.Single(monitor.Snapshot()!.MyPrs);
        Assert.Contains(monitor.Snapshot()!.Errors, error => error.Host == "github.com");

        _auth = "invalid JSON";
        await monitor.PollAsync(default);
        Assert.Equal(GitHubMonitor.DiscoveryFailed, monitor.Snapshot()!.Error);
        Assert.Single(monitor.Snapshot()!.MyPrs);

        Assert.Null(config.Save(ConfigJson("[]", true)));
        var snap = monitor.Snapshot()!;
        Assert.Empty(snap.Hosts);
        Assert.Empty(snap.MyPrs);
        Assert.Empty(snap.Errors);
        Assert.Null(snap.Error);
    }

    [Fact]
    public async Task EmptyAuthStatusReportsSignInNeededForDefaultHost()
    {
        _auth = """{"hosts":{}}""";
        var (monitor, _) = Create("null", withNotes: true);

        await monitor.PollAsync(default);

        Assert.Empty(_apiCalls);
        var snap = monitor.Snapshot()!;
        Assert.Equal(new GhHostView("github.com", null), Assert.Single(snap.Hosts));
        Assert.Equal(new GhHostError("github.com", GitHubMonitor.SignInNeeded), Assert.Single(snap.Errors));
        Assert.Empty(snap.MyPrs);
    }

    [Fact]
    public async Task FailedGhVersionReportsDiscoveryError()
    {
        _version = "not a version";
        var (monitor, _) = Create("null", withNotes: true);

        await monitor.PollAsync(default);

        Assert.Empty(_apiCalls);
        Assert.Equal(GitHubMonitor.DiscoveryFailed, monitor.Snapshot()!.Error);
    }

    [Fact]
    public async Task EmptyFirstDiscoveryWaitsForRefreshOnNextPoll()
    {
        _auth = """{"hosts":{}}""";
        var authStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var authRelease = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var authCalls = 0;
        var (monitor, _) = Create(BothHosts, withNotes: true, run: async (args, _) =>
        {
            if (args is ["auth", "status", "--json", "hosts", "--no-refresh"] && Interlocked.Increment(ref authCalls) == 2)
            {
                authStarted.TrySetResult();
                await authRelease.Task;
                _auth = """
                    {"hosts":{"github.com":[{"state":"success","active":true,"login":"public-user"}]}}
                    """;
            }
            return Run(args);
        });
        await monitor.PollAsync(default);
        Assert.Empty(_apiCalls);

        var second = monitor.PollAsync(default);
        await authStarted.Task.WaitAsync(TestTimeout);
        Assert.False(second.IsCompleted);
        authRelease.SetResult();
        await second.WaitAsync(TestTimeout);

        Assert.Contains(_apiCalls, args => args is ["api", "--hostname", "github.com", "graphql", "-f", ..]);
        Assert.Equal("Public PR", Assert.Single(monitor.Snapshot()!.MyPrs).Title);
    }

    [Fact]
    public async Task NotificationFailureKeepsGraphQlRowsWithoutHostError()
    {
        var (monitor, _) = Create(BothHosts, withNotes: true, run: (args, _) => Task.FromResult(
            args is ["api", "--hostname", "example.ghe.com", "notifications?per_page=50"]
                ? new GhRun(1, "", "enterprise notifications failed") : Run(args)));

        await monitor.PollAsync(default);

        var snap = monitor.Snapshot()!;
        Assert.Equal(["example.ghe.com", "github.com"], snap.MyPrs.Select(pr => pr.Host));
        Assert.Equal(["github.com", "example.ghe.com"], snap.ReviewRequests.Select(pr => pr.Host));
        Assert.Equal("github.com", Assert.Single(snap.NotificationItems).Host);
        Assert.Equal(1, snap.Notifications);
        Assert.Empty(snap.Errors);
        Assert.Null(snap.Error);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CanceledCycleDoesNotPublishLateHostResult(bool cancelDuringPublication)
    {
        using var cancellation = new CancellationTokenSource();
        var enterpriseNotifications = new TaskCompletionSource<GhRun>(TaskCreationOptions.RunContinuationsAsynchronously);
        var publicQuery = new TaskCompletionSource<GhRun>(TaskCreationOptions.RunContinuationsAsynchronously);
        var logger = new CallbackLogger(cancellation.Cancel);
        var (monitor, _) = Create(BothHosts, withNotes: true, run: (args, _) => args switch
        {
            ["api", "--hostname", "example.ghe.com", "notifications?per_page=50"] when !cancelDuringPublication => enterpriseNotifications.Task,
            ["api", "--hostname", "github.com", "graphql", ..] when cancelDuringPublication => publicQuery.Task,
            _ => Task.FromResult(Run(args))
        }, log: logger);

        var poll = monitor.PollAsync(cancellation.Token);
        var before = monitor.Snapshot()!;
        Assert.False(poll.IsCompleted);
        if (cancelDuringPublication)
        {
            AssertEnterpriseRows(before);
            publicQuery.SetResult(new GhRun(1, "", "public query failed"));
        }
        else
        {
            Assert.Equal("github.com", Assert.Single(before.MyPrs).Host);
            cancellation.Cancel();
            enterpriseNotifications.SetResult(new GhRun(0, "[]", ""));
        }

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => poll.WaitAsync(TestTimeout));
        Assert.Same(before, monitor.Snapshot());
    }

    [Fact]
    public async Task CanceledHostDoesNotSeedNextPollsTeamLookup()
    {
        var notifications = new TaskCompletionSource<GhRun>(TaskCreationOptions.RunContinuationsAsynchronously);
        var pauseNotifications = true;
        var (monitor, config) = Create(BothHosts, withNotes: false, run: (args, _) =>
            pauseNotifications && args is ["api", "--hostname", "example.ghe.com", "notifications?per_page=50"]
                ? notifications.Task : Task.FromResult(Run(args)));
        Assert.Null(config.Save(ConfigJson(BothHosts, false).Replace("\"notifications\":false", "\"countMentions\":true")));
        using var cancellation = new CancellationTokenSource();

        var poll = monitor.PollAsync(cancellation.Token);
        Assert.False(poll.IsCompleted);
        cancellation.Cancel();
        notifications.SetResult(new GhRun(0, "[]", ""));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => poll.WaitAsync(TestTimeout));

        pauseNotifications = false;
        _apiCalls.Clear();
        await monitor.PollAsync(default);

        var publicQuery = Assert.Single(_apiCalls, args => args is ["api", "--hostname", "github.com", "graphql", ..]);
        Assert.Contains("userLogins: [\"public-user\"]", publicQuery[5]);
        var enterpriseQuery = Assert.Single(_apiCalls, args => args is ["api", "--hostname", "example.ghe.com", "graphql", ..]);
        Assert.DoesNotContain("userLogins:", enterpriseQuery[5]);
    }

    private static void AssertEnterpriseRows(GhSnapshot snap)
    {
        Assert.Equal("example.ghe.com", Assert.Single(snap.MyPrs).Host);
        Assert.Equal("example.ghe.com", Assert.Single(snap.ReviewRequests).Host);
        Assert.Equal("example.ghe.com", Assert.Single(snap.NotificationItems).Host);
        Assert.Equal(2, snap.Notifications);
    }

    [Theory]
    [InlineData("[\"github.com\"]", "gh version 2.81.0", "public-user")]
    [InlineData("null", "gh version 2.80.0", null)]
    public async Task PollPreservesSingleHostSnapshot(string selected, string version, string? discoveredUser)
    {
        _version = version;
        var (monitor, _) = Create(selected, withNotes: true);

        await monitor.PollAsync(default);

        AssertCalls("github.com");
        var snap = Assert.IsType<GhSnapshot>(monitor.Snapshot());
        Assert.Equal("public-user", snap.User);
        Assert.Equal(new GhHostView("github.com", discoveredUser), Assert.Single(snap.Hosts));
        Assert.Null(snap.Error);
        Assert.Empty(snap.Errors);
        Assert.Equal(1, snap.Notifications);
        Assert.Equal("Public PR", Assert.Single(snap.MyPrs).Title);
        Assert.Equal("Public review", Assert.Single(snap.ReviewRequests).Title);
        Assert.Equal("Public note", Assert.Single(snap.NotificationItems).Title);
    }

    [Fact]
    public async Task ExplicitEmptySelectionPublishesEmptySnapshot()
    {
        var (monitor, _) = Create("[]", withNotes: true);

        await monitor.PollAsync(default);

        Assert.Empty(_apiCalls);
        var snap = Assert.IsType<GhSnapshot>(monitor.Snapshot());
        Assert.Null(snap.User);
        Assert.Null(snap.Error);
        Assert.Null(snap.UpdatedAt);
        Assert.Equal(0, snap.Notifications);
        Assert.Empty(snap.Hosts);
        Assert.Empty(snap.Errors);
        Assert.Empty(snap.MyPrs);
        Assert.Empty(snap.ReviewRequests);
        Assert.Empty(snap.NotificationItems);
    }

    [Fact]
    public async Task ReselectingHostDuringPollRestoresItsResult()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var resume = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var pause = false;
        var (monitor, config) = Create(BothHosts, withNotes: true, run: async (args, ct) =>
        {
            if (pause && args is ["api", "--hostname", "example.ghe.com", "graphql", ..])
            {
                started.TrySetResult();
                await resume.Task.WaitAsync(ct);
            }
            return Run(args);
        });
        pause = true;
        var poll = monitor.PollAsync(default);
        try
        {
            await started.Task.WaitAsync(TestTimeout);
            Assert.Null(config.Save(ConfigJson("[\"github.com\"]", true)));
            Assert.Equal("github.com", Assert.Single(monitor.Snapshot()!.Hosts).Host);
            Assert.Null(config.Save(ConfigJson(BothHosts, true)));
            Assert.Equal(2, monitor.Snapshot()!.Hosts.Count);
        }
        finally { resume.SetResult(); }
        await poll.WaitAsync(TestTimeout);

        var snap = monitor.Snapshot()!;
        Assert.Equal(2, snap.Hosts.Count);
        Assert.Contains(snap.MyPrs, pr => pr.Host == "example.ghe.com");
    }

    [Theory]
    [InlineData("graphql", false, 1)]
    [InlineData("graphql", true, 1)]
    [InlineData("notifications?per_page=50", false, 2)]
    public async Task UncheckingHostDuringPollSkipsFollowUpCallsAndDropsRows(string pausedEndpoint, bool fail, int expectedCalls)
    {
        const string selected = "[\"example.ghe.com\"]";
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var resume = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var pause = false;
        var (monitor, config) = Create(selected, withNotes: true, run: async (args, ct) =>
        {
            var result = Run(args);
            if (pause && args is ["api", "--hostname", "example.ghe.com", var endpoint, ..] && endpoint == pausedEndpoint)
            {
                started.TrySetResult();
                await resume.Task.WaitAsync(ct);
                if (fail) return new GhRun(1, "", "extended query failed");
            }
            return result;
        });
        Assert.Null(config.Save(ConfigJson(selected, true).Replace("\"notifications\":true", "\"notifications\":true,\"countMentions\":true")));
        await monitor.PollAsync(default);
        Assert.Single(monitor.Snapshot()!.MyPrs);
        _apiCalls.Clear();

        pause = true;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var poll = monitor.PollAsync(timeout.Token);
        try
        {
            await started.Task.WaitAsync(timeout.Token);
            Assert.Null(config.Save(ConfigJson("[]", true)));
        }
        finally { resume.TrySetResult(); }
        await poll;

        Assert.Equal(expectedCalls, _apiCalls.Count);
        Assert.Equal(pausedEndpoint, _apiCalls.Last()[3]);
        var snap = Assert.IsType<GhSnapshot>(monitor.Snapshot());
        Assert.Empty(snap.Hosts);
        Assert.Empty(snap.MyPrs);
        Assert.Empty(snap.ReviewRequests);
        Assert.Empty(snap.NotificationItems);
        Assert.Equal(0, snap.Notifications);
        Assert.Null(snap.UpdatedAt);
        Assert.Null(snap.Error);
        Assert.Empty(snap.Errors);
    }

    [Fact]
    public async Task SettingsSaveCannotOvertakeGitHubLaunch()
    {
        using var launch = new PollBoundary();
        var saved = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var process = new TaskCompletionSource<GhRun>(TaskCreationOptions.RunContinuationsAsynchronously);
        var launchedAfterSave = false;
        var (monitor, config) = Create("[\"example.ghe.com\"]", true, (args, _) =>
        {
            if (args is not ["api", "--hostname", "example.ghe.com", "graphql", ..]) return Task.FromResult(Run(args));
            launch.Pause();
            launchedAfterSave = saved.Task.IsCompleted;
            _apiCalls.Enqueue(args);
            return process.Task;
        });
        var poll = Task.Run(() => monitor.PollAsync(default));
        bool saveContended;
        try
        {
            saveContended = await RaceSaveAt(launch, config, "[]", () => saved.SetResult());
        }
        finally
        {
            process.SetResult(new GhRun(0, GraphQl("Enterprise", "enterprise-user", 2, 1), ""));
            await poll.WaitAsync(TestTimeout);
        }

        Assert.True(saveContended);
        Assert.False(launchedAfterSave);
        Assert.Equal("graphql", Assert.Single(_apiCalls)[3]);
        Assert.Empty(monitor.Snapshot()!.Hosts);
        Assert.Empty(monitor.Snapshot()!.MyPrs);
        Assert.Empty(monitor.Snapshot()!.Errors);
    }

    [Fact]
    public async Task SettingsSaveCannotOvertakeGitHubPublication()
    {
        using var publication = new PollBoundary();
        var publicNotifications = new TaskCompletionSource<GhRun>(TaskCreationOptions.RunContinuationsAsynchronously);
        var logger = new CallbackLogger(publication.Pause);
        var (monitor, config) = Create("[\"github.com\",\"example.ghe.com\"]", true, (args, _) => args switch
        {
            ["api", "--hostname", "github.com", "notifications?per_page=50"] => publicNotifications.Task,
            ["api", "--hostname", "example.ghe.com", "graphql", ..] => Task.FromResult(new GhRun(1, "", "enterprise query failed")),
            _ => Task.FromResult(Run(args))
        }, logger);
        GhSnapshot? atSave = null;
        config.Replaced += _ => atSave = monitor.Snapshot();
        var poll = Task.Run(() => monitor.PollAsync(default));
        bool saveContended;
        try
        {
            saveContended = await RaceSaveAt(publication, config, "[\"github.com\"]");
        }
        finally
        {
            publicNotifications.SetResult(new GhRun(0, "[]", ""));
            await poll.WaitAsync(TestTimeout);
        }

        Assert.True(saveContended);
        // Snapshot revalidates the new selection during the save: the deselected host's error is already gone.
        Assert.Equal("github.com", Assert.Single(atSave!.Hosts).Host);
        Assert.Empty(atSave.Errors);
        var snap = monitor.Snapshot()!;
        Assert.Equal("github.com", Assert.Single(snap.Hosts).Host);
        Assert.Equal("github.com", Assert.Single(snap.MyPrs).Host);
        Assert.Empty(snap.Errors);
        Assert.Null(snap.Error);
    }

    private static readonly TimeSpan TestTimeout = TimeSpan.FromSeconds(10);

    private static async Task<bool> RaceSaveAt(PollBoundary boundary, ConfigStore config, string selected, Action? afterSave = null)
    {
        var saveLock = (Lock)typeof(ConfigStore).GetField("_lock", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(config)!;
        var contended = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<string?>? save = null;
        try
        {
            await boundary.Reached.Task.WaitAsync(TestTimeout);
            save = Task.Run(() =>
            {
                var entered = saveLock.TryEnter();
                if (entered) saveLock.Exit();
                contended.SetResult(!entered);
                var result = config.Save(ConfigJson(selected, true));
                afterSave?.Invoke();
                return result;
            });
            // If unguarded, force the save to finish before the paused operation can continue.
            if (!await contended.Task.WaitAsync(TestTimeout)) await save.WaitAsync(TestTimeout);
        }
        finally { boundary.Resume.Set(); }
        Assert.Null(await save.WaitAsync(TestTimeout));
        return await contended.Task;
    }

    private sealed class PollBoundary : IDisposable
    {
        public TaskCompletionSource Reached { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public ManualResetEventSlim Resume { get; } = new();

        public void Pause()
        {
            Reached.SetResult();
            if (!Resume.Wait(TestTimeout)) throw new TimeoutException("The test did not release the poll boundary.");
        }

        public void Dispose() => Resume.Dispose();
    }

    private sealed class CallbackLogger(Action onDebug) : ILogger<GitHubMonitor>
    {
        public List<string> Messages { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            Messages.Add(formatter(state, exception) + exception);
            if (logLevel == LogLevel.Debug) onDebug();
        }
    }

    [Fact]
    public async Task FailedDiscoveryOnlyUsesAPreviouslyHealthyList()
    {
        var (monitor, _) = Create(BothHosts, withNotes: false);
        var healthy = _auth;
        _auth = "invalid JSON";

        await monitor.PollAsync(default);

        Assert.Equal("Could not list GitHub hosts.", monitor.Snapshot()!.Error);
        Assert.Empty(monitor.Snapshot()!.Hosts);
        Assert.Empty(_apiCalls);

        _auth = healthy;
        await monitor.PollAsync(default);
        AssertCalls("github.com", "example.ghe.com");
        _apiCalls.Clear();
        _auth = "invalid JSON";

        await monitor.PollAsync(default);

        AssertCalls("github.com", "example.ghe.com");
        Assert.Null(monitor.Snapshot()!.Error);
        Assert.Empty(monitor.Snapshot()!.Errors);
        Assert.Equal(2, monitor.Snapshot()!.MyPrs.Count);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OnlyColdPollWaitsForDelayedDiscovery(bool warm)
    {
        var status = new TaskCompletionSource<GhRun>(TaskCreationOptions.RunContinuationsAsynchronously);
        var delay = false;
        var refreshing = false;
        var (monitor, _) = Create(BothHosts, true, (args, _) =>
        {
            if (!delay || args[0] != "auth") return Task.FromResult(Run(args));
            refreshing = true;
            return status.Task;
        });
        if (warm) await _hosts.RefreshAsync(default);
        delay = true;
        var poll = monitor.PollAsync(default);
        try
        {
            Assert.True(refreshing);
            if (warm)
            {
                Assert.True(poll.IsCompletedSuccessfully);
                AssertCalls("github.com", "example.ghe.com");
                Assert.Equal(2, monitor.Snapshot()!.MyPrs.Count);
            }
            else
            {
                Assert.False(poll.IsCompleted);
                Assert.Empty(_apiCalls);
            }
        }
        finally
        {
            status.SetResult(new GhRun(0, _auth, ""));
            await poll.WaitAsync(TestTimeout);
        }
        AssertCalls("github.com", "example.ghe.com");
    }

    [Theory]
    [InlineData("graphql")]
    [InlineData("notifications?per_page=50")]
    public async Task SettingsDiscoveryDuringTaskStopsFollowUpAndPublication(string pausedEndpoint)
    {
        var resume = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var (monitor, _) = Create(BothHosts, true, async (args, ct) =>
        {
            var result = Run(args);
            if (args is ["api", "--hostname", "example.ghe.com", var endpoint, ..] && endpoint == pausedEndpoint)
                await resume.Task.WaitAsync(ct);
            return result;
        });
        var poll = monitor.PollAsync(default);
        try
        {
            Assert.Equal(pausedEndpoint, _apiCalls.Last()[3]);
            _auth = """{"hosts":{"github.com":[{"state":"success","active":true,"login":"public-user"}]}}""";
            Assert.Single((await _hosts.RefreshAsync(default)).Hosts);
            if (pausedEndpoint != "graphql")
            {
                var snap = monitor.Snapshot()!;
                Assert.Equal(["github.com", "example.ghe.com"], snap.Hosts.Select(host => host.Host));
                Assert.Equal(new GhHostError("example.ghe.com", GitHubMonitor.SignInNeeded), Assert.Single(snap.Errors));
            }
        }
        finally { resume.SetResult(); }
        await poll.WaitAsync(TestTimeout);
        Assert.Equal(pausedEndpoint, _apiCalls.Last()[3]);
        var final = monitor.Snapshot()!;
        Assert.Equal(["github.com", "example.ghe.com"], final.Hosts.Select(host => host.Host));
        Assert.Equal("github.com", Assert.Single(final.MyPrs).Host);
        Assert.Equal(new GhHostError("example.ghe.com", GitHubMonitor.SignInNeeded), Assert.Single(final.Errors));
    }

    private GitHubHosts _hosts = null!;
    private (GitHubMonitor, ConfigStore) Create(string selected, bool withNotes, Func<string[], CancellationToken, Task<GhRun>>? run = null,
        ILogger<GitHubMonitor>? log = null, TimeSpan? startDelay = null, TimeSpan? demandCheck = null)
    {
        var path = Path.Combine(_dir.FullName, "config.json");
        File.WriteAllText(path, ConfigJson(selected, withNotes));
        var config = new ConfigStore(path);
        _hosts = new GitHubHosts { Run = run ?? ((args, _) => Task.FromResult(Run(args))) };
        return (new GitHubMonitor(log ?? NullLogger<GitHubMonitor>.Instance, config, _hosts)
        {
            StartDelay = startDelay ?? TimeSpan.FromSeconds(3),
            DemandCheck = demandCheck ?? TimeSpan.FromSeconds(3),
        }, config);
    }

    private static string ConfigJson(string selected, bool withNotes) => $$"""
        {"github":{"hosts":{{selected}}},"pages":[{"id":"p","title":"p","enabled":true,"widgets":[
          {"id":"g","type":"github","x":0,"y":0,"w":5,"h":6,"options":{"notifications":{{(withNotes ? "true" : "false")}}} }
        ]}]}
        """;

    private GhRun Run(string[] args)
    {
        if (args is ["--version"]) return new(0, _version, "");
        if (args is ["auth", "status", "--json", "hosts", "--no-refresh"]) return new(0, _auth, "");
        _apiCalls.Enqueue(args);
        return args switch
        {
            ["api", "--hostname", "github.com", "graphql", "-f", _] => new(0, GraphQl("Public", "public-user", 1, 2), ""),
            ["api", "--hostname", "example.ghe.com", "graphql", "-f", _] => new(0, GraphQl("Enterprise", "enterprise-user", 2, 1), ""),
            ["api", "--hostname", "github.com", "notifications?per_page=50"] => new(0, $"[{Notification("Public", 1)}]", ""),
            ["api", "--hostname", "example.ghe.com", "notifications?per_page=50"] => new(0, $"[{Notification("Enterprise", 2)},{{}}]", ""),
            _ => throw new InvalidOperationException(string.Join(' ', args))
        };
    }

    private void AssertCalls(params string[] hosts)
    {
        Assert.Equal(hosts.Length * 2, _apiCalls.Count);
        foreach (var host in hosts)
        {
            var calls = _apiCalls.Where(args => args.Length >= 3 && args[2] == host).ToArray();
            Assert.Collection(calls,
                args =>
                {
                    Assert.Equal(6, args.Length);
                    Assert.Equal(["api", "--hostname", host, "graphql", "-f"], args[..5]);
                    Assert.StartsWith("query=", args[5]);
                },
                args => Assert.Equal(["api", "--hostname", host, "notifications?per_page=50"], args));
        }
    }

    private static string GraphQl(string title, string login, int prDay, int reviewDay) => $$$"""
        {"data":{"viewer":{"login":"{{{login}}}","pullRequests":{"nodes":[
          {"number":42,"title":"{{{title}}} PR","updatedAt":"2026-12-0{{{prDay}}}T00:00:00Z",
           "isDraft":false,"reviewDecision":null,"repository":{"nameWithOwner":"owner/repo"},"commits":{"nodes":[]}}
        ]}},"search":{"nodes":[
          {"number":43,"title":"{{{title}}} review","updatedAt":"2026-12-0{{{reviewDay}}}T00:00:00Z",
           "isDraft":true,"repository":{"nameWithOwner":"owner/repo"},"author":{"login":"reviewer"}}
        ]}}
        }
        """;

    private static string Notification(string title, int day) => $$$"""
        {"reason":"mention","updated_at":"2026-12-0{{{day}}}T00:00:00Z","repository":{"full_name":"owner/repo"},
         "subject":{"title":"{{{title}}} note","url":null,"type":"Issue"}}
        """;

    public void Dispose() => _dir.Delete(recursive: true);
}
