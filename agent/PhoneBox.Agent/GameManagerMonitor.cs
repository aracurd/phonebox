using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace PhoneBox.Agent;

/// <summary>A cover's crop box, as fractions of the picture (0 to 1).</summary>
public sealed record GameManagerFocus(double X, double Y, double W, double H);

/// <summary>
/// A game as the phone gets it. <c>Id</c> is the game's id ("D" format). <c>Cover</c> is the id to ask the agent's cover
/// endpoint for; null when the game has no banner or no image proxy is set.
/// </summary>
public sealed record GameManagerItem(string Id, string Name, string? Cover, GameManagerFocus? Focus, DateTimeOffset? AddedAt, string? Developer);

/// <summary>
/// The widget's answer. <c>State</c> is "off", "setup" (no usable address or key), "ok" or "error" with <c>ErrorKind</c>.
/// <c>Continue</c> is what was played last, <c>Latest</c> what was added last.
/// </summary>
public sealed record GameManagerSnapshot(string State, string? ErrorKind, IReadOnlyList<GameManagerItem> Continue, IReadOnlyList<GameManagerItem> Latest);

/// <summary>
/// Reads the GameManager API for the GameManager widget: the games played last and added last. It only sends GET requests.
/// Nothing is asked unless a phone asks for the widget's data while an enabled page shows the widget, and then one read at a
/// time, shared by every phone for the widgets' refresh time. Covers come from the image proxy by a signed address, only for
/// the ids the last read gave out. Starting or opening a game hands a gamemanager:// link to the system, only for those ids
/// and only as the asking widget allows. Failures are kept as a kind: their text can name the address.
/// </summary>
public sealed class GameManagerMonitor : IDisposable
{
    public const string WidgetType = "gamemanager";
    internal const int MaxItems = 20, MaxName = 200, MaxBanner = 200;
    internal const int DefaultRefreshMin = 5;
    /// <summary>A failed read is tried again sooner than the refresh time: the API may just have restarted.</summary>
    internal const long ErrorMs = 30_000;
    private const int MaxJson = 8 * 1024 * 1024, MaxCover = 2 * 1024 * 1024, MaxCachedCovers = 64;
    private static readonly string[] CoverTypes = ["image/jpeg", "image/png", "image/webp", "image/gif", "image/avif"];

    private sealed class GameManagerException(string kind) : Exception(kind) { public string Kind { get; } = kind; }

    /// <summary>The image proxy: its address, hex key and salt, and the bucket.</summary>
    private sealed record Covers(Uri Proxy, string Key, string Salt, string Bucket);
    private sealed record Settings(Uri Api, string Key, Covers? Covers);
    private sealed record Job(Settings Settings, long RefreshMs);
    /// <summary>An answer with the banner of each id it gave a cover to.</summary>
    private sealed record Read(Job Job, long At, long Ttl, GameManagerSnapshot Value, IReadOnlyDictionary<string, string> Banners);
    private sealed record CoverKey(Covers Covers, string Id, string Banner);

    /// <summary>A refused start: a code the phone translates (off, unknown, notAllowed, unsupported, failed) and an English text.</summary>
    public sealed record LaunchError(string Code, string Error);

    private readonly ConfigStore _config;
    private readonly ILogger<GameManagerMonitor> _log;
    private readonly HttpClient _http;
    private readonly Func<long> _now;
    private readonly TimeSpan _limit;
    private readonly SemaphoreSlim _gate = new(1, 1), _coverGate = new(3, 3);
    private readonly Lock _coverLock = new();
    private volatile string? _coverFailure; // the last cover failure kind, so each kind is logged once until a cover loads
    private readonly Dictionary<CoverKey, (byte[] Data, string Type)> _covers = [];
    private volatile Read? _last;

    /// <summary>Overridable for tests: hands the gamemanager:// link to the system (tests record it instead).</summary>
    internal Action<ProcessStartInfo> StartProcess { get; init; } = psi => { using var p = Process.Start(psi); };
    /// <summary>Overridable for tests: whether links can be opened here (Windows only, where GameManager runs).</summary>
    internal bool CanLaunch { get; init; } = OperatingSystem.IsWindows();

    public GameManagerMonitor(ConfigStore config, ILogger<GameManagerMonitor> log) : this(config, log, NewHandler()) { }

    internal GameManagerMonitor(ConfigStore config, ILogger<GameManagerMonitor> log, HttpMessageHandler handler, Func<long>? now = null, TimeSpan? limit = null)
    {
        _config = config;
        _log = log;
        // the deadline of each read covers the body too, which HttpClient.Timeout does not
        _http = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("PhoneBox/" + AppPaths.Version);
        _now = now ?? (() => Environment.TickCount64); // not the time of day: setting the clock back must not keep an old answer
        _limit = limit ?? TimeSpan.FromSeconds(8);
    }

