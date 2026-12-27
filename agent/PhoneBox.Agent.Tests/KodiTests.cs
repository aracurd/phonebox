using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using PhoneBox.Agent;
using Xunit;

/// <summary>Kodi in Now playing, against made-up answers written after Kodi's JSON-RPC schema (types.json, methods.json of Omega).</summary>
public sealed class KodiTests
{
    private const string Password = "s3cret-word";
    private static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 1, 2, 3];

    private sealed class Fixture : HttpMessageHandler
    {
        private static int _writes;
        private readonly string _dir = Path.Combine(Path.GetTempPath(), "phonebox-kodi-" + Guid.NewGuid().ToString("N"));
        public readonly ConfigStore Config;
        public readonly KodiMonitor Monitor;
        public readonly List<(string Path, string? Auth, string Body)> Calls = [];
        public long Clock = 1_000_000;
        public bool SlowPictures;
        public string Players = """[{"playerid":0,"playertype":"internal","type":"audio"}]""";
        public string Item = """{"label":"01. Song","title":"Song","artist":["One","Two"],"album":"Album","type":"song","thumbnail":"image://music@D%3a%5cSong.mp3/"}""";
        public string State = """{"live":false,"speed":1,"time":{"hours":0,"minutes":1,"seconds":2,"milliseconds":500},"totaltime":{"hours":1,"minutes":0,"seconds":0,"milliseconds":0}}""";
        public Func<HttpRequestMessage, HttpResponseMessage?>? Override;

        public Fixture(TimeSpan? limit = null)
        {
            Directory.CreateDirectory(_dir);
            Write();
            Config = new ConfigStore(Path.Combine(_dir, "config.json"));
            Monitor = new(Config, NullLogger<KodiMonitor>.Instance, new HttpClient(this, false), () => Clock, limit);
            Monitor.Want();
        }

        public void Write(bool enabled = true, string host = "192.168.1.20", string password = Password)
        {
            var path = Path.Combine(_dir, "config.json");
            File.WriteAllText(path, JsonSerializer.Serialize(new { kodi = new { enabled, host, port = 8080, user = "kodi", password } }));
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddSeconds(Interlocked.Increment(ref _writes)));
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
        {
            var body = r.Content is null ? "" : await r.Content.ReadAsStringAsync(ct);
            Calls.Add((r.RequestUri!.AbsolutePath, r.Headers.Authorization?.ToString(), body));
            if (Override?.Invoke(r) is { } custom) return custom;
            if (SlowPictures && r.RequestUri.AbsolutePath.StartsWith("/image/")) await Task.Delay(Timeout.Infinite, ct);
            if (r.RequestUri.AbsolutePath.StartsWith("/image/")) return new(HttpStatusCode.OK) { Content = new ByteArrayContent(Jpeg) };
            return Json(body.Contains("GetActivePlayers") ? $$"""[{"id":1,"jsonrpc":"2.0","result":{{Players}}}]"""
                : body.Contains("Ping") ? """[{"id":1,"jsonrpc":"2.0","result":"pong"}]"""
                // the answers of a batch may come in any order
                : $$$"""[{"id":3,"jsonrpc":"2.0","result":{{{State}}}},{"id":2,"jsonrpc":"2.0","result":{"item":{{{Item}}}}}]""");
        }

        public static HttpResponseMessage Json(string text) => new(HttpStatusCode.OK) { Content = new StringContent(text, Encoding.UTF8, "application/json") };

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (disposing) { Monitor.Dispose(); try { Directory.Delete(_dir, true); } catch (IOException) { } }
        }
    }

    [Fact]
    public async Task ASongIsShownWithItsPositionAndPicture()
    {
        using var f = new Fixture();
        Assert.Equal(KodiMonitor.PlayingPoll, await f.Monitor.ReadOnce(default));
        var m = f.Monitor.Peek()!;
        Assert.Equal(("Kodi", "Song", "One, Two", "Album", true, 3_600_000L), (m.App, m.Title, m.Artist, m.Album, m.Playing, m.DurMs));
        Assert.InRange(m.PosMs, 62_500, 72_500);
        Assert.True(m.ReadOnly);
        Assert.False(m.CanSeek);
        Assert.False(m.NotMusic);
        Assert.Equal(Jpeg, f.Monitor.Art(m.ArtId)!.Bytes);
        Assert.Equal("image/jpeg", f.Monitor.Art(m.ArtId)!.Mime);
        Assert.Null(f.Monitor.Art(m.ArtId + 1));
        // the whole image:// address is one part of the path, sent with the sign-in, and read once
        Assert.Equal("/image/image%3A%2F%2Fmusic%40D%253a%255cSong.mp3%2F", f.Calls[2].Path);
        Assert.All(f.Calls, c => Assert.Equal("Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes("kodi:" + Password)), c.Auth));
        await f.Monitor.ReadOnce(default);
        Assert.Single(f.Calls, c => c.Path.StartsWith("/image/"));
        Assert.Equal(m.ArtId, f.Monitor.Peek()!.ArtId);
    }

    [Theory]
    [InlineData("""{"label":"Film","title":"Film","type":"movie","year":2019}""", "Film", "", "2019")]
    [InlineData("""{"label":"Pilot","title":"Pilot","type":"episode","showtitle":"Show","season":1,"episode":2}""", "Pilot", "Show", "S01E02")]
    [InlineData("""{"label":"News 1","title":"Evening","type":"channel","channel":"News 1"}""", "Evening", "News 1", "")]
    [InlineData("""{"label":"holiday.mkv","title":"","type":"unknown","season":-1,"episode":-1,"year":1601}""", "holiday.mkv", "", "")]
    public async Task AFilmIsNotTakenForASong(string item, string title, string artist, string album)
    {
        using var f = new Fixture { Players = """[{"playerid":1,"playertype":"internal","type":"video"}]""", Item = item };
        await f.Monitor.ReadOnce(default);
        var m = f.Monitor.Peek()!;
        Assert.Equal((title, artist, album, true, 0), (m.Title, m.Artist, m.Album, m.NotMusic, m.ArtId));
        Assert.DoesNotContain("notMusic", JsonSerializer.Serialize(m, JsonSerializerOptions.Web));
    }

    [Fact]
    public async Task PausedPicturesAndAStoppedPlayer()
    {
        using var f = new Fixture { State = """{"live":true,"speed":0,"time":{"hours":0,"minutes":0,"seconds":9,"milliseconds":0},"totaltime":{"hours":0,"minutes":30,"seconds":0,"milliseconds":0}}""" };
        Assert.Equal(KodiMonitor.IdlePoll, await f.Monitor.ReadOnce(default)); // nothing moves: asked less often
        var m = f.Monitor.Peek()!;
        Assert.Equal((false, 9_000L, 0L), (m.Playing, m.PosMs, m.DurMs)); // live: no length

        // it stopped between the two calls
        f.Override = r => r.Content!.ReadAsStringAsync().Result.Contains("GetItem")
            ? Fixture.Json("""[{"id":2,"jsonrpc":"2.0","error":{"code":-32100,"message":"Failed to execute method."}},{"id":3,"jsonrpc":"2.0","error":{"code":-32100,"message":"Failed to execute method."}}]""") : null;
        Assert.Equal(KodiMonitor.IdlePoll, await f.Monitor.ReadOnce(default));
        Assert.Null(f.Monitor.Peek());

        f.Override = null;
        f.Players = """[{"playerid":2,"playertype":"internal","type":"picture"}]""";
        await f.Monitor.ReadOnce(default);
        Assert.Null(f.Monitor.Peek());
    }

    [Fact]
    public async Task AWrongPasswordIsNotTriedAgainUntilItChanges()
    {
        using var f = new Fixture { Override = _ => new(HttpStatusCode.Unauthorized) };
        await f.Monitor.ReadOnce(default);
        await f.Monitor.ReadOnce(default);
        Assert.Single(f.Calls);
        f.Clock += KodiMonitor.WantedForMs; // off the screen for a while, and back on it: once more
        f.Monitor.Want();
        await f.Monitor.ReadOnce(default);
        await f.Monitor.ReadOnce(default);
        Assert.Equal(2, f.Calls.Count);
        f.Override = null;
        f.Write(password: "other");
        await f.Monitor.ReadOnce(default);
        Assert.NotNull(f.Monitor.Peek());
        f.Write(); // back to the first one: tried again
        await f.Monitor.ReadOnce(default);
        Assert.NotNull(f.Monitor.Peek());
    }

    [Fact]
    public async Task OneMissedAnswerKeepsTheSongTheSecondTakesItOff()
    {
        using var f = new Fixture();
        await f.Monitor.ReadOnce(default);
        f.Override = _ => throw new HttpRequestException("gone");
        Assert.Equal(KodiMonitor.PlayingPoll, await f.Monitor.ReadOnce(default));
        Assert.NotNull(f.Monitor.Peek());
        Assert.Equal(KodiMonitor.FailedPoll, await f.Monitor.ReadOnce(default));
        Assert.Null(f.Monitor.Peek());
    }

    [Fact]
    public async Task APictureThatNeverComesDoesNotTakeTheSongOff()
    {
        using var f = new Fixture(TimeSpan.FromMilliseconds(300)) { SlowPictures = true };
        for (var i = 0; i < 3; i++) Assert.Equal(KodiMonitor.PlayingPoll, await f.Monitor.ReadOnce(default));
        Assert.Equal(("Song", 0), (f.Monitor.Peek()!.Title, f.Monitor.Peek()!.ArtId));
        Assert.Single(f.Calls, c => c.Path.StartsWith("/image/")); // nor is it asked for again and again
    }

    [Fact]
    public async Task NothingIsShownOnceNobodyLooksOrItIsTurnedOff()
    {
        using var f = new Fixture();
        await f.Monitor.ReadOnce(default);
        f.Clock += KodiMonitor.WantedForMs;
        Assert.Null(f.Monitor.Peek());
        f.Monitor.Want();
        var id = f.Monitor.Peek()!.ArtId;
        f.Write(enabled: false);
        Assert.Null(f.Monitor.Peek());
        Assert.Null(f.Monitor.Art(id));
        var asked = f.Calls.Count;
        await f.Monitor.ReadOnce(default);
        Assert.Equal(asked, f.Calls.Count);
    }

    [Fact]
    public async Task TheTestSaysWhatIsWrong()
    {
        using var f = new Fixture();
        Assert.Equal(new KodiTestResult(true, null), await f.Monitor.Test(new() { Host = "192.168.1.20", User = "kodi" }, default));
        Assert.StartsWith("Basic ", f.Calls[^1].Auth); // the stored password, for the same Kodi
        await f.Monitor.Test(new() { Host = "192.168.1.99" }, default);
        Assert.Null(f.Calls[^1].Auth); // never to another one
        Assert.Equal("config", (await f.Monitor.Test(new() { Host = "203.0.113.5" }, default)).ErrorKind);
        f.Override = _ => new(HttpStatusCode.Unauthorized);
        Assert.Equal("auth", (await f.Monitor.Test(new() { Host = "kodi.lan" }, default)).ErrorKind);
        f.Override = _ => Fixture.Json("<html>");
        Assert.Equal("notKodi", (await f.Monitor.Test(new() { Host = "kodi.lan" }, default)).ErrorKind);
        f.Override = _ => throw new HttpRequestException("refused");
        Assert.Equal("unreachable", (await f.Monitor.Test(new() { Host = "kodi.lan" }, default)).ErrorKind);
        using var outside = new KodiMonitor(f.Config, NullLogger<KodiMonitor>.Instance, KlipperMonitor.NewClient((_, _) => Task.FromResult(new[] { IPAddress.Parse("203.0.113.5") })));
        Assert.Equal("config", (await outside.Test(new() { Host = "kodi.example.test" }, default)).ErrorKind);
    }

    [Theory]
    [InlineData("192.168.1.20", true)]
    [InlineData("libreelec.local", true)]
    [InlineData("fe80::1", true)]
    [InlineData("8.8.8.8", false)]
    [InlineData("http://192.168.1.20", false)]
    [InlineData("user@host", false)]
    public void OnlyANameOrALocalAddressIsTaken(string host, bool ok)
    {
        Assert.Equal(ok, KodiConfig.Server(new() { Host = host }) is not null);
        Assert.Equal(ok, KodiConfig.Invalid(new() { Host = host }, new()) is null);
        Assert.Null(KodiConfig.Invalid(new() { Host = "kodi", Port = 0 }, new())); // an emptied port is Kodi's own
        Assert.Null(KodiConfig.Invalid(new() { Host = host }, new() { Host = host })); // a stored one does not block other settings
    }

    [Fact]
    public void ThePasswordIsWriteOnlyAndStaysWithItsKodi()
    {
        var settings = new JsonObject { ["kodi"] = new JsonObject { ["host"] = "kodi", ["password"] = Password } };
        KodiConfig.Redact(settings);
        Assert.DoesNotContain(Password, settings.ToJsonString());
        Assert.True((bool)settings["kodi"]!["passwordSet"]!);

        var stored = new AgentConfig { Kodi = new() { Host = "kodi", User = "me", Password = Password } };
        string? Saved(KodiConfig sent)
        {
            var proposed = new AgentConfig { Kodi = sent };
            ConfigStore.KeepWriteOnly(proposed, stored);
            return proposed.Kodi.Password;
        }
        Assert.Equal(Password, Saved(new() { Host = "KODI ", User = "me" }));
        Assert.Equal("", Saved(new() { Host = "kodi", User = "me", Password = "" }));
        Assert.Null(Saved(new() { Host = "other", User = "me" }));
        Assert.Null(Saved(new() { Host = "kodi", User = "me", Port = 81 }));
        Assert.Null(Saved(new() { Host = "kodi", User = "you" }));
    }

    [Fact]
    public void ThePhoneGetsNoneOfTheSettings()
    {
        using var f = new Fixture();
        var sent = JsonSerializer.Serialize(f.Config.Get().ToPublic());
        Assert.DoesNotContain(Password, sent);
        Assert.DoesNotContain("192.168.1.20", sent);
        Assert.False(Lan.AllowedOverLan(new PathString("/api/kodi/test")));
    }
}
