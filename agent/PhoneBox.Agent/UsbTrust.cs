using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace PhoneBox.Agent;

/// <summary>
/// Which phones on the USB cable the agent sets up. adb lists every Android device plugged in with USB debugging allowed,
/// and the prompt that allows it is on that phone, not on this computer: anyone who can reach the computer's USB port for
/// a moment could plug in a phone of their own with the PhoneBox app and be handed the panel, the Wi-Fi pairing data and
/// all. So a USB serial is used only when the user trusted it here (Settings › Phone connection › Trust), or when "Phone
/// to use" names it. Any other one waits as pending: its key is not read, no reverse rule is set, nothing is written to
/// it; the settings page shows it with Trust and Ignore, and the tray says so once.
/// <para>
/// Network serials are not asked about: adb only has one after <c>adb connect</c> on this computer, and
/// <see cref="AdbAutoConnect.Choose"/> takes one only when "Phone to use" names it or it is a phone remembered here.
/// The trust is in the adb serial alone, never in the serial number a phone reports about itself (<c>ro.serialno</c>).
/// </para>
/// </summary>
public sealed class UsbTrust(ConfigStore cfg, ILogger<UsbTrust> log)
{
    internal const int MaxTrusted = 64, MaxPending = 16, MaxSerialLength = 128;
    /// <summary>
    /// After an update from a version without the list: how long a phone that adb lists is still trusted without asking
    /// (see <see cref="StartGrace"/>). The window also closes at the first round that has a USB phone.
    /// </summary>
    internal const long GraceMs = 2 * 60_000;

    public const string NotPending = "not-pending", InvalidSerial = "invalid-serial", SaveFailed = "save-failed";

    public sealed record Result(int Status, string? Error = null, string? Version = null,
        IReadOnlyList<string>? TrustedUsbSerials = null, IReadOnlyList<string>? IgnoredDeviceSerials = null);

    internal Func<long> Clock { get; init; } = () => Environment.TickCount64;

    private readonly Lock _lock = new();
    private static readonly Lock Gate = new(); // one change of the lists at a time, the round's included
    private volatile string[] _pending = [];
    private long _graceUntil;

    /// <summary>USB serials attached now that wait for Trust or Ignore (oldest first).</summary>
    public string[] Pending => _pending;

    /// <summary>Raised once each time a serial starts waiting (a phone plugged in again waits again).</summary>
    public event Action<string>? Waiting;

    /// <summary>An adb USB serial the lists may hold: 1 to 128 characters, no space or control character, no network form.</summary>
    internal static bool IsValidSerial(string? serial) =>
        serial is { Length: > 0 and <= MaxSerialLength } && !serial.Any(ch => char.IsWhiteSpace(ch) || char.IsControl(ch))
        && !AgentConfig.IsNetworkSerial(serial);

    /// <summary>Whether the agent may use this adb serial: a network one, the one "Phone to use" names, or a trusted one.</summary>
    internal static bool IsTrusted(AgentConfig c, string serial) =>
        AgentConfig.IsNetworkSerial(serial)
        || (!string.IsNullOrEmpty(c.DeviceSerial) && c.DeviceSerial == serial)
        || (c.TrustedUsbSerials?.Contains(serial, StringComparer.Ordinal) ?? false);

    /// <summary>The first start after an update from a version without the list: phones adb lists soon after are kept.</summary>
    internal void StartGrace() => Interlocked.Exchange(ref _graceUntil, Math.Max(1, Clock() + GraceMs));

    internal bool GraceOpen => Interlocked.Read(ref _graceUntil) is var until and > 0 && Clock() < until;

    /// <summary>
    /// The round's step: of the devices <see cref="AdbAutoConnect.Choose"/> picked, those the agent may set up, in their
    /// order. The rest are pending now (the list is replaced each round, so a phone that left is no longer asked about).
    /// </summary>
    internal string[] Filter(string[] chosen, AgentConfig settings)
    {
        var waiting = chosen.Where(d => !IsTrusted(settings, d)).ToList();
        if (waiting.Count > 0 && GraceOpen)
        {
            var valid = waiting.Where(IsValidSerial).ToList();
            if (valid.Count > 0 && Keep(valid)) waiting.RemoveAll(s => valid.Contains(s, StringComparer.Ordinal));
        }
        // the window is for the phones that were on the cable when the agent was updated, not for the next one plugged in
        if (Interlocked.Read(ref _graceUntil) != 0 && (chosen.Any(d => !AgentConfig.IsNetworkSerial(d)) || !GraceOpen))
            Interlocked.Exchange(ref _graceUntil, 0);
        string[] fresh;
        lock (_lock)
        {
            var before = _pending;
            var now = waiting.Take(MaxPending).ToArray();
            fresh = now.Except(before, StringComparer.Ordinal).ToArray();
            _pending = now;
        }
        foreach (var serial in fresh)
        {
            log.LogWarning("USB: {Serial} is not trusted yet: it is left alone until Trust in Settings › Phone connection", serial);
            try { Waiting?.Invoke(serial); }
            catch (Exception ex) { log.LogWarning("USB: could not announce {Serial}: {Message}", serial, ex.Message); }
        }
        return chosen.Where(d => !waiting.Contains(d, StringComparer.Ordinal)).ToArray();
    }

