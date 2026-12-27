using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using PhoneBox.Agent;
using Xunit;

/// <summary>
/// A WorkBuddy chat title is prompt-derived text: while shareSessionTitles is off, no card may carry it —
/// not even a card that was opened before the switch was turned off. The card keeps the workspace's own
/// name alongside the title, and the read path chooses between them on every poll.
/// </summary>
[Collection("Approval request expiry")] // shares the static PhoneLastSeen with ApprovalExpiryTests
public sealed class ApprovalCardTitleSharingTests : IDisposable
{
    private readonly long _phone = Interlocked.Read(ref ApprovalStore.PhoneLastSeen);
    private readonly string _dir = Directory.CreateTempSubdirectory("pb-approval-title-").FullName;
    private readonly string _configPath;
    private readonly ConfigStore _cfg;
    private readonly PushStore _events;
    private readonly SessionMonitor _sessions;
    private int _stamp;

    public ApprovalCardTitleSharingTests()
    {
        _configPath = Path.Combine(_dir, "config.json");
        WriteConfig(shareTitles: true);
        _cfg = new ConfigStore(_configPath);
        _events = new PushStore(NullLogger<PushStore>.Instance, Path.Combine(_dir, "events.json"));
        Interlocked.Exchange(ref ApprovalStore.PhoneLastSeen, long.MaxValue);
        // the row a monitor would have read: a titled chat, with the workspace name it fallback to
        _sessions = new SessionMonitor(NullLogger<SessionMonitor>.Instance, _cfg)
        {
            Sessions = [new AgentSession("workbuddy:chat-42", "workbuddy", "Private chat title", "Private chat title",
                "busy", null, 1, 1, UntitledName: "workspace-name")],
        };
    }

    public void Dispose()
    {
        Interlocked.Exchange(ref ApprovalStore.PhoneLastSeen, _phone);
        _events.Dispose();
        Directory.Delete(_dir, recursive: true);
    }

    private ApprovalStore Store() => new(_events, NullLogger<ApprovalStore>.Instance, _cfg);

    /// <summary>Rewrite the config with a newer file stamp so ConfigStore.Get really picks the change up.</summary>
    private void WriteConfig(bool shareTitles)
    {
        var widget = """{"type":"sessions","options":{"workBuddyApprovals":true}}""";
        File.WriteAllText(_configPath, "{\"workBuddy\":{\"phoneApprovals\":true,\"answerElicitations\":true,"
            + "\"shareSessionTitles\":" + (shareTitles ? "true" : "false")
            + ",\"sessions\":true,\"onlyWhenAway\":false,\"timeoutSec\":30},"
            + "\"pages\":[{\"enabled\":true,\"widgets\":[" + widget + "]}]}");
        File.SetLastWriteTimeUtc(_configPath, DateTime.UtcNow.AddSeconds(_stamp++));
    }

    private static async Task<Approval> CardAsync(ApprovalStore store)
    {
        for (var i = 0; i < 100; i++)
        {
            if (store.Snapshot() is [var card]) return card;
            await Task.Delay(20);
        }
        throw new TimeoutException("no card reached the phone");
    }

    [Fact]
    public async Task AGlobalChatApprovalCardCarriesTheChatTitle()
    {
        // the monitor holds a Global chat's row: the permission hook's
        // input names no edition, so the row is found across both prefixes
        _sessions.Sessions =
        [
            new AgentSession("workbuddy-ai:chat-42", "workbuddy", "Global chat title",
                "Global chat title", "busy", null, 1, 1, UntitledName: "global-workspace"),
        ];
        var store = Store();
        using var input = JsonDocument.Parse("""{"tool_name":"Read","session_id":"chat-42","cwd":"/work/x"}""");
        var asking = ClaudeHook.HandleWorkBuddyAsync(input.RootElement, _cfg, store, _sessions, CancellationToken.None);
        var card = await CardAsync(store);
        Assert.Equal("Global chat title", card.Project);
        Assert.Equal("global-workspace", card.UntitledProject);
        WriteConfig(shareTitles: false);
        Assert.Equal("global-workspace", Assert.Single(store.Snapshot()).Project);
        Assert.True(store.Decide(card.Id, "allow"));
    }

    [Fact]
    public async Task APermissionCardDropsTheChatTitleTheMomentSharingIsTurnedOff()
    {
        var store = Store();
        using var input = JsonDocument.Parse("""{"tool_name":"Read","session_id":"chat-42","cwd":"/work/x"}""");
        var asking = ClaudeHook.HandleWorkBuddyAsync(input.RootElement, _cfg, store, _sessions, CancellationToken.None);
        var card = await CardAsync(store);
        Assert.Equal("Private chat title", card.Project);
        Assert.Equal("workspace-name", card.UntitledProject);

        WriteConfig(shareTitles: false);
        Assert.Equal("workspace-name", Assert.Single(store.Snapshot()).Project);
        Assert.True(store.Decide(card.Id, "allow"));
        // the answer itself is unaffected: the switch only decides what the card shows
        Assert.NotNull(await asking);
    }

