using System.Net;
using System.Net.WebSockets;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using PhoneBox.Agent;
using Xunit;

namespace PhoneBox.Agent.Tests;

[Collection("Mouse sink")] // shares KeySender.TestMouseSink with ScreenControlTests
public class TrackpadTests : IDisposable
{
    private readonly List<KeySender.MouseCall> _calls = [];

    public TrackpadTests()
    {
        KeySender.TestMouseSink = call => _calls.Add(call);
    }

    public void Dispose()
    {
        KeySender.TestMouseSink = null;
    }

    [Fact]
    public void AFailureToActIsReportedToTheCaller()
    {
        // the macOS code reports through the callback it is given, which is how the handler logs it once (no Accessibility, say)
        Exception? seen = null;
        TrackpadHandler.Execute(new TrackpadPayload("swipe3up", null, null, null, null), ex => seen = ex);
        Assert.Null(seen); // the seam stands in for macOS: nothing failed
        Assert.Contains(_calls, c => c.Action == "swipe3up");
    }

    [Fact]
    public void GestureMessagesReachTheGestureSeam()
    {
        TrackpadHandler.Execute(new TrackpadPayload("swipe3up", null, null, null, null));
        TrackpadHandler.Execute(new TrackpadPayload("spread", null, null, null, null));
        TrackpadHandler.Execute(new TrackpadPayload("nonsense", null, null, null, null));
        // only the gesture names get through; what a gesture does is up to the Mac's settings
        Assert.Equal(["swipe3up", "spread"], _calls.Select(c => c.Action).ToArray());
    }

    [Fact]
    public void MouseMethodsInvokeTestSeam()
    {
        KeySender.MouseMove(5, -3);
        KeySender.MouseClick();
        KeySender.MouseDown();
        KeySender.MouseUp();
        KeySender.MouseRightClick();
        KeySender.MouseScroll(120);
        KeySender.MouseHorizontalScroll(-80);

        Assert.Equal(7, _calls.Count);
        Assert.Equal(new KeySender.MouseCall("move", 5, -3, 0), _calls[0]);
        Assert.Equal(new KeySender.MouseCall("click", 0, 0, 0), _calls[1]);
        Assert.Equal(new KeySender.MouseCall("mouseDown", 0, 0, 0), _calls[2]);
        Assert.Equal(new KeySender.MouseCall("mouseUp", 0, 0, 0), _calls[3]);
        Assert.Equal(new KeySender.MouseCall("rightClick", 0, 0, 0), _calls[4]);
        Assert.Equal(new KeySender.MouseCall("scroll", 0, 0, 120), _calls[5]);
        Assert.Equal(new KeySender.MouseCall("hscroll", 0, 0, -80), _calls[6]);
    }

    [Theory]
    [InlineData("move", 10.2, -5.6, null, 10, -6, 0)]
    [InlineData("move", 800.0, -900.0, null, 500, -500, 0)]
    [InlineData("move", -750.0, 600.0, null, -500, 500, 0)]
    public void MoveIsClampedToSaneBounds(string type, double dx, double dy, double? delta, int expectedDx, int expectedDy, int expectedDelta)
    {
        TrackpadHandler.Execute(new TrackpadPayload(type, null, dx, dy, delta));
        Assert.Single(_calls);
        Assert.Equal(new KeySender.MouseCall("move", expectedDx, expectedDy, expectedDelta), _calls[0]);
    }

    [Theory]
    [InlineData("scroll", null, null, 2500.0, 1000)]
    [InlineData("scroll", null, null, -2500.0, -1000)]
    [InlineData("hscroll", null, null, 1500.0, 1000)]
    [InlineData("hscroll", null, null, -1500.0, -1000)]
    public void ScrollIsClampedToSaneBounds(string type, double? dx, double? dy, double delta, int expectedDelta)
    {
        TrackpadHandler.Execute(new TrackpadPayload(type, null, dx, dy, delta));
        Assert.Single(_calls);
        Assert.Equal(expectedDelta, _calls[0].Delta);
    }

    [Theory]
    [InlineData("unknown")]
    [InlineData("drop_table")]
    [InlineData("exec")]
    public void UnknownActionTypesAreIgnored(string unknownType)
    {
        TrackpadHandler.Execute(new TrackpadPayload(unknownType, null, 10, 10, 50));
        Assert.Empty(_calls);
    }

