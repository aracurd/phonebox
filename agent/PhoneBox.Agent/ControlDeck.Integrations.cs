using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace PhoneBox.Agent;

public sealed partial class ControlDeck
{
    private readonly Lock _mixerGate = new();
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> _actionResults = new();
    private nint _mixerLibrary;
    private string? _mixerPath;
    private VmLogin? _vmLogout, _vmDirty;
    private VmGet? _vmGet;
    private VmSet? _vmSet;
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int VmLogin();
    [UnmanagedFunctionPointer(CallingConvention.StdCall, CharSet = CharSet.Ansi)] private delegate int VmGet([MarshalAs(UnmanagedType.LPStr)] string name, out float value);
    [UnmanagedFunctionPointer(CallingConvention.StdCall, CharSet = CharSet.Ansi)] private delegate int VmSet([MarshalAs(UnmanagedType.LPStr)] string name, float value);

    private async Task<DeckResult> Workflow(DeckAction action, CancellationToken ct)
    {
        if (!Regex.IsMatch(action.Target, @"\A[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+\z")
            || !Regex.IsMatch(action.Argument ?? "", @"\A[A-Za-z0-9_.-]+\z")) return new(false, "Configure a repository and workflow filename");
        var gh = ToolProcess.Find("gh"); if (gh is null) return new(false, "Install and sign in to GitHub CLI on the computer");
        var start = new ProcessStartInfo(gh);
        foreach (var arg in new[] { "workflow", "run", action.Argument!, "--repo", action.Target }) start.ArgumentList.Add(arg);
        if (!string.IsNullOrWhiteSpace(action.Device)) { start.ArgumentList.Add("--ref"); start.ArgumentList.Add(action.Device); }
        var result = await ToolProcess.RunAsync(start, TimeSpan.FromSeconds(20), ct);
        _actionResults[action.Id] = result.ExitCode == 0 ? "Workflow dispatched" : "Dispatch failed";
        return new(result.ExitCode == 0, result.ExitCode == 0 ? null : "GitHub refused the workflow; check the computer's GitHub CLI account");
    }
    private static string? RouteAudioUnavailable(bool native, string? path)
    {
        // Linux (pactl) moves the streams itself; Windows needs the SoundVolumeView helper
        if (native || (OperatingSystem.IsWindows() && File.Exists(path))) return null;
        return OperatingSystem.IsWindows() ? "Configure SoundVolumeView on the computer to use application routing"
            : OperatingSystem.IsLinux() ? "Application routing needs pactl and a running sound server on the computer"
            : "Application routing is not available on this computer";
    }

    private async Task<DeckResult> RouteAudio(string? target, string? device, CancellationToken ct,
        string? actionId = null, DeckAudio? audio = null)
    {
        var native = _native.CanRouteApplications;
        var path = _config.Get().Controls.MixerExecutable;
        if (RouteAudioUnavailable(native, path) is { } unavailable) return new(false, unavailable);
        if (string.IsNullOrWhiteSpace(target) || target.Length > 256 || device is null
            || !(audio ?? Audio()).Devices.Any(d => d.Id == device && d.Direction == "output"))
            return new(false, "Choose an application and an active output device");
        if (native)
        {
            var moved = _native.RouteApplication(target, device, ct);
            Invalidate();
            if (actionId is not null)
                _actionResults[actionId] = moved switch { > 0 => "Routed", 0 => "Not playing", _ => "Routing request failed" };
            return moved switch
            {
                > 0 => new(true),
                0 => new(false, "The application is not playing any audio right now"),
                _ => new(false, "The application routing request failed"),
            };
        }
        var start = new ProcessStartInfo(path!); // checked above: without native routing the path exists
        foreach (var arg in new[] { "/SetAppDefault", device, "all", target }) start.ArgumentList.Add(arg);
        var result = await ToolProcess.RunAsync(start, TimeSpan.FromSeconds(10), ct);
        Invalidate();
        if (actionId is not null)
            _actionResults[actionId] = result.ExitCode == 0 ? "Routing requested" : "Routing request failed";
        return new(result.ExitCode == 0, result.ExitCode == 0 ? null : "The application routing request failed");
    }