    /// <summary>Trusts the phones attached during the window after an update; false when that could not be saved.</summary>
    private bool Keep(IReadOnlyList<string> serials)
    {
        var result = Change(null, copy =>
        {
            copy.TrustedUsbSerials = Add(copy.TrustedUsbSerials, serials.Where(IsValidSerial));
            return null;
        });
        if (result.Status != 200) return false;
        foreach (var serial in serials)
            log.LogInformation("USB: {Serial} trusted: it was on the cable when the agent was updated", serial);
        return true;
    }

    /// <summary>Trust in Settings: only a serial that waits now; the next round (a few seconds) sets it up.</summary>
    public Result Trust(string? serial, long? expectedVersion)
    {
        serial = serial?.Trim();
        if (!IsValidSerial(serial)) return new(400, InvalidSerial);
        if (!_pending.Contains(serial, StringComparer.Ordinal)) return new(404, NotPending);
        var result = Change(expectedVersion, copy =>
        {
            copy.TrustedUsbSerials = Add(copy.TrustedUsbSerials, [serial!]);
            return null;
        });
        if (result.Status != 200) return result;
        Forget(serial!);
        log.LogInformation("USB: {Serial} trusted in Settings", serial);
        return result;
    }

    /// <summary>Ignore in Settings: the serial goes to the ignored USB devices, as the list in Settings does.</summary>
    public Result Ignore(string? serial, long? expectedVersion)
    {
        serial = serial?.Trim();
        if (!IsValidSerial(serial)) return new(400, InvalidSerial);
        var result = Change(expectedVersion, copy =>
        {
            if (!copy.IgnoredDeviceSerials.Contains(serial, StringComparer.Ordinal)) copy.IgnoredDeviceSerials = [.. copy.IgnoredDeviceSerials, serial!];
            return null;
        });
        if (result.Status != 200) return result;
        Forget(serial!);
        log.LogInformation("USB: {Serial} ignored in Settings", serial);
        return result;
    }

    private void Forget(string serial)
    {
        lock (_lock) _pending = _pending.Where(s => s != serial).ToArray();
    }

    private static List<string> Add(List<string>? list, IEnumerable<string> serials)
    {
        var all = list?.ToList() ?? [];
        foreach (var s in serials) if (!all.Contains(s, StringComparer.Ordinal)) all.Add(s);
        // the oldest go first: a new phone must always be trustable
        return all.TakeLast(MaxTrusted).ToList();
    }

    private Result Change(long? expectedVersion, Func<AgentConfig, string?> change) => Change(cfg, expectedVersion, change);

    /// <summary>A change of the lists, saved over the version it read (like <see cref="PhoneAccess"/>).</summary>
    private static Result Change(ConfigStore cfg, long? expectedVersion, Func<AgentConfig, string?> change)
    {
        lock (Gate)
        {
            var (live, liveVersion) = cfg.GetLive();
            if (expectedVersion is { } expected && expected != liveVersion) return new(409, ConfigStore.Conflict);
            var copy = JsonSerializer.Deserialize<AgentConfig>(JsonSerializer.Serialize(live, ConfigStore.WriteOpts), ConfigStore.ReadOpts) ?? new AgentConfig();
            copy.IgnoredDeviceSerials ??= [];
            if (change(copy) is { } refused) return new(400, refused);
            var err = cfg.Save(JsonSerializer.Serialize(copy, ConfigStore.WriteOpts), expectedVersion ?? liveVersion, out var saved);
            if (err == ConfigStore.Conflict) return new(409, err);
            if (err is not null) return new(400, SaveFailed);
            var now = cfg.Get();
            return new(200, null, saved.ToString(CultureInfo.InvariantCulture), now.TrustedUsbSerials ?? [], now.IgnoredDeviceSerials);
        }
    }

