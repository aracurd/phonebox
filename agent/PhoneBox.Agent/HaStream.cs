using System.Net.WebSockets;
using System.Text.Json;

namespace PhoneBox.Agent;

/// <summary>
/// The states of the entities the Home Assistant widgets list, pushed by Home Assistant over its WebSocket API
/// (<c>subscribe_entities</c> with those ids, Home Assistant 2022.4 and later): a snapshot of just those entities, then
/// only what changes. It replaces reading the whole <c>/api/states</c> list every few seconds.
/// <para>
/// One connection, opened on the panel's first request and closed after <see cref="IdleClose"/> without one, to the
/// same address with the same token as the REST calls; the token goes in Home Assistant's auth message and is never
/// logged. A ping every <see cref="PingEvery"/> that gets no pong within <see cref="PongWait"/> drops the connection
/// (a computer that slept, a changed Wi-Fi), so values from a dead connection never pass as current.
/// </para>
/// <para>
/// <see cref="TryReadAsync"/> answers null whenever the stream cannot give current values, and the caller then reads
/// the REST list as before: a server that refuses the command (or a proxy that blocks WebSockets) is left to REST for
/// <see cref="RestFor"/>, a rejected token waits for a settings change or <see cref="AuthPause"/> (Home Assistant can ban
/// an address after failed sign-ins), and a connection that has been down longer than <see cref="Bridge"/> is bridged by REST.
/// </para>
/// </summary>
internal sealed class HaStream : IAsyncDisposable
{
    internal TimeSpan PingEvery { get; set; } = TimeSpan.FromSeconds(30);
    internal TimeSpan PongWait { get; set; } = TimeSpan.FromSeconds(10);
    internal TimeSpan IdleClose { get; set; } = TimeSpan.FromSeconds(60);
    internal TimeSpan Bridge { get; set; } = TimeSpan.FromSeconds(5);
    internal TimeSpan FirstWait { get; set; } = TimeSpan.FromSeconds(2);
    internal TimeSpan RestFor { get; set; } = TimeSpan.FromHours(1);
    internal TimeSpan AuthPause { get; set; } = TimeSpan.FromMinutes(30);
    internal TimeSpan FirstBackoff { get; set; } = TimeSpan.FromSeconds(1);
    internal TimeSpan MaxBackoff { get; set; } = TimeSpan.FromSeconds(30);
    internal TimeSpan ConnectTimeout { get; set; } = TimeSpan.FromSeconds(10);
    internal TimeSpan SnapshotTimeout { get; set; } = TimeSpan.FromSeconds(15);
    internal int FailedConnectsForRest { get; set; } = 3;
    internal int MaxMessageBytes { get; set; } = 4 * 1024 * 1024;

    /// <summary>For tests: how many connections were opened, how many failed ones counted towards REST, and whether one is open now.</summary>
    internal int Connects => Volatile.Read(ref _connects);
    internal int Strikes => Volatile.Read(ref _strikes);
    internal bool Running { get { lock (_gate) return _loop is not null; } }
    internal Task? Loop { get { lock (_gate) return _loop; } }
    internal bool Current { get { lock (_gate) return _current; } }

    private sealed class Raw
    {
        public string State = "";
        public Dictionary<string, JsonElement> Attrs = [];
        public double Changed; // last_changed, seconds since 1970
        public double Updated; // last_updated
        public DateTime OfferedAt = DateTime.MinValue; // when a fresh REST read put it here (see Guarded)
    }

    /// <summary>How long a fresh REST read is kept against older stream events that may still be on their way.</summary>
    internal TimeSpan OfferGuard { get; set; } = TimeSpan.FromSeconds(30);

    // A state a fresh REST read put in the map is kept against a stream event stamped older, until the next event that
    // is not older, or OfferGuard. Only such entries: if Home Assistant's clock steps back, later changes still apply.
    private bool Guarded(Raw have, double stamp) =>
        have.OfferedAt != DateTime.MinValue && DateTime.UtcNow - have.OfferedAt < OfferGuard && stamp < have.Updated;