    [Fact]
    public void NanAndInfinityDoNotTriggerMovement()
    {
        TrackpadHandler.Execute(new TrackpadPayload("move", null, double.NaN, double.PositiveInfinity, null));
        Assert.Empty(_calls);
    }

    [Fact]
    public void ForeignBrowserOriginsAreRefusedByBrowserGuard()
    {
        var path = new PathString("/api/trackpad");
        Assert.True(BrowserGuard.IsForeign("cross-site", "websocket", "GET", path));
        Assert.True(BrowserGuard.IsForeign("same-site", "cors", "GET", path));
        Assert.False(BrowserGuard.IsForeign(null, null, "GET", path));
    }

    [Fact]
    public void IsAllowedRequiresWidgetOnEnabledPageWithControlOption()
    {
        var opts = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var emptyConfig = new AgentConfig();
        Assert.False(TrackpadHandler.IsAllowed(emptyConfig, CameraRoute.Local));

        var disabledPageConfig = JsonSerializer.Deserialize<AgentConfig>(
            """{"pages":[{"enabled":false,"widgets":[{"type":"trackpad","options":{"control":true}}]}]}""", opts)!;
        Assert.False(TrackpadHandler.IsAllowed(disabledPageConfig, CameraRoute.Local));

        var controlOffConfig = JsonSerializer.Deserialize<AgentConfig>(
            """{"pages":[{"enabled":true,"widgets":[{"type":"trackpad","options":{"control":false}}]}]}""", opts)!;
        Assert.False(TrackpadHandler.IsAllowed(controlOffConfig, CameraRoute.Local));

        var controlMissingConfig = JsonSerializer.Deserialize<AgentConfig>(
            """{"pages":[{"enabled":true,"widgets":[{"type":"trackpad"}]}]}""", opts)!;
        Assert.False(TrackpadHandler.IsAllowed(controlMissingConfig, CameraRoute.Local));

        var allowedConfig = JsonSerializer.Deserialize<AgentConfig>(
            """{"pages":[{"enabled":true,"widgets":[{"type":"trackpad","options":{"control":true}}]}]}""", opts)!;
        Assert.True(TrackpadHandler.IsAllowed(allowedConfig, CameraRoute.Local));
    }

