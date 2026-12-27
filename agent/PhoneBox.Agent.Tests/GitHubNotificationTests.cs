using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using PhoneBox.Agent;
using Xunit;

// The GitHub widget lists the unread notifications themselves, not only their count.
public sealed class GitHubNotificationTests
{
    [Theory]
    [InlineData("github.com")]
    [InlineData("example.ghe.com")]
    public void NotificationsBecomeRows(string host)
    {
        using var doc = JsonDocument.Parse("""
            [
              {"reason":"review_requested","updated_at":"2026-11-29T12:00:00Z","repository":{"full_name":"me/app"},
               "subject":{"title":"Fix login","url":"https://api.github.com/repos/me/app/pulls/42","type":"PullRequest"}},
              {"reason":"subscribed","updated_at":"2026-11-28T08:00:00Z","repository":{"full_name":"org/lib"},
               "subject":{"title":"v2.0","url":"https://api.github.com/repos/org/lib/releases/123","type":"Release"}},
              {"reason":"mention","repository":{"full_name":"org/lib"}},
              {"reason":"mention","repository":{"full_name":"org/lib"},
               "subject":{"title":"Crash on start","url":"https://api.github.com/repos/org/lib/issues/7","type":"Issue"}}
            ]
            """);
        var rows = GitHubMonitor.ParseNotifications(doc.RootElement, 12, host);
        Assert.Equal(3, rows.Count);
        Assert.Equal(new GhNote("me/app", "Fix login", "PullRequest", "review_requested", 42,
            DateTimeOffset.Parse("2026-11-29T12:00:00Z").ToUnixTimeMilliseconds(), host), rows[0]);
        Assert.All(rows, row => Assert.Equal(host, row.Host));
        Assert.Equal(0, rows[1].Number); // a release has no issue number
        Assert.Equal(("Issue", 7), (rows[2].Type, rows[2].Number));
        Assert.Single(GitHubMonitor.ParseNotifications(doc.RootElement, 1, host));
    }

    private static AgentConfig Settings(string json) => JsonSerializer.Deserialize<AgentConfig>(json, ConfigStore.ReadOpts)!;

    [Theory]
    [InlineData("""{"pages":[{"id":"p","enabled":true,"widgets":[{"id":"w","type":"clock"}]}]}""", false)]
    [InlineData("""{"pages":[{"id":"p","enabled":true,"widgets":[{"id":"w","type":"github"}]}]}""", true)]
    [InlineData("""{"pages":[{"id":"p","enabled":false,"widgets":[{"id":"w","type":"github"}]}]}""", false)]
    [InlineData("""{"pages":[{"id":"p","enabled":true,"widgets":[{"id":"w","type":"html"}]}]}""", true)]
    [InlineData("""{"pages":[{"id":"p","enabled":true,"widgets":[{"id":"w","type":"pet"}]}]}""", true)]
    [InlineData("""{"pages":[{"id":"p","enabled":true,"widgets":[{"id":"w","type":"pet","options":{"reactCi":false}}]}]}""", false)]
    [InlineData("""{"pages":[],"rules":[{"id":"r","enabled":true,"when":"ci-failed"}]}""", true)]
    [InlineData("""{"pages":[],"rules":[{"id":"r","enabled":true,"when":"review-requested"}]}""", true)]
    [InlineData("""{"pages":[],"rules":[{"id":"r","enabled":false,"when":"ci-failed"}]}""", false)]
    public void GitHubIsAskedOnlyForWhatUsesIt(string json, bool wanted) => Assert.Equal(wanted, GitHubMonitor.WantedBy(Settings(json)));

