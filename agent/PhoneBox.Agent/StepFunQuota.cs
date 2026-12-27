using System.Globalization;
using System.Text.Json;

namespace PhoneBox.Agent;

/// <summary>
/// StepFun Step Plan usage, from <c>GET https://api.stepfun.com/step_plan/v1/usage</c>. The reply holds the plan name
/// and one or more credit buckets: <c>used_percent</c> is the share already used, and <c>total</c>/<c>remaining</c> are
/// integer strings in Credits. The documented <c>quota.windows</c> list is empty and its shape is not published, so this
/// version reads the credit buckets only. The key is a StepFun API key, read from the settings or from STEP_API_KEY; it
/// is only read here.
/// </summary>
internal static class StepFunQuota
{
    internal const string UsageUrl = "https://api.stepfun.com/step_plan/v1/usage";
    internal const string KeyVariable = "STEP_API_KEY";

    /// <summary>One reading: the credit buckets, the plan's name and the line under the card.</summary>
    internal readonly record struct Reading(IReadOnlyList<QuotaLimit> Limits, string? Plan, string? Extra);

    /// <summary>The key saved in Settings wins; without one, <paramref name="environment"/> (STEP_API_KEY) is read.</summary>
    internal static string? PickKey(string? saved, Func<string?> environment) =>
        string.IsNullOrWhiteSpace(saved) ? environment() : saved.Trim();

    /// <summary>The agent's own environment first, then on Windows the user's and the machine's saved variables.</summary>
    internal static string? ReadKey() => OperatingSystem.IsWindows()
        ? FirstNonBlank(
            Environment.GetEnvironmentVariable(KeyVariable),
            Environment.GetEnvironmentVariable(KeyVariable, EnvironmentVariableTarget.User),
            Environment.GetEnvironmentVariable(KeyVariable, EnvironmentVariableTarget.Machine))
        : FirstNonBlank(Environment.GetEnvironmentVariable(KeyVariable));

    /// <summary>The first value that is not blank, trimmed; blank values are skipped like an unset one.</summary>
    internal static string? FirstNonBlank(params string?[] values)
    {
        foreach (var value in values)
            if (!string.IsNullOrWhiteSpace(value)) return value.Trim();
        return null;
    }

    /// <summary>
    /// The credit buckets in the reply. A bucket without a percentage is left out: that is "no data", not zero.
    /// <c>used_percent</c> is preferred; when it is missing, the share is computed from <c>total</c> and
    /// <c>remaining</c> (integer strings in Credits).
    /// </summary>
    internal static Reading? Parse(string json)
    {
        JsonDocument doc;
        try { doc = JsonDocument.Parse(json); }
        catch (JsonException) { return null; }
        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;
            var quota = Prop(root, "quota");
            if (quota is not { ValueKind: JsonValueKind.Object } q) return null;
            if (!q.TryGetProperty("credit_buckets", out var buckets) || buckets.ValueKind != JsonValueKind.Array) return null;

            var found = new List<QuotaLimit>();
            long? remaining = null;
            long? expiresAt = null;
            foreach (var item in buckets.EnumerateArray())
            {
                if (found.Count >= 4) break;
                if (item.ValueKind != JsonValueKind.Object) continue;
                var percent = Num(item, "used_percent");
                if (percent is not { } p || !double.IsFinite(p))
                {
                    if (Int(item, "total") is not { } total || total <= 0 || Int(item, "remaining") is not { } left) continue;
                    p = (total - (double)left) * 100.0 / total;
                }
                var used = Math.Clamp(p, 0, 100);
                var type = Str(item, "type");
                var label = string.IsNullOrWhiteSpace(type) ? "Credit" : char.ToUpperInvariant(type.Trim()[0]) + type.Trim()[1..];
                var resets = Timestamp(item, "resets_at_ms");
                found.Add(new QuotaLimit(label, used, resets, null,
                    used >= 95 ? "critical" : used >= 80 ? "warning" : "normal"));
                var count = Int(item, "remaining");
                if (count is { } value && value != long.MinValue) remaining ??= value;
                expiresAt ??= Timestamp(item, "expires_at_ms");
            }
            if (found.Count == 0) return null;
            if (found.Count > 1)
            {
                // One remaining count cannot describe several buckets. Keep only the plan's own expiry below.
                remaining = null;
                expiresAt = null;
            }

            var planNode = Prop(root, "plan");
            var plan = planNode is { ValueKind: JsonValueKind.Object } pl ? Str(pl, "name") : null;
            expiresAt ??= planNode is { ValueKind: JsonValueKind.Object } p2
                && Prop(p2, "subscription") is { ValueKind: JsonValueKind.Object } sub
                ? Timestamp(sub, "expires_at_ms") : null;

            string? extra = null;
            if (remaining is { } leftCredits) extra = Compact(leftCredits) + " credits left";
            if (expiresAt is { } expires)
            {
                var until = "until " + DateTimeOffset.FromUnixTimeMilliseconds(expires).ToLocalTime().ToString("d MMM", CultureInfo.InvariantCulture);
                extra = extra is null ? until : extra + " · " + until;
            }
            return new Reading(found, string.IsNullOrWhiteSpace(plan) ? null : plan.Trim(), extra);
        }
    }

    /// <summary>A compact Credit count for the card: 1.6B, 983M, 12.3K, or the plain number.</summary>
    private static string Compact(long value)
    {
        var abs = Math.Abs((double)value);
        var (scale, suffix) = abs >= 1_000_000_000 ? (1_000_000_000d, "B")
            : abs >= 1_000_000 ? (1_000_000d, "M")
            : abs >= 1_000 ? (1_000d, "K") : (1d, "");
        if (suffix.Length == 0) return value.ToString(CultureInfo.InvariantCulture);
        var number = Math.Round(value / scale, 1);
        var promoted = false;
        if (suffix == "M" && Math.Abs(number) >= 1000) { number /= 1000; suffix = "B"; promoted = true; }
        else if (suffix == "K" && Math.Abs(number) >= 1000) { number /= 1000; suffix = "M"; promoted = true; }
        return number.ToString(promoted || number != Math.Truncate(number) ? "0.0" : "0", CultureInfo.InvariantCulture) + suffix;
    }

    private static JsonElement? Prop(JsonElement? e, string name) =>
        e is { ValueKind: JsonValueKind.Object } obj && obj.TryGetProperty(name, out var v) ? v : null;

    private static string? Str(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
            ? v.GetString() : null;

    private static double? Num(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number
            && v.TryGetDouble(out var d) && double.IsFinite(d) ? d : null;

    private static long? Timestamp(JsonElement e, string name)
    {
        if (Num(e, name) is not { } n || n <= 0) return null;
        var min = DateTimeOffset.MinValue.ToUnixTimeMilliseconds();
        var max = DateTimeOffset.MaxValue.ToUnixTimeMilliseconds();
        return n >= min && n <= max ? (long)n : null;
    }

    private static long? Int(JsonElement e, string name)
    {
        if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty(name, out var v)) return null;
        return v.ValueKind switch
        {
            JsonValueKind.Number when v.TryGetInt64(out var n) => n,
            JsonValueKind.String when long.TryParse(v.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) => n,
            _ => null,
        };
    }
}
