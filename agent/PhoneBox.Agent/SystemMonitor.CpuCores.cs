using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace PhoneBox.Agent;

public sealed partial class SystemMonitor
{
    private readonly CpuCoreLoads _coreLoads = new();

    private static readonly HashSet<string> CpuClockMetrics = ["cpuclock", "cpuclockavg", "cpuclockcore"];

    /// <summary>Whether each core is read by PhoneBox itself: while an enabled page shows CPU details (#1013), or on
    /// Linux while an enabled page shows a CPU clock metric.</summary>
    internal static bool CpuCoresWanted(AgentConfig cfg) => CpuCoresWanted(cfg, OperatingSystem.IsLinux());

    internal static bool CpuCoresWanted(AgentConfig cfg, bool isLinux) =>
        cfg.Widgets(enabledPagesOnly: true).Any(w => w.Type == "cpu" || (isLinux && WidgetUsesCpuClock(w)));

    private static bool WidgetUsesCpuClock(WidgetConfig w) => w.Type switch
    {
        "stat" or "gauge" => w.Str("metric") is { } m && CpuClockMetrics.Contains(m),
        "chart" => w.Opt("metrics") is { ValueKind: JsonValueKind.Array } list
            && list.EnumerateArray().Any(item => item.ValueKind == JsonValueKind.String
                && item.GetString() is { } key && CpuClockMetrics.Contains(key)),
        _ => false,
    };

