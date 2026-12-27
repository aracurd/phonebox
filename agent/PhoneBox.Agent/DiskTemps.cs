using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace PhoneBox.Agent;

/// <summary>One storage device as LibreHardwareMonitor lists it: the number in its id (<c>/nvme/1</c>), its name (the
/// model) and its own temperature, without the warning and critical limits it also lists as temperatures.</summary>
internal sealed record LhmDrive(int Number, string Model, double? TempC);

/// <summary>
/// The temperature of each listed drive that a Disk temperature metric shows (#1630): on Windows from
/// LibreHardwareMonitor, matched to the volume by its physical drive number and its model together; on Linux from the
/// nvme or drivetemp sensor of the volume's disk. Only the drives a widget picks are read, so a tile never wakes the other
/// disks; a Custom HTML widget doesn't count for that reason. macOS has none.
/// </summary>
internal static partial class DiskTemps
{
    internal const string Metric = "disktemp";
    private const int MaxDepth = 12;

    /// <summary>The drives disk temperature widgets on enabled pages pick: their Drive option, "" for the system drive.</summary>
    internal static HashSet<string> Shown(AgentConfig cfg) => cfg.Widgets(enabledPagesOnly: true)
        .Where(w => w.Type switch
        {
            "stat" or "gauge" => w.Str("metric") == Metric,
            "chart" => w.Opt("metrics") is { ValueKind: JsonValueKind.Array } series
                && series.EnumerateArray().Any(v => v.ValueKind == JsonValueKind.String && v.GetString() == Metric),
            _ => false,
        })
        .Select(w => w.Str("drive") ?? "").ToHashSet(StringComparer.Ordinal);

    internal static IReadOnlySet<string> Wanted(bool panelReading, AgentConfig? cfg) =>
        panelReading && cfg is not null ? Shown(cfg) : new HashSet<string>();

    /// <summary>The listed disks those drives name, as the panel picks them (main.js diskOf): a saved id, else the name;
    /// "" is the system drive, then "/", then C:, then the first one.</summary>
    internal static List<DiskInfo> Picked(IReadOnlyList<DiskInfo> disks, IReadOnlySet<string> drives)
    {
        var listed = disks.Where(d => d.TotalGb > 0).ToList();
        var picked = new List<DiskInfo>();
        foreach (var drive in drives)
        {
            var d = drive.Length > 0
                ? listed.FirstOrDefault(d => (d.Id is { Length: > 0 } id ? id : d.Name) == drive) ?? listed.FirstOrDefault(d => d.Name == drive)
                : listed.FirstOrDefault(d => d.IsSystem) ?? listed.FirstOrDefault(d => d.Name == "/")
                    ?? listed.FirstOrDefault(d => string.Equals(d.Name, "C:", StringComparison.OrdinalIgnoreCase)) ?? listed.FirstOrDefault();
            if (d is not null && !picked.Contains(d)) picked.Add(d);
        }
        return picked;
    }

    /// <summary>The temperatures put on their disks, rounded to a tenth; the others go without.</summary>
    internal static IReadOnlyList<DiskInfo> Merge(IReadOnlyList<DiskInfo> disks, IReadOnlyDictionary<string, double>? temps) =>
        temps is not { Count: > 0 } ? disks
            : disks.Select(d => temps.TryGetValue(Key(d), out var t) ? d with { TempC = Math.Round(t, 1) } : d).ToList();

    internal static string Key(DiskInfo d) => d.Id ?? SystemMonitor.DiskId(d.Name);

    internal static DiskTempReader? ForThisSystem() =>
#if WINDOWS
        OperatingSystem.IsWindows() ? new WindowsDiskTemps() :
#endif
        OperatingSystem.IsLinux() ? new LinuxDiskTemps() : null;

    // ---------------------------------------------------------------- LibreHardwareMonitor (Windows)

    /// <summary>The storage devices in a LibreHardwareMonitor <c>data.json</c> tree: hardware whose id is a storage type
    /// and a number (<c>/hdd/0</c> and <c>/nvme/0</c> in older versions, <c>/ata/0</c>, <c>/scsi/1</c>… in newer ones).</summary>
    internal static List<LhmDrive> ParseLhm(JsonElement root)
    {
        var drives = new List<LhmDrive>();
        Visit(root, 0);
        return drives;

        void Visit(JsonElement node, int depth)
        {
            if (node.ValueKind != JsonValueKind.Object || depth > MaxDepth) return;
            if (Str(node, "HardwareId") is { } id && StorageId().Match(id) is { Success: true } m
                && int.TryParse(m.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var number))
            {
                drives.Add(new LhmDrive(number, (Str(node, "Text") ?? "").Trim(), DriveTemp(node)));
                return;
            }
            if (node.TryGetProperty("Children", out var kids) && kids.ValueKind == JsonValueKind.Array)
                foreach (var kid in kids.EnumerateArray()) Visit(kid, depth + 1);
        }
    }

