using System.Diagnostics;
using System.Text;

namespace PhoneBox.Agent;

/// <summary>
/// Keeps DDC/CI off after it took the computer down. With some monitors and graphics drivers, Windows' own DDC/CI read
/// stops the system with a blue screen (0x139 in win32kfull's DdcciGetVCPFeature), and the agent, started again at
/// login, would ask again within a minute. Each agent process notes on the disk when one of its DDC/CI calls is running,
/// in a state file of its own (an isolated development agent can run beside the installed one). When an agent starts and
/// finds a call that was still running in an earlier boot of the computer, that call never returned, so DDC/CI stays off
/// until the user deletes the off file. A call cut short by an agent's own exit, with no restart of the computer, is not
/// one, nor is one that an ordinary shutdown ended: Windows notes the time of each, and never after a blue screen; and no
/// call starts while the session is ending. The boot is told by the system's boot id where there is one, so a clock
/// correction is not taken for a restart.
/// </summary>
internal sealed class DdcGuard
{
    /// <summary>One state file per agent process: ddc-state-&lt;pid&gt;-&lt;process start, UTC ticks&gt;.</summary>
    internal const string StatePrefix = "ddc-state-";
    internal const string OffName = "ddc-off";
    private const string Idle = "idle";
    private const string Running = "running";

    private readonly string _dir, _state, _off;
    private readonly Func<DateTimeOffset> _now;
    private readonly Func<TimeSpan> _uptime;
    private readonly Func<string?> _bootId;
    private readonly Func<int, long?> _processStart;
    private readonly Func<DateTimeOffset?> _lastShutdown;
    private readonly Func<bool> _ending;
    private readonly ILogger? _log;
    private readonly Lock _gate = new();
    private bool? _allowed;
    private int _calls;
    private bool _marked; // the state file says running

    internal static ILogger? Log;
    private static readonly Lazy<DdcGuard> SharedGuard = new(() =>
    {
        var guard = new DdcGuard(AppPaths.LocalDir, () => DateTimeOffset.UtcNow, () => TimeSpan.FromMilliseconds(Environment.TickCount64),
            SystemBootId, Environment.ProcessId, ProcessStart, LastShutdown, () => AdbReverse.SessionEnding, Log);
#if WINDOWS
        Microsoft.Win32.SystemEvents.SessionEnding += (_, _) => guard.SessionEnds();
#endif
        return guard;
    });
    internal static DdcGuard Shared => SharedGuard.Value;

    internal DdcGuard(string dir, Func<DateTimeOffset> now, Func<TimeSpan> uptime, Func<string?> bootId, int pid,
        Func<int, long?> processStart, Func<DateTimeOffset?> lastShutdown, Func<bool> ending, ILogger? log = null)
    {
        _dir = dir;
        _state = Path.Combine(dir, $"{StatePrefix}{pid}-{processStart(pid) ?? 0}");
        _off = Path.Combine(dir, OffName);
        _now = now;
        _uptime = uptime;
        _bootId = bootId;
        _processStart = processStart;
        _lastShutdown = lastShutdown;
        _ending = ending;
        _log = log;
    }

    /// <summary>This process's state file.</summary>
    internal string StatePath => _state;

    /// <summary>Whether DDC/CI may be used. Decided once, at the first call after the agent starts.</summary>
    internal bool Allowed
    {
        get { lock (_gate) return _allowed ??= Check(); }
    }

    /// <summary>Runs one DDC/CI call, or returns <paramref name="off"/> without running it while DDC/CI is off, while the
    /// session is ending, or when the call cannot be noted on the disk first.</summary>
    internal T Run<T>(Func<T> call, T off)
    {
        lock (_gate)
        {
            if (!(_allowed ??= Check())) return off;
            if (_ending()) return off;
            if (!_marked && !Write(_state, $"{Running} {_now().UtcTicks} {_bootId() ?? "-"} {_lastShutdown()?.UtcTicks.ToString() ?? "-"}")) return off;
            _marked = true;
            _calls++;
        }
        try { return call(); }
        finally
        {
            lock (_gate) if (--_calls == 0) Unmark();
        }
    }

    /// <summary>Windows is shutting down or signing out: a call under way that it cuts short is no crash. Kept beside
    /// <see cref="LastShutdown"/>, which is not known to change with every kind of shutdown (Fast Startup).</summary>
    internal void SessionEnds() { lock (_gate) Unmark(); }

    private void Unmark()
    {
        if (!_marked) return;
        _marked = false;
        Write(_state, Idle);
    }

