using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;

namespace PhoneBox.Agent;

/// <summary>The answer to Settings › Kodi › Test: whether Kodi answers there, or the kind of failure.</summary>
public sealed record KodiTestResult(bool Ok, string? ErrorKind);

/// <summary>
/// What a Kodi on the local network plays, as another player of Now playing (#1278): title, artist, position, length and
/// picture, read over its JSON-RPC interface. It only reads: the buttons of Now playing do not reach Kodi. It is asked
/// only while a widget that shows the media is on a screen (<see cref="Want"/>); the state frame uses the last reading.
/// </summary>
public sealed class KodiMonitor : BackgroundService
{
    internal const string App = "Kodi";
    internal const long WantedForMs = 15_000;
    internal const int FirstArtId = 1_000_000_000; // GET /api/art tells the two pictures apart by the id
    private const int MaxJson = 512 * 1024, MaxArt = 5 * 1024 * 1024, MaxText = 300;
    internal static readonly TimeSpan PlayingPoll = TimeSpan.FromSeconds(2), IdlePoll = TimeSpan.FromSeconds(5), FailedPoll = TimeSpan.FromSeconds(15);

    private sealed class KodiException(string kind) : Exception(kind) { public string Kind { get; } = kind; }
    private sealed record Settings(Uri Server, string? Login);
    private sealed record Reading(Settings Settings, MediaSnapshot Media);
    private sealed record Picture(Settings Settings, string Key, AlbumArt? Art, int Id);
    /// <summary>An item as Now playing shows it, and the picture Kodi names for it.</summary>
    internal sealed record Item(string Title, string Artist, string Album, string? Thumbnail, bool Music);

    private readonly ConfigStore _config;
    private readonly ILogger<KodiMonitor> _log;
    private readonly HttpClient _http;
    private readonly Func<long> _now;
    private readonly TimeSpan _limit;
    private readonly SemaphoreSlim _wake = new(0, 1);
    private volatile Reading? _last;
    private volatile Picture? _picture;
    private volatile Settings? _refused; // the sign-in Kodi did not take: not tried again until the settings change or a widget comes back on screen
    private long _wanted = long.MinValue / 2;
    private int _artId = FirstArtId, _failures;

    public KodiMonitor(ConfigStore config, ILogger<KodiMonitor> log) : this(config, log, KlipperMonitor.NewClient(Dns.GetHostAddressesAsync)) { }

    internal KodiMonitor(ConfigStore config, ILogger<KodiMonitor> log, HttpClient http, Func<long>? now = null, TimeSpan? limit = null)
    {
        _config = config;
        _log = log;
        _http = http; // local addresses only, no redirects, no proxy, no cookies
        _now = now ?? (() => Environment.TickCount64);
        _limit = limit ?? TimeSpan.FromSeconds(5);
    }

    private Settings? Current()
    {
        var c = _config.Get().Kodi;
        return c.Enabled && KodiConfig.Server(c) is { } server ? new(server, KodiConfig.Login(c.User, c.Password)) : null;
    }

    private bool Wanted => _now() - Interlocked.Read(ref _wanted) < WantedForMs;

    /// <summary>A widget that shows the media asks (GET /api/media): Kodi is read while that goes on.</summary>
    public void Want()
    {
        var before = Interlocked.Exchange(ref _wanted, _now());
        if (_now() - before < WantedForMs) return;
        _refused = null; // nobody looked for a while: the password may have been put right meanwhile, here or in Kodi
        try { _wake.Release(); } catch (SemaphoreFullException) { } // already waking
    }

    /// <summary>The last reading, carried forward to now; null while Kodi is off, plays nothing or nobody looks. Never waits.</summary>
    public MediaSnapshot? Peek()
    {
        if (_last is not { } last || !Wanted || Current() != last.Settings) return null;
        var m = last.Media;
        if (!m.Playing) return m;
        var stamp = Stopwatch.GetTimestamp();
        var elapsed = Stopwatch.GetElapsedTime(m.SampledAt, stamp).TotalMilliseconds;
        return m with { PosMs = MediaTimeline.AdvancePositionMs(m.PosMs, elapsed, true, m.PlaybackRate, m.DurMs), SampledAt = stamp };
    }

