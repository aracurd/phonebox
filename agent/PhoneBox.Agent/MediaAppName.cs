namespace PhoneBox.Agent;

/// <summary>
/// The player name Now playing shows (and the lyrics widget's per-player timing offset matches on). Kept apart from
/// the Windows MediaMonitor so it compiles, and is tested, on every platform.
/// </summary>
internal static class MediaAppName
{
    /// <summary>A friendly name for well-known players; anything else is the app's ID without its last dotted part.</summary>
    internal static string Friendly(string id)
    {
        var l = id.ToLowerInvariant();
        if (l.Contains("applemusic")) return "Apple Music"; // AppleInc.AppleMusicWin_…!App, otherwise reported as "AppleInc"
        if (l.Contains("spotify")) return "Spotify";
        if (l.Contains("chrome")) return "Chrome";
        if (l.Contains("firefox") || l.Contains("308046b0af4a39cb")) return "Firefox";
        // Zen, built on Firefox, reports a hash of its install folder too: F0DC299D809B9700 for the default one (#2017)
        if (l.Contains("f0dc299d809b9700") || l is "zen" or "zen.exe" || l.EndsWith("\\zen.exe")) return "Zen";
        if (l.Contains("msedge")) return "Edge";
        if (l.Contains("zune") || l.Contains("media")) return "Media Player";
        // only where a word starts: a browser's id ends in a random hash that can hold the letters ("Vivaldi.Q7K2VLCAE…")
        if (System.Text.RegularExpressions.Regex.IsMatch(l, "(?<![a-z0-9])vlc")) return "VLC";
        // a packaged app's family name ("Claude_pzs8sxrjxfjjc"): the name without its publisher hash
        var family = System.Text.RegularExpressions.Regex.Match(id.Split('!')[0], @"\A([^\\/_]+)_[a-z0-9]{13}\z");
        if (family.Success) return family.Groups[1].Value; // keep the publisher: two apps with the same suffix stay distinct for lyric offsets
        return Path.GetFileNameWithoutExtension(id.Split('!')[0]);
    }
}
