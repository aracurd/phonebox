using System.Globalization;
using System.Text.Json;

namespace PhoneBox.Agent;

/// <summary>
/// The read and write speed of each listed volume (#1630), for the Metric tile and the Chart's disk read and disk write
/// metrics: Windows' LogicalDisk performance counters, Linux's /proc/diskstats for the volume's device. Read only while a
/// panel shows one of those metrics (<see cref="Wanted"/>); macOS has none.
/// </summary>
internal abstract class DiskRates : IDisposable
{
    internal static readonly HashSet<string> Metrics = ["diskread", "diskwrite"];

    /// <summary>An enabled page shows a disk speed (or an HTML widget, which can read anything in the state).</summary>
    internal static bool Shown(AgentConfig cfg) => cfg.Widgets(enabledPagesOnly: true).Any(w =>
        w.Type == "html" || Names(w.Opt("metric")) || Names(w.Opt("metrics")));

    private static bool Names(JsonElement? value) => value switch
    {
        { ValueKind: JsonValueKind.String } v => Metrics.Contains(v.GetString()!),
        { ValueKind: JsonValueKind.Array } v => v.EnumerateArray().Any(e => Names(e)),
        _ => false,
    };

    internal static bool Wanted(bool panelReading, AgentConfig? cfg) => panelReading && (cfg is null || Shown(cfg));

    /// <summary>Bytes a second read and written per volume, by <see cref="SystemMonitor.DiskId(string)"/>; null when
    /// there is no reading yet (the first one only primes the counters).</summary>
    public abstract IReadOnlyDictionary<string, (double Read, double Write)>? Sample(IReadOnlyList<DiskInfo> disks);

    public virtual void Dispose() { }

    internal static DiskRates? ForThisSystem() =>
#if WINDOWS
        OperatingSystem.IsWindows() ? new WindowsDiskRates() :
#endif
        OperatingSystem.IsLinux() ? new LinuxDiskRates() : null;
}

/// <summary>Linux: sectors read and written (512 bytes each, whatever the disk's own sector size) from /proc/diskstats,
/// for the device /proc/self/mountinfo names for the volume's mount point.</summary>
internal sealed class LinuxDiskRates(Func<string, string?>? readFile = null, Func<long>? clock = null) : DiskRates
{
    private readonly Func<string, string?> _read = readFile ?? (p => { try { return File.ReadAllText(p); } catch { return null; } });
    private readonly Func<long> _clock = clock ?? (() => Environment.TickCount64);
    private Dictionary<(int, int), (long Read, long Write)>? _last;
    private long _lastAt;

    public override IReadOnlyDictionary<string, (double Read, double Write)>? Sample(IReadOnlyList<DiskInfo> disks)
    {
        var stats = ParseDiskStats(_read("/proc/diskstats"));
        var mounts = ParseMountInfo(_read("/proc/self/mountinfo"));
        var now = _clock();
        var last = _last;
        var seconds = (now - _lastAt) / 1000.0;
        _last = stats;
        _lastAt = now;
        if (last is null || seconds <= 0) return null;
        var rates = new Dictionary<string, (double, double)>();
        foreach (var d in disks)
        {
            var mount = d.Id ?? SystemMonitor.DiskId(d.Name, false);
            if (mount.Length == 0) mount = "/";
            if (!mounts.TryGetValue(mount, out var dev) || !stats.TryGetValue(dev, out var cur) || !last.TryGetValue(dev, out var before)) continue;
            if (Rate(before, cur, seconds) is { } rate) rates[d.Id ?? SystemMonitor.DiskId(d.Name, false)] = rate;
        }
        return rates;
    }

    /// <summary>Bytes a second between two readings; null after a counter reset (a device that came back).</summary>
    internal static (double Read, double Write)? Rate((long Read, long Write) before, (long Read, long Write) now, double seconds) =>
        now.Read < before.Read || now.Write < before.Write || seconds <= 0 ? null
            : ((now.Read - before.Read) * 512.0 / seconds, (now.Write - before.Write) * 512.0 / seconds);

    /// <summary><c>/proc/diskstats</c>: major, minor, name, then the counters; sectors read is the 6th field, written the 10th.</summary>
    internal static Dictionary<(int, int), (long Read, long Write)> ParseDiskStats(string? text)
    {
        var stats = new Dictionary<(int, int), (long, long)>();
        foreach (var line in (text ?? "").Split('\n'))
        {
            var f = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (f.Length < 10 || !int.TryParse(f[0], out var major) || !int.TryParse(f[1], out var minor)
                || !long.TryParse(f[5], NumberStyles.None, CultureInfo.InvariantCulture, out var read)
                || !long.TryParse(f[9], NumberStyles.None, CultureInfo.InvariantCulture, out var written)) continue;
            stats[(major, minor)] = (read, written);
        }
        return stats;
    }

    /// <summary>
    /// <c>/proc/self/mountinfo</c>: the device (major:minor, 3rd field) of each mount point (5th field, with \040 and the
    /// other octal escapes undone). A mount point mounted twice keeps its last line, the one in effect.
    /// </summary>
    internal static Dictionary<string, (int, int)> ParseMountInfo(string? text)
    {
        var mounts = new Dictionary<string, (int, int)>(StringComparer.Ordinal);
        foreach (var line in (text ?? "").Split('\n'))
        {
            var f = line.Split(' ');
            if (f.Length < 5 || f[2].Split(':') is not [var ma, var mi] || !int.TryParse(ma, out var major) || !int.TryParse(mi, out var minor)) continue;
            var point = Unescape(f[4]);
            mounts[point.Length > 1 ? point.TrimEnd('/') : point] = (major, minor);
        }
        return mounts;
    }

    private static string Unescape(string s) => System.Text.RegularExpressions.Regex.Replace(s, @"\\([0-7]{3})",
        m => ((char)Convert.ToInt32(m.Groups[1].Value, 8)).ToString());
}