    private readonly ConfigStore _config;
    private readonly ILogger _log;
    private readonly object _gate = new();
    private string _key = "";        // the server and token this state belongs to
    private Uri? _uri;
    private string _token = "";
    private string[] _want = [];
    private string _wantKey = "";
    private Dictionary<string, Raw> _map = [];
    private string? _liveFor;        // the set whose snapshot the map holds, while the connection is current
    private bool _current;           // connected, and the map is the snapshot of the set wanted now
    private bool _starting;          // a connection is being made that has not failed yet: worth waiting for
    private DateTime _downSince = DateTime.MinValue;
    private DateTime _restUntil = DateTime.MinValue;
    private DateTime _authUntil = DateTime.MinValue;
    private int _failedConnects;     // attempts that delivered no snapshot while REST worked (see RestWorked)
    private bool _restWorked;        // a REST read of this server succeeded since the last such attempt
    private bool _delivered;         // the current attempt delivered a snapshot
    private DateTime _lastDemand = DateTime.MinValue;
    private Task? _loop;
    private CancellationTokenSource? _cts;
    private TaskCompletionSource _settled = NewSignal(); // a snapshot arrived, or an attempt failed
    private TaskCompletionSource _changed = NewSignal();  // the wanted set changed, or the stream is to stop
    private int _connects;
    private int _strikes;    // every attempt counted in _failedConnects, never reset: for tests
    private int _generation; // the loop that may change this state; a stopped one finds it moved on
    private bool _disposed;

    internal HaStream(ConfigStore config, ILogger log)
    {
        _config = config;
        _log = log;
        _config.Replaced += OnReplaced;
    }

    private static TaskCompletionSource NewSignal() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    private static string KeyOf(string? url, string? token) =>
        string.IsNullOrWhiteSpace(url) || string.IsNullOrWhiteSpace(token) ? "" : $"{url.Trim().TrimEnd('/')}\n{token}";

    // a save that changes the server or the token (or turns Home Assistant off) ends the connection at once; raised
    // under the store's lock, so nothing here waits
    private void OnReplaced(AgentConfig cfg)
    {
        lock (_gate)
        {
            if (KeyOf(cfg.HomeAssistant.Url, cfg.HomeAssistant.Token) != _key) ResetLocked("", null, "");
        }
    }

    /// <summary>
    /// The current states of <paramref name="want"/> (the entities the widgets list) for this server and token, an
    /// entity Home Assistant does not have left out; or null when the stream cannot answer and REST must.
    /// </summary>
    internal async Task<Dictionary<string, HaEntity>?> TryReadAsync(string url, string token, IReadOnlyCollection<string> want)
    {
        Task settled;
        (string Key, string Want) asked;
        lock (_gate)
        {
            if (_disposed || want.Count == 0) return null;
            var key = KeyOf(url, token);
            if (key != _key)
            {
                if (!Uri.TryCreate(url.Trim().TrimEnd('/') + "/api/websocket", UriKind.Absolute, out var http) || http.Scheme is not ("http" or "https"))
                    return null;
                ResetLocked(key, new UriBuilder(http) { Scheme = http.Scheme == "https" ? "wss" : "ws" }.Uri, token);
            }
            var now = DateTime.UtcNow;
            _lastDemand = now;
            if (now < _restUntil || now < _authUntil) return null;
            var wantKey = string.Join(',', want.Distinct().OrderBy(x => x, StringComparer.Ordinal));
            if (wantKey != _wantKey)
            {
                _want = wantKey.Split(',');
                _wantKey = wantKey;
                _current = _current && _liveFor == wantKey;
                // an open connection subscribes to the new set: worth waiting for its snapshot
                if (_loop is not null && !_current) _starting = true;
                Signal(ref _changed);
            }
            if (_current) return SnapshotLocked();
            if (_loop is null) StartLocked();
            // a short break: the values from a moment ago stand in while it reconnects
            if (_liveFor == _wantKey && _downSince != DateTime.MinValue && now - _downSince < Bridge) return SnapshotLocked();
            if (!_starting) return null; // reconnecting after a failure: REST now, without waiting
            settled = _settled.Task;
            asked = (_key, _wantKey);
        }
        // the first read (or a new set): wait a moment for the snapshot rather than read the whole list each time a page opens
        await Task.WhenAny(settled, Task.Delay(FirstWait));
        lock (_gate)
        {
            // the settings or the set may have changed meanwhile: only a snapshot of what this read asked for answers it
            if (_key != asked.Key || _wantKey != asked.Want) return null;
            if (_current) return SnapshotLocked();
            _starting = false; // one read per attempt waits; the next ones read REST at once
            return null;
        }
    }

    /// <summary>
    /// A REST read of this server succeeded. Only a connection that fails while REST works counts towards leaving the
    /// stream to REST (a proxy that blocks WebSockets): a Home Assistant that restarts, or a computer that wakes before
    /// its network, fails both, and the stream keeps trying with its backoff.
    /// </summary>
    internal void RestWorked(string url, string token)
    {
        lock (_gate)
        {
            if (KeyOf(url, token) == _key) _restWorked = true;
        }
    }

