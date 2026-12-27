using System.Text.Json;

namespace PhoneBox.Agent;

/// <summary>Discover the DSH home folders the agent can manage: configured, environment, and the user's default.</summary>
internal static class DshSourceDiscovery
{
    private static StringComparer Comparer =>
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    internal static IReadOnlyList<string> Homes(string? configuredHome)
    {
        var homes = new List<string>();
        var seen = new HashSet<string>(Comparer);
        void Add(string? value)
        {
            var home = NormalizeHome(value);
            if (home is null || !seen.Add(home)) return;
            homes.Add(home);
        }
        Add(configuredHome);
        Add(Environment.GetEnvironmentVariable("DSH_HOME"));
        Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".dsh"));
        return homes;
    }

    internal static string? NormalizeHome(string? value)
    {
        var text = value?.Trim();
        if (text == "~") text = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        else if (text is not null && (text.StartsWith("~/", StringComparison.Ordinal) || text.StartsWith("~\\", StringComparison.Ordinal)))
            text = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), text[2..]);
        return CleanPath(text);
    }

    /// <summary>Windows UNC paths name another machine's share and are not install locations.</summary>
    internal static bool IsUncPath(string path) =>
        path.StartsWith(@"\\", StringComparison.Ordinal) || path.StartsWith("//", StringComparison.Ordinal);

    internal static string? CleanPath(string? value)
    {
        var s = value?.Trim();
        if (string.IsNullOrEmpty(s) || s.Length > 1000 || s.Any(char.IsControl)) return null;
        if (IsUncPath(s)) return null;
        try
        {
            if (!Path.IsPathFullyQualified(s)) return null;
            var full = Path.GetFullPath(s);
            var root = Path.GetPathRoot(full) ?? "";
            return full.Length > root.Length ? full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) : full;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return null; }
    }
}

/// <summary>
/// A stable file the bridge plugin reads to find the agent after a port change. The plugin cannot import the agent's
/// config, and hook files would need rewriting for every port; this one small file is read again for each request.
/// </summary>
internal static class DshBridgeDiscovery
{
    internal const string FileName = "dsh-bridge.json";
    internal static string PathFor(string configDir) => Path.Combine(configDir, FileName);

    internal static void Write(string configDir, int port)
    {
        try
        {
            Directory.CreateDirectory(configDir);
            var path = PathFor(configDir);
            var temp = path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(new { url = $"http://127.0.0.1:{port}", port }));
            File.Move(temp, path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