    /// <summary>The picture with this id, if it is the one shown now.</summary>
    public AlbumArt? Art(int id) => _picture is { Art: { } art } p && p.Id == id && p.Settings == Current() ? art : null;

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                if (!Wanted) { Show(null); await _wake.WaitAsync(ct); continue; }
                await _wake.WaitAsync(await ReadOnce(ct), ct);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        finally { _last = null; _picture = null; }
    }

    private void Show(Reading? next)
    {
        var before = _last;
        _last = next;
        if (next is null) _picture = null;
        if (StateSignal.MediaChanged(before?.Media, next?.Media)) StateSignal.Poke();
    }

    /// <summary>One reading; how long to wait for the next one.</summary>
    internal async Task<TimeSpan> ReadOnce(CancellationToken ct)
    {
        var now = Current();
        if (now != _refused) _refused = null; // other settings, or turned off, in between: the same ones may be tried again
        if (now is not { } s || s == _refused) { Show(null); return IdlePoll; }
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(_limit);
        try
        {
            var read = await ReadPlayer(s, limit.Token);
            if (_failures > 1) _log.LogInformation("kodi: answers again");
            _failures = 0;
            if (Current() != s) return TimeSpan.Zero; // changed meanwhile: not shown, read again with the new settings
            if (read is not var (item, media)) { Show(null); return IdlePoll; }
            var key = $"{item.Thumbnail}\n{item.Title}";
            var known = _picture is { } p && p.Settings == s && p.Key == key ? p : null;
            Show(new(s, media with { ArtId = known is { Art: not null } ? known.Id : 0 }));
            if (known is null)
            {
                var art = item.Thumbnail is null ? null : await ReadArt(s, item.Thumbnail, ct);
                if (Current() != s) return TimeSpan.Zero;
                _picture = new(s, key, art, ++_artId); // a picture that can't be read is not asked for again for this item
                if (art is not null) Show(new(s, media with { ArtId = _artId }));
            }
            return media.Playing ? PlayingPoll : IdlePoll;
        }
        catch (Exception) when (ct.IsCancellationRequested) { throw new OperationCanceledException(ct); }
        catch (Exception e)
        {
            var kind = KindOf(e, limit.Token);
            if (kind == "auth") _refused = s;
            // one missed answer does not take the song off the panel
            if (++_failures == 1 && kind != "auth") return PlayingPoll;
            if (_failures == 2 || kind == "auth") _log.LogInformation("kodi: {Kind}", kind); // never the address
            Show(null);
            return FailedPoll;
        }
    }

    private async Task<(Item Item, MediaSnapshot Media)?> ReadPlayer(Settings s, CancellationToken ct)
    {
        using var active = await Call(s, """[{"jsonrpc":"2.0","id":1,"method":"Player.GetActivePlayers"}]""", ct);
        if (Result(active, 1) is not { ValueKind: JsonValueKind.Array } players) throw new KodiException("notKodi");
        // music under a slide show is the one to show; pictures are no media
        var player = players.EnumerateArray().FirstOrDefault(p => Str(p, "type") is "video" or "audio");
        if (player.ValueKind != JsonValueKind.Object || Int(player, "playerid") is not { } id) return null;

        using var doc = await Call(s, $$$"""
            [{"jsonrpc":"2.0","id":2,"method":"Player.GetItem","params":{"playerid":{{{id}}},"properties":["title","artist","albumartist","album","showtitle","season","episode","year","channel","thumbnail"]}},
             {"jsonrpc":"2.0","id":3,"method":"Player.GetProperties","params":{"playerid":{{{id}}},"properties":["time","totaltime","speed","live"]}}]
            """, ct);
        var sampledAt = Stopwatch.GetTimestamp();
        // an error here is a player that stopped between the two calls
        if (Prop(Result(doc, 2), "item") is not { } node || Result(doc, 3) is not { ValueKind: JsonValueKind.Object } state) return null;
        if (ItemOf(node, Str(player, "type") == "audio") is not { } item) return null;
        var speed = Int(state, "speed") ?? 0;
        var live = Prop(state, "live") is { ValueKind: JsonValueKind.True };
        return (item, new MediaSnapshot(App, item.Title, item.Artist, item.Album, speed != 0, Millis(state, "time"), live ? 0 : Millis(state, "totaltime"), 0, false,
            speed > 0 ? speed : 1) { SampledAt = sampledAt, ReadOnly = true, NotMusic = !item.Music });
    }

    /// <summary>Two lines for any item: a song's artist and album, an episode's series and number, a film's year, a channel's name.</summary>
    internal static Item? ItemOf(JsonElement node, bool audio)
    {
        var type = Str(node, "type");
        string title = Text(node, "title"), label = Text(node, "label"), album = Text(node, "album");
        var artist = Names(node, "artist") is { Length: > 0 } names ? names : Names(node, "albumartist");
        var music = type is "song" or "musicvideo" || (audio && type is not "channel" && artist.Length > 0);
        if (title.Length == 0) title = label;
        if (!music)
            (artist, album) = Text(node, "showtitle") is { Length: > 0 } show ? (show, Episode(Int(node, "season"), Int(node, "episode")))
                : type == "channel" ? (Text(node, "channel") is { Length: > 0 } channel ? channel : label, "")
                : ("", Int(node, "year") is > 1800 and < 3000 and var year ? year.ToString() : "");
        if (artist == title) artist = "";
        if (title.Length == 0) return null;
        return new(title, artist, album, Str(node, "thumbnail") is { Length: > 0 and <= 4096 } picture ? picture : null, music);

        static string Episode(int? season, int? episode) => season is >= 0 && episode is > 0 ? $"S{season:00}E{episode:00}" : "";
    }

    /// <summary>Only from Kodi's own web server, whatever address the picture has; null when there is none to show.</summary>
    private async Task<AlbumArt?> ReadArt(Settings s, string picture, CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct); // its own: a slow picture is no missed answer
        limit.CancelAfter(_limit);
        try
        {
            using var request = Request(s, HttpMethod.Get, "image/" + Uri.EscapeDataString(picture));
            var data = await Send(request, MaxArt, limit.Token);
            return PictureType(data) is { } type ? new AlbumArt(data, type) : null;
        }
        catch (Exception) when (!ct.IsCancellationRequested) { return null; }
    }

    /// <summary>By its first bytes: Kodi names no usable type for a picture out of its cache.</summary>
    internal static string? PictureType(ReadOnlySpan<byte> d) =>
        d.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF]) ? "image/jpeg"
        : d.StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47]) ? "image/png"
        : d.Length > 12 && d.StartsWith("RIFF"u8) && d[8..12].SequenceEqual("WEBP"u8) ? "image/webp" : null;

    /// <summary>Settings › Kodi › Test: the Kodi typed on the page, with the typed or the stored password.</summary>
    internal async Task<KodiTestResult> Test(KodiConfig? sent, CancellationToken ct)
    {
        if (KodiConfig.Server(sent) is not { } server) return new(false, "config");
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(_limit);
        try
        {
            var s = new Settings(server, KodiConfig.Login(sent!.User?.Trim(), KodiConfig.PasswordFor(sent, _config.Get().Kodi)));
            using var doc = await Call(s, """[{"jsonrpc":"2.0","id":1,"method":"JSONRPC.Ping"}]""", limit.Token);
            var ok = Result(doc, 1) is { ValueKind: JsonValueKind.String } pong && pong.GetString() == "pong";
            if (ok && s == _refused) _refused = null; // the same password, set in Kodi meanwhile
            return ok ? new(true, null) : new(false, "notKodi");
        }
        catch (Exception) when (ct.IsCancellationRequested) { throw new OperationCanceledException(ct); }
        catch (Exception e) { return new(false, KindOf(e, limit.Token)); }
    }

    private static string KindOf(Exception e, CancellationToken limit) => e switch
    {
        KodiException k => k.Kind,
        JsonException => "notKodi",
        _ when e is KlipperMonitor.NotLocalException || e.InnerException is KlipperMonitor.NotLocalException => "config",
        _ => "unreachable",
    };

    private static HttpRequestMessage Request(Settings s, HttpMethod method, string path)
    {
        var request = new HttpRequestMessage(method, new Uri(s.Server, path));
        if (s.Login is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Basic", s.Login);
        return request;
    }

    private async Task<JsonDocument> Call(Settings s, string body, CancellationToken ct)
    {
        using var request = Request(s, HttpMethod.Post, "jsonrpc");
        request.Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json");
        return JsonDocument.Parse(await Send(request, MaxJson, ct));
    }

    private async Task<byte[]> Send(HttpRequestMessage request, int max, CancellationToken ct)
    {
        using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden) throw new KodiException("auth");
        if (!response.IsSuccessStatusCode || response.Content.Headers.ContentLength > max) throw new KodiException("notKodi");
        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var buffer = new MemoryStream();
        var chunk = new byte[16384];
        for (int read; (read = await stream.ReadAsync(chunk, ct)) > 0;)
        {
            if (buffer.Length + read > max) throw new KodiException("notKodi");
            buffer.Write(chunk, 0, read);
        }
        return buffer.ToArray();
    }

    // ---------------------------------------------------------------- JSON

    /// <summary>The result of one call of a batch: the answers may come in any order. Null for an error.</summary>
    private static JsonElement? Result(JsonDocument doc, int id)
    {
        if (doc.RootElement.ValueKind != JsonValueKind.Array) return null;
        foreach (var answer in doc.RootElement.EnumerateArray())
            if (Int(answer, "id") == id) return Prop(answer, "result");
        return null;
    }

    private static JsonElement? Prop(JsonElement? node, string name) =>
        node is { ValueKind: JsonValueKind.Object } n && n.TryGetProperty(name, out var value) ? value : null;
    private static string? Str(JsonElement? node, string name) => Prop(node, name) is { ValueKind: JsonValueKind.String } v ? v.GetString() : null;
    private static int? Int(JsonElement? node, string name) => Prop(node, name) is { ValueKind: JsonValueKind.Number } v && v.TryGetInt32(out var i) ? i : null;
    private static string Text(JsonElement? node, string name) => JellyfinMonitor.Clean(Str(node, name), MaxText) ?? "";
    private static string Names(JsonElement? node, string name) => Prop(node, name) is not { ValueKind: JsonValueKind.Array } list ? ""
        : JellyfinMonitor.Clean(string.Join(", ", list.EnumerateArray().Where(n => n.ValueKind == JsonValueKind.String).Select(n => n.GetString()).Where(n => !string.IsNullOrWhiteSpace(n))), MaxText) ?? "";
    private static long Millis(JsonElement? node, string name)
    {
        var t = Prop(node, name);
        return Math.Max(0, (Int(t, "hours") ?? 0) * 3_600_000L + (Int(t, "minutes") ?? 0) * 60_000L + (Int(t, "seconds") ?? 0) * 1000L + (Int(t, "milliseconds") ?? 0));
    }

    public override void Dispose() { base.Dispose(); _http.Dispose(); }
}
