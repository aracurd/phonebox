using System.Globalization;

namespace PhoneBox.Agent;

/// <summary>Linux system battery reading from /sys/class/power_supply, skipping peripheral device batteries.</summary>
internal static class LinuxPowerSupply
{
    private static readonly string[] SupplyFiles =
    [
        "type", "scope", "status", "present", "online", "capacity",
        "energy_now", "energy_full", "power_now", "charge_now", "charge_full", "current_now",
    ];

    internal static PcBatteryReading? Read(string root = "/sys/class/power_supply")
    {
        if (!Directory.Exists(root)) return null;
        var supplies = new List<IReadOnlyDictionary<string, string>>();
        try
        {
            foreach (var dir in Directory.EnumerateDirectories(root))
            {
                var map = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (var name in SupplyFiles)
                {
                    var path = Path.Combine(dir, name);
                    if (!File.Exists(path)) continue;
                    try
                    {
                        map[name] = File.ReadAllText(path).Trim();
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        // Skip unreadable sysfs attributes without failing the whole reading.
                    }
                }
                supplies.Add(map);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
        return Parse(supplies);
    }

    internal static PcBatteryReading? Parse(IEnumerable<IReadOnlyDictionary<string, string>> supplies)
    {
        var all = supplies as IReadOnlyList<IReadOnlyDictionary<string, string>> ?? supplies.ToList();
        var batteries = all.Where(s =>
            Eq(s, "type", "Battery") &&
            !Eq(s, "scope", "Device") &&
            !Eq(s, "present", "0")).ToList();
        if (batteries.Count == 0) return null;

        var percent = ComputePercent(batteries);
        if (percent is null) return null;

        var status = batteries.Any(b => Eq(b, "status", "Charging")) ? "charging"
            : batteries.Any(b => Eq(b, "status", "Discharging")) ? "battery"
            : all.Any(s => Eq(s, "type", "Mains") && Eq(s, "online", "1"))
                || batteries.Any(b => Eq(b, "status", "Full") || Eq(b, "status", "Not charging")) ? "plugged"
            : null;

        uint? seconds = status == "battery" ? ComputeSecondsRemaining(batteries) : null;
        return new PcBatteryReading(percent.Value, status, seconds);
    }

    private static int? ComputePercent(IReadOnlyList<IReadOnlyDictionary<string, string>> batteries)
    {
        if (TrySumRatio(batteries, "energy_now", "energy_full", out var energyNow, out var energyFull))
            return ClampPercent(energyNow * 100.0 / energyFull);

        if (TrySumRatio(batteries, "charge_now", "charge_full", out var chargeNow, out var chargeFull))
            return ClampPercent(chargeNow * 100.0 / chargeFull);

        // batteries that report different units: each one's own percentage, then their average
        double sum = 0;
        var count = 0;
        foreach (var b in batteries)
        {
            double? own = TryNumber(b, "capacity", out var cap) ? cap
                : TrySumRatio([b], "energy_now", "energy_full", out var en, out var ef) ? en * 100.0 / ef
                : TrySumRatio([b], "charge_now", "charge_full", out var cn, out var cf) ? cn * 100.0 / cf
                : null;
            if (own is null) continue;
            sum += own.Value;
            count++;
        }
        return count > 0 ? ClampPercent(sum / count) : null;
    }

    private static uint? ComputeSecondsRemaining(IReadOnlyList<IReadOnlyDictionary<string, string>> batteries)
    {
        // some drivers report the discharge rate as a negative number
        if (TrySumRatio(batteries, "energy_now", "power_now", out var energyNow, out var powerNow, rate: true))
            return HoursToSeconds(energyNow / powerNow);

        if (TrySumRatio(batteries, "charge_now", "current_now", out var chargeNow, out var currentNow, rate: true))
            return HoursToSeconds(chargeNow / currentNow);

        return null;
    }

    private static bool TrySumRatio(IReadOnlyList<IReadOnlyDictionary<string, string>> batteries,
        string numKey, string denKey, out double numSum, out double denSum, bool rate = false)
    {
        numSum = 0;
        denSum = 0;
        foreach (var b in batteries)
        {
            var hasDen = TryNumber(b, denKey, out var den);
            if (rate) den = Math.Abs(den);
            // a full or idle battery next to a discharging one reports a rate of 0; only the total has to be above 0
            if (!TryNumber(b, numKey, out var num) || num < 0 || !hasDen || den < 0 || (!rate && den == 0))
            {
                numSum = 0;
                denSum = 0;
                return false;
            }
            numSum += num;
            denSum += den;
        }
        return denSum > 0;
    }

    private static int ClampPercent(double value) =>
        (int)Math.Clamp(Math.Round(value), 0, 100);

    private static uint? HoursToSeconds(double hours) =>
        double.IsFinite(hours) && hours >= 0
            ? (uint)Math.Clamp(Math.Round(hours * 3600.0), 0, uint.MaxValue)
            : null;

    private static bool Eq(IReadOnlyDictionary<string, string> supply, string key, string expected) =>
        supply.TryGetValue(key, out var value) && value.Equals(expected, StringComparison.OrdinalIgnoreCase);

    private static bool TryNumber(IReadOnlyDictionary<string, string> supply, string key, out double value)
    {
        value = 0;
        return supply.TryGetValue(key, out var raw)
            && double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out value)
            && double.IsFinite(value);
    }
}
