using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using PhoneBox.Agent;
using Xunit;

/// <summary>
/// <c>GET /api/approvals/waiting</c> (#2169): a phone switched to another paired computer asks this one how many cards
/// wait here and for what, to offer a switch. It gets the count and, per card, the id, source, project, tool, kind,
/// machine and expiry only; it can't decide, withdraw or extend a card; and it never counts as the phone being here, so
/// with "Keep prompts waiting while the phone is away" off a new prompt is still left to the terminal. The real gate on
/// real loopback ports, as in <see cref="PhonePresenceGateTests"/>, in the same collection: the presence is shared.
/// </summary>
[Collection("Phone presence")]
public sealed class ApprovalWaitingListTests : IAsyncLifetime
{
    private const string UsbKey = "usb-key-0123456789abcdef0123456789abcdef";
    private const string WifiKey = "wifi-key-0123456789abcdef0123456789abcdef";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "pb-waiting-list-" + Guid.NewGuid());
    private readonly ConfigStore _store;
    private readonly PushStore _events;
    private readonly ApprovalStore _approvals;
    private readonly long _lastSeen = Interlocked.Read(ref ApprovalStore.PhoneLastSeen);
    private readonly string? _appVersion = UpdateService.AppVersion;
    private WebApplication? _app;
    private X509Certificate2? _cert;
    private HttpClient? _http;
    private int _local, _usbPort, _wifi;

    public ApprovalWaitingListTests()
    {
        Directory.CreateDirectory(_root);
        var config = Path.Combine(_root, "config.json");
        File.WriteAllText(config, "{\"lan\":{\"enabled\":true,\"token\":\"" + WifiKey + "\"},"
            + "\"claude\":{\"phoneApprovals\":true,\"onlyWhenAway\":false,\"timeoutSec\":30,\"waitForPhone\":false}}");
        _store = new ConfigStore(config);
        _events = new PushStore(NullLogger<PushStore>.Instance, Path.Combine(_root, "events.json"));
        _approvals = new ApprovalStore(_events, NullLogger<ApprovalStore>.Instance);
    }

    public async Task InitializeAsync()
    {
        _cert = Lan.Certificate(_root);
        for (var attempt = 0; ; attempt++)
        {
            (_local, _usbPort, _wifi) = (UsbLink.FreeLoopbackPort(), UsbLink.FreeLoopbackPort(), UsbLink.FreeLoopbackPort());
            if (_local == _usbPort || _local == _wifi || _usbPort == _wifi) continue;
            try { _app = await StartAsync(); break; }
            catch (IOException) when (attempt < 5) { /* another process took a port between picking and binding it */ }
        }
        var thumbprint = _cert.Thumbprint;
        _http = new HttpClient(new SocketsHttpHandler
        {
            UseProxy = false,
            SslOptions = { RemoteCertificateValidationCallback = (_, cert, _, _) => cert is not null && cert.GetCertHashString() == thumbprint },
        }) { Timeout = TimeSpan.FromSeconds(20) };
    }

    private async Task<WebApplication> StartAsync()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseKestrelHttpsConfiguration();
        builder.WebHost.ConfigureKestrel(k =>
        {
            k.Listen(IPAddress.Loopback, _local);
            k.Listen(IPAddress.Loopback, _usbPort, l => l.UseHttps(_cert!));
            k.Listen(IPAddress.Loopback, _wifi, l => l.UseHttps(_cert!));
        });
        builder.Services.AddSingleton(_approvals);
        var app = builder.Build();
        var usb = new UsbLink(_usbPort, "pin");
        usb.SetKey("serial1", UsbKey);
        var gate = new RequestGate(_local, [$"http://127.0.0.1:{_local}"], usb, _wifi, _store, _ => false, NullLogger.Instance);
        app.UseRouting();
        app.Use(gate.InvokeAsync);
        ApprovalApi.Map(app, gate);
        await app.StartAsync();
        return app;
    }

    public async Task DisposeAsync()
    {
        Interlocked.Exchange(ref ApprovalStore.PhoneLastSeen, _lastSeen);
        UpdateService.AppVersion = _appVersion;
        _http?.Dispose();
        if (_app is not null) { await _app.StopAsync(); await _app.DisposeAsync(); }
        _cert?.Dispose();
        _events.Dispose();
        try { Directory.Delete(_root, true); } catch (IOException) { }
    }

    private static void PhoneAway() =>
        Interlocked.Exchange(ref ApprovalStore.PhoneLastSeen, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - 60_000);

    private async Task<(HttpStatusCode Status, string Body)> Send(HttpMethod method, string via, string path)
    {
        var (url, key) = via switch
        {
            "local" => ($"http://127.0.0.1:{_local}", null),
            "usb" => ($"https://127.0.0.1:{_usbPort}", UsbKey),
            _ => ($"https://127.0.0.1:{_wifi}", WifiKey),
        };
        using var req = new HttpRequestMessage(method, url + path);
        if (key is not null) req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        req.Headers.Add("X-PhoneBox-App", "9.9.9");
        req.Headers.Add("X-PhoneBox-Device", "dev" + Guid.NewGuid().ToString("N")[..20]);
        req.Headers.Add("X-PhoneBox-Model", "Pixel 9");
        using var res = await _http!.SendAsync(req);
        return (res.StatusCode, await res.Content.ReadAsStringAsync());
    }

    private Task<(HttpStatusCode Status, string Body)> Poll(string via, string path = ApprovalApi.WaitingPath) =>
        Send(HttpMethod.Get, via, path);

    private static Approval Card(string id, string source = "Claude Code", string tool = "Run a command", string kind = "permission",
        string detail = "rm -rf build", string? machine = null, string project = "app", string? untitled = null,
        ApprovalOption[]? options = null)
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        return new Approval(id, source, "s", project, "/work/secret-folder/app", tool, detail, "a description", now, now + 60_000, kind,
            Options: options, Machine: machine, MachineId: machine is null ? null : "m-" + machine, UntitledProject: untitled);
    }

    [Theory]
    [InlineData("usb")]
    [InlineData("wifi")]
    public async Task ItGivesTheCountAndOnlyTheBannersFields(string via)
    {
        Interlocked.Exchange(ref ApprovalStore.PhoneLastSeen, long.MaxValue); // so the cards are made
        using var abort = new CancellationTokenSource();
        var asks = new[]
        {
            _approvals.AskAsync(Card("a1", machine: "nas"), abort.Token),
            _approvals.AskAsync(Card("a2", tool: "Claude has a question", kind: "question", detail: "Which framework?",
                options: [new ApprovalOption("React", "React", "the one with hooks")]), abort.Token),
        };
        PhoneAway();

        var (status, body) = await Poll(via);
        Assert.Equal(HttpStatusCode.OK, status);
        var root = JsonDocument.Parse(body).RootElement;
        Assert.Equal(new[] { "count", "items" }, root.EnumerateObject().Select(p => p.Name));
        Assert.Equal(2, root.GetProperty("count").GetInt32());
        var items = root.GetProperty("items").EnumerateArray().ToList();
        Assert.Equal(2, items.Count);
        foreach (var item in items)
            Assert.Equal(new[] { "id", "source", "project", "tool", "kind", "machine", "expiresAt" }, item.EnumerateObject().Select(p => p.Name));
        var remote = items.Single(i => i.GetProperty("id").GetString() == "a1");
        Assert.Equal("Claude Code", remote.GetProperty("source").GetString());
        Assert.Equal("app", remote.GetProperty("project").GetString());
        Assert.Equal("Run a command", remote.GetProperty("tool").GetString());
        Assert.Equal("permission", remote.GetProperty("kind").GetString());
        Assert.Equal("nas", remote.GetProperty("machine").GetString());
        Assert.True(remote.GetProperty("expiresAt").GetInt64() > DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        var question = items.Single(i => i.GetProperty("id").GetString() == "a2");
        Assert.Equal("question", question.GetProperty("kind").GetString());
        Assert.Equal(JsonValueKind.Null, question.GetProperty("machine").ValueKind);
        // no tool input, command, question, choice, description or folder path
        foreach (var text in new[] { "rm -rf", "Which framework", "React", "hooks", "a description", "secret-folder", "m-nas" })
            Assert.DoesNotContain(text, body);

        abort.Cancel();
        await Task.WhenAll(asks);
    }

    [Fact]
    public void ThePhonesBannerSwitchIsOffByDefaultAndReachesThePhone()
    {
        Assert.False(new DisplayConfig().OtherPcsAsking);
        foreach (var name in new[] { "config.default.json", "config.default.linux.json", "config.default.macos.json" })
        {
            using var stream = typeof(ConfigStore).Assembly.GetManifestResourceStream(name);
            Assert.NotNull(stream);
            var display = JsonDocument.Parse(stream, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }).RootElement.GetProperty("display");
            Assert.False(display.GetProperty("otherPcsAsking").GetBoolean());
        }
        var on = new AgentConfig { Display = new DisplayConfig { OtherPcsAsking = true } };
        Assert.True(JsonSerializer.SerializeToElement(on.ToPublic(), ConfigStore.WriteOpts).GetProperty("display").GetProperty("otherPcsAsking").GetBoolean());
    }

    [Fact]
    public void AChatTitleOrAQuestionAsTheTitleIsNotSent()
    {
        var cards = new[]
        {
            Card("w1", source: "WorkBuddy", tool: "WorkBuddy has a question", kind: "question", project: "Plan my trip to Rome", untitled: "trips"),
            Card("o1", source: "OpenCode", tool: "Which database should I use?", kind: "question"),
            Card("o2", source: "OpenCode", tool: "Edit a file"),
            Card("c1", project: "Plan my trip to Rome") with { Cwd = "/work/trips" }, // a named Claude Code session
            Card("c2", project: "Fix the login bug") with { Cwd = @"C:\work\shop\" }, // from a Windows machine
            Card("v1", source: "Mistral Vibe", tool: "Vibe has a question", project: "") with { Cwd = "" },
            Card("c3", project: "Tidy the invoices") with { Cwd = "/" }, // a named session at the root: no folder to name
            Card("c4", project: "Draft the release notes") with { Cwd = "" },
            Card("m1", source: "Codex", project: "api") with { Cwd = "" }, // another source keeps the project it gave
            Card("c5", project: "Sort the photos") with { Cwd = @"C:\" }, // a Windows drive root: no folder either
            Card("c6", project: "Plan the move") with { Cwd = "/work/C:" }, // a folder named C: is a folder
        };
        var body = JsonSerializer.Serialize(ApprovalApi.Waiting(cards));
        Assert.DoesNotContain("Rome", body);
        Assert.DoesNotContain("database", body);
        var items = JsonDocument.Parse(body).RootElement.GetProperty("items").EnumerateArray().ToList();
        Assert.Equal("trips", items[0].GetProperty("project").GetString());
        Assert.Equal("OpenCode has a question", items[1].GetProperty("tool").GetString());
        Assert.Equal("Edit a file", items[2].GetProperty("tool").GetString()); // a permission card keeps its tool
        Assert.Equal("trips", items[3].GetProperty("project").GetString());
        Assert.Equal("shop", items[4].GetProperty("project").GetString());
        Assert.Equal("", items[5].GetProperty("project").GetString());
        Assert.DoesNotContain("login", body);
        Assert.Equal("", items[6].GetProperty("project").GetString());
        Assert.Equal("", items[7].GetProperty("project").GetString());
        Assert.DoesNotContain("invoices", body);
        Assert.DoesNotContain("release notes", body);
        Assert.Equal("api", items[8].GetProperty("project").GetString());
        Assert.Equal("", items[9].GetProperty("project").GetString());
        Assert.DoesNotContain("photos", body);
        Assert.Equal("C:", items[10].GetProperty("project").GetString());
    }

    [Theory]
    [InlineData("usb")]
    [InlineData("wifi")]
    public async Task ItCannotDecideWithdrawOrExtendACard(string via)
    {
        Interlocked.Exchange(ref ApprovalStore.PhoneLastSeen, long.MaxValue);
        using var abort = new CancellationTokenSource();
        var pending = _approvals.AskAsync(Card("c1"), abort.Token);
        var before = Assert.Single(_approvals.Snapshot());
        PhoneAway();

        for (var i = 0; i < 3; i++) Assert.Equal(HttpStatusCode.OK, (await Poll(via)).Status);
        Assert.Equal(HttpStatusCode.OK, (await Poll(via, ApprovalApi.WaitingPath + "?id=c1&decision=allow")).Status);
        // nothing else is mapped on the path: a POST is the decision route's, for a card named "waiting", which there isn't
        Assert.Equal(HttpStatusCode.NotFound, (await Send(HttpMethod.Post, via, ApprovalApi.WaitingPath + "?decision=allow")).Status);
        foreach (var method in new[] { HttpMethod.Delete, HttpMethod.Put, HttpMethod.Patch })
            Assert.NotEqual(HttpStatusCode.OK, (await Send(method, via, ApprovalApi.WaitingPath)).Status);

        Assert.False(pending.IsCompleted);
        var after = Assert.Single(_approvals.Snapshot());
        Assert.Equal(before, after); // same card, same expiry
        abort.Cancel();
        Assert.Null(await pending);
    }

    [Theory]
    [InlineData("usb", "/api/approvals/waiting")]
    [InlineData("wifi", "/api/approvals/waiting")]
    [InlineData("wifi", "/API/Approvals/Waiting/")]
    public async Task PollingItIsNotThePhoneBeingHereSoANewPromptStillGetsNoCard(string via, string path)
    {
        PhoneAway();
        for (var i = 0; i < 3; i++) Assert.Equal(HttpStatusCode.OK, (await Poll(via, path)).Status);
        Assert.False(ApprovalStore.PhoneConnected);

        // "Keep prompts waiting while the phone is away" is off: the prompt goes to the terminal, with no card
        var request = JsonDocument.Parse("""{"session_id":"s","cwd":"/work/app","tool_name":"Bash","tool_input":{"command":"npm test"}}""").RootElement;
        Assert.Null(await ClaudeHook.HandleAsync(request, _store, _approvals, new SessionMonitor(NullLogger<SessionMonitor>.Instance), default)
            .WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.Empty(_approvals.Snapshot());
        Assert.Equal(0, JsonDocument.Parse((await Poll(via)).Body).RootElement.GetProperty("count").GetInt32());
    }

    [Fact]
    public async Task AnyOtherRequestFromThePhoneStillSaysItIsHere()
    {
        PhoneAway();
        // the card list itself is not mapped here, so the gate's 404 is enough: it ran, and it marked the phone present
        await Poll("wifi", "/api/approvals");
        Assert.True(ApprovalStore.PhoneConnected);
    }

    [Fact]
    public async Task TheLocalPortNeedsNoPhoneAndSaysNothingAboutOne()
    {
        PhoneAway();
        var (status, body) = await Poll("local");
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(0, JsonDocument.Parse(body).RootElement.GetProperty("count").GetInt32());
        Assert.False(ApprovalStore.PhoneConnected);
    }
}