    [Fact]
    public async Task NothingIsAskedUntilAWidgetNeedsItAndNothingIsKeptAfterwards()
    {
        var path = Path.Combine(Directory.CreateTempSubdirectory("pb-ghwanted-").FullName, "config.json");
        const string without = """{"pages":[{"id":"p","title":"p","enabled":true,"widgets":[{"id":"w","type":"clock","x":0,"y":0,"w":4,"h":3}]}]}""";
        File.WriteAllText(path, without);
        var store = new ConfigStore(path);
        var asked = 0;
        var hosts = new GitHubHosts
        {
            Run = (args, _) => Task.FromResult(args is ["--version"]
                ? new GhRun(0, "gh version 2.81.0 (2025-01-01)", "")
                : new GhRun(0, """{"hosts":{"github.com":[{"state":"success","active":true,"login":"me"}]}}""", "")),
        };
        using var gh = new GitHubMonitor(NullLogger<GitHubMonitor>.Instance, store, hosts)
        {
            StartDelay = TimeSpan.Zero, DemandCheck = TimeSpan.FromMilliseconds(20),
            GhRunner = (_, _) => { Interlocked.Increment(ref asked); throw new InvalidOperationException("offline"); },
        };
        await gh.StartAsync(CancellationToken.None);
        try
        {
            await Task.Delay(300);
            Assert.Equal(0, Volatile.Read(ref asked));
            Assert.Null(store.Save(without.Replace("clock", "github")));
            for (var i = 0; i < 400 && (gh.Snapshot() is null || Volatile.Read(ref asked) == 0); i++) await Task.Delay(25);
            Assert.True(Volatile.Read(ref asked) > 0);
            Assert.NotNull(gh.Snapshot());
            Assert.Null(store.Save(without));
            Assert.Null(gh.Snapshot());
            for (var i = 0; i < 400 && gh.HoldsSummary; i++) await Task.Delay(25);
            Assert.False(gh.HoldsSummary); // forgotten, not only hidden
        }
        finally { await gh.StopAsync(CancellationToken.None); }
    }

    private static ConfigStore Config(bool? notifications)
    {
        var dir = Directory.CreateTempSubdirectory("pb-ghnotes-").FullName;
        var path = Path.Combine(dir, "config.json");
        var options = notifications is { } on ? new Dictionary<string, object> { ["notifications"] = on } : new Dictionary<string, object>();
        File.WriteAllText(path, JsonSerializer.Serialize(new { pages = new[] { new { id = "p", title = "p", enabled = true,
            widgets = new[] { new { id = "g", type = "github", x = 0, y = 0, w = 5, h = 6, options } } } } }));
        return new ConfigStore(path);
    }

    [Theory]
    [InlineData(null, false)]   // the default: off
    [InlineData(false, false)]
    [InlineData(true, true)]
    public void NotificationTitlesReachThePhoneOnlyWhenAWidgetAsksForThem(bool? option, bool shared)
    {
        var gh = new GitHubMonitor(Microsoft.Extensions.Logging.Abstractions.NullLogger<GitHubMonitor>.Instance, Config(option));
        typeof(GitHubMonitor).GetField("_snap", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .SetValue(gh, new GhSnapshot("me", 3, [], [], 0, null)
                { NotificationItems = [new GhNote("me/private", "Secret title", "Issue", "mention", 1, 0)] });
        var snap = gh.Snapshot()!;
        Assert.Equal(3, snap.Notifications); // the bell's count stays either way
        Assert.Equal(shared ? 1 : 0, snap.NotificationItems.Count);
        Assert.Equal(shared, gh.NotesWanted);
    }
}

// #1181: only a GitHub widget on an enabled page (or an enabled Smart Stack child) with the option set to true asks for
// the notification titles.
public sealed class GitHubNotificationOptInTests
{
    private static AgentConfig Load(string json)
    {
        var dir = Directory.CreateTempSubdirectory("pb-ghnotes-optin-").FullName;
        try
        {
            var path = Path.Combine(dir, "config.json");
            File.WriteAllText(path, json);
            return new ConfigStore(path).Get();
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    [Theory]
    [InlineData("""{"pages":[{"id":"h","enabled":true,"widgets":[]},{"id":"a","enabled":false,"widgets":[{"id":"g","type":"github","options":{"notifications":true}}]}]}""", false)]
    [InlineData("""{"pages":[{"id":"a","enabled":true,"widgets":[{"id":"g","type":"github","options":{"notifications":"yes"}}]}]}""", false)]
    [InlineData("""{"pages":[{"id":"a","enabled":true,"widgets":[{"id":"g","type":"github-stars","options":{"notifications":true}}]}]}""", false)]
    [InlineData("""{"pages":[{"id":"a","enabled":true,"widgets":[{"id":"s","type":"stack","options":{"widgets":[{"id":"g","type":"github","enabled":false,"options":{"notifications":true}}]}}]}]}""", false)]
    [InlineData("""{"pages":[{"id":"a","enabled":true,"widgets":[{"id":"s","type":"stack","options":{"widgets":[{"id":"g","type":"github","enabled":true,"options":{"notifications":true}}]}}]}]}""", true)]
    public void OnlyAnEnabledGitHubWidgetWithTheOptionAsks(string json, bool wanted) =>
        Assert.Equal(wanted, GitHubMonitor.NotesWantedBy(Load(json)));
}