    [GeneratedRegex(@"^/(?:hdd|nvme|ata|scsi|usb|sd|mmc|raid|sas|ahci|disk)/(\d{1,4})$")]
    private static partial Regex StorageId();

    /// <summary>The drive's own temperature: the sensor whose id ends in <c>/temperature/0</c>, or, without ids, the one
    /// named "Temperature" or "Composite Temperature"; never the warning or critical limit.</summary>
    private static double? DriveTemp(JsonElement hardware)
    {
        double? byName = null;
        foreach (var (sensor, depth) in Leaves(hardware, 0))
        {
            if (depth > MaxDepth || Str(sensor, "Value") is not { } value || Gpus.ParseLhmValue(value, "Temperature") is not { Kind: "temp" } t)
                continue;
            if (Str(sensor, "SensorId") is { Length: > 0 } sid)
            {
                if (sid.EndsWith("/temperature/0", StringComparison.Ordinal)) return t.Value;
                continue;
            }
            if (byName is null && (Str(sensor, "Text") ?? "").Trim() is "Temperature" or "Composite Temperature") byName = t.Value;
        }
        return byName;
    }

    private static IEnumerable<(JsonElement, int)> Leaves(JsonElement node, int depth)
    {
        if (node.ValueKind != JsonValueKind.Object || depth > MaxDepth) yield break;
        if (node.TryGetProperty("Children", out var kids) && kids.ValueKind == JsonValueKind.Array && kids.GetArrayLength() > 0)
        {
            foreach (var kid in kids.EnumerateArray())
                foreach (var leaf in Leaves(kid, depth + 1)) yield return leaf;
        }
        else if (depth > 0) yield return (node, depth);
    }

    /// <summary>
    /// The temperature LibreHardwareMonitor gives the volume's physical drive: only when exactly one of its devices has
    /// this model, and that one has the same number. Two drives of one model give none: LibreHardwareMonitor's numbering
    /// isn't sure to be Windows' drive numbering, so the number alone can't tell them apart.
    /// </summary>
    internal static double? Match(int number, IReadOnlyList<string> models, IReadOnlyList<LhmDrive> drives)
    {
        var same = drives.Where(d => models.Any(m => SameModel(m, d.Model))).ToList();
        return same is [{ } only] && only.Number == number ? only.TempC : null;
    }

