using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using PhoneBox.Agent;
using Xunit;

/// <summary>Synced lyrics from the user's own .lrc files (#669): found by name, before LRCLIB, and without its lookup.</summary>
public sealed class LyricsFilesTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("phonebox-lrc-").FullName;
    private string Music => Path.Combine(_dir, "music");

    public LyricsFilesTests() => Directory.CreateDirectory(Music);
    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    private void Put(string name, string text, Encoding? encoding = null)
    {
        var path = Path.Combine(Music, name.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text, encoding ?? new UTF8Encoding(false));
    }

    private string? Words(string title, string artist) => new LyricsFiles().Find(Music, title, artist)?.Synced;

    [Theory]
    [InlineData("Daft Punk - Get Lucky.lrc", "Get Lucky", "Daft Punk")]
    [InlineData("daft_punk_-_get_lucky.LRC", "Get Lucky", "Daft Punk")]
    [InlineData("Daft Punk - Get Lucky (feat. Pharrell Williams).lrc", "Get Lucky", "Daft Punk, Pharrell Williams")]
    [InlineData("Daft Punk - Get Lucky.lrc", "Get Lucky (feat. Pharrell Williams) - 2023 Remaster", "Daft Punk")]
    [InlineData("08. Daft Punk - Get Lucky.lrc", "Get Lucky", "Daft Punk")]
    [InlineData("50 Cent - In da Club.lrc", "In Da Club", "50 Cent")]
    [InlineData("Halo - Beyonce.lrc", "Halo", "Beyoncé")]
    [InlineData("Daft Punk/Random Access Memories/08 Get Lucky.lrc", "Get Lucky", "Daft Punk")]
    [InlineData("AC-DC - Back in Black.lrc", "Back In Black", "AC/DC")]
    [InlineData("米津玄師 - Lemon.lrc", "Lemon", "米津玄師")]
    public void AFileIsFoundByItsName(string file, string title, string artist)
    {
        Put("Other/Somebody - Something.lrc", "[00:01.00]no");
        Put(file, "[00:01.00]yes");
        Assert.Equal("[00:01.00]yes", Words(title, artist));
    }

    [Fact]
    public void AnotherSongIsNotTaken()
    {
        Put("Artist - Home Alone.lrc", "[00:01.00]no");
        Put("Artist - Home (Live).lrc", "[00:01.00]no"); // another recording: its times would be wrong
        Put("Loose/Home.lrc", "[ar:Somebody else]\n[00:01.00]no");
        Assert.Null(Words("Home", "Artist"));
        Put("Loose/03 Home.lrc", "[ar: Artist]\n[00:01.00]tagged");
        Assert.Equal("[00:01.00]tagged", Words("Home", "Artist"));
    }

    [Fact]
    public void ATitleNeverLeadsOutOfTheFolder()
    {
        File.WriteAllText(Path.Combine(_dir, "secret.lrc"), "[00:01.00]secret");
        File.WriteAllText(Path.Combine(Music, "A - secret.txt"), "[00:01.00]not lyrics");
        foreach (var title in new[] { "../secret", @"..\secret", Path.Combine(_dir, "secret"), "secret", new string('(', 5000) + " remaster" })
            Assert.Null(Words(title, "A"));
        Assert.Null(new LyricsFiles().Find("music", "secret", "A")); // not a full path
        Assert.Null(new LyricsFiles().Find(Path.GetPathRoot(_dir), "secret", "A")); // a whole drive
        Assert.Null(new LyricsFiles().Count(Path.Combine(_dir, "missing")));
    }

    [Fact]
    public void WordMarksGoAndTheFilesOwnOffsetIsApplied()
    {
        var synced = LyricsFiles.Parse("[ti:Song]\r\n[offset:+500]\r\n[00:01.20]<00:01.20>One <00:01.60>two<00:02.00>\r\n[01:00.00][01:10.5]again\r\n[00:00.10]start")!;
        Assert.Equal("[00:00.700]One two\n[00:59.500][01:10.000]again\n[00:00.000]start", synced.Synced);
        Assert.Equal("file", synced.Source);
        var plain = LyricsFiles.Parse("[ar:X]\nFirst\n\nSecond [chorus]\n")!;
        Assert.Null(plain.Synced);
        Assert.Equal("First\n\nSecond [chorus]", plain.Plain);
        Assert.Null(LyricsFiles.Parse("[ti:Song]\n[00:01.00]\n"));
        Assert.Null(LyricsFiles.Parse("  "));
    }

    [Fact]
    public void AFileWithoutWordsGivesWayToTheNext()
    {
        Put("A - Song.lrc", "[ti:Song]\n[00:01.00]");
        Put("Album/01 A - Song.lrc", "[00:01.00]words");
        Assert.Equal("[00:01.00]words", Words("Song", "A"));
        // half a character at the cut, or from the player itself, is no error
        Assert.Null(Words(new string('x', LyricsFiles.MaxNameLength - 1) + "🎵", "A"));
        Assert.Null(Words("Song", "\ud83c"));
    }

    [Fact]
    public void OldEncodingsAreRead()
    {
        Put("A - Utf16.lrc", "[00:01.00]çalışır", Encoding.Unicode);
        Put("A - Mark.lrc", "[00:01.00]çalışır", new UTF8Encoding(true));
        Put("A - Latin.lrc", "[00:01.00]déjà vu", Encoding.Latin1);
        Assert.Equal("[00:01.00]çalışır", Words("Utf16", "A"));
        Assert.Equal("[00:01.00]çalışır", Words("Mark", "A"));
        Assert.Equal("[00:01.00]déjà vu", Words("Latin", "A"));
    }

    [Fact]
    public void ANewFileIsSeenAfterAMiss()
    {
        var now = 0L;
        var files = new LyricsFiles(() => now);
        Assert.Null(files.Find(Music, "New", "A"));
        Put("A - New.lrc", "[00:01.00]new");
        now = LyricsFiles.RereadAfterMissMs - 1;
        Assert.Null(files.Find(Music, "New", "A")); // the folder is not read for every miss
        now++;
        Assert.NotNull(files.Find(Music, "New", "A"));
    }

    private sealed class Lrclib : HttpMessageHandler
    {
        public int Asked;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Interlocked.Increment(ref Asked);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""[{"trackName":"Net","artistName":"A","duration":200,"syncedLyrics":"[00:01.00]net","plainLyrics":"net"}]""", Encoding.UTF8, "application/json") });
        }
    }

    [Fact]
    public async Task TheFolderComesFirstAndLrclibOnlyForAWidgetThatMayAskIt()
    {
        Put("A - Own.lrc", "[00:01.00]own");
        var path = Path.Combine(_dir, "config.json");
        File.WriteAllText(path, JsonSerializer.Serialize(new { lyrics = new { folder = Music }, pages = new[] { new { id = "p", title = "P", enabled = true, widgets = new object[] {
            new { id = "on", type = "lyrics", x = 0, y = 0, w = 6, h = 3, options = new { lookup = true } },
            new { id = "off", type = "lyrics", x = 6, y = 0, w = 6, h = 3, options = new { lookup = false } },
            new { id = "clock", type = "clock", x = 0, y = 3, w = 6, h = 3 } } } } }));
        var lrclib = new Lrclib();
        using var lyrics = new LyricsService(new ConfigStore(path), NullLogger<LyricsService>.Instance, lrclib);
        Task<LyricsResult> Ask(string title, string widget) => lyrics.ForAsync(new MediaSnapshot("Spotify", title, "A", "", true, 1000, 200_000, 0, true), null, "p/" + widget, CancellationToken.None);

        foreach (var widget in new[] { "on", "off" })
        {
            var own = await Ask("Own", widget);
            Assert.Equal(("ok", "[00:01.00]own", "file"), (own.Status, own.Synced, own.Source));
        }
        Assert.Equal(0, lrclib.Asked);
        var net = await Ask("Net", "on");
        Assert.Equal(("ok", "[00:01.00]net", null), (net.Status, net.Synced, net.Source));
        Assert.True(lrclib.Asked > 0);
        var asked = lrclib.Asked;
        Assert.Equal("notfound", (await Ask("Net", "off")).Status); // not the answer the other widget got
        Assert.Equal("off", (await Ask("Own", "clock")).Status);
        Assert.Equal(asked, lrclib.Asked);
    }

    [Fact]
    public void ThePhoneLearnsOnlyThatThereIsAFolder()
    {
        var path = Path.Combine(_dir, "config.json");
        File.WriteAllText(path, JsonSerializer.Serialize(new { lyrics = new { folder = " " + Music + " " } }));
        var json = JsonSerializer.Serialize(new ConfigStore(path).Get().ToPublic(), JsonSerializerOptions.Web);
        Assert.Contains("\"lyrics\":{\"files\":true}", json);
        Assert.DoesNotContain(JsonSerializer.Serialize(Music).Trim('"'), json);
        Assert.False(Lan.AllowedOverLan(new PathString("/api/lyrics/files")));
        File.WriteAllText(path, """{"lyrics":null}""");
        Assert.Contains("\"lyrics\":{\"files\":false}", JsonSerializer.Serialize(new ConfigStore(path).Get().ToPublic(), JsonSerializerOptions.Web));
    }
}
