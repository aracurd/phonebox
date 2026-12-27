using static PhoneBox.Agent.MacCoreAudio;

namespace PhoneBox.Agent;

/// <summary>
/// Every output and microphone of this Mac from Core Audio, for the Audio devices widget, the device volume controls and
/// "make this the default": the macOS side of what Core Audio's endpoints are on Windows and pactl is on Linux.
/// A device with both directions (a USB or Bluetooth headset) is listed once per direction, so each direction has its
/// own id: <c>output:&lt;UID&gt;</c> or <c>input:&lt;UID&gt;</c>. The UID is Core Audio's persistent device UID, so a
/// device picked in a widget keeps its id across reconnects and restarts. Hidden devices are left out.
/// macOS has one default per direction; it is reported for each of the Windows roles (console, media, communications),
/// as on Linux. Application streams (per-app volume) and level meters are not read: macOS has no public API for the
/// streams, and the meters would need an audio tap per device.
/// </summary>
internal sealed class MacDeckAudio
{
    internal const int CacheMs = 300;

    private readonly Func<IReadOnlyList<Raw>?> _list;
    private readonly Func<string, uint, bool> _setDefault;
    private readonly Func<uint, string, int?, bool?, bool> _setLevel;
    private readonly Func<long> _now;
    private readonly Lock _gate = new();
    private readonly Lock _writes = new();
    private (long At, DeckAudio Audio)? _cache;

    /// <summary>One device in one direction, as Core Audio reports it. Muted is null when the device has a mute that could
    /// not be read (false when it has none: such a device is never muted). HasVolume is false when the device has no
    /// volume Core Audio can set (CanControl may still be true for a microphone with a mute). Unread marks a device
    /// Core Audio lists whose UID or streams could not be read: it is left out of the devices, and the listing is
    /// reported incomplete (DeckAudio.Complete), so a microphone missing from it is not taken for one that has
    /// gone.</summary>
    internal sealed record Raw(uint Object, string Uid, string Name, string Direction, bool Default, int Volume, bool? Muted,
        bool CanControl, bool HasVolume = true, bool Unread = false);

    /// <summary>True once Core Audio has listed the devices: from then on a failed listing is reported as unavailable, not
    /// replaced by the system output, so panic and "Mics off" never take a list without microphones for the full one.</summary>
    public bool HasAnswered { get; private set; }

    internal MacDeckAudio(Func<IReadOnlyList<Raw>?> list, Func<string, uint, bool> setDefault,
        Func<uint, string, int?, bool?, bool> setLevel, Func<long>? now = null)
    {
        _list = list;
        _setDefault = setDefault;
        _setLevel = setLevel;
        _now = now ?? (() => Environment.TickCount64);
    }

    /// <summary>The Core Audio backend on macOS; null elsewhere.</summary>
    public static MacDeckAudio? TryCreate() => OperatingSystem.IsMacOS() ? new(ListDevices, WriteDefault, WriteLevel) : null;

    /// <summary>The devices, kept for <see cref="CacheMs"/> so a burst of state requests reads Core Audio once; null when
    /// Core Audio could not be read.</summary>
    public DeckAudio? Read(bool fresh = false)
    {
        lock (_gate)
        {
            var now = _now();
            if (!fresh && _cache is { } c && now - c.At < CacheMs) return c.Audio;
            var raw = List();
            if (raw is null) { _cache = null; return null; }
            var audio = Build(raw);
            _cache = (now, audio);
            return audio;
        }
    }

    private IReadOnlyList<Raw>? List()
    {
        try
        {
            // any answer counts, a push-to-talk lookup's too: from then on a failed listing is unavailable
            var raw = _list();
            if (raw is not null) HasAnswered = true;
            return raw;
        }
        catch { return null; }
    }

    private void Forget() { lock (_gate) _cache = null; }

    internal static string IdOf(string direction, string uid) => $"{direction}:{uid}";

    internal static (string Direction, string Uid)? Parse(string id)
    {
        var colon = id.IndexOf(':');
        if (colon <= 0 || colon == id.Length - 1) return null;
        var direction = id[..colon];
        return direction is "output" or "input" ? (direction, id[(colon + 1)..]) : null;
    }

