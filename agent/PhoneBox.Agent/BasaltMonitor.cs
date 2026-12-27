using System.Text.Json;

namespace PhoneBox.Agent;

/// <summary>
/// One model the Basalt engine knows about: its id, whether it is loaded right now, whether it is asleep, the
/// context it runs with and whether it takes images. Only these fields reach the phone.
/// </summary>
public sealed record BasaltModelInfo(string Id, bool Loaded, bool Asleep, long? Context, bool Image);

/// <summary>
/// The engine's own numbers from its /metrics answer: the live decode speed and its recent window, the slot
/// and KV-cache pressure, the request totals and the expert map (where each expert lives, where the last
/// request's lookups went). Only these aggregates reach the phone - nothing from a chat ever passes through.
/// </summary>
public sealed record BasaltMetrics(
    string? Version,
    string? State,
    double? TokS,
    int? SlotsTotal,
    int? SlotsActive,
    int? QueueDepth,
    long? KvUsed,
    long? KvCapacity,
    long? Requests,
    long? PromptTokens,
    long? ReusedTokens,
    IReadOnlyList<double>? History,
    long? ExpertTotal,
    long? ExpertSlots,
    IReadOnlyList<int>? ExpertTier,
    IReadOnlyList<double>? ExpertRouted);

/// <summary>
/// One refresh of the Basalt engine: its /health answer and, with a key set, its model list and its /metrics.
/// </summary>
public sealed record BasaltSnapshot(
    bool Connected,
    string? Error,
    string? Status,
    string? Model,
    bool Loaded,
    bool Loading,
    long? MaxContext,
    bool Images,
    IReadOnlyList<BasaltModelInfo> Models,
    BasaltMetrics? Metrics);

/// <summary>
/// Polls the local Basalt engine (the OpenAI-compatible inference server behind basalt-hub): /health each poll,
/// and /v1/models plus /metrics only when an API key is set (the engine answers those two 401 without a key;
/// /health needs none). Only the status fields and aggregate numbers leave the machine - nothing from a chat
/// ever passes through here. Runs only while Settings › General › Basalt has an address; an empty address polls
/// nothing and the snapshot stays null. Polling is idle-gated: the engine is polled only while a widget on a
/// phone has asked for its card within <see cref="IdleGap"/>, so an idle panel costs the engine nothing.
/// The API key is only ever sent to the engine itself.
/// </summary>
public sealed class BasaltMonitor(ConfigStore config, ILogger<BasaltMonitor> log) : BackgroundService
{
    internal BasaltMonitor(ILogger<BasaltMonitor> log) : this(null!, log) { }
    /// <summary>For tests: the server address, overriding the setting.</summary>
    internal string? UrlOverride { get; set; }
    /// <summary>For tests: a fake handler instead of the network.</summary>
    internal HttpMessageHandler? HttpHandler { get; init; }

    /// <summary>The most of one answer this side buffers: a huge model list must not make the agent allocate it.</summary>
    internal const int MaxBodyBytes = 1024 * 1024;
    /// <summary>The most samples of one /metrics array kept: the expert map has 576 cells and the speed window
    /// 60 samples today; the cap keeps a future engine from making the agent buffer more than the card can draw.</summary>
    internal const int MaxArrayItems = 1024;
    /// <summary>The longest one REST call (headers and body) may take.</summary>
    internal static readonly TimeSpan MaxRestCall = TimeSpan.FromSeconds(8);
    /// <summary>For tests: the deadline one REST call gives up after.</summary>
    internal TimeSpan RestCallTimeout { get; init; } = MaxRestCall;

    private HttpClient? _http;
    private HttpClient Http => _http ??= NewHttpClient(HttpHandler);

    private static HttpClient NewHttpClient(HttpMessageHandler? handler)
    {
        var owner = handler is null ? new SocketsHttpHandler { AllowAutoRedirect = false } : null;
        var http = new HttpClient(handler ?? owner!) { Timeout = MaxRestCall };
        http.MaxResponseContentBufferSize = MaxBodyBytes;
        http.DefaultRequestHeaders.UserAgent.ParseAdd("PhoneBox/" + AppPaths.Version);
        return http;
    }

