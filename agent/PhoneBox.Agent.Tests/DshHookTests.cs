using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using PhoneBox.Agent;
using Xunit;

namespace PhoneBox.Agent.Tests;

// PhoneLastSeen is process-wide: the no-phone case changes it, so this class must not run beside the tests that read it.
[Collection("Approval request expiry")]
public sealed class DshHookTests
{
    private static JsonElement Json(string text) => JsonDocument.Parse(text).RootElement.Clone();

    private sealed class Fixture : IDisposable
    {
        public ConfigStore Cfg { get; }
        public ApprovalStore Approvals { get; }
        public SessionMonitor Sessions { get; }
        public string Dir { get; }
        private readonly PushStore _push;
        private readonly long _seen = Interlocked.Read(ref ApprovalStore.PhoneLastSeen);

        public Fixture(bool phoneApprovals, int? dshTimeoutSec = null, bool dshOnlyWhenAway = false)
        {
            Dir = Path.Combine(Path.GetTempPath(), "phonebox-dsh-hook-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Dir);
            var cfgPath = Path.Combine(Dir, "config.json");
            // DSH must work with Claude's own approval switch OFF — it has its own settings, and they never fall back to
            // Claude Code's: Claude's 30 seconds and OnlyWhenAway are deliberately different from the DSH values here.
            var dsh = "{\"phoneApprovals\":" + phoneApprovals.ToString().ToLowerInvariant()
                + (dshTimeoutSec is { } t ? ",\"timeoutSec\":" + t : "")
                + (dshOnlyWhenAway ? ",\"onlyWhenAway\":true" : "") + "}";
            File.WriteAllText(cfgPath, "{\"dsh\":" + dsh + ",\"claude\":{\"phoneApprovals\":false,\"timeoutSec\":30,\"onlyWhenAway\":false}}");
            Cfg = new ConfigStore(cfgPath);
            _push = new PushStore(NullLogger<PushStore>.Instance, Path.Combine(Dir, "push.json"));
            Approvals = new ApprovalStore(_push, NullLogger<ApprovalStore>.Instance);
            Sessions = new SessionMonitor(NullLogger<SessionMonitor>.Instance);
            if (phoneApprovals) Interlocked.Exchange(ref ApprovalStore.PhoneLastSeen, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        }
        public void Dispose() { Interlocked.Exchange(ref ApprovalStore.PhoneLastSeen, _seen); _push.Dispose(); if (Directory.Exists(Dir)) Directory.Delete(Dir, true); }
    }
    private static Fixture Setup(bool phoneApprovals = true, int? dshTimeoutSec = null)
        => new(phoneApprovals, dshTimeoutSec);

    private const string Request = """
        {"hook_event_name":"PermissionRequest","session_id":"dsh-sess-1","cwd":"/work/dsh",
         "tool_name":"Bash","tool_input":{"command":"npm test"}}
        """;

    [Fact]
    public async Task PermissionRequestIsShownAsDshAndReturnsAllow()
    {
        using var f = Setup();
        var pending = DshHook.HandleAsync(Json(Request), f.Cfg, f.Approvals, f.Sessions, CancellationToken.None);
        var approval = Assert.Single(f.Approvals.Snapshot());
        Assert.Equal("DSH", approval.Source);
        Assert.Equal("dsh", approval.Project);
        Assert.Equal("Run a command", approval.Tool);
        Assert.Equal("npm test", approval.Detail);
        Assert.True(approval.HighRisk);
        Assert.True(f.Approvals.Decide(approval.Id, "allow"));

        var output = JsonSerializer.Serialize(await pending);
        Assert.Contains("PermissionRequest", output);
        Assert.Contains("\"behavior\":\"allow\"", output);
    }

    /// <summary>
    /// DSH's card cannot show a command, so every DSH card is high risk — even when the tool name is one the Claude Code
    /// list treats as safe. The detail line stays empty: the seam carries no arguments, and the description is the
    /// reason shown on its own line.
    /// </summary>
    [Fact]
    public async Task ADshCardIsHighRiskEvenForASafeLookingTool()
    {
        using var f = Setup();
        var request = """{"hook_event_name":"PermissionRequest","session_id":"dsh-sess-1","cwd":"/work/dsh","tool_name":"Read","tool_input":{"description":"read the config"}}""";
        var pending = DshHook.HandleAsync(Json(request), f.Cfg, f.Approvals, f.Sessions, CancellationToken.None);
        var approval = Assert.Single(f.Approvals.Snapshot());
        Assert.True(approval.HighRisk);
        Assert.Equal("", approval.Detail);
        Assert.True(f.Approvals.Decide(approval.Id, "deny"));
        await pending;
    }

    /// <summary>
    /// DSH's card id comes from outside the agent, so a second card with an id that is already waiting is refused
    /// instead of taking that card's place (which would leave the first request unanswerable).
    /// </summary>
    [Fact]
    public async Task ASecondCardWithTheSameIdIsRefused()
    {
        using var f = Setup();
        var request = """{"hook_event_name":"PermissionRequest","approval_id":"ap-same","session_id":"dsh-sess-1","cwd":"/work/dsh","tool_name":"Bash","tool_input":{"command":"npm test"}}""";
        var first = DshHook.HandleAsync(Json(request), f.Cfg, f.Approvals, f.Sessions, CancellationToken.None);
        var second = await DshHook.HandleAsync(Json(request), f.Cfg, f.Approvals, f.Sessions, CancellationToken.None);
        Assert.Null(second);
        var approval = Assert.Single(f.Approvals.Snapshot());
        Assert.Equal("ap-same", approval.Id);
        Assert.True(f.Approvals.Decide(approval.Id, "deny"));
        await first;
    }

    [Fact]
    public async Task DenyReturnsPhoneBoxDenialMessage()
    {
        using var f = Setup();
        var pending = DshHook.HandleAsync(Json(Request), f.Cfg, f.Approvals, f.Sessions, CancellationToken.None);
        var approval = Assert.Single(f.Approvals.Snapshot());
        Assert.True(f.Approvals.Decide(approval.Id, "deny"));
        var output = JsonSerializer.Serialize(await pending);
        Assert.Contains("\"behavior\":\"deny\"", output);
        Assert.Contains("Denied from the PhoneBox panel.", output);
    }

    [Fact]
    public async Task NoPhoneReturnsNull()
    {
        using var f = Setup();
        Interlocked.Exchange(ref ApprovalStore.PhoneLastSeen, 0);
        var output = await DshHook.HandleAsync(Json(Request), f.Cfg, f.Approvals, f.Sessions, CancellationToken.None);
        Assert.Null(output);
        Assert.Empty(f.Approvals.Snapshot());
    }

    /// <summary>
    /// An array is not a permission request, so it is refused before a card exists. (An empty object is not malformed:
    /// it becomes a card for "a tool" and waits for the phone, so it must not be used to test the rejection path.)
    /// </summary>
    [Fact]
    public async Task MalformedJsonReturnsNull()
    {
        using var f = Setup();
        var output = await DshHook.HandleAsync(Json("[]"), f.Cfg, f.Approvals, f.Sessions, CancellationToken.None);
        Assert.Null(output);
        Assert.Empty(f.Approvals.Snapshot());
    }

    [Fact]
    public void DshPhoneApprovalsOffIsHonoredByConfig()
    {
        using var f = Setup(phoneApprovals: false);
        Assert.False(f.Cfg.Get().Dsh.PhoneApprovals);
    }

    [Fact]
    public async Task SuppliedApprovalIdIsUsedAndCanBeWithdrawn()
    {
        using var f = Setup();
        var input = Json("""
            {"hook_event_name":"PermissionRequest","approval_id":"bridge-card-123","session_id":"s",
             "cwd":"/work/dsh","tool_name":"Bash","tool_input":{"command":"echo hi"}}
            """);
        var pending = DshHook.HandleAsync(input, f.Cfg, f.Approvals, f.Sessions, CancellationToken.None);
        var approval = Assert.Single(f.Approvals.Snapshot());
        Assert.Equal("bridge-card-123", approval.Id);
        // A second surface won: withdraw the phone card by its exact id; the hook ends with no decision.
        Assert.True(f.Approvals.WithdrawById("bridge-card-123"));
        Assert.Empty(f.Approvals.Snapshot());
        Assert.Null(await pending);
    }

    [Fact]
    public async Task WithdrawByIdIsIdempotentAndLeavesOtherCards()
    {
        using var f = Setup();
        var pending = DshHook.HandleAsync(Json(Request), f.Cfg, f.Approvals, f.Sessions, CancellationToken.None);
        var a = Assert.Single(f.Approvals.Snapshot());
        Assert.True(f.Approvals.WithdrawById(a.Id));
        Assert.False(f.Approvals.WithdrawById(a.Id)); // already gone
        Assert.Null(await pending);
    }

    [Fact]
    public async Task DescriptionOnlyInputShowsNoJsonOnTheCard()
    {
        using var f = Setup();
        // DSH has no tool arguments: the plugin sends the reason as tool_input.description, which the card shows on its
        // own line. The detail line must stay empty instead of repeating it as {"description": "…"}.
        var input = Json("""
            {"hook_event_name":"PermissionRequest","session_id":"s","cwd":"/work/dsh","tool_name":"pwsh",
             "tool_input":{"description":"escalate sandbox to danger-full-access: a probe needs it"}}
            """);
        var pending = DshHook.HandleAsync(input, f.Cfg, f.Approvals, f.Sessions, CancellationToken.None);
        var card = Assert.Single(f.Approvals.Snapshot());
        Assert.Equal("", card.Detail);
        Assert.Equal("escalate sandbox to danger-full-access: a probe needs it", card.Description);
        Assert.True(f.Approvals.Decide(card.Id, "allow"));
        Assert.NotNull(await pending);
    }

    [Theory]
    [InlineData("""{"hook_event_name":"PermissionRequest","session_id":"s","cwd":"/work/dsh","tool_name":"Read"}""")]
    [InlineData("""{"hook_event_name":"PermissionRequest","session_id":"s","cwd":"/work/dsh","tool_name":"Read","tool_input":{}}""")]
    public async Task MissingToolInputStillShowsCardWithEmptyDetail(string request)
    {
        using var f = Setup();
        var pending = DshHook.HandleAsync(Json(request), f.Cfg, f.Approvals, f.Sessions, CancellationToken.None);
        var card = Assert.Single(f.Approvals.Snapshot());
        Assert.Equal("", card.Detail);
        Assert.True(card.HighRisk);
        Assert.True(f.Approvals.Decide(card.Id, "deny"));
        Assert.NotNull(await pending);
    }

    [Fact]
    public async Task SwitchOffWhileCardWaitsDropsTheAnswer()
    {
        using var f = Setup();
        var pending = DshHook.HandleAsync(Json(Request), f.Cfg, f.Approvals, f.Sessions, CancellationToken.None);
        var card = Assert.Single(f.Approvals.Snapshot());
        f.Cfg.Get().Dsh.PhoneApprovals = false;
        Assert.True(f.Approvals.Decide(card.Id, "allow"));
        Assert.Null(await pending);
    }

    [Fact]
    public async Task SwitchOffAtRequestReturnsEmptyWithoutCard()
    {
        using var f = Setup(phoneApprovals: false);
        var output = await DshHook.HandleAsync(Json(Request), f.Cfg, f.Approvals, f.Sessions, CancellationToken.None);
        Assert.Null(output);
        Assert.Empty(f.Approvals.Snapshot());
    }

    [Fact]
    public async Task CardTimesOutWithoutDecision()
    {
        using var f = Setup(dshTimeoutSec: 10);
        var pending = DshHook.HandleAsync(Json(Request), f.Cfg, f.Approvals, f.Sessions, CancellationToken.None);
        var card = Assert.Single(f.Approvals.Snapshot());
        Assert.Null(await pending.WaitAsync(TimeSpan.FromSeconds(15)));
        Assert.False(f.Approvals.Decide(card.Id, "allow"));
        Assert.Empty(f.Approvals.Snapshot());
    }

    [Fact]
    public async Task CardExpiryComesFromTheDshTimeoutNotFromClaudes()
    {
        using var f = Setup(dshTimeoutSec: 45);
        var pending = DshHook.HandleAsync(Json(Request), f.Cfg, f.Approvals, f.Sessions, CancellationToken.None);
        var approval = Assert.Single(f.Approvals.Snapshot());
        // Claude's own timeout is 30 in this fixture, so a card that borrowed it would live 30 s.
        Assert.Equal(45_000, approval.ExpiresAt - approval.CreatedAt);
        Assert.True(f.Approvals.Decide(approval.Id, "allow"));
        Assert.NotNull(await pending);
    }

    [Fact]
    public void DshTimeoutIsClampedWithoutTouchingClaudes()
    {
        var dir = Path.Combine(Path.GetTempPath(), "phonebox-dsh-config-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, "config.json");
            File.WriteAllText(path, """{"dsh":{"timeoutSec":5},"claude":{"timeoutSec":30}}""");
            Assert.Equal(10, new ConfigStore(path).Get().Dsh.TimeoutSec);
            File.WriteAllText(path, """{"dsh":{"timeoutSec":99999},"claude":{"timeoutSec":30}}""");
            var cfg = new ConfigStore(path).Get();
            Assert.Equal(3600, cfg.Dsh.TimeoutSec);
            Assert.Equal(30, cfg.Claude.TimeoutSec);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void DshOnlyWhenAwayIsItsOwnSetting()
    {
        var dir = Path.Combine(Path.GetTempPath(), "phonebox-dsh-config-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, "config.json");
            File.WriteAllText(path, """{"dsh":{"onlyWhenAway":true},"claude":{"onlyWhenAway":false}}""");
            var cfg = new ConfigStore(path).Get();
            Assert.True(cfg.Dsh.OnlyWhenAway);
            Assert.False(cfg.Claude.OnlyWhenAway);
        }
        finally { Directory.Delete(dir, true); }
    }
}