    internal static DeckAudio Build(IReadOnlyList<Raw> raw)
    {
        // one channel each: per-channel volumes are not listed (see Device), so no balance is offered for them.
        // A mute that could not be read is listed as muted: panic and "Mics off" still mute the microphone (they mute
        // every controllable one), but it is never recorded as open, so "Unmute microphones" or a profile cannot open it
        // a device that could not be read is left out, and the listing says it is incomplete
        var devices = raw
            .Where(r => !r.Unread)
            .Select(r => new DeckDevice(IdOf(r.Direction, r.Uid), r.Name, r.Direction, r.Default, r.Volume,
                r.Muted ?? true, 0, 1, r.CanControl, HasVolume: r.HasVolume))
            .ToList();
        var defaults = new Dictionary<string, string>();
        foreach (var d in devices.Where(d => d.Default))
            for (var role = 0; role < 3; role++) defaults[$"{d.Direction}:{role}"] = d.Id;
        return new(true, null, devices, [], defaults) { Complete = !raw.Any(r => r.Unread) };
    }

    /// <summary>Makes the device the default of its direction; true once Core Audio reports it as the default.</summary>
    public bool DefaultDevice(string id, int? role = null)
    {
        if (role is < 0 or > 2) return false;
        lock (_writes)
        {
            if (Find(id) is not { } device) return false;
            if (device.Default) return true;
            var ok = Write(() => _setDefault(device.Direction, device.Object));
            Forget();
            return ok && Read()?.Devices.FirstOrDefault(d => d.Id == id)?.Default == true;
        }
    }

    /// <summary>A microphone's mute state, read fresh for push-to-talk's restore target; null when the microphone is gone,
    /// cannot be controlled, or its mute could not be read, so no hold starts from a state that is not known.</summary>
    public bool? MicrophoneMuted(string id) =>
        Find(id) is { Direction: "input", CanControl: true } device ? device.Muted : null;

    /// <summary>Sets a device's volume (0-100) and/or mute. A channel request is refused: the widget's balance needs
    /// per-channel volumes, which this backend does not list. A device listed as not controllable is refused too, so
    /// push-to-talk never opens a microphone that panic and "Mics off" leave out. A volume request for a device without
    /// a volume fails; a mute sent with it is still written.</summary>
    public bool Device(string id, int? volume, bool? muted, int? channel = null)
    {
        if (channel is not null) return false;
        lock (_writes)
        {
            if (Find(id) is not { CanControl: true } device) return false;
            // a volume is never written to a device that has none (see HasVolume): a mute asked for with it still is,
            // as when Core Audio refuses a volume, and the request fails
            if (volume is not null && !device.HasVolume)
            {
                if (muted is not null)
                {
                    Write(() => _setLevel(device.Object, device.Direction, null, muted));
                    Forget();
                }
                return false;
            }
            if (volume is null && muted is null) return true;
            var ok = Write(() => _setLevel(device.Object, device.Direction, volume is { } v ? Math.Clamp(v, 0, 100) : null, muted));
            Forget();
            return ok;
        }
    }

    /// <summary>A Core Audio write that throws is a failed write, as a listing that throws is no listing (see List); the
    /// caller still forgets the kept listing, since part of the write may have been done.</summary>
    private static bool Write(Func<bool> write)
    {
        try { return write(); }
        catch { return false; }
    }

    /// <summary>The device behind an id, read fresh: a write must not act on a device that has just gone away.</summary>
    private Raw? Find(string id) =>
        Parse(id) is { } key ? List()?.FirstOrDefault(r => r.Direction == key.Direction && r.Uid == key.Uid) : null;

    /// <summary>
    /// Whether a mute request ends as asked: already so (<paramref name="current"/>, read just before; nothing is
    /// written, so a fixed mute that matches does not fail the request), written, or unmute on a device that has no
    /// mute at all (most HDMI and DisplayPort outputs), which is never muted. Muting such a device fails: nothing would
    /// go quiet.
    /// </summary>
    internal static bool MuteDone(bool muted, bool exists, Func<bool> write, bool? current = null) =>
        exists ? current == muted || write() : !muted;

    // ---- Core Audio ----------------------------------------------------------------------------------------------

