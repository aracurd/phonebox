using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using PhoneBox.Agent;
using Xunit;

/// <summary>
/// Keep prompts waiting while the phone is away (claude.waitForPhone, off by default): a Claude Code permission prompt
/// or question made while no phone is connected (asleep, reconnecting, switched to another computer) stays a card until
/// its time runs out, so a phone that comes back in time still answers it. Before, it was left to the terminal at once
/// and never reached the phone. Other agents and the reply card keep going without a card.
/// </summary>
[Collection("Approval request expiry")] // shares the static PhoneLastSeen with the other approval tests
public sealed class ApprovalWaitForPhoneTests : IDisposable
{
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

    private readonly long _phone = Interlocked.Read(ref ApprovalStore.PhoneLastSeen);
    private readonly string _dir = Directory.CreateTempSubdirectory("pb-wait-for-phone-").FullName;
    private readonly Capture _log = new();
    private readonly PushStore _events;
    private readonly ApprovalStore _store;

    public ApprovalWaitForPhoneTests()
    {
        _events = new PushStore(NullLogger<PushStore>.Instance, Path.Combine(_dir, "events.json"));
        _store = new ApprovalStore(_events, _log);
        PhoneAway();
    }

    public void Dispose()
    {
        Interlocked.Exchange(ref ApprovalStore.PhoneLastSeen, _phone);
        _events.Dispose();
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private static void PhoneAway() =>
        Interlocked.Exchange(ref ApprovalStore.PhoneLastSeen, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - 60_000);

    private static void PhoneBack() =>
        Interlocked.Exchange(ref ApprovalStore.PhoneLastSeen, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());

    private static JsonElement Json(string s) => JsonDocument.Parse(s).RootElement.Clone();

    private static readonly JsonElement BashRequest =
        Json("""{"session_id":"s","cwd":"/work/app","tool_name":"Bash","tool_input":{"command":"npm test"}}""");

    private ConfigStore Config(string claude)
    {
        var path = Path.Combine(_dir, "config.json");
        File.WriteAllText(path, "{\"claude\":{\"phoneApprovals\":true,\"onlyWhenAway\":false,\"timeoutSec\":30," + claude + "}}");
        return new ConfigStore(path);
    }

    private static SessionMonitor Sessions() => new(NullLogger<SessionMonitor>.Instance);

    private async Task<Approval> CardAsync()
    {
        for (var i = 0; i < 100; i++)
        {
            if (_store.Snapshot() is [var card]) return card;
            await Task.Delay(20);
        }
        throw new TimeoutException("no card was kept for the phone");
    }

    private static Approval Card(long expiresIn, string? machineId = null)
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        return new Approval(ApprovalStore.NewId(), "Claude Code", "s", "app", "/work/app", "Bash", "npm test", null, now, now + expiresIn,
            Machine: machineId is null ? null : "nas", MachineId: machineId);
    }

