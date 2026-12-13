using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using PhoneBox.Agent;
using Xunit;

/// <summary>The GameManager widget's reader, cover proxy and launcher, against made-up answers in the shape of /api/games/stats.</summary>
public sealed class GameManagerTests
{
    private const string Key = "gm-secret-key-123", Url = "https://api.example.test:8443", Proxy = "https://img.example.test:8443";
    private const string ProxyKey = "943b421c9eb07c830af81030552c86009268de4e532ba2ee2eab8247c6da0881";
    private const string ProxySalt = "520f986b998545b4785e0defbc4f3c1203f22de2374a3d53cb7a7fe9fea309c5";
    private static string Id(long n) => $"0b6e7a3c-7d2f-4c1e-9a55-{n:x12}";

    private sealed class Recorder : ILogger<GameManagerMonitor>
    {
        public readonly StringBuilder Text = new();
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel level) => true;
        public void Log<TState>(LogLevel level, EventId id, TState state, Exception? e, Func<TState, Exception?, string> format) => Text.AppendLine(format(state, e) + e);
    }

    private sealed class Fixture : HttpMessageHandler
    {
        private static int _writes;
        private readonly string _dir = Path.Combine(Path.GetTempPath(), "phonebox-gamemanager-" + Guid.NewGuid().ToString("N"));
        public readonly ConfigStore Config;
        public readonly List<(HttpMethod Method, Uri Uri, string? ApiKey)> Calls = [];
        public readonly List<ProcessStartInfo> Started = [];
        public readonly Recorder Log = new();
        public readonly GameManagerMonitor Monitor;
        public long Clock = 1_000_000;
        public string Stats = Answer([], []);
        public Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage?>>? Override;

        public Fixture(object? options = null, bool enabled = true, bool page = true, string url = Url, string? key = Key, bool covers = true,
            object? second = null, bool canLaunch = true, TimeSpan? limit = null)
        {
            Directory.CreateDirectory(_dir);
            Write(options, enabled, page, url, key, covers, second);
            Config = new ConfigStore(Path.Combine(_dir, "config.json"));
            Monitor = new(Config, Log, this, () => Clock, limit) { StartProcess = Started.Add, CanLaunch = canLaunch };
        }

        public void Write(object? options = null, bool enabled = true, bool page = true, string url = Url, string? key = Key, bool covers = true, object? second = null)
        {
            var path = Path.Combine(_dir, "config.json");
            var widgets = new List<object> { new { id = "w1", type = "gamemanager", x = 0, y = 0, w = 12, h = 4, options = options ?? new { } } };
            if (second is not null) widgets.Add(new { id = "w2", type = "gamemanager", x = 0, y = 4, w = 12, h = 2, options = second });
            File.WriteAllText(path, JsonSerializer.Serialize(new
            {
                gameManager = new { enabled, url, apiKey = key, imageProxyUrl = covers ? Proxy : null, imageProxyKey = ProxyKey, imageProxySalt = ProxySalt, imageBucket = "m-images" },
                pages = new[] { new { id = "p1", title = "P", enabled = page, widgets = widgets.ToArray() },
                    new { id = "p2", title = "Other", enabled = true, widgets = new object[] { new { id = "w9", type = "clock", x = 0, y = 0, w = 6, h = 4 } } } },
            }));
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddSeconds(Interlocked.Increment(ref _writes)));
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
        {
            lock (Calls) Calls.Add((r.Method, r.RequestUri!, r.Headers.TryGetValues("X-Api-Key", out var a) ? a.Single() : null));
            if (Override is not null && await Override(r, ct) is { } custom) return custom;
            if (r.RequestUri!.Host == "img.example.test") return Picture("image/webp");
            return r.RequestUri.AbsolutePath == "/api/games/stats" ? Json(Stats) : new(HttpStatusCode.NotFound);
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (disposing && Directory.Exists(_dir)) Directory.Delete(_dir, true);
        }
    }

    private static HttpResponseMessage Json(string body) => new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
    private static HttpResponseMessage Picture(string type) => new(HttpStatusCode.OK) { Content = new ByteArrayContent([1, 2, 3]) { Headers = { ContentType = new(type) } } };
    private static object Game(int n, string name, string? banner = "banner.jpg", object? focus = null, string? developer = "Studio") => new
    {
        id = Id(n).ToUpperInvariant(), name, banner, bannerFocus = focus, developer, addedAt = "2026-12-01T10:00:00Z", playTime = 3600, path = @"D:\Games\secret",
    };
    private static string Answer(object[] played, object[] added) => JsonSerializer.Serialize(new
    {
        totalGames = 42, recentlyPlayed = played, recentlyAdded = added, featured = Array.Empty<object>(), recentlyCompleted = Array.Empty<object>(),
    });

    // ---------------------------------------------------------------- the answer

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task NothingIsAskedWhenOffOrWhenNoEnabledPageShowsTheWidget(bool enabled, bool page)
    {
        using var f = new Fixture(enabled: enabled, page: page);
        Assert.Equal("off", (await f.Monitor.Snapshot(default)).State);
        Assert.Null(await f.Monitor.Cover(Id(1), default));
        Assert.Equal("off", f.Monitor.Launch("play", null, "p1/w1", Id(1))?.Code);
        Assert.Empty(f.Calls);
        Assert.Empty(f.Started);
    }

    [Theory]
    [InlineData("http://192.168.1.10:8443", Key)] // https only, even on the local network
    [InlineData("", Key)]
    [InlineData(Url, null)]
    [InlineData(Url, "has space")]
    public async Task WithoutAnHttpsAddressAndAUsableKeyItIsSetup(string url, string? key)
    {
        using var f = new Fixture(url: url, key: key);
        Assert.Equal("setup", (await f.Monitor.Snapshot(default)).State);
        Assert.Empty(f.Calls);
    }

    [Fact]
    public async Task ContinueIsWhatWasPlayedAndLatestWhatWasAdded()
    {
        using var f = new Fixture();
        f.Stats = Answer(
            [Game(1, "  Lantern\u0007 Keep ", focus: new { x = 0.1, y = 0.2, width = 0.5, height = 0.6 }), Game(2, "No banner", banner: null), new { id = "nope", name = "Bad id" }],
            [Game(3, "Tidewater", banner: "../x.jpg", focus: new { x = 0.8, y = 0, width = 0.5, height = 1 }, developer: null), Game(1, "Lantern Keep")]);
        var s = await f.Monitor.Snapshot(default);
        Assert.Equal(("ok", null), (s.State, s.ErrorKind));
        Assert.Equal([Id(1), Id(2)], s.Continue.Select(i => i.Id)); // lowercase with hyphens
        Assert.Equal([Id(3), Id(1)], s.Latest.Select(i => i.Id));
        var first = s.Continue[0];
        Assert.Equal(("Lantern Keep", Id(1), "Studio"), (first.Name, first.Cover, first.Developer));
        Assert.Equal(new GameManagerFocus(0.1, 0.2, 0.5, 0.6), first.Focus);
        Assert.Equal(new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero), first.AddedAt);
        Assert.Null(s.Continue[1].Cover);
        Assert.Equal((null, null, null), (s.Latest[0].Cover, s.Latest[0].Focus, s.Latest[0].Developer)); // a banner that leaves its folder, a box outside the picture
        var sent = JsonSerializer.Serialize(s);
        foreach (var secret in new[] { Key, "example.test", ProxyKey, ProxySalt, "banner.jpg", "secret", "m-images" }) Assert.DoesNotContain(secret, sent);
    }

    [Fact]
    public async Task EachListHasAtMostTwentyGamesAndNoCoversWithoutTheProxy()
    {
        using var f = new Fixture(covers: false);
        var many = Enumerable.Range(1, 30).Select(n => Game(n, "Game " + n)).ToArray();
        f.Stats = Answer(many, many);
        var s = await f.Monitor.Snapshot(default);
        Assert.Equal((20, 20), (s.Continue.Count, s.Latest.Count));
        Assert.All(s.Continue, i => Assert.Null(i.Cover));
    }

    [Fact]
    public async Task ItOnlySendsGetRequestsWithTheKeyInTheHeaderAndNeverToTheImageProxy()
    {
        using var f = new Fixture();
        f.Stats = Answer([Game(1, "A")], []);
        await f.Monitor.Snapshot(default);
        Assert.NotNull(await f.Monitor.Cover(Id(1), default));
        Assert.Equal(2, f.Calls.Count);
        Assert.All(f.Calls, c => Assert.Equal(HttpMethod.Get, c.Method));
        Assert.Equal((Url + "/api/games/stats", Key), (f.Calls[0].Uri.ToString(), f.Calls[0].ApiKey));
        Assert.Null(f.Calls[1].ApiKey);
        Assert.All(f.Calls, c => Assert.DoesNotContain(Key, c.Uri.ToString()));
        Assert.DoesNotContain("example.test", f.Log.Text.ToString());
        Assert.DoesNotContain(Key, f.Log.Text.ToString());
    }

    [Fact]
    public async Task AnAnswerIsSharedForTheShortestRefreshOfTheWidgets()
    {
        using var f = new Fixture(new { refresh = 10 }, second: new { refresh = 2 });
        await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => f.Monitor.Snapshot(default)));
        Assert.Single(f.Calls);
        f.Clock += 2 * 60_000 - 1;
        await f.Monitor.Snapshot(default);
        Assert.Single(f.Calls);
        f.Clock += 1;
        await f.Monitor.Snapshot(default);
        Assert.Equal(2, f.Calls.Count);
    }

    [Fact]
    public async Task AFailedReadIsTriedAgainSoonerThanTheRefresh()
    {
        using var f = new Fixture();
        f.Override = (_, _) => Task.FromResult<HttpResponseMessage?>(new(HttpStatusCode.BadGateway));
        Assert.Equal("server", (await f.Monitor.Snapshot(default)).ErrorKind);
        f.Clock += GameManagerMonitor.ErrorMs;
        f.Override = null;
        Assert.Equal("ok", (await f.Monitor.Snapshot(default)).State);
        Assert.Equal(2, f.Calls.Count);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, "", "auth")]
    [InlineData(HttpStatusCode.Forbidden, "", "auth")]
    [InlineData(HttpStatusCode.Found, "", "redirect")]
    [InlineData(HttpStatusCode.InternalServerError, "", "server")]
    [InlineData(HttpStatusCode.NotFound, "", "notGameManager")]
    [InlineData(HttpStatusCode.OK, "<html>", "notGameManager")]
    [InlineData(HttpStatusCode.OK, "{}", "notGameManager")]
    [InlineData(HttpStatusCode.OK, "[]", "notGameManager")]
    public async Task AFailureIsAKindAndLeavesNoOldRows(HttpStatusCode code, string body, string kind)
    {
        using var f = new Fixture();
        f.Stats = Answer([Game(1, "A")], []);
        Assert.Single((await f.Monitor.Snapshot(default)).Continue);
        f.Clock += 5 * 60_000;
        f.Override = (_, _) => Task.FromResult<HttpResponseMessage?>(new(code) { Content = new StringContent(body) });
        var s = await f.Monitor.Snapshot(default);
        Assert.Equal(("error", kind, 0, 0), (s.State, s.ErrorKind, s.Continue.Count, s.Latest.Count));
        Assert.Null(await f.Monitor.Cover(Id(1), default));
    }

    [Fact]
    public async Task AnApiThatStallsIsATimeout()
    {
        using var f = new Fixture(limit: TimeSpan.FromMilliseconds(100));
        f.Override = async (_, ct) => { await Task.Delay(Timeout.Infinite, ct); return null; };
        Assert.Equal("timeout", (await f.Monitor.Snapshot(default)).ErrorKind);
    }

    // ---------------------------------------------------------------- covers

    /// <summary>The signing as the image proxy documents it, written out here on its own so the test does not reuse the agent's code.</summary>
    private static string Signed(string path)
    {
        using var mac = new HMACSHA256(Convert.FromHexString(ProxyKey));
        var hash = mac.ComputeHash([.. Convert.FromHexString(ProxySalt), .. Encoding.UTF8.GetBytes(path)]);
        return "/" + Convert.ToBase64String(hash).Replace("+", "-").Replace("/", "_").Replace("=", "") + path;
    }

    [Fact]
    public void TheCoverPathIsSignedOverTheSaltAndThePath()
    {
        var id = Id(0x1f0e2d3c4b5a);
        // computed outside .NET for this key and salt
        Assert.Equal("/YPdpfEovNhhOUSGsPgNQvj3Uw7NwYUc2D6v_Vkeme0o/rs:fit:400:255/plain/s3://m-images/0b6e7a3c-7d2f-4c1e-9a55-1f0e2d3c4b5a/banner.jpg",
            GameManagerMonitor.CoverPath(ProxyKey, ProxySalt, "m-images", id, "banner.jpg"));
        Assert.Equal("/LKp2tcN7TUl8P4uZzJ34-jcqXpihiqgDB9DgF4_FcN4/raw:1/plain/s3://m-images/0b6e7a3c-7d2f-4c1e-9a55-1f0e2d3c4b5a/Anim.GIF",
            GameManagerMonitor.CoverPath(ProxyKey, ProxySalt, "m-images", id, "Anim.GIF")); // an animated picture as it is
        Assert.Equal(Signed($"/rs:fit:400:255/plain/s3://covers/{id}/cover%20art.png"), GameManagerMonitor.CoverPath(ProxyKey, ProxySalt, "covers", id, "cover art.png"));
    }

    [Theory]
    [InlineData("a/b.jpg")]
    [InlineData("a\\b.jpg")]
    [InlineData("..")]
    [InlineData("x..jpg")]
    [InlineData("a\nb.jpg")]
    [InlineData("")]
    public void ABannerThatIsNotOneFileNameIsNotUsed(string banner)
    {
        Assert.Null(GameManagerMonitor.UsableBanner(banner));
        Assert.Null(GameManagerMonitor.UsableBanner(new string('a', GameManagerMonitor.MaxBanner + 1)));
        Assert.Equal("b.jpg", GameManagerMonitor.UsableBanner("b.jpg"));
    }

    [Fact]
    public async Task OnlyACoverIdFromTheLastAnswerIsFetchedFromTheSignedAddressAndOnlyOnce()
    {
        using var f = new Fixture();
        f.Stats = Answer([Game(1, "A")], [Game(2, "B", banner: null)]);
        Assert.Null(await f.Monitor.Cover(Id(1), default)); // nothing was read yet
        await f.Monitor.Snapshot(default);
        f.Calls.Clear();
        foreach (var id in new[] { null, "", Id(2), Id(3), Id(1).ToUpperInvariant(), "../api", "https://evil.example/x.jpg" }) Assert.Null(await f.Monitor.Cover(id, default));
        Assert.Empty(f.Calls);
        Assert.Equal("image/webp", (await f.Monitor.Cover(Id(1), default))!.Value.Type);
        await f.Monitor.Cover(Id(1), default);
        var call = Assert.Single(f.Calls);
        Assert.Equal(Proxy + Signed($"/rs:fit:400:255/plain/s3://m-images/{Id(1)}/banner.jpg"), call.Uri.OriginalString);
        Assert.Equal($"/plain/s3://m-images/{Id(1)}/banner.jpg", call.Uri.AbsolutePath[call.Uri.AbsolutePath.IndexOf("/plain/", StringComparison.Ordinal)..]);
    }

    [Theory]
    [InlineData("text/html")]
    [InlineData("image/svg+xml")]
    public async Task ACoverThatIsNotAPictureIsRefused(string type)
    {
        using var f = new Fixture();
        f.Stats = Answer([Game(1, "A")], []);
        await f.Monitor.Snapshot(default);
        f.Override = (_, _) => Task.FromResult<HttpResponseMessage?>(Picture(type));
        Assert.Null(await f.Monitor.Cover(Id(1), default));
    }

    // ---------------------------------------------------------------- starting and opening

    [Fact]
    public async Task AContinueGameStartsAndALatestGameOpensByDefault()
    {
        using var f = new Fixture();
        f.Stats = Answer([Game(1, "A")], [Game(2, "B")]);
        await f.Monitor.Snapshot(default);
        Assert.Null(f.Monitor.Launch("play", null, "p1/w1", Id(1).ToUpperInvariant()));
        Assert.Null(f.Monitor.Launch("open", null, "p1/w1", Id(2)));
        Assert.Equal([$"gamemanager://play?id={Id(1)}", $"gamemanager://open?id={Id(2)}"], f.Started.Select(p => p.FileName));
        Assert.All(f.Started, p => Assert.True(p.UseShellExecute));
        Assert.Equal("notAllowed", f.Monitor.Launch("open", null, "p1/w1", Id(1))?.Code);
        Assert.Equal("notAllowed", f.Monitor.Launch("play", null, "p1/w1", Id(2))?.Code);
        Assert.Equal(2, f.Started.Count);
    }

    [Fact]
    public async Task OnlyAnIdFromTheLastAnswerAndOnlyAsTheAskingWidgetAllows()
    {
        using var f = new Fixture(new { tapContinue = "none", tapLatest = "play" });
        f.Stats = Answer([Game(1, "A"), Game(3, "Both")], [Game(2, "B"), Game(3, "Both")]);
        await f.Monitor.Snapshot(default);
        Assert.Equal("unknown", f.Monitor.Launch("play", null, "p1/w1", Id(9))?.Code);
        Assert.Equal("unknown", f.Monitor.Launch("play", null, "p1/w1", "not-a-guid")?.Code);
        Assert.Equal("notAllowed", f.Monitor.Launch("play", null, "p1/w1", Id(1))?.Code);
        Assert.Equal("notAllowed", f.Monitor.Launch("play", null, "p1/other", Id(2))?.Code); // no such widget
        Assert.Null(f.Monitor.Launch("play", null, "p1/w1", Id(2)));
        Assert.Null(f.Monitor.Launch("play", null, "p1/w1", Id(3))); // in both rows: the Latest option allows it
        Assert.Equal([$"gamemanager://play?id={Id(2)}", $"gamemanager://play?id={Id(3)}"], f.Started.Select(p => p.FileName));
    }

    [Fact]
    public async Task OffTheComputerGamesCannotBeStarted()
    {
        using var f = new Fixture(canLaunch: false);
        f.Stats = Answer([Game(1, "A")], []);
        await f.Monitor.Snapshot(default);
        Assert.Equal("unsupported", f.Monitor.Launch("play", null, "p1/w1", Id(1))?.Code);
        Assert.Empty(f.Started);
    }

    // ---------------------------------------------------------------- settings

    [Theory]
    [InlineData("https://api.example.test:8443", true)]
    [InlineData("https://api.example.test/base/", true)]
    [InlineData("http://192.168.1.10:8443", false)]
    [InlineData("http://127.0.0.1", false)]
    [InlineData("api.example.test", false)]
    [InlineData("https://ann:pass@api.example.test", false)]
    [InlineData("https://api.example.test/?x=1", false)]
    public void OnlyAnHttpsAddressIsUsedAndASaveSaysSo(string url, bool ok)
    {
        Assert.Equal(ok, GameManagerConfig.ParseServer(url) is not null);
        Assert.Equal(ok, GameManagerConfig.Invalid(new() { Url = url }, new()) is null);
        Assert.Equal(ok, GameManagerConfig.Invalid(new() { ImageProxyUrl = url }, new()) is null);
        Assert.Equal(url, GameManagerConfig.Normalized(new() { Url = url }).Url); // never dropped
    }

    [Fact]
    public void KeysSaltsAndBucketsThatCannotBeUsedAreRefusedOnSave()
    {
        Assert.NotNull(GameManagerConfig.Invalid(new() { ApiKey = "a b" }, new()));
        Assert.NotNull(GameManagerConfig.Invalid(new() { ImageProxyKey = "xyz" }, new()));
        Assert.NotNull(GameManagerConfig.Invalid(new() { ImageProxySalt = "abc" }, new())); // an odd number of digits
        Assert.NotNull(GameManagerConfig.Invalid(new() { ImageBucket = "Bad_Bucket" }, new()));
        Assert.Null(GameManagerConfig.Invalid(new() { ApiKey = Key, ImageProxyKey = ProxyKey, ImageProxySalt = ProxySalt, ImageBucket = "m-images" }, new()));
        Assert.Null(GameManagerConfig.Invalid(null, new()));
        Assert.Equal("m-images", GameManagerConfig.Normalized(new() { ImageBucket = " " }).ImageBucket);
        // a stored mistake blocks nothing until GameManager is turned on
        var bad = new GameManagerConfig { Url = "nowhere" };
        Assert.Null(GameManagerConfig.Invalid(new() { Url = "nowhere" }, bad));
        Assert.NotNull(GameManagerConfig.Invalid(new() { Enabled = true, Url = "nowhere" }, bad));
    }

    [Fact]
    public void TheSecretsAreWriteOnlyAndStayWithTheirAddresses()
    {
        var settings = new JsonObject { ["gameManager"] = new JsonObject { ["url"] = Url, ["apiKey"] = Key, ["imageProxyKey"] = ProxyKey, ["imageProxySalt"] = "" } };
        GameManagerConfig.Redact(settings);
        var g = settings["gameManager"]!;
        Assert.DoesNotContain(Key, settings.ToJsonString());
        Assert.DoesNotContain(ProxyKey, settings.ToJsonString());
        Assert.Equal((true, true, false), ((bool)g["apiKeySet"]!, (bool)g["imageProxyKeySet"]!, (bool)g["imageProxySaltSet"]!));

        var stored = new AgentConfig { GameManager = new() { Url = Url, ApiKey = Key, ImageProxyUrl = Proxy, ImageProxyKey = ProxyKey, ImageProxySalt = ProxySalt } };
        GameManagerConfig Saved(GameManagerConfig sent)
        {
            var proposed = new AgentConfig { GameManager = sent };
            ConfigStore.KeepWriteOnly(proposed, stored);
            return proposed.GameManager;
        }
        var same = Saved(new() { Url = Url + "/", ImageProxyUrl = Proxy });
        Assert.Equal((Key, ProxyKey, ProxySalt), (same.ApiKey, same.ImageProxyKey, same.ImageProxySalt));
        var moved = Saved(new() { Url = "https://other.example.test", ImageProxyUrl = Proxy });
        Assert.Equal((null, ProxyKey), (moved.ApiKey, moved.ImageProxyKey));
        var proxyMoved = Saved(new() { Url = Url, ImageProxyUrl = "https://other.example.test" });
        Assert.Equal((Key, null, null), (proxyMoved.ApiKey, proxyMoved.ImageProxyKey, proxyMoved.ImageProxySalt));
        Assert.Equal("", Saved(new() { Url = Url, ApiKey = "" }).ApiKey);
        Assert.Equal("new", Saved(new() { Url = Url, ApiKey = "new" }).ApiKey);
    }

    [Fact]
    public void ThePhoneGetsNoneOfTheSettingsAndOnlyTheWidgetPaths()
    {
        using var f = new Fixture();
        var sent = JsonSerializer.Serialize(f.Config.Get().ToPublic());
        foreach (var secret in new[] { Key, "example.test", ProxyKey, ProxySalt }) Assert.DoesNotContain(secret, sent);
        foreach (var path in new[] { "/api/gamemanager", "/api/gamemanager/cover", "/api/gamemanager/play", "/api/gamemanager/open" })
            Assert.True(Lan.AllowedOverLan(new PathString(path)), path);
        Assert.False(Lan.AllowedOverLan(new PathString("/api/gamemanager/other")));
        Assert.False(new AgentConfig().GameManager.Enabled);
    }

    [Fact]
    public async Task ARefusedCoverIsLoggedOnceByKindWithoutTheAddressOrKeys()
    {
        using var f = new Fixture();
        f.Stats = Answer([Game(1, "A"), Game(2, "B")], []);
        f.Override = (r, _) => Task.FromResult(r.RequestUri!.Host == "img.example.test" ? new HttpResponseMessage(HttpStatusCode.Forbidden) : null);
        await f.Monitor.Snapshot(default);

        Assert.Null(await f.Monitor.Cover(Id(1), default));
        Assert.Null(await f.Monitor.Cover(Id(2), default));

        var log = f.Log.Text.ToString();
        Assert.Single(log.Split('\n'), l => l.Contains("covers failed (refused), check the image proxy key and salt"));
        Assert.DoesNotContain("img.example.test", log);
        Assert.DoesNotContain(ProxyKey, log);
        Assert.DoesNotContain(ProxySalt, log);
    }

    [Fact]
    public async Task ACoverThatLoadsAgainLetsTheNextFailureBeLogged()
    {
        using var f = new Fixture();
        f.Stats = Answer([Game(1, "A"), Game(2, "B"), Game(3, "C")], []);
        var refuse = true;
        f.Override = (r, _) => Task.FromResult(r.RequestUri!.Host == "img.example.test" && refuse ? new HttpResponseMessage(HttpStatusCode.Forbidden) : null);
        await f.Monitor.Snapshot(default);

        Assert.Null(await f.Monitor.Cover(Id(1), default));
        refuse = false;
        Assert.NotNull(await f.Monitor.Cover(Id(2), default));
        refuse = true;
        Assert.Null(await f.Monitor.Cover(Id(3), default));

        Assert.Equal(2, f.Log.Text.ToString().Split('\n').Count(l => l.Contains("covers failed (refused)")));
    }
}