    // A snapshot is published together with the engine that produced it: an older refresh that finishes after
    // the address moved must never be shown as the new engine's data.
    private sealed record PublishedSnapshot(Uri Url, BasaltSnapshot Snapshot);
    private volatile PublishedSnapshot? _published;
    private readonly SemaphoreSlim _gate = new(1, 1);
    // The active refresh: an address change cancels the retired walk, so a stalled body cannot hold the gate -
    // and the new engine's first snapshot - until shutdown.
    private CancellationTokenSource? _activeRefresh;
    private int _addressGeneration;

    // The engine is polled only while a widget on a phone shows the card: every /api/basalt ask notes the time
    // it arrived, and the poll loop refreshes only while an ask is within IdleGap of now. An idle panel costs
    // the engine nothing at all.
    /// <summary>How long after the last phone ask the engine keeps being polled.</summary>
    internal static readonly TimeSpan IdleGap = TimeSpan.FromMinutes(2);
    private long _lastAskedTicks;
    // When the last refresh finished; the poll loop waits the configured interval between refreshes.
    private long _lastPollTicks;

    /// <summary>Notes that a phone just asked for this card's data: the poll loop stays alive for
    /// <see cref="IdleGap"/> from now.</summary>
    public void NotePhoneAsk() => Interlocked.Exchange(ref _lastAskedTicks, DateTime.UtcNow.Ticks);

    /// <summary>Whether a phone asked within <see cref="IdleGap"/>.</summary>
    public bool RecentlyAsked() => TimeSpan.FromTicks(DateTime.UtcNow.Ticks - Interlocked.Read(ref _lastAskedTicks)) < IdleGap;

    /// <summary>The last refresh; null while nothing has been polled yet or the address is not set. Also null
    /// the moment the address changes and until the next refresh: the snapshot belongs to the engine the old
    /// address pointed at, and it must not keep showing as if it were the new engine's.</summary>
    public BasaltSnapshot? Snapshot()
        => HasAddress && _published is { } published && UrlMatches(published.Url) ? published.Snapshot : null;

    /// <summary>What /api/basalt answers with. A null snapshot means the first refresh has not finished (or the
    /// address moved); the handler reports the address state separately, so the widget can say "set the address"
    /// rather than "offline".</summary>
    public BasaltSnapshot? ReadForPhone() => Snapshot();

    /// <summary>Whether an address is configured at all. The endpoint reports it separately from the snapshot:
    /// the snapshot is also null before the first refresh has finished, and the widget must say "set the
    /// address", not "offline", in that case.</summary>
    public bool HasAddress
        => Uri.TryCreate(Url(), UriKind.Absolute, out var u) && (u.Scheme == Uri.UriSchemeHttp || u.Scheme == Uri.UriSchemeHttps);

    private string Url() => UrlOverride ?? config?.Get().Basalt.Url ?? "";
    private int RefreshSeconds() => Math.Clamp(config?.Get().Basalt.RefreshSeconds ?? BasaltConfig.DefaultRefreshSeconds, 10, 3600);

    private bool UrlMatches(Uri url) => Uri.Equals(BaseOf(Url()), url);