    [Fact]
    public void TheSwitchIsOffByDefault()
    {
        Assert.False(new ClaudeConfig().WaitForPhone);
        foreach (var name in new[] { "config.default.json", "config.default.linux.json", "config.default.macos.json" })
        {
            using var stream = typeof(ConfigStore).Assembly.GetManifestResourceStream(name);
            Assert.NotNull(stream);
            var claude = JsonDocument.Parse(stream, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }).RootElement.GetProperty("claude");
            Assert.False(claude.GetProperty("waitForPhone").GetBoolean());
        }
    }

    [Fact]
    public async Task WithTheSwitchOffAPromptMadeWhileThePhoneIsAwayIsLeftToTheTerminal()
    {
        Assert.Null(await ClaudeHook.HandleAsync(BashRequest, Config("\"waitForPhone\":false"), _store, Sessions(), default));
        Assert.Empty(_store.Snapshot());
        Assert.Contains("left to the computer", Assert.Single(_log.Lines));
    }

    [Fact]
    public async Task APromptMadeWhileThePhoneIsAwayWaitsAndThePhoneThatComesBackAnswersIt()
    {
        var ask = ClaudeHook.HandleAsync(BashRequest, Config("\"waitForPhone\":true"), _store, Sessions(), default);
        var card = await CardAsync();
        Assert.False(ask.IsCompleted);
        Assert.Equal("Run a command", card.Tool);
        Assert.Contains(_log.Lines, l => l.Contains("waits for the phone") && l.Contains("last seen"));

        PhoneBack(); // the phone's next poll gets the card from Snapshot()
        Assert.True(_store.Decide(card.Id, "allow"));
        var output = JsonSerializer.SerializeToElement(await ask);
        Assert.Equal("allow", output.GetProperty("hookSpecificOutput").GetProperty("decision").GetProperty("behavior").GetString());
    }

    [Fact]
    public async Task AQuestionMadeWhileThePhoneIsAwayWaitsForItsAnswer()
    {
        var question = Json("""
            {"session_id":"s","cwd":"/work/app","tool_name":"AskUserQuestion","tool_input":{"questions":[{"question":"Which framework?",
              "options":[{"label":"React"},{"label":"Vue"}]}]}}
            """);
        var ask = ClaudeHook.HandleAsync(question, Config("\"waitForPhone\":true,\"answerQuestions\":true"), _store, Sessions(), default);
        var card = await CardAsync();
        Assert.Equal("question", card.Kind);

        PhoneBack();
        Assert.True(_store.Decide(card.Id, "answer", "Vue"));
        var output = JsonSerializer.SerializeToElement(await ask);
        var answers = output.GetProperty("hookSpecificOutput").GetProperty("decision").GetProperty("updatedInput").GetProperty("answers");
        Assert.Equal("Vue", answers.GetProperty("Which framework?").GetString());
    }

    [Fact]
    public async Task AskOnThePhoneTurnedOffWhileTheCardWaitsDropsTheDecision()
    {
        var ask = ClaudeHook.HandleAsync(BashRequest, Config("\"waitForPhone\":true"), _store, Sessions(), default);
        var card = await CardAsync();
        // the same file, which the hook's ConfigStore reads again: Ask on the phone is now off
        var path = Path.Combine(_dir, "config.json");
        File.WriteAllText(path, "{\"claude\":{\"phoneApprovals\":false,\"onlyWhenAway\":false,\"timeoutSec\":30,\"waitForPhone\":true}}");
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(1));

        PhoneBack();
        Assert.True(_store.Decide(card.Id, "allow"));
        Assert.Null(await ask); // no output: Claude Code asks in the terminal
        Assert.Contains(_log.Lines, l => l.Contains("Ask on the phone was turned off while the card waited"));
    }

    [Fact]
    public async Task AWaitingCardEndsAtItsExpiryWithoutAPhone()
    {
        var ask = _store.AskAsync(Card(expiresIn: 300), default, waitForPhone: true);
        Assert.Single(_store.Snapshot());
        Assert.Null(await ask.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.Empty(_store.Snapshot());
    }

    [Fact]
    public async Task AnswerInTheTerminalStillWithdrawsAWaitingCard()
    {
        var ask = ClaudeHook.HandleAsync(BashRequest, Config("\"waitForPhone\":true"), _store, Sessions(), default);
        await CardAsync();
        var posted = Json("""{"hook_event_name":"PostToolUse","session_id":"s","tool_name":"Bash","tool_input":{"command":"npm test"}}""");
        Assert.Equal(1, ClaudeHook.Continued(posted, _store));
        Assert.Null(await ask.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.Empty(_store.Snapshot());
    }

    [Fact]
    public async Task ARemoteMachineStaysCappedWhileThePhoneIsAway()
    {
        using var cts = new CancellationTokenSource();
        var asks = Enumerable.Range(0, ApprovalStore.MaxPerMachine)
            .Select(_ => _store.AskAsync(Card(expiresIn: 60_000, machineId: "m1"), cts.Token, waitForPhone: true)).ToList();
        Assert.Equal(ApprovalStore.MaxPerMachine, _store.Snapshot().Count);
        Assert.Null(await _store.AskAsync(Card(expiresIn: 60_000, machineId: "m1"), cts.Token, waitForPhone: true));
        Assert.Equal(ApprovalStore.MaxPerMachine, _store.Snapshot().Count);
        cts.Cancel();
        await Task.WhenAll(asks);
    }

    [Fact]
    public async Task OtherAgentsAndTheReplyCardDoNotWait()
    {
        var cfg = Config("\"waitForPhone\":true,\"replyOnStop\":true");
        // Codex shares Claude Code's hook code but may wait for the hook's answer: no card without a phone
        Assert.Null(await CodexHook.HandleAsync(BashRequest, cfg, _store, Sessions(), default).WaitAsync(TimeSpan.FromSeconds(10)));
        // the reply card holds the end of Claude Code's turn, so it is not kept for a phone that is away either
        var stop = Json("""{"hook_event_name":"Stop","session_id":"s","cwd":"/work/app"}""");
        Assert.Null(await ClaudeHook.HandleStopAsync(stop, cfg, _store, Sessions(), default).WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.Empty(_store.Snapshot());
        Assert.False(ClaudeHook.WaitsForPhone(cfg, "Cursor"));
        Assert.False(ClaudeHook.WaitsForPhone(cfg, "WorkBuddy"));
        Assert.True(ClaudeHook.WaitsForPhone(cfg, "Claude Code"));
    }
}