    [Fact]
    public async Task AnElicitationCardDropsTheChatTitleTheMomentSharingIsTurnedOff()
    {
        var store = Store();
        var input = JsonDocument.Parse("""{"session_id":"chat-42","message":"Which framework?","requested_schema":{"type":"object","properties":{"framework":{"type":"string","enum":["React","Vue"]}}}}""").RootElement.Clone();
        var asking = WorkBuddyElicitation.HandleAsync(input, _cfg, store, _sessions, CancellationToken.None);
        var card = await CardAsync(store);
        Assert.Equal("Private chat title", card.Project);
        Assert.Equal("workspace-name", card.UntitledProject);

        WriteConfig(shareTitles: false);
        Assert.Equal("workspace-name", Assert.Single(store.Snapshot()).Project);
        Assert.True(store.Decide(card.Id, "answer", "Vue"));
        Assert.NotNull(await asking); // the answer still goes back; only the card's name changed
    }

    [Fact]
    public async Task ATurnedOffSwitchNeverPutsTheTitleOnACard()
    {
        WriteConfig(shareTitles: false);
        var store = Store();
        var input = JsonDocument.Parse("""{"session_id":"chat-42","message":"Which framework?","requested_schema":{"type":"object","properties":{"framework":{"type":"string","enum":["React","Vue"]}}}}""").RootElement.Clone();
        var asking = WorkBuddyElicitation.HandleAsync(input, _cfg, store, _sessions, CancellationToken.None);
        var card = await CardAsync(store);
        Assert.Equal("workspace-name", card.Project);
        Assert.Equal("workspace-name", card.UntitledProject);
        Assert.True(store.Decide(card.Id, "answer", "React"));
        await asking;
    }

    [Fact]
    public async Task OtherAgentsCardsAreNotReprojected()
    {
        var store = Store();
        var card = new Approval("x", "Claude Code", "s", "claude-title", "/w", "Read", "d", null,
            1, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + 60_000);
        var asking = store.AskAsync(card, CancellationToken.None);
        WriteConfig(shareTitles: false);
        Assert.Equal("claude-title", Assert.Single(store.Snapshot()).Project);
        Assert.True(store.Decide("x", "allow"));
        Assert.Equal("allow", await asking);
    }

    [Fact]
    public async Task TheSentToThePhoneLogLineFollowsTheCardWhenSharingIsOff()
    {
        // with title sharing off, the "sent to the phone" log line carries the workspace
        // name, not the chat title: logs attached to bug reports keep prompt-derived text out
        WriteConfig(shareTitles: false);
        var log = new Capture();
        var store = new ApprovalStore(_events, log, _cfg);
        var input = JsonDocument.Parse("""{"session_id":"chat-42","message":"Which framework?","requested_schema":{"type":"object","properties":{"framework":{"type":"string","enum":["React","Vue"]}}}}""").RootElement.Clone();
        var asking = WorkBuddyElicitation.HandleAsync(input, _cfg, store, _sessions, CancellationToken.None);
        var card = await CardAsync(store);
        Assert.Equal("workspace-name", Assert.Single(store.Snapshot()).Project);
        Assert.True(store.Decide(card.Id, "answer", "React"));
        Assert.NotNull(await asking);
        var sent = Assert.Single(log.Lines, l => l.Contains("sent to the phone"));
        Assert.DoesNotContain("Private chat title", sent);
        Assert.Contains("workspace-name", sent);
    }

    [Fact]
    public async Task TheSentToThePhoneLogLineCarriesTheTitleWhileSharingIsOn()
    {
        // sharing on: the log may carry the chat title, matching what the card shows
        WriteConfig(shareTitles: true);
        var log = new Capture();
        var store = new ApprovalStore(_events, log, _cfg);
        var input = JsonDocument.Parse("""{"session_id":"chat-42","message":"Which framework?","requested_schema":{"type":"object","properties":{"framework":{"type":"string","enum":["React","Vue"]}}}}""").RootElement.Clone();
        var asking = WorkBuddyElicitation.HandleAsync(input, _cfg, store, _sessions, CancellationToken.None);
        var card = await CardAsync(store);
        Assert.Equal("Private chat title", Assert.Single(store.Snapshot()).Project);
        Assert.True(store.Decide(card.Id, "answer", "Vue"));
        Assert.NotNull(await asking);
        var sent = Assert.Single(log.Lines, l => l.Contains("sent to the phone"));
        Assert.Contains("Private chat title", sent);
    }

    [Fact]
    public async Task ACardThatAlreadyHoldsTheTitleIsNotLoggedUnderItWhenSharingIsOff()
    {
        // a direct AskAsync with the title already on the card: Snapshot() would
        // reproject what the phone sees, but the log must reproject on its own —
        // a card built with the title before the switch was turned off (or by any
        // path that does not read the switch) still logs the workspace name
        WriteConfig(shareTitles: false);
        var log = new Capture();
        var store = new ApprovalStore(_events, log, _cfg);
        var card = new Approval("t", "WorkBuddy", "chat-42", "Private chat title", "/work/x", "Question",
            "Which framework?", null, 1, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + 60_000,
            Kind: "question", Custom: true, UntitledProject: "workspace-name");
        var asking = store.AskAsync(card, CancellationToken.None);
        Assert.Equal("workspace-name", Assert.Single(store.Snapshot()).Project);
        Assert.True(store.Decide("t", "answer", "React"));
        Assert.NotNull(await asking);
        var sent = Assert.Single(log.Lines, l => l.Contains("sent to the phone"));
        Assert.DoesNotContain("Private chat title", sent);
        Assert.Contains("workspace-name", sent);
    }

    private sealed class Capture : ILogger<ApprovalStore>
    {
        public readonly List<string> Lines = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            lock (Lines) Lines.Add(formatter(state, exception));
        }
    }
}
