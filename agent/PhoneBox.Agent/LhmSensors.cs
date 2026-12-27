using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace PhoneBox.Agent;

/// <summary>One sensor of LibreHardwareMonitor: its id there, its name, the hardware it belongs to, and the value with its
/// unit. Temperatures are always °C and transfer rates B/s; everything else keeps the unit LibreHardwareMonitor gave.</summary>
public sealed record LhmSensorReading(string Id, string Name, string Hardware, double Value, string Unit);

/// <summary>
/// Any LibreHardwareMonitor sensor as a metric (#1345): a fan of the mainboard, the water temperature, a voltage. The panel
/// gets only the sensors its widgets name; Settings gets the whole list, on the computer, when the picker asks.
/// Apart from <see cref="Gpus.ParseLhmValue"/>, which knows only the units the GPU and CPU readings need.
/// </summary>
internal static partial class LhmSensors
{
    internal const string Metric = "sensor";
    internal const int MaxShown = 64, MaxListed = 2000, MaxIdLength = 300;
    private const int MaxDepth = 12;

    /// <summary>The ids of the sensors that widgets on enabled pages show: their Sensor option, while their metric is a sensor.</summary>
    internal static HashSet<string> Shown(AgentConfig cfg) => cfg.Widgets(enabledPagesOnly: true)
        .Where(w => w.Type switch
        {
            "stat" or "gauge" => w.Str("metric") == Metric,
            "chart" => w.Opt("metrics") is { ValueKind: JsonValueKind.Array } series
                && series.EnumerateArray().Any(v => v.ValueKind == JsonValueKind.String && v.GetString() == Metric),
            _ => false,
        })
        .Select(w => w.Str("sensor")).OfType<string>().Where(id => id.Length is > 0 and <= MaxIdLength)
        .Distinct(StringComparer.Ordinal).Take(MaxShown).ToHashSet(StringComparer.Ordinal);

    /// <summary>The sensors in a <c>data.json</c> tree, in its order: all of them, or only the <paramref name="wanted"/> ones.</summary>
    internal static List<LhmSensorReading> Read(JsonElement root, IReadOnlySet<string>? wanted = null)
    {
        var found = new List<LhmSensorReading>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        if (wanted is not { Count: 0 }) Visit(root, null, "", "", 0);
        return found;

        // group and over: the texts one and two levels above a node
        void Visit(JsonElement node, string? hardware, string group, string over, int depth)
        {
            if (node.ValueKind != JsonValueKind.Object || depth > MaxDepth || found.Count >= (wanted?.Count ?? MaxListed)) return;
            var text = Str(node, "Text") ?? "";
            if (Str(node, "HardwareId") is not null) hardware = text;
            if (node.TryGetProperty("Children", out var kids) && kids.ValueKind == JsonValueKind.Array && kids.GetArrayLength() > 0)
            {
                foreach (var kid in kids.EnumerateArray()) Visit(kid, hardware, text, group, depth + 1);
                return;
            }
            if (text.Length == 0 || Parse(Str(node, "Value")) is not { } value) return;
            // versions without ids: the names on the way are all there is. The hardware is then the text above the group.
            var owner = hardware ?? over;
            var id = Str(node, "SensorId") is { Length: > 0 } own ? own : $"{owner}/{group}/{text}";
            if (id.Length > MaxIdLength || wanted?.Contains(id) == false || !seen.Add(id)) return;
            found.Add(new LhmSensorReading(id, text, owner, value.Value, value.Unit));
        }
    }

    /// <summary>"1450 RPM", "12,096 V", "45,0 °C" in the user's own notation. Null for what is no number, such as a time span.</summary>
    internal static (double Value, string Unit)? Parse(string? text)
    {
        if (text is null || Value().Match(text) is not { Success: true } m
            || !double.TryParse(m.Groups[1].Value.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var v)) return null;
        return m.Groups[2].Value switch
        {
            "°F" => (Math.Round((v - 32) / 1.8, 1), "°C"),
            // the unit of a rate changes with its size, which a history can't
            "KB/s" => (v * 1024, "B/s"),
            "MB/s" => (v * 1024 * 1024, "B/s"),
            "GB/s" => (v * 1024 * 1024 * 1024, "B/s"),
            var unit => (v, unit),
        };
    }

    private static string? Str(JsonElement node, string key) =>
        node.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    [GeneratedRegex(@"^\s*(-?\d{1,15}(?:[.,]\d{1,6})?)\s*([^\s\d:][^\s:]{0,7})?\s*$", RegexOptions.CultureInvariant)]
    private static partial Regex Value();
}