    private bool Check()
    {
        try
        {
            if (File.Exists(_off)) { _log?.LogInformation("DDC/CI is off since a call stopped the computer; delete {Path} to try it again", _off); return false; }
            var boot = _bootId();
            var bootTime = _now() - _uptime();
            var shutdown = _lastShutdown();
            var crashed = new List<(string Path, DateTimeOffset Started)>();
            foreach (var path in Directory.GetFiles(_dir, StatePrefix + "*"))
            {
                if (path == _state) continue;
                var alive = Owner(Path.GetFileName(path)) is { } owner && _processStart(owner.Pid) == owner.Start;
                (DateTimeOffset Started, string? Boot, long? Shutdown)? read;
                // one file that cannot be read (its agent is just deleting it) says nothing about the others
                try { read = Read(path); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { _log?.LogDebug(ex, "DDC/CI guard could not read {Path}", path); continue; }
                if (read is { } call)
                {
                    // the boot id when both sides have one; else the call against the time this boot began
                    var earlierBoot = boot is not null && call.Boot is not null ? call.Boot != boot : call.Started < bootTime;
                    // Windows completed a shutdown since the call began (told by the change, not by the clock): only a crash leaves none
                    var shutDown = shutdown is { } last && call.Shutdown is { } before && last.UtcTicks != before;
                    if (earlierBoot && !shutDown) { crashed.Add((path, call.Started)); continue; }
                    if (alive) continue; // another agent's call is running now
                }
                else if (alive) continue;
                TryDelete(path); // the call ended, or its agent exited without a restart
            }
            // once more: another agent starting now may have found the crash, written the off file and deleted the evidence
            if (crashed.Count == 0) return !File.Exists(_off);

            var started = crashed.Min(c => c.Started);
            var text = $"DDC/CI was turned off: the computer restarted during a DDC/CI call (monitor brightness or screen power) that started at {started:u}.{Environment.NewLine}Delete this file and restart PhoneBox to use DDC/CI again.{Environment.NewLine}";
            // the off file must be on the disk before the evidence goes, or a power cut in between would allow DDC/CI again
            if (!Write(_off, text))
            {
                _log?.LogWarning("The computer restarted during a DDC/CI call, and {Path} could not be written; DDC/CI stays off for now", _off);
                return false;
            }
            foreach (var (path, _) in crashed) TryDelete(path);
            _log?.LogWarning("The computer restarted during a DDC/CI call that started at {Started:u}; DDC/CI stays off (monitor brightness, screen power). Delete {Path} to try it again", started, _off);
            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log?.LogDebug(ex, "DDC/CI guard could not read its state");
            return true;
        }
    }

    /// <summary>The running call a state file names, or null for "idle" and anything unreadable.</summary>
    private static (DateTimeOffset Started, string? Boot, long? Shutdown)? Read(string path)
    {
        var parts = File.ReadAllText(path).Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length is < 2 or > 4 || parts[0] != Running
            || !long.TryParse(parts[1], out var ticks) || ticks <= 0 || ticks > DateTimeOffset.MaxValue.UtcTicks) return null;
        long? shutdown = null;
        if (parts.Length == 4 && parts[3] != "-")
        {
            if (!long.TryParse(parts[3], out var last)) return null;
            shutdown = last;
        }
        return (new DateTimeOffset(ticks, TimeSpan.Zero), parts.Length >= 3 && parts[2] != "-" ? parts[2] : null, shutdown);
    }

    private static (int Pid, long Start)? Owner(string name)
    {
        var parts = name[StatePrefix.Length..].Split('-');
        return parts.Length == 2 && int.TryParse(parts[0], out var pid) && long.TryParse(parts[1], out var start) ? (pid, start) : null;
    }

    // written through to the disk: a blue screen right after this line must still find it at the next start
    private bool Write(string path, string text)
    {
        try
        {
            Directory.CreateDirectory(_dir);
            using var file = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read, 256, FileOptions.WriteThrough);
            file.Write(Encoding.UTF8.GetBytes(text));
            file.Flush(flushToDisk: true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log?.LogDebug(ex, "DDC/CI guard could not write {Path}", path);
            return false;
        }
    }

    private void TryDelete(string path)
    {
        try { File.Delete(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { _log?.LogDebug(ex, "DDC/CI guard could not remove {Path}", path); }
    }

    /// <summary>The process's start time in UTC ticks, or null when no such process runs (or it cannot be read).</summary>
    private static long? ProcessStart(int pid)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            return process.StartTime.ToUniversalTime().Ticks;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>When Windows last completed a shutdown or restart; null elsewhere, or when it cannot be read.</summary>
    private static DateTimeOffset? LastShutdown()
    {
#if WINDOWS
        try
        {
            using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Windows");
            return key?.GetValue("ShutdownTime") is byte[] { Length: 8 } time ? DateTimeOffset.FromFileTime(BitConverter.ToInt64(time)) : null;
        }
        catch { return null; }
#else
        return null;
#endif
    }

    /// <summary>A value that changes at every start of the computer: Windows' BootId, Linux's boot_id; null elsewhere.</summary>
    private static string? SystemBootId()
    {
        try
        {
#if WINDOWS
            using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management\PrefetchParameters");
            return key?.GetValue("BootId")?.ToString();
#else
            return OperatingSystem.IsLinux() ? File.ReadAllText("/proc/sys/kernel/random/boot_id").Trim() : null;
#endif
        }
        catch { return null; }
    }
}
