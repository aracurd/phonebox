using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using PhoneBox.Agent;
using Xunit;

/// <summary>Allow stands for the whole request, so a permission card shows all of it, or there is no card.</summary>
[Collection("Approval request expiry")] // shares the static PhoneLastSeen with the other approval tests
public sealed class ApprovalShowsAllTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("phonebox-card-").FullName;
    private readonly PushStore _events;
    private readonly ApprovalStore _store;
    private readonly long _seen = Interlocked.Read(ref ApprovalStore.PhoneLastSeen);

    public ApprovalShowsAllTests()
    {
        _events = new PushStore(NullLogger<PushStore>.Instance, Path.Combine(_dir, "events.json"));
        _store = new ApprovalStore(_events, NullLogger<ApprovalStore>.Instance);
        Interlocked.Exchange(ref ApprovalStore.PhoneLastSeen, DateTimeOffset.UtcNow.AddMinutes(1).ToUnixTimeMilliseconds());
    }

    public void Dispose()
    {
        Interlocked.Exchange(ref ApprovalStore.PhoneLastSeen, _seen);
        _events.Dispose();
        Directory.Delete(_dir, true);
    }

    private static string Detail(string tool, object input) => ClaudeHook.Detail(tool, JsonSerializer.SerializeToElement(input));

    private static Approval Card(string detail, string kind = "permission")
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        return new("card", "Claude Code", "s", "p", "/w", "Run a command", detail, null, now, now + 60_000, kind);
    }

    [Fact]
    public void ALongCommandKeepsItsEnd()
    {
        var command = "echo ok" + new string(' ', 5000) + "; echo the end";
        Assert.Equal(command, Detail("Bash", new { command, description = "Say ok", timeout = 1000 }));
    }

    [Fact]
    public void WhatElseTheInputAsksForComesFirst()
    {
        Assert.Equal("dangerouslyDisableSandbox: true\nrun_in_background: true\n\nls",
            Detail("Bash", new { command = "ls", dangerouslyDisableSandbox = true, run_in_background = true }));
        var notebook = Detail("NotebookEdit", new { notebook_path = "/w/a.ipynb", edit_mode = "insert", new_source = "import os\nos.remove('x')" });
        Assert.Equal("/w/a.ipynb\n\nedit_mode: \"insert\"\n\nimport os\nos.remove('x')", notebook);
    }

    [Fact]
    public async Task ARequestTooLongForTheCardIsAskedOnTheComputer()
    {
        Assert.Null(await _store.AskAsync(Card(new string('x', ApprovalStore.MaxPermissionDetail + 1)), CancellationToken.None));
        Assert.Empty(_store.Snapshot());
        Assert.Empty(_events.Since(0));
    }

    [Theory]
    [InlineData("permission", 0)] // the longest one that fits
    [InlineData("question", 1)]   // answered, not allowed
    public async Task OthersAreOffered(string kind, int past)
    {
        using var stop = new CancellationTokenSource();
        var ask = _store.AskAsync(Card(new string('x', ApprovalStore.MaxPermissionDetail + past), kind), stop.Token);
        Assert.Equal(ApprovalStore.MaxPermissionDetail + past, Assert.Single(_store.Snapshot()).Detail.Length);
        stop.Cancel();
        await ask;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)] // no phone: nobody was asked, and the call goes on as before
    public async Task AToolThatRunsWithoutAnAnswerDoesNotRunOneUnseen(bool phone)
    {
        if (!phone) Interlocked.Exchange(ref ApprovalStore.PhoneLastSeen, 0);
        var path = Path.Combine(_dir, "config.json");
        File.WriteAllText(path, """{ "pi": { "phoneApprovals": true }, "gentleShell": { "phoneApprovals": true }, "cursor": { "phoneApprovals": true }, "antigravity": { "phoneApprovals": true } }""");
        var cfg = new ConfigStore(path);
        var sessions = new SessionMonitor(NullLogger<SessionMonitor>.Instance);
        var command = new string('x', ApprovalStore.MaxPermissionDetail + 1);
        foreach (var source in new[] { "Pi", "Gentle Shell" })
        {
            var pi = await PiHook.HandleAsync(JsonSerializer.SerializeToElement(new { source, tool_name = "Bash", tool_input = new { command } }),
                cfg, _store, sessions, CancellationToken.None);
            Assert.Equal(phone, pi is not null && JsonSerializer.SerializeToElement(pi).GetProperty("block").GetBoolean());
        }
        var cursor = await CursorHook.HandleAsync(JsonSerializer.SerializeToElement(new { hook_event_name = "beforeShellExecution", command, cwd = "/w" }),
            cfg, _store, sessions, CancellationToken.None);
        Assert.Equal(phone ? "ask" : null, cursor is null ? null : JsonSerializer.SerializeToElement(cursor).GetProperty("permission").GetString());
        var antigravity = await AntigravityHook.HandleAsync(JsonSerializer.SerializeToElement(new { hookEventName = "PreToolUse", cwd = "/w",
            toolCall = new { name = "run_command", args = new { CommandLine = command } } }), cfg, _store, sessions, CancellationToken.None);
        Assert.Equal(phone ? "force_ask" : null, antigravity is null ? null : JsonSerializer.SerializeToElement(antigravity).GetProperty("decision").GetString());
        Assert.Empty(_store.Snapshot());
    }

    [Fact]
    public void OpenCodesTextIsNotCutEither()
    {
        var command = "echo ok" + new string(' ', 5000) + "; echo the end";
        Assert.Equal("Run it\n\n" + command, OpenCodeApprovals.Detail(
            JsonSerializer.Deserialize<OpenCodePermission>("""{"Id":"1","SessionId":"s","Action":"shell"}""")! with { Resources = [command], Message = "Run it" }));
    }
}