    private static IReadOnlyList<Raw>? ListDevices()
    {
        if (ReadIds(SystemObject, Devices, Global) is not { } ids) return null;
        var defaultOutput = ReadUInt(SystemObject, DefaultOutput, Global);
        var defaultInput = ReadUInt(SystemObject, DefaultInput, Global);
        var list = new List<Raw>();
        foreach (var id in ids)
        {
            if (ReadUInt(id, Hidden, Global) is 1) continue;
            if (ReadString(id, Uid) is not { } uid) { list.Add(Unreadable(id)); continue; }
            if (uid.Length == 0) continue;
            var name = ReadString(id, Name) ?? uid;
            foreach (var (direction, scope, isDefault) in new[] { ("output", Output, id == defaultOutput), ("input", Input, id == defaultInput) })
            {
                var streams = Count(id, Streams, scope);
                if (streams is null) { list.Add(Unreadable(id)); continue; }
                if (streams == 0) continue;
                var (volume, hasVolume) = Level(id, scope);
                // a device with a mute but no volume can still be muted: panic must close it, and "Mics off" a
                // microphone. It is listed with HasVolume false, so nothing writes it a volume
                var canControl = hasVolume || Settable(id, Mute, scope, 0);
                bool? muted = !Exists(id, Mute, scope, 0) ? false : ReadUInt(id, Mute, scope) is { } m ? m == 1 : null;
                list.Add(new(id, uid, name, direction, isDefault, volume, muted, canControl, hasVolume));
            }
        }
        return list;
    }

    /// <summary>A device whose UID or streams could not be read (it may be going away): it marks the listing
    /// incomplete.</summary>
    private static Raw Unreadable(uint id) => new(id, "", "", "", false, 0, null, false, Unread: true);

    /// <summary>The volume in percent: the virtual main volume (what System Settings shows), the main element, or the
    /// average of the first two channels; 100 and not controllable for a device without a volume (most HDMI outputs).</summary>
    private static (int Volume, bool CanControl) Level(uint id, uint scope)
    {
        var value = ReadFloat(id, VirtualMain, scope, 0) ?? ReadFloat(id, Volume, scope, 0);
        var channels = new uint[] { 1, 2 }.Select(c => (Element: c, Value: ReadFloat(id, Volume, scope, c))).ToArray();
        // the channels count even when the main volume can be read: WriteLevel falls back to them when it cannot be set
        var canControl = Settable(id, VirtualMain, scope, 0) || Settable(id, Volume, scope, 0)
            || ChannelsSettable(channels.Select(c =>
                (c.Value is not null, c.Value is not null && Settable(id, Volume, scope, c.Element))));
        if (value is null)
        {
            var read = channels.Where(c => c.Value is not null).Select(c => c.Value!.Value).ToArray();
            if (read.Length > 0) value = read.Average();
        }
        return value is { } v ? ((int)Math.Round(Math.Clamp(v, 0f, 1f) * 100), canControl) : (100, false);
    }

    /// <summary>Whether WriteLevel's per-channel fallback can set the volume. It writes every channel it can read and
    /// fails when one of them refuses, after the others have moved, so each readable channel must be settable (and one
    /// must be readable).</summary>
    internal static bool ChannelsSettable(IEnumerable<(bool Readable, bool Settable)> channels)
    {
        var readable = channels.Where(c => c.Readable).ToArray();
        return readable.Length > 0 && readable.All(c => c.Settable);
    }

    private static bool WriteDefault(string direction, uint device) =>
        WriteUInt(SystemObject, direction == "output" ? DefaultOutput : DefaultInput, Global, 0, device);

    private static bool WriteLevel(uint device, string direction, int? volume, bool? muted)
    {
        var scope = direction == "output" ? Output : Input;
        var ok = true;
        if (volume is { } level)
        {
            var value = level / 100f;
            ok = WriteFloat(device, VirtualMain, scope, 0, value) || WriteFloat(device, Volume, scope, 0, value);
            if (!ok)
            {
                // only per-channel volumes: move each by the same factor so the balance stays (as MacAudioProbe does)
                var current = new[] { ReadFloat(device, Volume, scope, 1), ReadFloat(device, Volume, scope, 2) };
                var targets = MacAudioProbe.ScaleChannels(current.Where(c => c is not null).Select(c => c!.Value).ToArray(), value);
                var next = 0;
                bool? Channel(uint element) => current[element - 1] is null ? null : WriteFloat(device, Volume, scope, element, targets[next++]);
                ok = MacAudioProbe.AllWritten([Channel(1), Channel(2)]);
            }
        }
        if (muted is { } m)
        {
            var exists = Exists(device, Mute, scope, 0);
            bool? current = exists && ReadUInt(device, Mute, scope) is { } now ? now == 1 : null;
            ok = MuteDone(m, exists, () => WriteUInt(device, Mute, scope, 0, m ? 1u : 0u), current) && ok;
        }
        return ok;
    }
}
