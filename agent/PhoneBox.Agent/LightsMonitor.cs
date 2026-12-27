using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;

namespace PhoneBox.Agent;

/// <summary>
/// What the Lights widget gets for one light: its id and name, the connection's state (and only the kind of an error), and
/// how it is set. <paramref name="Temperature"/> is in kelvin, null for a light that has none. Never the address.
/// </summary>
public sealed record LightStatus(string Id, string Name, string State, string? ErrorKind, bool? On, int? Brightness, int? Temperature);

/// <summary>The answer to Settings › Lights › Test: the product's own name, or the kind of failure.</summary>
public sealed record LightTestResult(bool Ok, string? ErrorKind, string? Product);

/// <summary>One change to a light, as the phone may ask for it: exactly one of the three.</summary>
internal sealed record LightChange(bool? On, int? Brightness, int? Temperature)
{
    /// <summary>The checked change; null when there is none, more than one, or a value out of range.</summary>
    internal static LightChange? From(bool? on, int? brightness, int? temperature)
    {
        if ((on is null ? 0 : 1) + (brightness is null ? 0 : 1) + (temperature is null ? 0 : 1) != 1) return null;
        if (brightness is < 1 or > 100 || temperature is < ElgatoReport.MinKelvin or > ElgatoReport.MaxKelvin) return null;
        return new(on, brightness, temperature);
    }
}

/// <summary>What an Elgato light sends and takes on <c>/elgato/lights</c>. Pure, so the tests feed it saved answers.</summary>
internal static class ElgatoReport
{
    // the light counts its colour in mired (a million divided by the kelvin), from 143 (cool) to 344 (warm)
    internal const int MinKelvin = 2900, MaxKelvin = 7000;
    private const int MinMired = 143, MaxMired = 344;

    internal static (bool On, int? Brightness, int? Temperature) Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Object || !doc.RootElement.TryGetProperty("lights", out var lights)
            || lights.ValueKind != JsonValueKind.Array || lights.GetArrayLength() == 0 || Int(lights[0], "on") is not { } on)
            throw new JsonException("not a light");
        return (on != 0, Int(lights[0], "brightness") is { } b ? Math.Clamp(b, 0, 100) : null,
            Int(lights[0], "temperature") is > 0 and { } mired ? Kelvin(mired) : null);
    }

    internal static string Body(LightChange c)
    {
        var set = c.On is { } on ? $"\"on\":{(on ? 1 : 0)}" : c.Brightness is { } b ? $"\"brightness\":{b}" : $"\"temperature\":{Mired(c.Temperature!.Value)}";
        return $$"""{"numberOfLights":1,"lights":[{{{set}}}]}""";
    }

    internal static int Mired(int kelvin) => Math.Clamp((int)Math.Round(1_000_000.0 / kelvin), MinMired, MaxMired);
    /// <summary>To the nearest 50 K: a step of one mired is up to that much.</summary>
    internal static int Kelvin(int mired) => Math.Clamp((int)Math.Round(1_000_000.0 / mired / 50) * 50, MinKelvin, MaxKelvin);

    private static int? Int(JsonElement o, string name) =>
        o.ValueKind == JsonValueKind.Object && o.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var i) ? i : null;
}

/// <summary>
/// The Elgato lights in the settings, read over the HTTP interface each one has on the local network, only while a Lights
/// widget on an enabled page shows it. A change comes from the phone as the light's id and one value, and is sent only for a
/// widget with its control option on (off by default) that shows that light.
/// </summary>
public sealed class LightsMonitor : BackgroundService
{
    public const string WidgetType = "lights";
    internal const string Off = "off", Connecting = "connecting", Connected = "connected", Error = "error";
    internal const int MaxAnswer = 64 * 1024;

    /// <summary>A refusal: the HTTP status, a code the phone translates, and the agent's own words (never an address).</summary>
    public sealed record Refusal(int Status, string Code, string Error);
    internal static readonly Refusal NotAllowed = new(StatusCodes.Status403Forbidden, "not-allowed", "This light is not on a Lights widget that may control it.");
    internal static readonly Refusal BadValue = new(StatusCodes.Status400BadRequest, "value", "Send one of on, brightness (1 to 100) or temperature (2900 to 7000).");
    internal static readonly Refusal TooFast = new(StatusCodes.Status429TooManyRequests, "rate", $"At most {ValueRateGate.PerSecond} changes a second for one light.");
    internal static readonly Refusal NotTaken = new(StatusCodes.Status502BadGateway, "refused", "The light did not take the change.");