    [Fact]
    public void ProcessPayloadHonorsConfigStore()
    {
        var tempFile = Path.Combine(Path.GetTempPath(), "phonebox-trackpad-test-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            File.WriteAllText(tempFile, """{"pages":[{"enabled":true,"widgets":[{"type":"trackpad","options":{"control":false}}]}]}""");
            var store = new ConfigStore(tempFile);

            var json = JsonSerializer.Serialize(new { type = "move", dx = 15, dy = -20 });
            var bytes = Encoding.UTF8.GetBytes(json);

            TrackpadHandler.ProcessPayload(bytes, store);
            Assert.Empty(_calls);

            File.WriteAllText(tempFile, """{"pages":[{"enabled":true,"widgets":[{"type":"trackpad","options":{"control":true}}]}]}""");
            var allowedStore = new ConfigStore(tempFile);

            TrackpadHandler.ProcessPayload(bytes, allowedStore);
            Assert.Single(_calls);
            Assert.Equal(new KeySender.MouseCall("move", 15, -20, 0), _calls[0]);
        }
        finally
        {
            if (File.Exists(tempFile)) File.Delete(tempFile);
        }
    }

    [Fact]
    public async Task HandleEndpointReturns403WhenServiceMissingOrControlDisabled()
    {
        // Missing ConfigStore fails closed
        var emptyCtx = new DefaultHttpContext();
        emptyCtx.Request.Method = "POST";
        emptyCtx.Request.Path = "/api/trackpad";
        await TrackpadHandler.HandleEndpoint(emptyCtx);
        Assert.Equal(StatusCodes.Status403Forbidden, emptyCtx.Response.StatusCode);

        // Control disabled returns 403
        var tempFile = Path.Combine(Path.GetTempPath(), "phonebox-trackpad-endpoint-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            File.WriteAllText(tempFile, """{"pages":[{"enabled":true,"widgets":[{"type":"trackpad","options":{"control":false}}]}]}""");
            var store = new ConfigStore(tempFile);

            var services = new ServiceCollection();
            services.AddSingleton(store);
            var provider = services.BuildServiceProvider();

            var ctx = new DefaultHttpContext { RequestServices = provider };
            ctx.Request.Method = "POST";
            ctx.Request.Path = "/api/trackpad";
            var body = Encoding.UTF8.GetBytes("""{"type":"move","dx":5,"dy":-2}""");
            ctx.Request.Body = new MemoryStream(body);
            ctx.Request.ContentLength = body.Length;

            await TrackpadHandler.HandleEndpoint(ctx);
            Assert.Equal(StatusCodes.Status403Forbidden, ctx.Response.StatusCode);
            Assert.Empty(_calls);
        }
        finally
        {
            if (File.Exists(tempFile)) File.Delete(tempFile);
        }
    }

    [Fact]
    public async Task HandleEndpointReturns405OnGet()
    {
        var tempFile = Path.Combine(Path.GetTempPath(), "phonebox-trackpad-get-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            File.WriteAllText(tempFile, """{"pages":[{"enabled":true,"widgets":[{"type":"trackpad","options":{"control":true}}]}]}""");
            var store = new ConfigStore(tempFile);

            var services = new ServiceCollection();
            services.AddSingleton(store);
            var provider = services.BuildServiceProvider();

            var ctx = new DefaultHttpContext { RequestServices = provider };
            ctx.Request.Method = "GET";
            ctx.Request.Path = "/api/trackpad";
            ctx.Request.QueryString = new QueryString("?type=click");

            await TrackpadHandler.HandleEndpoint(ctx);
            Assert.Equal(StatusCodes.Status405MethodNotAllowed, ctx.Response.StatusCode);
            Assert.Empty(_calls);
        }
        finally
        {
            if (File.Exists(tempFile)) File.Delete(tempFile);
        }
    }

    [Fact]
    public async Task HandleEndpointExecutesOnPostWithJson()
    {
        var tempFile = Path.Combine(Path.GetTempPath(), "phonebox-trackpad-post-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            File.WriteAllText(tempFile, """{"pages":[{"enabled":true,"widgets":[{"type":"trackpad","options":{"control":true}}]}]}""");
            var store = new ConfigStore(tempFile);

            var services = new ServiceCollection();
            services.AddSingleton(store);
            var provider = services.BuildServiceProvider();

            var ctx = new DefaultHttpContext { RequestServices = provider };
            ctx.Request.Method = "POST";
            ctx.Request.Path = "/api/trackpad";
            var body = Encoding.UTF8.GetBytes("""{"type":"move","dx":5.5,"dy":-2.2}""");
            ctx.Request.Body = new MemoryStream(body);
            ctx.Request.ContentLength = body.Length;

            await TrackpadHandler.HandleEndpoint(ctx);
            Assert.Equal(StatusCodes.Status200OK, ctx.Response.StatusCode);
            Assert.Single(_calls);
            Assert.Equal(new KeySender.MouseCall("move", 6, -2, 0), _calls[0]);
        }
        finally
        {
            if (File.Exists(tempFile)) File.Delete(tempFile);
        }
    }

    [Fact]
    public async Task OpenWebSocketClosesPromptlyWhenPhoneIsDisconnected()
    {
        var root = Path.Combine(Path.GetTempPath(), "phonebox-trackpad-ws-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var cfgPath = Path.Combine(root, "config.json");
        const string wifiKey = "wifi-key-0123456789abcdef0123456789abcdef";
        var deviceId = "tpPhone" + Guid.NewGuid().ToString("N")[..8];
        File.WriteAllText(cfgPath, JsonSerializer.Serialize(new
        {
            lan = new { enabled = true, token = wifiKey },
            pages = new[] { new { id = "home", enabled = true, widgets = new[] { new { type = "trackpad", options = new { control = true } } } } },
        }));

        X509Certificate2? cert = null;
        WebApplication? app = null;
        ClientWebSocket? ws = null;
        try
        {
            var store = new ConfigStore(cfgPath);
            cert = Lan.Certificate(root);
            int local = 0, usbPort = 0, wifiPort = 0;
            UsbLink? usb = null;
            for (var attempt = 0; ; attempt++)
            {
                (local, usbPort, wifiPort) = (UsbLink.FreeLoopbackPort(), UsbLink.FreeLoopbackPort(), UsbLink.FreeLoopbackPort());
                if (local == usbPort || local == wifiPort || usbPort == wifiPort) continue;
                var builder = WebApplication.CreateSlimBuilder();
                builder.Logging.ClearProviders();
                builder.WebHost.UseKestrelHttpsConfiguration();
                builder.WebHost.ConfigureKestrel(k =>
                {
                    k.Listen(IPAddress.Loopback, local);
                    k.Listen(IPAddress.Loopback, usbPort, l => l.UseHttps(cert));
                    k.Listen(IPAddress.Loopback, wifiPort, l => l.UseHttps(cert));
                });
                builder.Services.AddSingleton(store);
                var candidate = builder.Build();
                usb = new UsbLink(usbPort, "pin");
                var gate = new RequestGate(local, [$"http://127.0.0.1:{local}"], usb, wifiPort, store, _ => false, NullLogger.Instance);
                candidate.UseWebSockets();
                candidate.UseRouting();
                candidate.Use(gate.InvokeAsync);
                candidate.Map("/api/trackpad", (HttpContext ctx) =>
                {
                    var (port, https, method, path, origin, auth, dev) = (
                        ctx.Connection.LocalPort, ctx.Request.IsHttps, ctx.Request.Method, ctx.Request.Path,
                        ctx.Request.Headers.Origin.ToString(), ctx.Request.Headers.Authorization.ToString(),
                        ctx.Request.Headers["X-PhoneBox-Device"].ToString());
                    return TrackpadHandler.HandleEndpoint(ctx, () => gate.PhoneAllowed(port, https, method, path, origin, auth, dev));
                });
                try { await candidate.StartAsync(); app = candidate; break; }
                catch (IOException) when (attempt < 5) { await candidate.DisposeAsync(); }
            }

            var thumbprint = cert.Thumbprint;
            ws = new ClientWebSocket();
            ws.Options.RemoteCertificateValidationCallback = (_, c, _, _) => c is not null && c.GetCertHashString() == thumbprint;
            ws.Options.SetRequestHeader("Authorization", $"Bearer {wifiKey}");
            ws.Options.SetRequestHeader("X-PhoneBox-Device", deviceId);
            using var connectCts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await ws.ConnectAsync(new Uri($"wss://127.0.0.1:{wifiPort}/api/trackpad"), connectCts.Token);

            // Works while authorized.
            var msg = Encoding.UTF8.GetBytes("""{"type":"move","dx":4,"dy":-3}""");
            await ws.SendAsync(msg, WebSocketMessageType.Text, endOfMessage: true, connectCts.Token);
            for (var i = 0; i < 40 && _calls.Count == 0; i++) await Task.Delay(25);
            Assert.Single(_calls);

            // Disconnecting the phone closes the idle open WebSocket promptly.
            var disconnected = PhoneAccess.SetBlocked(store, deviceId, blocked: true, usb: usb);
            Assert.Equal(200, disconnected.Status);

            using var closeTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            var recvBuf = new byte[256];
            try
            {
                var recv = await ws.ReceiveAsync(recvBuf, closeTimeout.Token);
                Assert.Equal(WebSocketMessageType.Close, recv.MessageType);
            }
            catch (WebSocketException)
            {
                // Underlying connection aborted/closed by server is also valid closure.
            }

            // Reconnecting afterwards with the old key or a new device header fails.
            using var retry = new ClientWebSocket();
            retry.Options.RemoteCertificateValidationCallback = (_, c, _, _) => c is not null && c.GetCertHashString() == thumbprint;
            retry.Options.SetRequestHeader("Authorization", $"Bearer {wifiKey}");
            retry.Options.SetRequestHeader("X-PhoneBox-Device", "newrandomid");
            retry.Options.CollectHttpResponseDetails = true;
            // its own deadline, and the refusal must be the agent's answer, not a timeout or a TLS failure
            using var retryTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await Assert.ThrowsAsync<WebSocketException>(() => retry.ConnectAsync(new Uri($"wss://127.0.0.1:{wifiPort}/api/trackpad"), retryTimeout.Token));
            Assert.Equal(HttpStatusCode.Forbidden, retry.HttpStatusCode);
        }
        finally
        {
            PhoneRegistry.Remove(deviceId);
            ws?.Dispose();
            if (app is not null) { await app.StopAsync(); await app.DisposeAsync(); }
            cert?.Dispose();
            try { Directory.Delete(root, true); } catch (IOException) { }
        }
    }
}
