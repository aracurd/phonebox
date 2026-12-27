using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using PhoneBox.Agent;
using Xunit;

/// <summary>
/// Trust and Ignore for a waiting USB phone answer on the local port only: a phone, on the USB tunnel or over Wi-Fi with
/// a valid key, must never trust itself or another phone. The real request gate in front of the real routes, on real
/// loopback ports, as in <see cref="PhonePresenceGateTests"/>.
/// </summary>
public sealed class UsbTrustGateTests : IAsyncLifetime
{
    private const string UsbKey = "usb-key-0123456789abcdef0123456789abcdef";
    private const string WifiKey = "wifi-key-0123456789abcdef0123456789abcdef";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "pb-usbtrust-gate-" + Guid.NewGuid());
    private readonly ConfigStore _store;
    private readonly UsbTrust _trust;
    private WebApplication? _app;
    private X509Certificate2? _cert;
    private HttpClient? _http;
    private int _local, _usbPort, _wifi;

    public UsbTrustGateTests()
    {
        Directory.CreateDirectory(_root);
        var config = Path.Combine(_root, "config.json");
        File.WriteAllText(config, "{\"trustedUsbSerials\":[\"MINE\"],\"lan\":{\"enabled\":true,\"token\":\"" + WifiKey + "\"}}");
        _store = new ConfigStore(config);
        _trust = new UsbTrust(_store, NullLogger<UsbTrust>.Instance);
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
        builder.Services.AddSingleton(_trust);
        var app = builder.Build();
        var usb = new UsbLink(_usbPort, "pin") { Trusted = s => UsbTrust.IsTrusted(_store.Get(), s) };
        usb.SetKey("MINE", UsbKey); // a trusted phone with its key: still not allowed to trust anything
        var gate = new RequestGate(_local, [$"http://127.0.0.1:{_local}"], usb, _wifi, _store, _ => false, NullLogger.Instance);
        app.UseRouting();
        app.Use(gate.InvokeAsync);
        UsbTrustApi.Map(app, _local);
        await app.StartAsync();
        return app;
    }

    public async Task DisposeAsync()
    {
        _http?.Dispose();
        if (_app is not null) { await _app.StopAsync(); await _app.DisposeAsync(); }
        _cert?.Dispose();
        try { Directory.Delete(_root, true); } catch (IOException) { }
    }

    private async Task<HttpStatusCode> Post(string via, string path, string serial, string? origin = null)
    {
        var (url, key) = via switch
        {
            "local" => ($"http://127.0.0.1:{_local}", null),
            "usb" => ($"https://127.0.0.1:{_usbPort}", UsbKey),
            _ => ($"https://127.0.0.1:{_wifi}", WifiKey),
        };
        using var req = new HttpRequestMessage(HttpMethod.Post, $"{url}{path}?serial={Uri.EscapeDataString(serial)}");
        if (key is not null) req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        if (origin is not null) req.Headers.Add("Origin", origin);
        using var res = await _http!.SendAsync(req);
        return res.StatusCode;
    }

    [Theory]
    [InlineData("usb", UsbTrustApi.TrustPath)]
    [InlineData("wifi", UsbTrustApi.TrustPath)]
    [InlineData("usb", UsbTrustApi.IgnorePath)]
    [InlineData("wifi", UsbTrustApi.IgnorePath)]
    public async Task APhoneWithItsKeyIsRefused(string via, string path)
    {
        _trust.Filter(["STRANGER"], _store.Get());
        Assert.Equal(HttpStatusCode.Forbidden, await Post(via, path, "STRANGER"));
        Assert.Equal(["MINE"], _store.Get().TrustedUsbSerials);
        Assert.DoesNotContain("STRANGER", _store.Get().IgnoredDeviceSerials);
        Assert.Equal(["STRANGER"], _trust.Pending);
    }

    [Fact]
    public async Task AnotherSiteInTheBrowserIsRefused()
    {
        _trust.Filter(["STRANGER"], _store.Get());
        Assert.Equal(HttpStatusCode.Forbidden, await Post("local", UsbTrustApi.TrustPath, "STRANGER", origin: "https://evil.example"));
        Assert.Equal(["MINE"], _store.Get().TrustedUsbSerials);
    }

    [Fact]
    public async Task TheSettingsPageTrustsAWaitingPhone()
    {
        Assert.Equal(HttpStatusCode.NotFound, await Post("local", UsbTrustApi.TrustPath, "STRANGER")); // not waiting
        _trust.Filter(["STRANGER"], _store.Get());
        Assert.Equal(HttpStatusCode.OK, await Post("local", UsbTrustApi.TrustPath, "STRANGER", origin: $"http://127.0.0.1:{_local}"));
        Assert.Equal(["MINE", "STRANGER"], _store.Get().TrustedUsbSerials);
        Assert.Empty(_trust.Pending);
    }

    [Fact]
    public async Task TheSettingsPageIgnoresAWaitingPhone()
    {
        _trust.Filter(["STRANGER"], _store.Get());
        Assert.Equal(HttpStatusCode.OK, await Post("local", UsbTrustApi.IgnorePath, "STRANGER"));
        Assert.Contains("STRANGER", _store.Get().IgnoredDeviceSerials);
        Assert.Equal(["MINE"], _store.Get().TrustedUsbSerials);
    }
}