    /// <summary>The same model, letter case and spacing aside. A model Windows cut short (an ATA product id keeps only
    /// its first 16 characters) matches the whole one it begins, when at least 14 characters are left.</summary>
    internal static bool SameModel(string a, string b)
    {
        a = Spaces().Replace(a.Trim(), " ");
        b = Spaces().Replace(b.Trim(), " ");
        if (a.Length == 0 || b.Length == 0) return false;
        if (string.Equals(a, b, StringComparison.OrdinalIgnoreCase)) return true;
        var (shorter, longer) = a.Length <= b.Length ? (a, b) : (b, a);
        return shorter.Length >= 14 && longer.StartsWith(shorter, StringComparison.OrdinalIgnoreCase) && longer[shorter.Length] == ' ';
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    private static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
}

/// <summary>Reads the temperatures of the picked disks, by <see cref="DiskTemps.Key"/>.</summary>
internal abstract class DiskTempReader
{
    /// <param name="lhm">LibreHardwareMonitor's storage devices now (Windows), null when it doesn't answer.</param>
    public abstract IReadOnlyDictionary<string, double> Read(IReadOnlyList<DiskInfo> picked, IReadOnlyList<LhmDrive>? lhm);
}

/// <summary>
/// Linux: the hwmon of the volume's disk, found from the major:minor that /proc/self/mountinfo gives its mount point —
/// <c>/sys/dev/block/M:m</c>, its whole disk if it is a partition, through a device mapper or md device with a single
/// member (LUKS, a one-disk LVM), then the hwmon of the disk's device named "nvme" or "drivetemp". A volume over
/// several disks has none. drivetemp asks the drive itself, which on some drives restarts their spin-down timer (and can
/// take a while), so a drive read through it is read once a minute; nvme every 15 s.
/// </summary>
internal sealed partial class LinuxDiskTemps(Func<string, string?>? readFile = null, Func<string, string?>? realPath = null,
    Func<string, IEnumerable<string>>? dirs = null, Func<long>? clock = null) : DiskTempReader
{
    internal const long NvmeEveryMs = 15_000, DrivetempEveryMs = 60_000, ForgetAfterMs = 600_000;
    private readonly Func<string, string?> _read = readFile ?? (p => { try { return File.ReadAllText(p); } catch { return null; } });
    private readonly Func<string, string?> _real = realPath ?? RealPath;
    private readonly Func<string, IEnumerable<string>> _dirs = dirs ?? (p => { try { return Directory.GetDirectories(p).Select(Path.GetFileName).OfType<string>().ToList(); } catch { return []; } });
    private readonly Func<long> _clock = clock ?? (() => Environment.TickCount64);
    // by sensor (its hwmon folder), not by volume: two volumes of one drive ask it once, a volume that moves to another
    // drive gets that drive's reading, and a sensor's deadline outlives a pause in the demand
    private readonly Dictionary<string, (double? Temp, long At, long Every)> _last = new(StringComparer.Ordinal);

    public override IReadOnlyDictionary<string, double> Read(IReadOnlyList<DiskInfo> picked, IReadOnlyList<LhmDrive>? lhm)
    {
        var now = _clock();
        var temps = new Dictionary<string, double>(StringComparer.Ordinal);
        var mounts = LinuxDiskRates.ParseMountInfo(_read("/proc/self/mountinfo"));
        foreach (var d in picked)
        {
            var key = DiskTemps.Key(d);
            // where the volume is now: files of /proc and /sys only, which ask no drive anything
            if (Sensor(key.Length == 0 ? "/" : key, mounts) is not { } sensor) continue;
            if (!_last.TryGetValue(sensor.Hwmon, out var last) || now - last.At >= last.Every)
                _last[sensor.Hwmon] = last = (ReadTemp(sensor.Hwmon), now, sensor.Every);
            if (last.Temp is { } t) temps[key] = t;
        }
        foreach (var old in _last.Where(e => now - e.Value.At >= ForgetAfterMs).Select(e => e.Key).ToList()) _last.Remove(old);
        return temps;
    }

    /// <summary>The hwmon folder of the volume's disk, and how often it may be asked.</summary>
    private (string Hwmon, long Every)? Sensor(string mountPoint, Dictionary<string, (int, int)> mounts)
    {
        if (!mounts.TryGetValue(mountPoint, out var dev)) return null;
        var disk = Disk(_real($"/sys/dev/block/{dev.Item1}:{dev.Item2}"), 0);
        if (disk is null || _real(disk + "/device") is not { } device) return null;
        foreach (var hwmon in Hwmons(device))
        {
            var name = _read(hwmon + "/name")?.Trim();
            if (name is "nvme" or "drivetemp") return (hwmon, name == "drivetemp" ? DrivetempEveryMs : NvmeEveryMs);
        }
        return null;
    }

    /// <summary>The sensor's temperature: the only file here that asks the drive itself.</summary>
    private double? ReadTemp(string hwmon) =>
        long.TryParse(_read(hwmon + "/temp1_input")?.Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var milli)
            && milli is > -40_000 and < 150_000 ? milli / 1000.0 : null;

    /// <summary>The whole disk under a block device: a partition's parent, the one member of a dm or md device.</summary>
    private string? Disk(string? block, int depth)
    {
        if (block is null || depth > 4) return null;
        if (_read(block + "/partition") is not null) return block.LastIndexOf('/') is > 0 and var cut ? Disk(block[..cut], depth + 1) : null;
        var members = _dirs(block + "/slaves").ToList();
        if (members.Count == 0) return block;
        return members.Count == 1 ? Disk(_real(block + "/slaves/" + members[0]), depth + 1) : null;
    }

    /// <summary>A device's hwmon folders: its own (an nvme controller), under its hwmon class folder (a SCSI disk with
    /// drivetemp), and those of the controllers of an nvme subsystem (native multipath).</summary>
    private IEnumerable<string> Hwmons(string device)
    {
        var top = _dirs(device).ToList();
        foreach (var h in top.Where(IsHwmon).Order(StringComparer.Ordinal)) yield return device + "/" + h;
        if (top.Contains("hwmon"))
            foreach (var h in _dirs(device + "/hwmon").Where(IsHwmon).Order(StringComparer.Ordinal)) yield return device + "/hwmon/" + h;
        foreach (var ctrl in top.Where(n => NvmeController().IsMatch(n)).Order(StringComparer.Ordinal))
            foreach (var h in _dirs(device + "/" + ctrl).Where(IsHwmon).Order(StringComparer.Ordinal)) yield return device + "/" + ctrl + "/" + h;
    }

    private static bool IsHwmon(string name) => name.StartsWith("hwmon", StringComparison.Ordinal) && name.Length > 5 && name[5..].All(char.IsAsciiDigit);

    [GeneratedRegex(@"^nvme\d+$")]
    private static partial Regex NvmeController();

    private static string? RealPath(string path)
    {
        try
        {
            var info = new DirectoryInfo(path);
            if (!info.Exists) return null;
            var target = info.ResolveLinkTarget(returnFinalTarget: true);
            return (target?.FullName ?? info.FullName).Replace('\\', '/');
        }
        catch { return null; }
    }
}