    /// <summary>
    /// The first start of a version with the list. A settings file without it was written by an earlier version, which
    /// set up every phone on the cable: the phones it is known to have used are trusted now, so nobody is asked about the
    /// phone they already use. Known means: a USB serial whose key came with requests (usb-phones.json, since 0.11.1), the
    /// serial "Phone to use" names, and the serial numbers of the phones remembered for Wi-Fi ADB; never a blocked or
    /// ignored one. True when the file is such an earlier one and an agent has run with it (<paramref name="ranBefore"/>,
    /// see <see cref="RanBefore"/>): the caller then keeps, for a short while, the phones adb lists at this start too
    /// (<see cref="StartGrace"/>), for an update from a version before usb-phones.json. A file written by hand or by a
    /// script before the first start has nothing of its own to grandfather, and opens no window.
    /// <para>
    /// A file that cannot be read as a JSON object, one that has the key (every default and every installer writes it),
    /// or no file at all is never taken for an earlier one: a fresh install must not trust whatever is on the cable.
    /// A file that cannot be read is left as it is; the list then stays empty until it can be.
    /// </para>
    /// </summary>
    internal static bool Migrate(ConfigStore cfg, bool fileExistedBefore, bool ranBefore, IEnumerable<string> knownSerials,
        Func<string, bool> blocked, ILogger log)
    {
        if (cfg.Get().TrustedUsbSerials is not null) return false;
        // valid JSON with a value of the wrong type can't be loaded either: the settings in use are the defaults then, and saving
        // them here would replace everything the file holds
        if (cfg.Unreadable) return false;
        JsonObject? settings = null;
        if (File.Exists(cfg.Path))
        {
            try
            {
                settings = JsonNode.Parse(File.ReadAllText(cfg.Path), null,
                    new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }) as JsonObject;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
            if (settings is null) return false; // not readable: left as it is, and nothing is trusted from it
        }
        // a key that is there, even as null, was written by this version: only a file without it is an earlier one
        var earlier = fileExistedBefore && settings is not null
            && !settings.Any(p => p.Key.Equals("trustedUsbSerials", StringComparison.OrdinalIgnoreCase));
        var c = cfg.Get();
        List<string> keep = !earlier ? [] : knownSerials.Append(c.DeviceSerial ?? "").Select(s => s?.Trim()).Where(IsValidSerial).Cast<string>()
            .Where(s => !blocked(s) && !c.IgnoredDeviceSerials.Contains(s, StringComparer.Ordinal))
            .Distinct(StringComparer.Ordinal).ToList();
        var result = Change(cfg, null, copy =>
        {
            copy.TrustedUsbSerials = Add([], keep);
            return null;
        });
        if (result.Status != 200)
        {
            log.LogWarning("USB: could not save the trusted USB phones ({Error}); a phone on the cable waits for Trust in Settings", result.Error);
            return false;
        }
        if (earlier)
            log.LogInformation("USB: phones are now trusted one by one; kept from before the update: {Serials}",
                keep.Count == 0 ? "none" : string.Join(", ", keep));
        return earlier && ranBefore;
    }

    /// <summary>
    /// Whether an agent has started with this settings file: every start since 0.6.0 writes the Wi-Fi key it made into
    /// <c>lan.token</c> (<see cref="ConfigStore.PersistGenerated"/>). Read before this start writes anything.
    /// </summary>
    internal static bool RanBefore(string configPath)
    {
        try
        {
            if (!File.Exists(configPath)) return false;
            var settings = JsonNode.Parse(File.ReadAllText(configPath), null,
                new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }) as JsonObject;
            var lan = settings?.FirstOrDefault(p => p.Key.Equals("lan", StringComparison.OrdinalIgnoreCase)).Value as JsonObject;
            var token = lan?.FirstOrDefault(p => p.Key.Equals("token", StringComparison.OrdinalIgnoreCase)).Value;
            return token is JsonValue v && v.TryGetValue<string>(out var text) && !string.IsNullOrWhiteSpace(text);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException) { return false; }
    }

    /// <summary>The serial numbers of the phones remembered for Wi-Fi ADB (wifi-adb-phones.json beside the settings).</summary>
    internal static IEnumerable<string> RememberedSerials(string configDir)
    {
        try
        {
            var path = Path.Combine(configDir, "wifi-adb-phones.json");
            if (!File.Exists(path)) return [];
            return (JsonSerializer.Deserialize<List<RememberedPhone>>(File.ReadAllText(path), ConfigStore.ReadOpts) ?? [])
                .Where(p => p is not null).Select(p => p.HwSerial).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return []; }
    }
}