    /// <summary>
    /// No redirects (one could carry the key to another host), no cookies, no proxy. Only https addresses are used (see
    /// <see cref="GameManagerConfig.ParseServer"/>), with the certificate checked as the system does, so a private root
    /// this computer trusts works.
    /// </summary>
    internal static SocketsHttpHandler NewHandler() => new()
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        UseProxy = false,
        ConnectTimeout = TimeSpan.FromSeconds(5),
        PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        AutomaticDecompression = DecompressionMethods.All,
    };

    // ---------------------------------------------------------------- what the phone gets

    private static GameManagerSnapshot Empty(string state, string? errorKind = null) => new(state, errorKind, [], []);

    /// <summary>The shortest refresh time of the widgets on enabled pages, in ms; null when there is no such widget.</summary>
    private static long? Refresh(AgentConfig c)
    {
        var widgets = c.Widgets(enabledPagesOnly: true).Where(w => w.Type == WidgetType).ToList();
        return widgets.Count == 0 ? null : widgets.Min(w => Math.Clamp(w.Int("refresh") ?? DefaultRefreshMin, 1, 60)) * 60_000L;
    }

    /// <summary>What to read now, or null with the answer that says why nothing is.</summary>
    private Job? Current(out GameManagerSnapshot refused)
    {
        var c = _config.Get();
        var g = c.GameManager;
        refused = Empty("off");
        if (g.Enabled && Refresh(c) is { } refresh)
        {
            if (GameManagerConfig.ParseServer(g.Url) is { } api && GameManagerConfig.UsableKey(g.ApiKey))
            {
                var covers = GameManagerConfig.ParseServer(g.ImageProxyUrl) is { } proxy && GameManagerConfig.Hex(g.ImageProxyKey) is not null
                    && GameManagerConfig.Hex(g.ImageProxySalt) is not null && GameManagerConfig.UsableBucket(g.ImageBucket)
                    ? new Covers(proxy, g.ImageProxyKey!, g.ImageProxySalt!, g.ImageBucket!) : null;
                return new(new(api, g.ApiKey!, covers), refresh);
            }
            refused = Empty("setup");
        }
        _last = null; // nothing of the library is kept once it is off or no widget shows it
        lock (_coverLock) _covers.Clear();
        return null;
    }

    public async Task<GameManagerSnapshot> Snapshot(CancellationToken ct)
    {
        if (Current(out var refused) is null) return refused;
        await _gate.WaitAsync(ct);
        try
        {
            // the settings can change while the API is read: that answer is dropped, and read once more for the new ones
            for (var attempt = 0; attempt < 2; attempt++)
            {
                if (Current(out refused) is not { } job) return refused;
                if (_last is { } last && last.Job == job && _now() - last.At < last.Ttl) return last.Value;
                var (value, banners) = await ReadAll(job, ct);
                if (Current(out refused) is not { } after) return refused;
                if (after != job) continue;
                if (_last?.Value.State != value.State || _last?.Value.ErrorKind != value.ErrorKind)
                    _log.LogInformation("gamemanager: {State} {Kind}", value.State, value.ErrorKind ?? ""); // never the address
                _last = new(job, _now(), value.State == "ok" ? job.RefreshMs : Math.Min(job.RefreshMs, ErrorMs), value, banners);
                return value;
            }
            return Empty("error", "other");
        }
        finally { _gate.Release(); }
    }

    private async Task<(GameManagerSnapshot, IReadOnlyDictionary<string, string>)> ReadAll(Job job, CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(_limit);
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, new Uri(job.Settings.Api, "api/games/stats"));
            req.Headers.TryAddWithoutValidation("X-Api-Key", job.Settings.Key);
            req.Headers.Accept.ParseAdd("application/json");
            var (data, _) = await Send(req, MaxJson, limit.Token);
            using var doc = JsonDocument.Parse(data);
            if (Prop(doc.RootElement, "recentlyPlayed") is not { ValueKind: JsonValueKind.Array } played
                || Prop(doc.RootElement, "recentlyAdded") is not { ValueKind: JsonValueKind.Array } added)
                throw new GameManagerException("notGameManager");
            var banners = new Dictionary<string, string>();
            var hasCovers = job.Settings.Covers is not null;
            List<GameManagerItem> List(JsonElement games) => games.EnumerateArray().Select(g => ItemOf(g, hasCovers, banners)).OfType<GameManagerItem>().Take(MaxItems).ToList();
            return (new("ok", null, List(played), List(added)), banners);
        }
        catch (Exception) when (ct.IsCancellationRequested) { throw new OperationCanceledException(ct); }
        catch (Exception e) { return (Empty("error", KindOf(e, limit.Token)), new Dictionary<string, string>()); }
    }

    private static GameManagerItem? ItemOf(JsonElement node, bool hasCovers, Dictionary<string, string> banners)
    {
        if (!Guid.TryParse(Str(node, "id"), out var guid)) return null;
        var id = guid.ToString("D");
        string? cover = null;
        if (hasCovers && UsableBanner(Str(node, "banner")) is { } banner)
        {
            banners[id] = banner;
            cover = id;
        }
        DateTimeOffset? added = DateTimeOffset.TryParse(Str(node, "addedAt"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var at) ? at.ToUniversalTime() : null;
        return new(id, JellyfinMonitor.Clean(Str(node, "name"), MaxName) ?? "?", cover, FocusOf(Prop(node, "bannerFocus")), added,
            JellyfinMonitor.Clean(Str(node, "developer"), MaxName));
    }

    /// <summary>A banner file name that can go in a path as one segment: no separators, no "..", no control characters.</summary>
    internal static string? UsableBanner(string? b) =>
        b is { Length: > 0 and <= MaxBanner } && !b.Contains('/') && !b.Contains('\\') && !b.Contains("..") && !b.Any(char.IsControl) ? b : null;

    /// <summary>A crop box inside the picture, or null.</summary>
    private static GameManagerFocus? FocusOf(JsonElement? f)
    {
        double? N(string name) => Prop(f, name) is { ValueKind: JsonValueKind.Number } v && v.TryGetDouble(out var d) && double.IsFinite(d) ? d : null;
        if (N("x") is not { } x || N("y") is not { } y || N("width") is not { } w || N("height") is not { } h) return null;
        const double slack = 1e-6; // fractions that add up to just over 1
        return x >= 0 && y >= 0 && w > 0 && h > 0 && x + w <= 1 + slack && y + h <= 1 + slack ? new(x, y, w, h) : null;
    }

    // ---------------------------------------------------------------- covers

    /// <summary>
    /// The signed proxy path of a cover: the banner scaled to fit 400 × 255, or as it is for an animated .gif. The banner is
    /// escaped, and the signature covers the path exactly as it is sent.
    /// </summary>
    internal static string CoverPath(string keyHex, string saltHex, string bucket, string id, string banner)
    {
        var source = $"/plain/s3://{bucket}/{id}/{Uri.EscapeDataString(banner)}";
        var path = (banner.EndsWith(".gif", StringComparison.OrdinalIgnoreCase) ? "/raw:1" : "/rs:fit:400:255") + source;
        var salt = Convert.FromHexString(saltHex);
        var signed = new byte[salt.Length + Encoding.UTF8.GetByteCount(path)];
        salt.CopyTo(signed, 0);
        Encoding.UTF8.GetBytes(path, signed.AsSpan(salt.Length));
        var mac = HMACSHA256.HashData(Convert.FromHexString(keyHex), signed);
        return "/" + Convert.ToBase64String(mac).TrimEnd('=').Replace('+', '-').Replace('/', '_') + path;
    }

    /// <summary>The cover of an id the last read gave out; null for any other id.</summary>
    public async Task<(byte[] Data, string Type)?> Cover(string? id, CancellationToken ct)
    {
        if (Current(out _) is not { Settings.Covers: { } covers } job || _last is not { } last || last.Job != job) return null;
        if (id is null || !last.Banners.TryGetValue(id, out var banner)) return null;
        var key = new CoverKey(covers, id, banner);
        lock (_coverLock) if (_covers.TryGetValue(key, out var ready)) return ready; // one in memory doesn't wait for the proxy
        await _coverGate.WaitAsync(ct);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        try
        {
            if (!Same()) return null; // turned off or changed while it waited: nothing more is asked or served with the old settings
            lock (_coverLock) if (_covers.TryGetValue(key, out var kept)) return kept; // another phone fetched it meanwhile
            limit.CancelAfter(_limit);
            var url = covers.Proxy.GetLeftPart(UriPartial.Path).TrimEnd('/') + CoverPath(covers.Key, covers.Salt, covers.Bucket, id, banner);
            // the path is sent as it was signed: no unescaping or folding of the "//" in it
            using var req = new HttpRequestMessage(HttpMethod.Get, new Uri(url, new UriCreationOptions { DangerousDisablePathAndQueryCanonicalization = true }));
            var (data, type) = await Send(req, MaxCover, limit.Token);
            if (type is null || !CoverTypes.Contains(type)) return CoverFailed("notImage");
            lock (_coverLock)
            {
                if (!Same()) return null; // nor is a picture kept or shown that arrives after the cache was cleared
                if (_covers.Count >= MaxCachedCovers) _covers.Clear();
                _covers[key] = (data, type);
            }
            _coverFailure = null;
            return (data, type);
        }
        // the widget keeps the name's initials; a 401 or 403 from the proxy means it refused the signature
        catch (Exception e) when (!ct.IsCancellationRequested) { return CoverFailed(KindOf(e, limit.Token) is "auth" ? "refused" : KindOf(e, limit.Token)); }
        finally { _coverGate.Release(); }

        bool Same() => Current(out _) is { } now && now.Settings == job.Settings;
    }

    /// <summary>Logs a cover failure by kind only (never the address, the signature or the keys), once until a cover loads again.</summary>
    private (byte[] Data, string Type)? CoverFailed(string kind)
    {
        if (_coverFailure != kind)
            _log.LogWarning("gamemanager: covers failed ({Kind}){Hint}", kind, kind == "refused" ? ", check the image proxy key and salt" : "");
        _coverFailure = kind;
        return null;
    }

    // ---------------------------------------------------------------- starting and opening games

    /// <summary>
    /// Hands gamemanager://<paramref name="action"/>?id=… ("play" or "open") to the system for the asking
    /// <paramref name="widget"/> ("pageId/widgetId"): the id must be in the last answer, and that widget's tap option for the
    /// row the id is in must be this action (tapContinue, "play" by default; tapLatest, "open" by default). Returns why it
    /// did not, or null when the link was opened.
    /// </summary>
    public LaunchError? Launch(string action, string? deviceId, string? widget, string? id)
    {
        if (Current(out _) is not { } job) return new("off", "Turn on GameManager in Settings › General");
        if (!Guid.TryParse(id, out var guid) || _last is not { } last || last.Job.Settings != job.Settings) return Unknown;
        var key = guid.ToString("D");
        bool inContinue = last.Value.Continue.Any(i => i.Id == key), inLatest = last.Value.Latest.Any(i => i.Id == key);
        if (!inContinue && !inLatest) return Unknown;
        var w = PanelWidgets.Find(_config.Get(), deviceId, widget, WidgetType);
        if (w is null || !(inContinue && (w.Str("tapContinue") ?? "play") == action || inLatest && (w.Str("tapLatest") ?? "open") == action))
            return new("notAllowed", "This widget's settings don't allow that");
        if (!CanLaunch) return new("unsupported", "Games can only be started on Windows");
        // built from the parsed id only, so no text from the request reaches the link handler
        var link = $"gamemanager://{(action == "play" ? "play" : "open")}?id={key}";
        try
        {
            StartProcess(new ProcessStartInfo { FileName = link, UseShellExecute = true });
            _log.LogInformation("gamemanager {Action} sent from the phone: game {Id}", action, key);
            return null;
        }
        catch (Exception ex)
        {
            _log.LogWarning("could not open gamemanager link for game {Id}: {Msg}", key, ex.Message);
            return new("failed", "GameManager could not be started");
        }
    }

    private static readonly LaunchError Unknown = new("unknown", "That game is not in the widget's lists");

    // ---------------------------------------------------------------- requests and answers

    private async Task<(byte[] Data, string? Type)> Send(HttpRequestMessage req, int max, CancellationToken ct)
    {
        using var res = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
        var code = (int)res.StatusCode;
        if (code is 401 or 403) throw new GameManagerException("auth");
        if (code is 404) throw new GameManagerException("notGameManager");
        if (code is >= 300 and < 400) throw new GameManagerException("redirect");
        if (code is < 200 or >= 300) throw new GameManagerException("server");
        if (res.Content.Headers.ContentLength > max) throw new GameManagerException("other");
        await using var stream = await res.Content.ReadAsStreamAsync(ct);
        using var body = new MemoryStream();
        var chunk = new byte[16384];
        int n;
        while ((n = await stream.ReadAsync(chunk, ct)) > 0)
        {
            if (body.Length + n > max) throw new GameManagerException("other");
            body.Write(chunk, 0, n);
        }
        return (body.ToArray(), res.Content.Headers.ContentType?.MediaType?.ToLowerInvariant());
    }

    /// <summary>The kind of a failure, for the phone; never its text, which can name the address.</summary>
    private static string KindOf(Exception e, CancellationToken limit)
    {
        if (e is GameManagerException g) return g.Kind;
        // the time ran out: whatever the stopped read threw, it is a timeout
        if (limit.IsCancellationRequested) return "timeout";
        if (e is JsonException) return "notGameManager";
        return WebsiteMonitor.ErrorKind(e);
    }

    // TryGetProperty throws on anything but an object: an answer of another shape has no such value
    private static JsonElement? Prop(JsonElement? o, string name) => o is { ValueKind: JsonValueKind.Object } x && x.TryGetProperty(name, out var v) ? v : null;
    private static string? Str(JsonElement? o, string name) => Prop(o, name) is { ValueKind: JsonValueKind.String } v ? v.GetString() : null;

    public void Dispose() { _http.Dispose(); _gate.Dispose(); _coverGate.Dispose(); }
}