    private async Task<DeckResult> RouteMixerApplication(string id, string? output, string? widget, string? deviceId,
        CancellationToken ct)
    {
        var config = _config.Get();
        var mixer = PanelWidgets.Find(config, deviceId, widget, "audio-mixer");
        if (mixer?.Bool("routeOutput") != true)
            return new(false, "Application output selection is off");

        // Resolve the opaque mixer row against current sessions. The phone never supplies the process target.
        var audio = _native.Audio();
        var app = ByApplication(audio).Sessions.FirstOrDefault(s => s.Id == id && s.Active && s.Pid > 0);
        // one app (text, as saved before) or several ticked in Settings (a list); none = all
        var filters = (mixer.Opt("application") is { ValueKind: System.Text.Json.JsonValueKind.Array } list ? list.EnumerateArray() : [])
            .Where(e => e.ValueKind == System.Text.Json.JsonValueKind.String).Select(e => e.GetString()!)
            .Concat([mixer.Str("application")]).Where(f => !string.IsNullOrEmpty(f)).ToList();
        if (app is null || (filters.Count > 0 && !filters.Any(f => app.Name.Contains(f, StringComparison.OrdinalIgnoreCase)
            || app.ProcessName?.Contains(f, StringComparison.OrdinalIgnoreCase) == true)))
            return new(false, "The application is not playing any audio right now");

        // exactly the row's streams (#2009): every process of the app on Windows, every stream of it on Linux, also the
        // ones that play nothing now but have a session, as they are the ones that start playing next
        return await RouteMixerRow(RowSessions(audio, app.Id), output, ct, audio);
    }

    /// <summary>At most this many processes of one mixer row are routed on Windows.</summary>
    internal const int MaxRoutePids = 16;
    /// <summary>All of a row's SoundVolumeView calls together get this long.</summary>
    internal static readonly TimeSpan RouteBudget = TimeSpan.FromSeconds(10);

    /// <summary>The streams a mixer row (<c>application:&lt;key&gt;</c>, see <see cref="ByApplication"/>) stands for, active or not.</summary>
    internal static IReadOnlyList<DeckSession> RowSessions(DeckAudio audio, string rowId) =>
        audio.Sessions.Where(s => "application:" + ApplicationKey(s) == rowId).ToList();

    /// <summary>The row's processes for SoundVolumeView: each once, at most <see cref="MaxRoutePids"/>.</summary>
    internal static IReadOnlyList<int> RowPids(IEnumerable<DeckSession> row) =>
        row.Where(s => s.Pid > 0).Select(s => s.Pid).Distinct().Take(MaxRoutePids).ToList();

    /// <summary>The row has more processes than are routed: the answer then says routing did not finish.</summary>
    internal static bool RowOverCap(IEnumerable<DeckSession> row) =>
        row.Where(s => s.Pid > 0).Select(s => s.Pid).Distinct().Count() > MaxRoutePids;

    private async Task<DeckResult> RouteMixerRow(IReadOnlyList<DeckSession> row, string? device, CancellationToken ct, DeckAudio audio)
    {
        var native = _native.CanRouteApplications;
        var path = _config.Get().Controls.MixerExecutable;
        if (RouteAudioUnavailable(native, path) is { } unavailable) return new(false, unavailable);
        if (row.Count == 0 || device is null || !audio.Devices.Any(d => d.Id == device && d.Direction == "output"))
            return new(false, "Choose an application and an active output device");
        if (native)
        {
            var moved = _native.RouteStreams(row.Select(s => (s.Id, s.Pid)).ToArray(), device, ct);
            Invalidate();
            return Routed(moved);
        }
        var pids = RowPids(row);
        if (pids.Count == 0) return new(false, "The application is not playing any audio right now");
        // the processes past the cap keep their output: not a success, though the ones routed stay routed
        var ok = await SetAppDefault(path!, device, pids, ct) && !RowOverCap(row);
        Invalidate();
        return new(ok, ok ? null : "The application routing request failed");
    }

