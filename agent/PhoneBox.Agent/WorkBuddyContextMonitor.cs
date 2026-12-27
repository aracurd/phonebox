using System.Text.Json;

namespace PhoneBox.Agent;

/// <summary>
/// FR-10, narrowed to one number: from the WorkBuddy transcript tail the session reader has
/// already loaded, take the newest <c>context-usage</c> record's <c>contextTokens</c> and put it
/// on the row as <see cref="AgentSession.LastInputTokens"/>. There is no assumed window size,
/// percentage, warning or category breakdown: the phone already shows a bare token count as
/// Context (Pi does the same), and none of those invented numbers are needed to show it.
/// Nothing here opens a file — the row's own tail is the whole window.
/// </summary>
internal static class WorkBuddyContextMonitor
{
    /// <summary>Newest <c>contextTokens</c> in a tail that is already in memory; null when the
    /// tail holds no usable <c>context-usage</c> record. The tail is scanned newest-first, so
    /// the first match wins. One bad line is walked past, never guessed at.</summary>
    internal static long? NewestContextTokens(string? tail)
    {
        if (string.IsNullOrEmpty(tail)) return null;
        var lines = tail.Split('\n');
        for (var i = lines.Length - 1; i >= 0; i--)
        {
            var line = lines[i].Trim();
            if (line.Length == 0) continue;
            JsonDocument? doc = null;
            try { doc = JsonDocument.Parse(line); }
            catch (JsonException) { continue; }
            try
            {
                var root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object || Str(root, "type") != "context-usage") continue;
                if (!root.TryGetProperty("contextTokens", out var tokens) || tokens.ValueKind != JsonValueKind.Number
                    || !tokens.TryGetInt64(out var count) || count < 0) continue;
                return count;
            }
            finally { doc.Dispose(); }
        }
        return null;
    }

    private static string? Str(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
            ? v.GetString() : null;
}
