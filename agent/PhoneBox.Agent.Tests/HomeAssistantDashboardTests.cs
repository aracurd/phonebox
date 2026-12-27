using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using PhoneBox.Agent;
using Xunit;

/// <summary>
/// ListDashboardsAsync over a fake Home Assistant WebSocket API: the auth exchange, the dashboard list, the views of
/// each dashboard (including one made by a strategy, which has no views of its own), the close, and the error paths.
/// </summary>
public sealed class HomeAssistantDashboardTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "pb-ha-dash-" + Guid.NewGuid().ToString("N"));
    private readonly ConfigStore _store;

    public HomeAssistantDashboardTests()
    {
        Directory.CreateDirectory(_dir);
        var path = Path.Combine(_dir, "config.json");
        File.WriteAllText(path, "{}");
        _store = new ConfigStore(path);
    }

    private void Configure(string url, string token = "secret") =>
        Assert.Null(_store.Save(JsonSerializer.Serialize(new { homeAssistant = new { url, token } })));

    private HomeAssistant Client(ListLogger<HomeAssistant> log) => new(_store, log);

    private static JsonElement AsJson(object value) =>
        JsonDocument.Parse(JsonSerializer.Serialize(value)).RootElement.Clone();

    [Fact]
    public async Task WithoutASavedUrlOrTokenItIsNotConfiguredAndOpensNoSocket()
    {
        await using var server = new FakeHaSocket((_, _) => Task.CompletedTask);
        Configure(server.HttpUrl, token: "");
        var result = AsJson(await Client(new ListLogger<HomeAssistant>()).ListDashboardsAsync());

        Assert.False(result.GetProperty("configured").GetBoolean());
        Assert.Equal("Set up Home Assistant in Settings › General", result.GetProperty("error").GetString());
        Assert.Empty(result.GetProperty("views").EnumerateArray());
        Assert.Equal(0, server.Connections);
    }

    [Theory]
    [InlineData("ftp://home.local:21")]
    [InlineData("not a url")]
    public async Task AUrlThatIsNotHttpIsNotConfigured(string url)
    {
        Configure(url);
        var result = AsJson(await Client(new ListLogger<HomeAssistant>()).ListDashboardsAsync());

        Assert.False(result.GetProperty("configured").GetBoolean());
        Assert.Empty(result.GetProperty("views").EnumerateArray());
    }

    [Fact]
    public async Task ARejectedTokenIsReportedWithTheAddressThePhoneWouldUse()
    {
        await using var server = new FakeHaSocket(async (ws, _) =>
        {
            Assert.Equal("auth", (await Receive(ws)).GetProperty("type").GetString());
            await Send(ws, """{"type":"auth_invalid","message":"no"}""");
        });
        Configure(server.HttpUrl);
        var result = AsJson(await Client(new ListLogger<HomeAssistant>()).ListDashboardsAsync());

        Assert.True(result.GetProperty("configured").GetBoolean());
        Assert.Equal("The token was rejected", result.GetProperty("error").GetString());
        Assert.Equal(server.HttpUrl, result.GetProperty("phoneUrl").GetString());
        Assert.Empty(result.GetProperty("views").EnumerateArray());
    }

    [Fact]
    public async Task ItListsEveryDashboardWithItsViewsAndFallsBackToTheRootForAStrategyDashboard()
    {
        await using var server = new FakeHaSocket(async (ws, _) =>
        {
            var auth = await Receive(ws);
            Assert.Equal("secret", auth.GetProperty("access_token").GetString());
            await Send(ws, """{"type":"auth_ok","ha_version":"2026.1"}""");

            var list = await Receive(ws);
            Assert.Equal("lovelace/dashboards/list", list.GetProperty("type").GetString());
            await Reply(ws, list, """
                [{"url_path":"lovelace","title":"My Home"},
                 {"url_path":"studio","title":"Studio"},
                 {"url_path":"energy"}]
                """);

            var overview = await Receive(ws);
            Assert.Equal("lovelace/config", overview.GetProperty("type").GetString());
            Assert.False(overview.TryGetProperty("url_path", out JsonElement _));    // the default dashboard has none
            await Reply(ws, overview, """
                {"views":[{"title":"Lights","path":"lights"},{"title":"Climate"},{}]}
                """);

            var studio = await Receive(ws);
            Assert.Equal("studio", studio.GetProperty("url_path").GetString());
            await Reply(ws, studio, """{"views":[{"path":"desk","title":"Desk"}]}""");

            var energy = await Receive(ws);
            Assert.Equal("energy", energy.GetProperty("url_path").GetString());
            await Reply(ws, energy, error: (code: "config_not_found", message: "not found"));
        });
        Configure(server.HttpUrl);

        var result = AsJson(await Client(new ListLogger<HomeAssistant>()).ListDashboardsAsync());
        Assert.True(result.GetProperty("configured").GetBoolean());
        Assert.Equal(JsonValueKind.Null, result.GetProperty("error").ValueKind);

        var views = result.GetProperty("views").EnumerateArray()
            .Select(v => (Path: v.GetProperty("path").GetString(), Name: v.GetProperty("name").GetString())).ToArray();
        Assert.Equal(
        [
            ("lovelace/lights", "My Home › Lights"),
            ("lovelace/1", "My Home › Climate"),      // no path: its place in the list
            ("lovelace/2", "My Home › 2"),            // no title: the key
            ("studio/desk", "Studio › Desk"),
            ("energy", "energy"),                    // a strategy dashboard: no views of its own, the root is listed
        ], views);
        // a config_not_found dashboard is not a problem; the client closed the socket politely
        if (server.CloseStatus != WebSocketCloseStatus.NormalClosure) Assert.Fail($"the client did not close politely: {server.CloseStatus}");
    }

    [Fact]
    public async Task ARefusedDashboardListAndReadAreReportedButTheViewsItCouldReadAreKept()
    {
        await using var server = new FakeHaSocket(async (ws, _) =>
        {
            await Receive(ws);                                           // auth
            await Send(ws, """{"type":"auth_ok"}""");
            await Reply(ws, await Receive(ws), error: (code: "unauthorized", message: "admin only"));
            await Reply(ws, await Receive(ws), error: (code: "unknown_error", message: "boom"));
        });
        Configure(server.HttpUrl);
        var result = AsJson(await Client(new ListLogger<HomeAssistant>()).ListDashboardsAsync());

        // the first problem is kept, and the default dashboard is still listed
        Assert.Equal("Home Assistant did not list its dashboards: admin only", result.GetProperty("error").GetString());
        var only = Assert.Single(result.GetProperty("views").EnumerateArray());
        Assert.Equal("lovelace", only.GetProperty("path").GetString());
        Assert.Equal("Overview", only.GetProperty("name").GetString());
    }

    [Fact]
    public async Task MessagesForAnotherCommandAreSkippedUntilTheAnswerArrives()
    {
        await using var server = new FakeHaSocket(async (ws, _) =>
        {
            await Receive(ws);                                           // auth
            await Send(ws, """{"type":"auth_ok"}""");

            var list = await Receive(ws);
            await Send(ws, """{"type":"event","event":{"x":1}}""");       // no id
            await Send(ws, """{"id":"nope","success":true}""");           // an id that is not a number
            await Send(ws, """{"id":9999,"success":true}""");             // another command's answer
            await Reply(ws, list, "[]");

            var config = await Receive(ws);
            // a failure without a code or a message gets the defaults
            await Send(ws, "{\"id\":" + config.GetProperty("id").GetInt32() + ",\"success\":false}");
        });
        Configure(server.HttpUrl);
        var result = AsJson(await Client(new ListLogger<HomeAssistant>()).ListDashboardsAsync());

        Assert.Equal("Home Assistant did not give the views of Overview: no reason given",
            result.GetProperty("error").GetString());
        var only = Assert.Single(result.GetProperty("views").EnumerateArray());
        Assert.Equal("lovelace", only.GetProperty("path").GetString());
    }

    [Fact]
    public async Task AConnectionClosedByHomeAssistantIsReported()
    {
        await using var server = new FakeHaSocket(async (ws, _) =>
            await ws.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "bye", CancellationToken.None));
        Configure(server.HttpUrl);
        var result = AsJson(await Client(new ListLogger<HomeAssistant>()).ListDashboardsAsync());

        Assert.True(result.GetProperty("configured").GetBoolean());
        Assert.Equal("Home Assistant closed the connection", result.GetProperty("error").GetString());
        Assert.Empty(result.GetProperty("views").EnumerateArray());
    }

    [Fact]
    public async Task AServerThatIsNotThereIsReportedAndLogged()
    {
        var port = TestPorts.Reserve(); // nobody listens on it
        Configure($"http://127.0.0.1:{port}");
        var log = new ListLogger<HomeAssistant>();
        var result = AsJson(await Client(log).ListDashboardsAsync());

        Assert.True(result.GetProperty("configured").GetBoolean());
        Assert.False(string.IsNullOrEmpty(result.GetProperty("error").GetString()));
        Assert.Contains(log.Lines, l => l.Contains("Home Assistant dashboards", StringComparison.Ordinal));
        Assert.Empty(result.GetProperty("views").EnumerateArray());
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    // --- the WebSocket protocol, shared with the fake -------------------------------------------------

    private static async Task<JsonElement> Receive(WebSocket ws)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[8192];
        WebSocketReceiveResult r;
        do
        {
            r = await ws.ReceiveAsync(chunk, CancellationToken.None);
            buffer.Write(chunk, 0, r.Count);
        } while (!r.EndOfMessage);
        return JsonDocument.Parse(buffer.ToArray()).RootElement.Clone();
    }

    private static Task Send(WebSocket ws, string json) =>
        ws.SendAsync(Encoding.UTF8.GetBytes(json), WebSocketMessageType.Text, true, CancellationToken.None);

    private static Task Reply(WebSocket ws, JsonElement command, string? result = null,
        (string code, string message)? error = null)
    {
        var id = command.GetProperty("id").GetInt32();
        var json = error is { } e
            ? "{\"id\":" + id + ",\"type\":\"result\",\"success\":false,\"error\":{\"code\":\"" + e.code
              + "\",\"message\":\"" + e.message + "\"}}"
            : "{\"id\":" + id + ",\"type\":\"result\",\"success\":true,\"result\":" + (result ?? "null") + "}";
        return Send(ws, json);
    }

    /// <summary>
    /// A Home Assistant WebSocket endpoint on Kestrel: answers auth_required itself, then hands the socket to the test.
    /// An assertion the test makes inside the handler fails the test, not the connection.
    /// </summary>
    private sealed class FakeHaSocket : IAsyncDisposable
    {
        private readonly WebApplication _app;
        private readonly Task _run;
        private Exception? _failure;
        private int _connections;

        public FakeHaSocket(Func<WebSocket, CancellationToken, Task> talk)
        {
            var builder = WebApplication.CreateBuilder();
            builder.Logging.ClearProviders();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            _app = builder.Build();
            _app.UseWebSockets();
            _app.Run(async ctx =>
            {
                if (ctx.Request.Path != "/api/websocket" || !ctx.WebSockets.IsWebSocketRequest)
                {
                    ctx.Response.StatusCode = 404;
                    return;
                }
                Interlocked.Increment(ref _connections);
                using var ws = await ctx.WebSockets.AcceptWebSocketAsync(new WebSocketAcceptContext { DangerousEnableCompression = false });
                try
                {
                    await Send(ws, """{"type":"auth_required","ha_version":"2026.1"}""");
                    await talk(ws, ctx.RequestAborted);
                    // the client's close: read it so CloseStatus is recorded (a client that just drops the socket after
                    // an error sends none, which is not a failure of the fake)
                    while (true)
                    {
                        var r = await ws.ReceiveAsync(new byte[8192], CancellationToken.None);
                        if (r.MessageType != WebSocketMessageType.Close) continue;
                        CloseStatus = r.CloseStatus ?? WebSocketCloseStatus.Empty;
                        break;
                    }
                    await ws.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, CancellationToken.None);
                }
                catch (WebSocketException) { /* the client went away */ }
                catch (Exception ex) { _failure ??= ex; }
            });
            _run = _app.StartAsync();
            _run.GetAwaiter().GetResult();
        }

        public string HttpUrl => _app.Urls.First().TrimEnd('/');
        public int Connections => Volatile.Read(ref _connections);
        public WebSocketCloseStatus? CloseStatus { get; private set; }

        public async ValueTask DisposeAsync()
        {
            using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(5));            await _app.StopAsync(stop.Token);
            await _app.DisposeAsync();
            if (_failure is not null) throw new Xunit.Sdk.XunitException("the fake failed: " + _failure);
        }
    }
}