    private static DeckResult Routed(int? moved) => moved switch
    {
        > 0 => new(true),
        0 => new(false, "The application is not playing any audio right now"),
        _ => new(false, "The application routing request failed"),
    };

    /// <summary>
    /// SoundVolumeView's <c>/SetAppDefault</c> for each process, one after the other within <see cref="RouteBudget"/> in
    /// all, so an app with many processes can't hold the phone for long. False when one failed or the time ran out; the
    /// ones that moved stay moved.
    /// </summary>
    internal static async Task<bool> SetAppDefault(string path, string device, IReadOnlyList<int> pids, CancellationToken ct,
        Func<ProcessStartInfo, TimeSpan, CancellationToken, Task<ToolProcess.Result>>? run = null, TimeSpan? budget = null,
        Func<long>? clock = null)
    {
        run ??= ToolProcess.RunAsync;
        clock ??= () => Environment.TickCount64;
        var deadline = clock() + (long)(budget ?? RouteBudget).TotalMilliseconds;
        var all = true;
        foreach (var pid in pids)
        {
            var left = deadline - clock();
            if (left <= 0) return false;
            var start = new ProcessStartInfo(path);
            foreach (var arg in new[] { "/SetAppDefault", device, "all", pid.ToString(CultureInfo.InvariantCulture) }) start.ArgumentList.Add(arg);
            try { all &= (await run(start, TimeSpan.FromMilliseconds(left), ct)).ExitCode == 0; }
            catch (TimeoutException) { return false; }
        }
        return all && clock() <= deadline; // the last call can start in time and end past the budget
    }