    private sealed class Slot(string address)
    {
        public readonly string Address = address;
        /// <summary>One request at a time, so an answer from before a change never lands after it.</summary>
        public readonly SemaphoreSlim Turn = new(1, 1);
        public volatile Reading Last = new(Connecting, null, null, null, null);
        public DateTime Due;
        public TimeSpan Wait;
    }
    private sealed record Reading(string State, string? ErrorKind, bool? On, int? Brightness, int? Temperature);

    private readonly ConfigStore _config;
    private readonly ILogger<LightsMonitor> _log;
    private readonly HttpClient _http;
    private readonly ConcurrentDictionary<string, Slot> _slots = new(StringComparer.Ordinal);

    internal TimeSpan PollEvery { get; init; } = TimeSpan.FromSeconds(3);
    internal TimeSpan ConfigCheck { get; init; } = TimeSpan.FromSeconds(1);
    internal TimeSpan Limit { get; init; } = TimeSpan.FromSeconds(3);

    public LightsMonitor(ConfigStore config, ILogger<LightsMonitor> log) : this(config, log, NewClient()) { }

    internal LightsMonitor(ConfigStore config, ILogger<LightsMonitor> log, HttpClient http)
    {
        _config = config;
        _log = log;
        _http = http;
    }

    /// <summary>Local addresses only, no redirects, no proxy, no cookies; an answer is a few hundred bytes.</summary>
    internal static HttpClient NewClient()
    {
        var http = KlipperMonitor.NewClient(Dns.GetHostAddressesAsync);
        http.MaxResponseContentBufferSize = MaxAnswer;
        return http;
    }

    /// <summary>The lights one widget shows: every one without a name in its option, else those with that name.</summary>
    internal static IEnumerable<ElgatoLight> ShownBy(WidgetConfig w, LightsConfig c) =>
        (w.Str("light") ?? "").Trim() is { Length: > 0 } name ? c.Elgato.Where(l => string.Equals(l.Name, name, StringComparison.OrdinalIgnoreCase)) : c.Elgato;

    /// <summary>The lights to ask: those some Lights widget on an enabled page shows. None while the setting is off.</summary>
    internal static List<ElgatoLight> Shown(AgentConfig c) =>
        c.Lights.Enabled ? PanelWidgets.OnEnabledPages(c, WidgetType).SelectMany(w => ShownBy(w, c.Lights)).Distinct().ToList() : [];

    /// <summary>The light a change is for, if the asking widget may control it; null otherwise.</summary>
    internal static ElgatoLight? Controlled(AgentConfig c, string? deviceId, string? widget, string id) =>
        c.Lights.Enabled && PanelWidgets.Find(c, deviceId, widget, WidgetType) is { } w && w.Bool("control") == true
            ? ShownBy(w, c.Lights).FirstOrDefault(l => l.Id == id) : null;

