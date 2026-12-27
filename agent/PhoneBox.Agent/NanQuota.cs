using System.Globalization;
using System.Text.Json;

namespace PhoneBox.Agent;

/// <summary>
/// NaN Builders credit usage, from <c>GET https://api.nan.builders/v1/usage</c>. The reply holds the billing period's
/// <c>credits</c>: <c>allowance</c>, <c>used</c> and <c>remaining</c> credits and the period end. The key is a NaN
/// Builders API key, read from the settings or from NAN_API_KEY; it is only read here.
/// </summary>
internal static class NanQuota
{
    internal const string UsageUrl = "https://api.nan.builders/v1/usage";
    internal const string KeyVariable = "NAN_API_KEY";
    internal const string PlanName = "NaN Builders";

    /// <summary>One reading: the plan-credits limit and the line under the card.</summary>
    internal readonly record struct Reading(IReadOnlyList<QuotaLimit> Limits, string? Plan, string? Extra);

    /// <summary>The key saved in Settings wins; without one, <paramref name="environment"/> (NAN_API_KEY) is read.</summary>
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
    /// The billing period's credits: the used share of the allowance, the reset time at period_end and a line naming the
    /// remaining credits and the period end. Missing, non-finite or non-positive numbers and a missing or malformed
    /// period end are not a reading: null lets the reader treat the reply as unrecognized instead of showing 0%.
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
            if (!root.TryGetProperty("credits", out var credits) || credits.ValueKind != JsonValueKind.Object) return null;
            var allowance = Num(credits, "allowance");
            var used = Num(credits, "used");
            var remaining = Num(credits, "remaining");
            if (allowance is not { } a || a <= 0 || used is not { } u || remaining is not { } r) return null;
            if (Timestamp(credits, "period_end") is not { } resets) return null;

            var percent = Math.Clamp(u / a * 100.0, 0, 100);
            var severity = percent >= 95 ? "critical" : percent >= 80 ? "warning" : "normal";
            var limit = new QuotaLimit("Plan credits", percent, resets, null, severity);
            var extra = r.ToString("0.##", CultureInfo.InvariantCulture) + " credits left · until "
                + DateTimeOffset.FromUnixTimeMilliseconds(resets).ToLocalTime().ToString("d MMM", CultureInfo.InvariantCulture);
            return new Reading([limit], PlanName, extra);
        }
    }

    private static double? Num(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number
            && v.TryGetDouble(out var d) && double.IsFinite(d) ? d : null;

    private static string? Str(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
            ? v.GetString() : null;

    private static long? Timestamp(JsonElement e, string name)
    {
        var text = Str(e, name);
        if (string.IsNullOrWhiteSpace(text)) return null;
        if (!DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var value)) return null;
        var ms = value.ToUnixTimeMilliseconds();
        var min = DateTimeOffset.MinValue.ToUnixTimeMilliseconds();
        var max = DateTimeOffset.MaxValue.ToUnixTimeMilliseconds();
        return ms >= min && ms <= max ? ms : null;
    }
}