    /// <summary>
    /// The cores for this sample: LibreHardwareMonitor's, which know temperature and clock too, or the system's own load of
    /// each logical processor (with its clock on Linux) while a panel shows CPU details or a CPU clock metric.
    /// </summary>
    private (IReadOnlyList<CpuCoreReading>? Cores, double? MaxLoad) Cores()
    {
        // also when it gives no load: its cores can't be matched to the system's logical processors
        if (_cpuCores is { Count: > 0 } known) { _coreLoads.Forget(); return (known, _cpuCoreMaxLoad); }
        if (config is null || !PanelReading || !CpuCoresWanted(config.Get())) { _coreLoads.Forget(); return (_cpuCores, _cpuCoreMaxLoad); }
        IReadOnlyList<CpuCoreReading>? cores;
        Dictionary<int, double>? procClocks = null;
        try { cores = _coreLoads.Next(CoreTimes(), core => CoreClock(core, ref procClocks)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException or EntryPointNotFoundException)
        {
            log.LogDebug("cpu cores: {Msg}", ex.Message);
            cores = null;
        }
        return cores is null ? (_cpuCores, _cpuCoreMaxLoad) : (cores, cores.Max(c => c.Load));
    }

    internal static Dictionary<int, (long Idle, long Total)> CoreTimes()
    {
        if (OperatingSystem.IsWindows()) return WindowsCoreTimes();
#if !WINDOWS
        return UnixSystem.CpuCoreTimes();
#else
        return [];
#endif
    }

    /// <summary>The current clock, on Linux only: scaling_cur_freq, falling back to cpuinfo_cur_freq and then /proc/cpuinfo
    /// (read at most once per sample, for VMs without cpufreq). What Windows gives without a driver is the rated clock, and
    /// macOS gives none. None is better than a wrong one.</summary>
    private static double? CoreClock(int core, ref Dictionary<int, double>? procClocks) => OperatingSystem.IsLinux()
        ? CoreClockFrom(core, "/sys/devices/system/cpu", ref procClocks, static () => ReadText("/proc/cpuinfo")) : null;

    internal static double? CoreClockFrom(int core, string cpuRoot, ref Dictionary<int, double>? procClocks, Func<string?> readProcCpuInfo)
    {
        var cpufreq = Path.Combine(cpuRoot, $"cpu{core.ToString(CultureInfo.InvariantCulture)}", "cpufreq");
        var mhz = CpuCoreLoads.Mhz(ReadText(Path.Combine(cpufreq, "scaling_cur_freq")))
            ?? CpuCoreLoads.Mhz(ReadText(Path.Combine(cpufreq, "cpuinfo_cur_freq")));
        if (mhz is not null) return mhz;
        procClocks ??= CpuCoreLoads.ParseProcCpuInfoClocks(readProcCpuInfo());
        return procClocks.TryGetValue(core, out var fallback) ? fallback : null;
    }

    private static string? ReadText(string file)
    {
        try { return File.ReadAllText(file); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    private const int ProcessorPerformance = 8; // SystemProcessorPerformanceInformation

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessorTimes
    {
        public long Idle, Kernel, User, Dpc, Interrupt; // kernel time includes idle time
        public uint InterruptCount;
    }

    [DllImport("kernel32.dll")] private static extern ushort GetActiveProcessorGroupCount();
    [DllImport("kernel32.dll")] private static extern uint GetActiveProcessorCount(ushort group);
    [DllImport("ntdll.dll")]
    private static extern int NtQuerySystemInformationEx(int kind, ref ushort group, int groupSize, [Out] ProcessorTimes[] times, int size, out int needed);

    /// <summary>The times of every logical processor, group by group: a computer with more than 64 has several groups.</summary>
    private static Dictionary<int, (long Idle, long Total)> WindowsCoreTimes()
    {
        var all = new Dictionary<int, (long, long)>();
        for (ushort group = 0; group < GetActiveProcessorGroupCount(); group++)
        {
            var times = new ProcessorTimes[GetActiveProcessorCount(group)];
            var which = group;
            if (NtQuerySystemInformationEx(ProcessorPerformance, ref which, sizeof(ushort), times, times.Length * Marshal.SizeOf<ProcessorTimes>(), out _) != 0) return [];
            foreach (var t in times) all[all.Count] = (t.Idle, t.Kernel + t.User);
        }
        return all;
    }
}

/// <summary>Turns the growing busy and idle times of each logical processor into its load since the reading before.</summary>
internal sealed class CpuCoreLoads
{
    private Dictionary<int, (long Idle, long Total)>? _before;

    /// <summary>The next reading starts anew: a load over the minutes in which nobody looked says nothing.</summary>
    public void Forget() => _before = null;

    /// <summary>The cores numbered from 1, or null for the first reading. A core that came online since, or whose counter
    /// stood still or wrapped, has no load this time and is left out.</summary>
    public IReadOnlyList<CpuCoreReading>? Next(Dictionary<int, (long Idle, long Total)> now, Func<int, double?> clock)
    {
        var before = _before;
        _before = now;
        if (before is null) return null;
        var cores = new List<CpuCoreReading>();
        foreach (var (core, (idle, total)) in now.OrderBy(x => x.Key))
        {
            if (!before.TryGetValue(core, out var last) || total <= last.Total) continue;
            var load = 100.0 * (total - last.Total - (idle - last.Idle)) / (total - last.Total);
            cores.Add(new(core + 1, null, clock(core), Math.Round(Math.Clamp(load, 0, 100), 1)));
        }
        return cores.Count > 0 ? cores : null;
    }

    /// <summary>The <c>cpuN</c> lines of Linux's /proc/stat: user nice system idle iowait irq softirq steal …; the first
    /// line, without a number, is all of them together.</summary>
    public static Dictionary<int, (long Idle, long Total)> ParseProcStat(IEnumerable<string> lines)
    {
        var all = new Dictionary<int, (long, long)>();
        foreach (var line in lines.TakeWhile(l => l.StartsWith("cpu", StringComparison.Ordinal)))
        {
            var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 6 || !int.TryParse(parts[0].AsSpan(3), NumberStyles.None, CultureInfo.InvariantCulture, out var core)) continue;
            var f = parts.Skip(1).Take(8).Select(x => long.Parse(x, CultureInfo.InvariantCulture)).ToArray();
            all[core] = (f[3] + f[4], f.Sum());
        }
        return all;
    }

    /// <summary>A cpufreq file's kHz as MHz; null when the kernel gives none.</summary>
    public static double? Mhz(string? khz) =>
        double.TryParse(khz?.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var value) && value > 0 ? Math.Round(value / 1000) : null;

    /// <summary>The "cpu MHz" of each processor from Linux's /proc/cpuinfo, keyed by logical processor number.</summary>
    public static Dictionary<int, double> ParseProcCpuInfoClocks(string? procCpuInfo)
    {
        var clocks = new Dictionary<int, double>();
        if (string.IsNullOrEmpty(procCpuInfo)) return clocks;
        int? processor = null;
        foreach (var raw in procCpuInfo.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0) { processor = null; continue; }
            var colon = line.IndexOf(':');
            if (colon <= 0) continue;
            var key = line[..colon].Trim();
            var val = line[(colon + 1)..].Trim();
            if (key.Equals("processor", StringComparison.OrdinalIgnoreCase)
                && int.TryParse(val, NumberStyles.None, CultureInfo.InvariantCulture, out var num))
                processor = num;
            else if (processor is { } id && key.Equals("cpu MHz", StringComparison.OrdinalIgnoreCase)
                && double.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out var mhz) && mhz > 0)
            {
                clocks[id] = Math.Round(mhz);
                processor = null;
            }
        }
        return clocks;
    }
}