    /// <summary>Every light in the settings, in their order; "off" for one that no widget shows.</summary>
    public IReadOnlyList<LightStatus> Snapshot(LightsConfig c) => c.Elgato.Select(l =>
    {
        var slot = c.Enabled ? _slots.GetValueOrDefault(l.Id!) : null;
        // an address changed a moment ago: the last reading is another light's
        var r = slot is null ? new(Off, null, null, null, null) : slot.Address != Address(l) ? new(Connecting, null, null, null, null) : slot.Last;
        return new LightStatus(l.Id!, l.Name!, r.State, r.ErrorKind, r.On, r.Brightness, r.Temperature);
    }).ToList();

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                await PollOnce(ct);
                await Task.Delay(ConfigCheck, ct);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        finally { _slots.Clear(); }
    }

    /// <summary>Reads each shown light whose turn it is, all at once, and forgets the ones no longer shown.</summary>
    internal Task PollOnce(CancellationToken ct)
    {
        var shown = Shown(_config.Get());
        foreach (var id in _slots.Keys)
            if (!shown.Any(l => l.Id == id)) _slots.TryRemove(id, out _);
        return Task.WhenAll(shown.Select(async l =>
        {
            var slot = SlotOf(l);
            if (DateTime.UtcNow < slot.Due) return;
            await slot.Turn.WaitAsync(ct);
            try { await Read(l, slot, ct); } finally { slot.Turn.Release(); }
        }));
    }

    private Slot SlotOf(ElgatoLight l) =>
        _slots.AddOrUpdate(l.Id!, _ => new Slot(Address(l)), (_, old) => old.Address == Address(l) ? old : new Slot(Address(l)));

    private async Task Read(ElgatoLight l, Slot slot, CancellationToken ct)
    {
        try
        {
            var (on, brightness, temperature) = ElgatoReport.Parse(await Ask(l, HttpMethod.Get, "elgato/lights", null, ct));
            slot.Last = new(Connected, null, on, brightness, temperature);
            slot.Wait = TimeSpan.Zero;
            slot.Due = DateTime.UtcNow + PollEvery;
        }
        catch (Exception e) when (!ct.IsCancellationRequested)
        {
            var kind = KindOf(e);
            if (slot.Last.ErrorKind != kind) _log.LogInformation("light {Name}: {Kind}", l.Name, kind); // never the address
            slot.Last = new(Error, kind, null, null, null);
            slot.Wait = TimeSpan.FromSeconds(Math.Clamp(slot.Wait.TotalSeconds * 2, 5, 60));
            slot.Due = DateTime.UtcNow + slot.Wait;
        }
    }

    /// <summary>The whole check and the change: the asking widget, the value, the rate, then the light.</summary>
    /// <returns>Null when the light took it, or why not.</returns>
    public async Task<Refusal?> Set(string? deviceId, string? widget, string id, bool? on, int? brightness, int? temperature, ValueRateGate gate, CancellationToken ct)
    {
        if (Controlled(_config.Get(), deviceId, widget, id) is not { } light) return NotAllowed;
        if (LightChange.From(on, brightness, temperature) is not { } change) return BadValue;
        if (!gate.TryTake("light:" + id)) return TooFast;
        var slot = SlotOf(light);
        await slot.Turn.WaitAsync(ct);
        try
        {
            await Ask(light, HttpMethod.Put, "elgato/lights", ElgatoReport.Body(change), ct);
            await Read(light, slot, ct); // what the light made of it
            return null;
        }
        catch (Exception e) when (!ct.IsCancellationRequested)
        {
            _log.LogInformation("light {Name}: change not taken ({Kind})", light.Name, KindOf(e));
            return NotTaken;
        }
        finally { slot.Turn.Release(); }
    }

    /// <summary>Settings › Test: asks the typed address once what it is.</summary>
    internal async Task<LightTestResult> Test(ElgatoLight typed, CancellationToken ct)
    {
        if (LightsConfig.Usable(typed) is not { } light) return new(false, KlipperConfig.IsPublicLiteral(typed.Host) ? "notLocal" : "network", null);
        try
        {
            using var doc = JsonDocument.Parse(await Ask(light, HttpMethod.Get, "elgato/accessory-info", null, ct));
            var product = doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("productName", out var p) && p.ValueKind == JsonValueKind.String ? p.GetString()! : throw new JsonException();
            var name = new string(product.Where(ch => !char.IsControl(ch)).Take(60).ToArray()).Trim();
            return new(true, null, name);
        }
        catch (Exception e) when (!ct.IsCancellationRequested) { return new(false, KindOf(e), null); }
    }

    private async Task<string> Ask(ElgatoLight l, HttpMethod method, string path, string? body, CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(Limit);
        using var req = new HttpRequestMessage(method, $"http://{Address(l)}/{path}");
        if (body is not null) req.Content = new StringContent(body, Encoding.UTF8, "application/json");
        using var res = await _http.SendAsync(req, limit.Token);
        res.EnsureSuccessStatusCode();
        return await res.Content.ReadAsStringAsync(limit.Token);
    }

    private static string Address(ElgatoLight l) => $"{(l.Host!.Contains(':') ? $"[{l.Host}]" : l.Host)}:{l.Port}";

    /// <summary>The kind of a failure for the phone and the settings page; never its text, which names the address.</summary>
    internal static string KindOf(Exception e) => KlipperMonitor.ErrorKind(e) switch
    {
        "dns" or "refused" or "timeout" => "network",
        "notLocal" => "notLocal",
        "auth" or "http" or "notMoonraker" => "notLight",
        _ => "other",
    };
}