    internal static bool MixerParameter(string name) => Regex.IsMatch(name,
        @"\A(?:Strip|Bus)\[(?:[0-9]|[1-5][0-9]|6[0-3])\]\.(?:Gain|Mute|Solo|Mono|A[1-5]|B[1-3])\z", RegexOptions.CultureInvariant);
    private bool ConnectMixer()
    {
        if (!OperatingSystem.IsWindows()) return false;
        var path = _config.Get().Controls.MixerLibrary;
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return false;
        if (_mixerLibrary != 0 && path == _mixerPath) return true;
        DisposeMixer();
        try
        {
            _mixerLibrary = NativeLibrary.Load(path); _mixerPath = path;
            T Load<T>(string name) where T : Delegate => Marshal.GetDelegateForFunctionPointer<T>(NativeLibrary.GetExport(_mixerLibrary, name));
            var login = Load<VmLogin>("VBVMR_Login");
            _vmLogout = Load<VmLogin>("VBVMR_Logout"); _vmDirty = Load<VmLogin>("VBVMR_IsParametersDirty");
            _vmGet = Load<VmGet>("VBVMR_GetParameterFloat"); _vmSet = Load<VmSet>("VBVMR_SetParameterFloat");
            if (login() < 0) { DisposeMixer(); return false; }
            return true;
        }
        catch { DisposeMixer(); return false; }
    }
    private string? MixerValue(DeckAction action)
    {
        lock (_mixerGate)
        {
            if (!MixerParameter(action.Target) || !ConnectMixer() || _vmDirty!() < 0 || _vmGet!(action.Target, out var value) != 0 || !float.IsFinite(value)) return null;
            return value.ToString("0.##", CultureInfo.InvariantCulture);
        }
    }
    private DeckResult MixerAction(DeckAction action, int? value)
    {
        lock (_mixerGate)
        {
            if (!MixerParameter(action.Target) || !ConnectMixer() || _vmDirty!() < 0) return new(false, "Configure the installed Voicemeeter Remote DLL and start its audio engine");
            var level = action.Target.EndsWith(".Gain", StringComparison.Ordinal) ? Math.Clamp(value ?? action.Value, -60, 12) : Math.Clamp(value ?? action.Value, 0, 1);
            return _vmSet!(action.Target, level) == 0 ? new(true) : new(false, "Voicemeeter refused the parameter");
        }
    }
    private void DisposeMixer()
    {
        lock (_mixerGate)
        {
            if (_mixerLibrary == 0) return;
            try { _vmLogout?.Invoke(); } catch { }
            NativeLibrary.Free(_mixerLibrary); _mixerLibrary = 0; _mixerPath = null; _vmGet = null; _vmSet = null; _vmLogout = null; _vmDirty = null;
        }
    }
    internal DeckItem Describe(DeckAction action)
    {
        var state = action.Kind is "task" or "server" ? _tasks.State(action.Id) : _actionResults.GetValueOrDefault(action.Id);
        var available = true;
        if (action.Kind == "service") { state = _native.ActionState(action) ?? "Service unavailable"; available = state != "Service unavailable"; }
        if (action.Kind is "sound" or "radio")
        {
            if (action.Kind == "radio")
            {
                if (_radioGate.TryEnter())
                {
                    try
                    {
                        state = _native.ActionState(action);
                        if (state is not null and not "Playing") OnNativeSoundStoppedCore(action.Id);
                    }
                    finally { _radioGate.Exit(); }
                }
                else state = IsRadioPlaying(action) ? "Playing" : "Stopped";
            }
            else state = _native.ActionState(action);
            // null: no player here (Linux / macOS without ffplay, mpv or vlc)
            available = OperatingSystem.IsWindows() || state is not null;
            state ??= OperatingSystem.IsWindows() ? "Playback unavailable" : "Install ffplay, mpv, or vlc";
        }
        if (action.Kind == StreamerBot.Kind && (!Guid.TryParse(action.Target, out _) || StreamerBot.Port(action.Device) is null)) { available = false; state = "Unavailable"; }
        if (action.Kind == "workflow" && ToolProcess.Find("gh") is null) { available = false; state = "Install GitHub CLI"; }
        if (action.Kind == "playlist" && string.IsNullOrWhiteSpace(_config.Get().Controls.SpotifyClientId) && string.IsNullOrWhiteSpace(_config.Get().Controls.SpotifyToken)) { available = false; state = "Connect Spotify in desktop settings"; }
        if (action.Kind == "plex-playlist" && (string.IsNullOrWhiteSpace(_config.Get().Controls.PlexUrl) || string.IsNullOrWhiteSpace(_config.Get().Controls.PlexToken))) { available = false; state = "Connect Plex in desktop settings"; }
        if (action.Kind == "midi" && (!int.TryParse(action.Device, out var midiPort) || !_midi.Any(p => p.Id == midiPort.ToString()))) { available = false; state = "MIDI port unavailable"; }
        if (action.Kind is "app" or "project" or "shortcut" or "focus")
        {
            var shortcut = _config.Get().Shortcuts.FirstOrDefault(s => s.Id == action.Target);
            available = shortcut is not null; state = shortcut is null ? "Shortcut is missing" : ShortcutRunning(shortcut) ? "Running" : "Ready";
        }
        if (action.Kind is "mixer" or "mixer-mute") { state = MixerValue(action); available = state is not null; state ??= "Mixer is not connected"; }
        if (action.Kind == "audio-route" && !_native.CanRouteApplications
            && (!OperatingSystem.IsWindows() || string.IsNullOrWhiteSpace(_config.Get().Controls.MixerExecutable) || !File.Exists(_config.Get().Controls.MixerExecutable)))
        { available = false; state = OperatingSystem.IsWindows() ? "Configure SoundVolumeView" : OperatingSystem.IsLinux() ? "Needs pactl and a sound server" : "Unavailable"; }
        var rev = action.Kind == "radio"
            ? RadioLogoCache.CacheKey(action, _config.Get().Controls.AllowOnlineRadioLogos)[..12]
            : null;
        return new(action.Id, action.Label, action.Kind, state, available, rev);
    }
}
