using System.Text.Json;

namespace PhoneBox.Agent;

/// <summary>
/// The version-compatibility layer's entry point: reads WorkBuddy's own files through the
/// schema version detected inside each file, so a caller always gets data in a known shape
/// regardless of which WorkBuddy version wrote it. Every method is read-only, returns null
/// when the file is missing, unreadable or from an unknown schema version (fail-loud), and
/// never throws — the same stance as <see cref="WorkBuddyDb"/>.
/// </summary>
internal static class WorkBuddyCompat
{
    /// <summary>
    /// Read the display-name map that WorkBuddy writes to workspace-display-names.json.
    /// Returns a dictionary of normalized path → display name, or null when the file is
    /// missing, unreadable, or from a schema version this layer does not know.
    /// The file is read once: the version field inside it is checked and the data parsed
    /// in the same pass, so there is no TOCTOU gap between version detection and parsing.
    /// </summary>
    /// <param name="settled">True when the answer is definite (the file read, or definitely
    /// missing or malformed); false when a transient IO failure (a lock, a half-written
    /// file) means the caller should not cache this answer and should try again later.</param>
    internal static IReadOnlyDictionary<string, string>? ReadDisplayNames(
        out bool settled, string? homeDir = null, WorkBuddyEdition? edition = null)
    {
        settled = true;
        // Cn is the edition of a standard WorkBuddy install and the default everywhere in
        // the agent. WorkBuddyNames passes the edition it already resolved, so this default
        // only serves direct callers.
        edition ??= WorkBuddyEdition.Cn;
        var home = homeDir ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (home.Length == 0) return null;
        var root = Path.Combine(home, edition.Folder);
        var path = Path.Combine(root, "workspace-display-names.json");

        try
        {
            using var doc = JsonDocument.Parse(SharedFile.ReadAllText(path));
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return null;

            // Read the version from the file itself so the parse and the version check
            // share one read — no TOCTOU window. A missing version is the implicit v1 the
            // old reader accepted (it never looked at version): only a present value that
            // is not an int, or an int other than 1, means an unknown schema (fail-loud).
            if (!doc.RootElement.TryGetProperty("version", out var ver))
                return ReadV1(doc);
            if (ver.ValueKind != JsonValueKind.Number || !ver.TryGetInt32(out var version))
                return null;
            return version == 1 ? ReadV1(doc) : null;
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return null; }
        catch (IOException) { settled = false; return null; }
        catch (UnauthorizedAccessException) { settled = false; return null; }
        // A half-written file parses as malformed JSON. WorkBuddy rewrites it in place, so
        // this is transient: keep the last good names and retry, as the old reader did.
        catch (JsonException) { settled = false; return null; }
        catch { return null; }
    }

    /// <summary>
    /// Schema v1: {"version":1,"workspaces":{"&lt;key&gt;":{"displayName":"...","path":"..."}}},
    /// with the <c>version</c> field optional (its absence is the implicit v1).
    /// Each workspace value is an object with a displayName string and an optional path string.
    /// Both the key and the path are added to the map, matching the contract of
    /// <see cref="WorkBuddyNames"/>.
    /// </summary>
    private static IReadOnlyDictionary<string, string>? ReadV1(JsonDocument doc)
    {
        if (!doc.RootElement.TryGetProperty("workspaces", out var ws)
            || ws.ValueKind != JsonValueKind.Object)
            return null;

        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var workspace in ws.EnumerateObject())
        {
            if (workspace.Value.ValueKind != JsonValueKind.Object) continue;
            var name = Str(workspace.Value, "displayName");
            if (string.IsNullOrWhiteSpace(name)) continue;
            result[WorkBuddyNames.Normalize(workspace.Name)] = name;
            if (Str(workspace.Value, "path") is { Length: > 0 } path)
                result[WorkBuddyNames.Normalize(path)] = name;
        }
        return result.AsReadOnly();
    }

    private static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
}