    /// <summary>The configured address as a base URI, or null when it is not one.</summary>
    private static Uri? BaseOf(string url)
        => Uri.TryCreate(url, UriKind.Absolute, out var u) && (u.Scheme == Uri.UriSchemeHttp || u.Scheme == Uri.UriSchemeHttps) ? u : null;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (config is null) return; // tests drive RefreshAsync directly
        await Task.WhenAll(PollLoopAsync(stoppingToken), AddressWatchAsync(stoppingToken));
    }

    private async Task PollLoopAsync(CancellationToken ct)
    {
        // A second at a time: refresh when a phone widget has asked within the idle gap and the configured
        // interval has passed since the last refresh. Both checks are cheap - the config store re-reads the
        // file only when its write time moved.
        while (!ct.IsCancellationRequested)
        {
            await Task.Delay(TimeSpan.FromSeconds(1), ct);
            if (!RecentlyAsked()) continue;
            var last = Interlocked.Read(ref _lastPollTicks);
            if (last != 0 && TimeSpan.FromTicks(DateTime.UtcNow.Ticks - last) < TimeSpan.FromSeconds(RefreshSeconds())) continue;
            await RefreshAsync(ct);
        }
    }

    // The refresh sees an address change only on its poll interval: this loop notices it itself, every second.
    private async Task AddressWatchAsync(CancellationToken ct)
    {
        var last = BaseOf(Url());
        while (!ct.IsCancellationRequested)
        {
            await Task.Delay(TimeSpan.FromSeconds(1), ct);
            var cur = BaseOf(Url());
            if (!Uri.Equals(cur, last))
            {
                last = cur;
                CancelRefresh();
                // A new address is a new engine: refresh it at once while a phone widget is watching, not at
                // the next poll (which can be an hour away at the maximum interval). Run it off the watcher
                // so another address change is still noticed, and let the newest change cancel the retired
                // walk. An idle panel's new engine waits for the next ask instead.
                var generation = ++_addressGeneration;
                _ = RefreshAfterAddressChangeAsync(ct, generation);
            }
        }
    }

    private async Task RefreshAfterAddressChangeAsync(CancellationToken ct, int generation)
    {
        if (generation != _addressGeneration) return;
        // An idle panel is not watching the new engine: refreshing at once would ask it for nobody. The
        // change already hides the old snapshot; the poll timer is reset so the next ask is not delayed by
        // the old engine's interval, and the poll loop takes it from there.
        if (!RecentlyAsked())
        {
            Interlocked.Exchange(ref _lastPollTicks, 0);
            return;
        }
        try { await RefreshAsync(ct); }
        catch (OperationCanceledException) { }
    }

    private void CancelRefresh()
    {
        var old = Interlocked.Exchange(ref _activeRefresh, null);
        // Cancel only, never dispose: RefreshAsync owns the disposal (its finally block), and the refresh may
        // still be reading its token. One that finished first has disposed the source already - there is
        // nothing left to cancel (the same pattern as LlamaSwapMonitor.CancelRefresh).
        try { old?.Cancel(); }
        catch (ObjectDisposedException) { }
    }

    /// <summary>One refresh: /health, then /v1/models and /metrics when a key is set. A health failure publishes a
    /// disconnected snapshot with the error kind; the last good numbers are not kept, so the widget says offline
    /// rather than passing stale data off as current. A model-list or metrics failure on its own leaves the
    /// engine connected with that part empty.</summary>
    internal async Task RefreshAsync(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            // Address and key from one snapshot: a settings save in between - the health await below widens the
            // window - must not pair the old address with the new key.
            var current = config?.Get().Basalt;
            var url = BaseOf(UrlOverride ?? current?.Url ?? "");
            if (url is null) return; // no address: Snapshot() already answers null through HasAddress
            var read = CancellationTokenSource.CreateLinkedTokenSource(ct);
            Volatile.Write(ref _activeRefresh, read);
            try
            {
                BasaltSnapshot snapshot;
                try
                {
                    using var health = await GetJsonAsync(url, "health", null, read.Token);
                    var key = current is null || string.IsNullOrWhiteSpace(current.ApiKey) ? null : current.ApiKey.Trim();
                    // A failing model list or metrics on their own (a mistyped key, a timeout) leaves the healthy
                    // engine connected: the status strip still tells the truth, and the missing part says nothing
                    // about the engine itself.
                    IReadOnlyList<BasaltModelInfo> models = [];
                    BasaltMetrics? metrics = null;
                    if (key is not null)
                    {
                        try { models = await ReadModelsAsync(url, key, read.Token); }
                        catch (Exception ex) when (!read.IsCancellationRequested) { log.LogDebug(ex, "basalt model list failed"); }
                        try { metrics = await ReadMetricsAsync(url, key, read.Token); }
                        catch (Exception ex) when (!read.IsCancellationRequested) { log.LogDebug(ex, "basalt metrics failed"); }
                    }
                    snapshot = new BasaltSnapshot(
                        true, null,
                        Str(health.RootElement, "status"), Str(health.RootElement, "model"),
                        Bool(health.RootElement, "loaded"), Bool(health.RootElement, "loading"),
                        Long(health.RootElement, "max_context"), Bool(health.RootElement, "images"),
                        models, metrics);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                catch (Exception ex)
                {
                    log.LogDebug(ex, "basalt refresh failed");
                    snapshot = new BasaltSnapshot(false, KindOf(ex), null, null, false, false, null, false, [], null);
                }
                // an address that moved during the refresh published nothing: its data belongs to the old engine
                if (UrlMatches(url)) _published = new PublishedSnapshot(url, snapshot);
                Interlocked.Exchange(ref _lastPollTicks, DateTime.UtcNow.Ticks);
            }
            finally
            {
                Interlocked.CompareExchange(ref _activeRefresh, null, read);
                read.Dispose();
            }
        }
        finally { _gate.Release(); }
    }

    private async Task<IReadOnlyList<BasaltModelInfo>> ReadModelsAsync(Uri baseUri, string apiKey, CancellationToken ct)
    {
        using var doc = await GetJsonAsync(baseUri, "v1/models", apiKey, ct);
        if (doc.RootElement.ValueKind != JsonValueKind.Object
            || !doc.RootElement.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array) return [];
        var models = new List<BasaltModelInfo>();
        foreach (var m in data.EnumerateArray())
        {
            if (m.ValueKind != JsonValueKind.Object) continue;
            var id = m.TryGetProperty("id", out var idEl) && idEl.ValueKind == JsonValueKind.String ? idEl.GetString() : null;
            if (string.IsNullOrWhiteSpace(id)) continue;
            models.Add(new BasaltModelInfo(
                id,
                m.TryGetProperty("status", out var st) && st.ValueKind == JsonValueKind.Object
                    && st.TryGetProperty("value", out var sv) && sv.ValueKind == JsonValueKind.String && sv.GetString() == "loaded",
                m.TryGetProperty("asleep", out var asp) && asp.ValueKind == JsonValueKind.True,
                m.TryGetProperty("meta", out var meta) && meta.ValueKind == JsonValueKind.Object
                    && meta.TryGetProperty("n_ctx", out var ctx) && ctx.ValueKind == JsonValueKind.Number && ctx.TryGetInt64(out var n) ? n : null,
                m.TryGetProperty("architecture", out var arch) && arch.ValueKind == JsonValueKind.Object
                    && arch.TryGetProperty("input_modalities", out var mods) && mods.ValueKind == JsonValueKind.Array
                    && mods.EnumerateArray().Any(x => x.ValueKind == JsonValueKind.String && x.GetString() == "image")));
        }
        return models;
    }

    /// <summary>Reads the engine's own numbers from /metrics: the live state and decode speed, the slot and
    /// KV-cache pressure, the request totals and the expert map. Everything is an aggregate - no prompt text, no
    /// request path, nothing from a chat. Arrays are capped and rounded: the phone does not need more than a
    /// thousand samples or more precision than a tenth of a token per second.</summary>
    private async Task<BasaltMetrics?> ReadMetricsAsync(Uri baseUri, string apiKey, CancellationToken ct)
    {
        using var doc = await GetJsonAsync(baseUri, "metrics", apiKey, ct);
        if (doc.RootElement.ValueKind != JsonValueKind.Object) return null;
        var root = doc.RootElement;
        var live = Obj(root, "live");
        var engine = Obj(root, "engine");
        var totals = Obj(root, "totals");
        var history = Obj(root, "history");
        var experts = Obj(root, "experts_map");
        var slots = live is { } l ? Obj(l, "slots") : null;
        var kv = live is { } l2 ? Obj(l2, "kv") : null;
        return new BasaltMetrics(
            Str(engine, "version"),
            Str(live, "state"),
            Dbl(live, "tok_s"),
            Int(slots, "total"),
            Int(slots, "active"),
            Int(slots, "queue_depth"),
            Long(kv, "used_tokens"),
            Long(kv, "capacity_tokens"),
            Long(totals, "requests"),
            Long(totals, "prompt"),
            Long(totals, "reused"),
            Doubles(history, "tok_s"),
            Long(engine, "expert_total"),
            Long(engine, "expert_slots"),
            Ints(experts, "tier"),
            Doubles(experts, "routed"));
    }

    private async Task<JsonDocument> GetJsonAsync(Uri baseUri, string relative, string? apiKey, CancellationToken ct)
    {
        using var call = CancellationTokenSource.CreateLinkedTokenSource(ct);
        call.CancelAfter(RestCallTimeout);
        var request = new HttpRequestMessage(HttpMethod.Get, new Uri(baseUri, relative));
        if (apiKey is not null) request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", apiKey);
        using var response = await Http.SendAsync(request, call.Token);
        var body = await response.Content.ReadAsStringAsync(call.Token);
        if (!response.IsSuccessStatusCode) throw new HttpRequestException("HTTP " + (int)response.StatusCode);
        return JsonDocument.Parse(body);
    }

    private static string KindOf(Exception ex)
        => ex is OperationCanceledException or TaskCanceledException ? "timeout" : "unreachable";

    private static string? Str(JsonElement o, string name)
        => o.ValueKind == JsonValueKind.Object && o.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static bool Bool(JsonElement o, string name)
        => o.ValueKind == JsonValueKind.Object && o.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;

    private static long? Long(JsonElement o, string name)
    {
        if (o.ValueKind != JsonValueKind.Object || !o.TryGetProperty(name, out var v)) return null;
        return v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var n) ? n : null;
    }

    // The same readers over a section that may be missing: /metrics sections an engine build does not have
    // simply read as null, and the widget shows a dash for them.
    private static JsonElement? Obj(JsonElement o, string name)
        => o.ValueKind == JsonValueKind.Object && o.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Object ? v : null;

    private static string? Str(JsonElement? o, string name) => o is { } x ? Str(x, name) : null;

    private static long? Long(JsonElement? o, string name) => o is { } x ? Long(x, name) : null;

    private static int? Int(JsonElement? o, string name)
    {
        if (o is not { } x || x.ValueKind != JsonValueKind.Object || !x.TryGetProperty(name, out var v)) return null;
        return v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var n) ? n : null;
    }

    // The engine's own numbers arrive as floats (tok_s 195.123456): a tenth is all the card shows, and rounding
    // keeps the payload small on the USB and Wi-Fi hops. A number too big to hold (1e400 parses as infinity)
    // reads as null: a non-finite double would fail the answer's own JSON serialization.
    private static double? Dbl(JsonElement? o, string name)
    {
        if (o is not { } x || x.ValueKind != JsonValueKind.Object || !x.TryGetProperty(name, out var v)) return null;
        return v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var d) && double.IsFinite(d) ? Math.Round(d, 1) : null;
    }

    private static IReadOnlyList<int>? Ints(JsonElement? o, string name)
    {
        if (o is not { } x || x.ValueKind != JsonValueKind.Object || !x.TryGetProperty(name, out var arr) || arr.ValueKind != JsonValueKind.Array) return null;
        var list = new List<int>();
        foreach (var el in arr.EnumerateArray())
        {
            if (list.Count >= MaxArrayItems) break;
            if (el.ValueKind == JsonValueKind.Number && el.TryGetInt32(out var n)) list.Add(n);
        }
        return list;
    }

    private static IReadOnlyList<double>? Doubles(JsonElement? o, string name)
    {
        if (o is not { } x || x.ValueKind != JsonValueKind.Object || !x.TryGetProperty(name, out var arr) || arr.ValueKind != JsonValueKind.Array) return null;
        var list = new List<double>();
        foreach (var el in arr.EnumerateArray())
        {
            if (list.Count >= MaxArrayItems) break;
            if (el.ValueKind == JsonValueKind.Number && el.TryGetDouble(out var d) && double.IsFinite(d)) list.Add(Math.Round(d, 1));
        }
        return list;
    }
}