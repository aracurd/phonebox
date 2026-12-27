namespace PhoneBox.Agent;

/// <summary>
/// Which of the computer's media apps Now playing follows (Settings › Now playing, #1826): every app, only the listed
/// ones, or all but the listed ones. One choice for the whole agent, so the panel, the rules, the lyrics and the Control
/// Deck agree on what is playing. An app is named by the key its system gives it (Windows: the media session's app id,
/// such as <c>Spotify.exe</c>; Linux: the MPRIS player name; macOS: the Now Playing app) or by the name shown for it,
/// compared without case. The list stays on this computer: it is never sent to a phone.
/// </summary>
public sealed class MediaAppsConfig
{
    public const string All = "all", Only = "only", Except = "except";
    /// <summary>all, only or except; anything else is read as all.</summary>
    public string Mode { get; set; } = All;
    public List<string> Apps { get; set; } = [];
}

internal static class MediaApps
{
    internal const int MaxApps = 40, MaxChars = 200;

    /// <summary>The mode and the list as they are kept: a known mode, entries trimmed, cut to 200 characters, without
    /// empty ones or repeats (any case), at most 40.</summary>
    internal static MediaAppsConfig Normalize(MediaAppsConfig? c)
    {
        var mode = c?.Mode?.Trim().ToLowerInvariant() is MediaAppsConfig.Only or MediaAppsConfig.Except ? c!.Mode!.Trim().ToLowerInvariant() : MediaAppsConfig.All;
        var apps = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in c?.Apps ?? [])
        {
            var app = (raw ?? "").Trim();
            if (app.Length > MaxChars) app = app[..MaxChars].TrimEnd();
            if (app.Length == 0 || !seen.Add(app)) continue;
            apps.Add(app);
            if (apps.Count == MaxApps) break;
        }
        return new MediaAppsConfig { Mode = mode, Apps = apps };
    }

    /// <summary>Whether the choice leaves any app out: "only" with an empty list counts every app, like "all".</summary>
    internal static bool Filters(MediaAppsConfig? c) =>
        c is { Apps.Count: > 0 } && c.Mode is MediaAppsConfig.Only or MediaAppsConfig.Except;

    /// <summary>Whether an app counts for Now playing, by its key and the name shown for it.</summary>
    internal static bool Counts(MediaAppsConfig? c, string? key, string? name = null) => Counts(c, [key, name]);

    /// <summary>
    /// Whether an app counts, by every name it goes by (a key, an instance, the name shown): it is listed when any of them
    /// is, a key also by its base (<see cref="BaseKey"/>), and only then is "only" or "except" applied, once.
    /// </summary>
    internal static bool Counts(MediaAppsConfig? c, IReadOnlyList<string?> aliases)
    {
        if (!Filters(c)) return true;
        var listed = c!.Apps.Any(a => aliases.Any(n => Same(a, n) || Same(a, BaseKey(n))));
        return c.Mode == MediaAppsConfig.Only ? listed : !listed;
    }

    private static bool Same(string a, string? b) => !string.IsNullOrEmpty(b) && string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// A key without what names one running copy: an MPRIS player's <c>.instance1234</c> (firefox.instance_1_23 → firefox),
    /// so one entry covers every window of the app.
    /// </summary>
    internal static string? BaseKey(string? key)
    {
        if (string.IsNullOrEmpty(key)) return key;
        var i = key.IndexOf(".instance", StringComparison.OrdinalIgnoreCase);
        return i > 0 ? key[..i] : key;
    }

    /// <summary>
    /// Whether play/pause may fall back to the media key while no counted player is known: not while a player that does not
    /// count is there, since the system would hand the key to it. With no player at all the key goes out as before (a player
    /// the system does not list, such as one that has just been closed).
    /// </summary>
    internal static bool MediaKeyAllowed(MediaAppsConfig? c, IEnumerable<(string Key, string Name)> players) =>
        !Filters(c) || !players.Any(p => !Counts(c, p.Key, p.Name));

    /// <summary><see cref="Pick"/>: the system's current player.</summary>
    internal const int CurrentOne = -2;
    /// <summary><see cref="Pick"/>: no player to show.</summary>
    internal const int NoneCounts = -1;

    /// <summary>
    /// The player Now playing follows: the one picked by a swipe while it is still there and counts, else the system's
    /// current one if it counts, else the first in <paramref name="players"/> (the system's order) that counts. An index
    /// into <paramref name="players"/>, <see cref="CurrentOne"/> or <see cref="NoneCounts"/>. Two players can share a
    /// key (two windows or profiles of a browser): where the current one has the key asked for, it is the one.
    /// </summary>
    internal static int Pick(MediaAppsConfig? c, IReadOnlyList<(string Key, string Name)> players, string? selectedKey,
        (string Key, string Name)? current)
    {
        bool Ok((string Key, string Name) p) => Counts(c, p.Key, p.Name);
        if (selectedKey is not null)
        {
            if (current is { } cur && cur.Key == selectedKey && Ok(cur)) return CurrentOne;
            for (var i = 0; i < players.Count; i++) if (players[i].Key == selectedKey && Ok(players[i])) return i;
        }
        if (current is { } now && Ok(now)) return CurrentOne;
        if (!Filters(c)) return NoneCounts; // every app counts and the system has no current one
        for (var i = 0; i < players.Count; i++) if (Ok(players[i])) return i;
        return NoneCounts;
    }
}