    /// <summary>A state read by REST (the lock's fresh read): kept unless the stream already has a newer one.</summary>
    internal void Offer(string url, string token, string id, JsonElement state)
    {
        lock (_gate)
        {
            if (KeyOf(url, token) != _key || _key == "" || FromJson(state) is not { } raw) return;
            if (_map.TryGetValue(id, out var have) && have.Updated > raw.Updated) return;
            raw.OfferedAt = DateTime.UtcNow;
            _map[id] = raw;
        }
    }

    private Dictionary<string, HaEntity> SnapshotLocked() =>
        _map.Where(p => _want.Contains(p.Key)).ToDictionary(p => p.Key, p => Entity(p.Key, p.Value));

    private static HaEntity Entity(string id, Raw r)
    {
        string? A(string n) => r.Attrs.TryGetValue(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        return new HaEntity(id, r.State, A("friendly_name") ?? id, A("unit_of_measurement"), A("device_class"), A("icon"),
            (long)Math.Round(r.Changed * 1000));
    }

    private static void Signal(ref TaskCompletionSource signal)
    {
        var old = signal;
        signal = NewSignal();
        old.TrySetResult();
    }

    private void ResetLocked(string key, Uri? uri, string token)
    {
        StopLocked();
        _key = key;
        _uri = uri;
        _token = token;
        _map = [];
        _liveFor = null;
        _current = false;
        _downSince = DateTime.MinValue;
        _restUntil = DateTime.MinValue;
        _authUntil = DateTime.MinValue;
        _failedConnects = 0;
        _restWorked = false;
        _want = [];
        _wantKey = "";
    }

    private void StopLocked()
    {
        _generation++;
        if (_cts is { } cts) _ = Task.Run(() => { try { cts.Cancel(); } catch (ObjectDisposedException) { } });
        _cts = null;
        _loop = null;
        _current = false;
        _starting = false;
        Signal(ref _changed);
        Signal(ref _settled);
    }

    private void StartLocked()
    {
        var cts = new CancellationTokenSource();
        _cts = cts;
        _starting = true;
        var gen = ++_generation;
        var uri = _uri!;
        var token = _token;
        Task loop = null!;
        loop = Task.Run(async () =>
        {
            try { await RunAsync(gen, uri, token, cts.Token); }
            catch (OperationCanceledException) { }
            catch (Exception ex) { _log.LogDebug("home assistant stream: {Msg}", ex.Message); }
            finally
            {
                lock (_gate)
                {
                    if (ReferenceEquals(_loop, loop))
                    {
                        _loop = null;
                        _cts = null;
                        _current = false;
                        _starting = false;
                        Signal(ref _settled);
                    }
                }
                cts.Dispose();
            }
        });
        _loop = loop;
    }

    private bool Mine(int gen, CancellationToken ct) => !ct.IsCancellationRequested && _generation == gen;

    private async Task RunAsync(int gen, Uri uri, string token, CancellationToken ct)
    {
        var backoff = FirstBackoff;
        while (!ct.IsCancellationRequested)
        {
            lock (_gate)
            {
                if (!Mine(gen, ct) || DateTime.UtcNow - _lastDemand > IdleClose) return;
            }
            lock (_gate) _delivered = false;
            try
            {
                using var ws = new ClientWebSocket();
                // the token follows the handshake: no redirect may take the connection to another server
                using var invoker = new HttpMessageInvoker(new SocketsHttpHandler { AllowAutoRedirect = false });
                Interlocked.Increment(ref _connects);
                using (var connecting = CancellationTokenSource.CreateLinkedTokenSource(ct))
                {
                    connecting.CancelAfter(ConnectTimeout);
                    await ws.ConnectAsync(uri, invoker, connecting.Token);
                    await ReceiveAsync(ws, connecting.Token); // auth_required
                    await SendAsync(ws, new Dictionary<string, object?> { ["type"] = "auth", ["access_token"] = token }, connecting.Token);
                    var auth = await ReceiveAsync(ws, connecting.Token);
                    var type = auth.TryGetProperty("type", out var t) ? t.GetString() : null;
                    if (type == "auth_invalid")
                    {
                        _log.LogInformation("home assistant: the token was rejected; the live connection waits for a settings change");
                        lock (_gate)
                        {
                            if (Mine(gen, ct)) { _authUntil = DateTime.UtcNow + AuthPause; _starting = false; Signal(ref _settled); }
                        }
                        return;
                    }
                    if (type != "auth_ok") throw new InvalidOperationException("Home Assistant did not accept the connection");
                }
                var end = await PumpAsync(ws, gen, ct);
                if (end == "refused")
                {
                    _log.LogInformation("home assistant: no live updates from this server; reading its state list instead");
                    lock (_gate)
                    {
                        if (Mine(gen, ct)) { _restUntil = DateTime.UtcNow + RestFor; _starting = false; Signal(ref _settled); }
                    }
                    await CloseQuietlyAsync(ws);
                    return;
                }
                await CloseQuietlyAsync(ws);
                if (end is "idle" or "stopped") return;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
            catch (InvalidDataException ex)
            {
                // a message over the cap would come again on every connection: REST for a while
                _log.LogInformation("home assistant: {Msg}; reading its state list instead", ex.Message);
                lock (_gate)
                {
                    if (Mine(gen, ct)) { _restUntil = DateTime.UtcNow + RestFor; _current = false; _starting = false; Signal(ref _settled); }
                }
                return;
            }
            catch (Exception ex)
            {
                _log.LogDebug("home assistant stream: {Msg}", ex is OperationCanceledException ? "no answer" : ex.Message);
            }
            lock (_gate)
            {
                if (!Mine(gen, ct)) return;
                // the bridge starts only when a connection that was current is lost: after an idle close (or a new set
                // whose snapshot never came) the map is old, and a failed reconnect must not serve it; later failed
                // retries keep the time already set
                if (_current) _downSince = DateTime.UtcNow;
                _current = false;
                _starting = false;
                if (_delivered) backoff = FirstBackoff; // it worked until now: try again soon
                // a server (or a proxy on the way) that never lets a connection through while REST works: REST for a
                // while, not a try every 30 seconds for ever
                var strike = !_delivered && _restWorked;
                if (strike) { _restWorked = false; Interlocked.Increment(ref _strikes); }
                if (strike && ++_failedConnects >= FailedConnectsForRest)
                {
                    _failedConnects = 0;
                    _restUntil = DateTime.UtcNow + RestFor;
                    _log.LogInformation("home assistant: the live connection failed {Count} times; reading its state list instead", FailedConnectsForRest);
                    Signal(ref _settled);
                    return;
                }
                Signal(ref _settled);
            }
            await Task.Delay(backoff, ct);
            backoff = TimeSpan.FromTicks(Math.Min(backoff.Ticks * 2, MaxBackoff.Ticks));
        }
    }

    /// <summary>
    /// Carries the subscription until the panel stops asking ("idle"), the settings change ("stopped") or Home Assistant
    /// refuses the command ("refused"); a lost connection or a missed pong throws.
    /// </summary>
    private async Task<string> PumpAsync(ClientWebSocket ws, int gen, CancellationToken ct)
    {
        var nextId = 0;
        int? subscription = null, pending = null;
        string? subscribedFor = null, pendingFor = null;
        var first = false;
        var awaiting = DateTime.MinValue; // when the subscription was sent whose snapshot has not come yet
        int? ping = null;
        var pingSent = DateTime.MinValue;
        var nextPing = DateTime.UtcNow + PingEvery;
        Task<JsonElement>? receive = null;
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        try
        {
            while (true)
            {
                string wantKey;
                string[] want;
                Task changed;
                lock (_gate)
                {
                    if (!Mine(gen, ct)) return "stopped";
                    if (DateTime.UtcNow - _lastDemand > IdleClose) return "idle";
                    wantKey = _wantKey;
                    want = _want;
                    changed = _changed.Task;
                }
                // an empty list would subscribe to every entity: never sent (the reader asks only with ids)
                if (pending is null && subscribedFor != wantKey && want.Length > 0)
                {
                    if (subscription is { } old)
                        await SendAsync(ws, new Dictionary<string, object?> { ["id"] = ++nextId, ["type"] = "unsubscribe_events", ["subscription"] = old }, ct);
                    subscription = null;
                    pending = ++nextId;
                    pendingFor = wantKey;
                    await SendAsync(ws, new Dictionary<string, object?> { ["id"] = pending, ["type"] = "subscribe_entities", ["entity_ids"] = want }, ct);
                    awaiting = DateTime.UtcNow;
                }
                var now = DateTime.UtcNow;
                // signed in but no snapshot: not a connection to keep (nor one to count as working)
                if (awaiting != DateTime.MinValue && now - awaiting >= SnapshotTimeout) throw new TimeoutException("Home Assistant sent no states");
                if (ping is null && now >= nextPing)
                {
                    ping = ++nextId;
                    pingSent = now;
                    await SendAsync(ws, new Dictionary<string, object?> { ["id"] = ping, ["type"] = "ping" }, ct);
                }
                if (ping is not null && now - pingSent >= PongWait) throw new TimeoutException("Home Assistant did not answer a ping");
                var deadline = ping is null ? nextPing : pingSent + PongWait;
                if (awaiting != DateTime.MinValue && awaiting + SnapshotTimeout < deadline) deadline = awaiting + SnapshotTimeout;
                var due = deadline - now;
                // woken at least every second, so an idle panel or a missed pong is noticed in time
                var wait = TimeSpan.FromTicks(Math.Clamp(due.Ticks, 0, TimeSpan.FromSeconds(1).Ticks));
                receive ??= ReceiveAsync(ws, stop.Token);
                var done = await Task.WhenAny(receive, changed, Task.Delay(wait, ct));
                if (done != receive) continue;
                var m = await receive;
                receive = null;
                var type = m.TryGetProperty("type", out var t) ? t.GetString() : null;
                var id = m.TryGetProperty("id", out var i) && i.ValueKind == JsonValueKind.Number ? i.GetInt32() : (int?)null;
                if (type == "pong" && id == ping)
                {
                    ping = null;
                    nextPing = DateTime.UtcNow + PingEvery;
                }
                else if (type == "result" && id == pending)
                {
                    if (!(m.TryGetProperty("success", out var ok) && ok.ValueKind == JsonValueKind.True)) return "refused";
                    subscription = pending;
                    subscribedFor = pendingFor;
                    pending = null;
                    first = true;
                }
                else if (type == "event" && id == subscription && m.TryGetProperty("event", out var ev) && ev.ValueKind == JsonValueKind.Object)
                {
                    Apply(gen, ev, subscribedFor!, first, ct);
                    if (first) awaiting = DateTime.MinValue;
                    first = false;
                }
            }
        }
        finally
        {
            stop.Cancel();
            if (receive is not null) try { await receive; } catch { /* the connection is going away */ }
        }
    }

    // the first event of a subscription is the snapshot of its set and replaces the map; later ones add ("a"), change
    // ("c": "+" sets, "-" removes attributes) and remove ("r") entities
    private void Apply(int gen, JsonElement ev, string setKey, bool snapshot, CancellationToken ct)
    {
        lock (_gate)
        {
            if (!Mine(gen, ct)) return;
            var map = snapshot ? [] : _map;
            // a state a fresh REST read gave (Offer) may be newer than an event, or a snapshot, already on its way: kept
            if (ev.TryGetProperty("a", out var added) && added.ValueKind == JsonValueKind.Object)
                foreach (var p in added.EnumerateObject())
                {
                    if (p.Value.ValueKind != JsonValueKind.Object) continue;
                    var raw = Compressed(p.Value, new Raw());
                    map[p.Name] = _map.TryGetValue(p.Name, out var have) && Guarded(have, raw.Updated) ? have : raw;
                }
            if (ev.TryGetProperty("c", out var changes) && changes.ValueKind == JsonValueKind.Object)
                foreach (var p in changes.EnumerateObject())
                {
                    if (!map.TryGetValue(p.Name, out var raw) || p.Value.ValueKind != JsonValueKind.Object) continue;
                    var plus = p.Value.TryGetProperty("+", out var pl) && pl.ValueKind == JsonValueKind.Object ? pl : default;
                    if (plus.ValueKind == JsonValueKind.Object && Stamp(plus) is { } at && Guarded(raw, at)) continue;
                    raw.OfferedAt = DateTime.MinValue; // the stream has caught up with the fresh read
                    if (plus.ValueKind == JsonValueKind.Object) Compressed(plus, raw);
                    if (p.Value.TryGetProperty("-", out var minus) && minus.ValueKind == JsonValueKind.Object
                        && minus.TryGetProperty("a", out var gone) && gone.ValueKind == JsonValueKind.Array)
                        foreach (var name in gone.EnumerateArray())
                            if (name.ValueKind == JsonValueKind.String) raw.Attrs.Remove(name.GetString()!);
                }
            if (ev.TryGetProperty("r", out var removed) && removed.ValueKind == JsonValueKind.Array)
                foreach (var r in removed.EnumerateArray())
                    if (r.ValueKind == JsonValueKind.String) map.Remove(r.GetString()!);
            if (!snapshot) return;
            _map = map;
            _liveFor = setKey;
            _current = setKey == _wantKey;
            _downSince = DateTime.MinValue;
            _starting = false;
            _delivered = true;
            _failedConnects = 0;
            Signal(ref _settled);
        }
    }

    // Home Assistant's compressed state: s (state), a (attributes, merged), lc (last changed), lu (last updated, when
    // it differs from lc)
    private static Raw Compressed(JsonElement c, Raw raw)
    {
        if (c.TryGetProperty("s", out var s) && s.ValueKind == JsonValueKind.String) raw.State = s.GetString()!;
        if (c.TryGetProperty("a", out var a) && a.ValueKind == JsonValueKind.Object)
            foreach (var p in a.EnumerateObject()) raw.Attrs[p.Name] = p.Value.Clone();
        var lc = c.TryGetProperty("lc", out var l) && l.ValueKind == JsonValueKind.Number ? l.GetDouble() : (double?)null;
        var lu = c.TryGetProperty("lu", out var u) && u.ValueKind == JsonValueKind.Number ? u.GetDouble() : (double?)null;
        if (lc is { } changed) raw.Changed = changed;
        if ((lu ?? lc) is { } updated) raw.Updated = updated;
        return raw;
    }

    // when a change happened: its last_updated (lu), or last_changed (lc) when both moved
    private static double? Stamp(JsonElement c) =>
        c.TryGetProperty("lu", out var u) && u.ValueKind == JsonValueKind.Number ? u.GetDouble()
        : c.TryGetProperty("lc", out var l) && l.ValueKind == JsonValueKind.Number ? l.GetDouble() : null;

    // a state as /api/states/{id} gives it
    private static Raw? FromJson(JsonElement e)
    {
        if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty("state", out var s) || s.ValueKind != JsonValueKind.String) return null;
        static double Seconds(JsonElement e, string name) =>
            e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && DateTimeOffset.TryParse(v.GetString(), out var at)
                ? (at.UtcTicks - DateTimeOffset.UnixEpoch.UtcTicks) / (double)TimeSpan.TicksPerSecond : 0; // the fraction kept
        var raw = new Raw { State = s.GetString()!, Changed = Seconds(e, "last_changed"), Updated = Seconds(e, "last_updated") };
        if (raw.Updated == 0) raw.Updated = raw.Changed;
        if (e.TryGetProperty("attributes", out var a) && a.ValueKind == JsonValueKind.Object)
            foreach (var p in a.EnumerateObject()) raw.Attrs[p.Name] = p.Value.Clone();
        return raw;
    }

    private async Task<JsonElement> ReceiveAsync(ClientWebSocket ws, CancellationToken ct)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[16 * 1024];
        WebSocketReceiveResult r;
        do
        {
            r = await ws.ReceiveAsync(chunk, ct);
            if (r.MessageType == WebSocketMessageType.Close) throw new InvalidOperationException("Home Assistant closed the connection");
            buffer.Write(chunk, 0, r.Count);
            if (buffer.Length > MaxMessageBytes) throw new InvalidDataException("Home Assistant sent more than the live connection takes");
        } while (!r.EndOfMessage);
        using var doc = JsonDocument.Parse(buffer.ToArray());
        return doc.RootElement.Clone();
    }

    private static Task SendAsync(ClientWebSocket ws, Dictionary<string, object?> message, CancellationToken ct) =>
        ws.SendAsync(JsonSerializer.SerializeToUtf8Bytes(message), WebSocketMessageType.Text, true, ct);

    // closing is a courtesy: at most two seconds
    private static async Task CloseQuietlyAsync(ClientWebSocket ws)
    {
        try
        {
            using var closing = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            if (ws.State == WebSocketState.Open) await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, null, closing.Token);
        }
        catch { /* the server did not answer the close in time */ }
    }

    public async ValueTask DisposeAsync()
    {
        Task? loop;
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            _config.Replaced -= OnReplaced;
            loop = _loop;
            if (_cts is { } cts) try { cts.Cancel(); } catch (ObjectDisposedException) { }
            _cts = null;
            _loop = null;
            Signal(ref _changed);
            Signal(ref _settled);
        }
        if (loop is not null) await Task.WhenAny(loop, Task.Delay(TimeSpan.FromSeconds(5)));
    }
}
