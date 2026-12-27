using System.Globalization;
using System.IO.Enumeration;
using System.Text;
using System.Text.RegularExpressions;

namespace PhoneBox.Agent;

/// <summary>Synced lyrics from files on this computer (<c>lyrics</c> in config.json, #669); nothing is read while it is empty.</summary>
public sealed class LyricsConfig
{
    /// <summary>The full path of a folder with <c>.lrc</c> files. It never goes to the phone, which is told only that there is one.</summary>
    public string Folder { get; set; } = "";
    /// <summary>
    /// The https address of the user's own LRCLIB-compatible server, asked instead of lrclib.net (#2111); empty = lrclib.net.
    /// One that can't be used (<see cref="LyricsService.ServerOf"/>) asks nobody, never lrclib.net after all.
    /// </summary>
    public string Server { get; set; } = "";
}

/// <summary>
/// The <c>.lrc</c> files of one folder and its subfolders, found by artist and title. The folder is listed and the names are
/// compared: a title or an artist from a player never becomes part of a path. Links and files that are only in the cloud are
/// left out, as in the photo frame. No log line names a file.
/// </summary>
internal sealed partial class LyricsFiles(Func<long>? clock = null)
{
    internal const int MaxFiles = 20_000, MaxEntries = 100_000, MaxBytes = 512 * 1024, MaxNameLength = 300;
    /// <summary>A list is used this long; a song it doesn't have reads the folder again after the shorter time.</summary>
    internal const long RereadMs = 5 * 60_000, RereadAfterMissMs = 20_000;

    private sealed record Index(string Root, long At, Dictionary<string, List<string>> ByName, Dictionary<string, List<string>> ByTitle, int Files);

    private readonly Func<long> _clock = clock ?? (() => Environment.TickCount64);
    private readonly Lock _gate = new();
    private Index? _index;

    /// <summary>The folder ready to be read, or null: empty, not a full path on this computer, missing, or too broad (a whole
    /// drive, the home folder itself, a system folder), by the photo frame's rules.</summary>
    internal static string? Usable(string? folder)
    {
        folder = folder?.Trim();
        return string.IsNullOrEmpty(folder) || PhotoFrame.RefuseRoot(folder) is not null ? null : Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
    }

    /// <summary>How many lyric files the folder has, read now; null when the folder can't be used.</summary>
    public int? Count(string? folder)
    {
        if (Usable(folder) is not { } root) return null;
        lock (_gate) return (_index = Read(root)).Files;
    }

    /// <summary>The lyrics of a song from the folder, or null. Blocks on the disk, so it runs on a worker.</summary>
    public LyricsResult? Find(string? folder, string title, string artist)
    {
        if (Usable(folder) is not { } root) return null;
        var song = Title(title);
        if (song.Length == 0) return null;
        lock (_gate)
        {
            var now = _clock();
            var fresh = _index is null || _index.Root != root || now - _index.At >= RereadMs;
            if (fresh) _index = Read(root);
            var found = Words(_index!, song, artist);
            if (found is null && !fresh && now - _index!.At >= RereadAfterMissMs) found = Words(_index = Read(root), song, artist);
            return found;
        }
    }

    /// <summary>The words of the first file for the song that has any: one that is empty or can't be read gives way to the next.</summary>
    private static LyricsResult? Words(Index index, string song, string artist) =>
        Match(index, song, artist).Distinct().Take(20).Select(f => Parse(Text(index.Root, f))).FirstOrDefault(r => r is not null);

    private static IEnumerable<string> Match(Index index, string song, string artist)
    {
        var artists = Artists(artist);
        foreach (var a in artists)
            if (index.ByName.TryGetValue(a + "\n" + song, out var named)) foreach (var f in named) yield return f;
        if (!index.ByTitle.TryGetValue(song, out var titled)) yield break;
        // the name has the title alone, as in a music folder (Artist/Album/03 Title.lrc): the artist must be one of the
        // folders, or stand in the file ([ar:…]). A player that names no artist gets a file only when there is just one
        if (artists.Count == 0)
        {
            if (titled.Count == 1) yield return titled[0];
            yield break;
        }
        foreach (var f in titled.Where(f => Folders(index.Root, f).Any(artists.Contains))) yield return f;
        foreach (var f in titled.Take(20).Where(f => ArtistTag().Match(Text(index.Root, f) ?? "") is { Success: true } m && Artists(m.Groups[1].Value).Intersect(artists).Any())) yield return f;
    }

    private static IEnumerable<string> Folders(string root, string file) =>
        Path.GetRelativePath(root, Path.GetDirectoryName(file)!).Split(Path.DirectorySeparatorChar).Append(Path.GetFileName(root)).Select(Norm).Where(n => n.Length > 0);

    private Index Read(string root)
    {
        var byName = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var byTitle = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var entries = 0;
        var found = new List<string>();
        try
        {
            var all = new FileSystemEnumerable<string?>(root,
                (ref FileSystemEntry e) => IsLyrics(ref e) ? e.ToFullPath() : null,
                new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.Hidden | FileAttributes.System, MaxRecursionDepth = 12 })
            {
                ShouldRecursePredicate = (ref FileSystemEntry e) => (e.Attributes & FileAttributes.ReparsePoint) == 0 || e.ToFileSystemInfo().LinkTarget is null,
            };
            foreach (var file in all)
            {
                if (++entries > MaxEntries || found.Count >= MaxFiles) break;
                if (file is not null) found.Add(file);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } // what was listed so far still counts
        // the shorter name first: "Artist - Song" before "Artist - Song (2011 Remaster)", which means the same song here
        foreach (var file in found.OrderBy(f => Path.GetFileName(f).Length).ThenBy(f => f, StringComparer.Ordinal))
        {
            var name = Path.GetFileNameWithoutExtension(file).Replace('_', ' ').Trim();
            // a leading track number is dropped, and also kept: "50 Cent - …" is a name
            foreach (var n in new[] { name, TrackNumber().Replace(name, "") }.Distinct())
            {
                if (Title(n) is { Length: > 0 } alone) Add(byTitle, alone, file);
                for (var at = n.IndexOf(" - ", StringComparison.Ordinal); at > 0; at = n.IndexOf(" - ", at + 1, StringComparison.Ordinal))
                {
                    var (left, right) = (n[..at], n[(at + 3)..]);
                    foreach (var a in Artists(left)) if (Title(right) is { Length: > 0 } t) Add(byName, a + "\n" + t, file);
                    foreach (var a in Artists(right)) if (Title(left) is { Length: > 0 } t) Add(byName, a + "\n" + t, file); // "Title - Artist"
                }
            }
        }
        return new(root, _clock(), byName, byTitle, found.Count);
    }

    private static void Add(Dictionary<string, List<string>> index, string key, string file)
    {
        if (!index.TryGetValue(key, out var list)) index[key] = list = [];
        if (list.Count == 0 || list[^1] != file) list.Add(file); // a file's own names come one after the other
    }

    private static bool IsLyrics(ref FileSystemEntry e) =>
        !e.IsDirectory && e.FileName.EndsWith(".lrc", StringComparison.OrdinalIgnoreCase) && e.Length is > 0 and <= MaxBytes
        && !PhotoFrame.CloudOnly(e.Attributes)
        && ((e.Attributes & FileAttributes.ReparsePoint) == 0 || e.ToFileSystemInfo().LinkTarget is null);

    /// <summary>The file's text: UTF-8 or UTF-16 with a mark, plain UTF-8, else one byte a letter as old tools wrote it.</summary>
    private static string? Text(string root, string path)
    {
        try
        {
            // looked at again now: since the folder was listed the file may have gone to the cloud, or it or a folder on
            // its way may have become a link
            var info = new FileInfo(path);
            if (!info.Exists || PhotoFrame.CloudOnly(info.Attributes) || PhotoFrame.IsLink(info.Attributes, () => info.LinkTarget)) return null;
            for (var d = info.Directory; d is not null && d.FullName.Length > root.Length; d = d.Parent)
                if (PhotoFrame.IsLink(d.Attributes, () => d.LinkTarget)) return null;
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (file.Length > MaxBytes) return null; // it grew since the folder was listed
            var bytes = new byte[file.Length];
            file.ReadExactly(bytes);
            if (bytes is [0xFF, 0xFE, ..]) return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
            if (bytes is [0xFE, 0xFF, ..]) return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);
            var start = bytes is [0xEF, 0xBB, 0xBF, ..] ? 3 : 0;
            try { return new UTF8Encoding(false, true).GetString(bytes, start, bytes.Length - start); }
            catch (DecoderFallbackException) { return Encoding.Latin1.GetString(bytes); }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>
    /// The lyrics as the panel takes them. The marks of single words (<c>&lt;mm:ss.xx&gt;</c>) go, and a file's own
    /// <c>[offset:…]</c> (ms, positive: earlier) is worked into its times. Null when the file has no words.
    /// </summary>
    internal static LyricsResult? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        text = WordStamp().Replace(text, "");
        var offset = OffsetTag().Match(text) is { Success: true } o && int.TryParse(o.Groups[1].Value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var ms)
            ? Math.Clamp(ms, -60_000, 60_000) : 0;
        var lines = text.Split('\n').Select(l => l.TrimEnd('\r', ' ', '\t')).Where(l => !Tag().IsMatch(l)).ToList();
        if (lines.Any(l => Stamped().IsMatch(l)))
        {
            if (!lines.Any(l => Stamped().Replace(l, "").Trim().Length > 0)) return null;
            if (offset != 0) lines = lines.Select(l => Stamped().Replace(l, all => Stamp().Replace(all.Value, s => Shift(s, offset)))).ToList();
            return new("ok", Synced: string.Join('\n', lines).Trim('\n'), Source: "file");
        }
        var plain = string.Join('\n', lines).Trim('\n', ' ');
        return plain.Length > 0 ? new("ok", Plain: plain, Source: "file") : null;
    }

    private static string Shift(Match s, int offset)
    {
        var seconds = double.Parse(s.Groups[2].Value.Replace(':', '.'), CultureInfo.InvariantCulture);
        var at = Math.Max(0, (long)Math.Round((int.Parse(s.Groups[1].Value, CultureInfo.InvariantCulture) * 60 + seconds) * 1000) - offset);
        return string.Create(CultureInfo.InvariantCulture, $"[{at / 60_000:00}:{at % 60_000 / 1000:00}.{at % 1000:000}]");
    }

    /// <summary>An artist field as names to compare: the whole, and the first of several ("A, B", "A feat. B").</summary>
    private static List<string> Artists(string artist)
    {
        if (artist.Length > MaxNameLength) artist = artist[..MaxNameLength];
        return new[] { Norm(artist), Norm(MoreArtists().Split(artist)[0]) }.Where(a => a.Length > 0).Distinct().ToList();
    }

    /// <summary>A title to compare, without what names the same recording again: "(feat. B)", "(2011 Remaster)", "- Remastered".</summary>
    private static string Title(string title)
    {
        // a title comes from a player or a web page: nothing real is this long
        title = LyricsService.WithoutExtras(title.Length > MaxNameLength ? title[..MaxNameLength] : title).Trim();
        while (true)
        {
            var at = title.EndsWith(')') ? title.LastIndexOf('(') : title.EndsWith(']') ? title.LastIndexOf('[') : title.LastIndexOf(" - ", StringComparison.Ordinal);
            if (at <= 0 || !SameRecording().IsMatch(title[at..]) || title[..at].Trim() is not { Length: > 0 } rest) return Norm(title);
            title = rest;
        }
    }

    /// <summary>Letters and digits only, lower case and without accents, one space between words.</summary>
    internal static string Norm(string s)
    {
        var b = new StringBuilder(s.Length);
        // half a character, from a player or a name that was cut: compared as it is, since it can't be normalized
        try { s = s.Normalize(NormalizationForm.FormKD); } catch (ArgumentException) { }
        foreach (var c in s)
        {
            if (char.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark || c is '\'' or '’') continue;
            if (char.IsLetterOrDigit(c) || char.IsSurrogate(c)) b.Append(char.ToLowerInvariant(c));
            else if (b.Length > 0 && b[^1] != ' ') b.Append(' ');
        }
        return b.ToString().TrimEnd();
    }

    [GeneratedRegex(@"^\d{1,3}(?:-\d{1,3})?\s*[.)\-]?\s+(?=\S)")] private static partial Regex TrackNumber();
    [GeneratedRegex(@"\s*(?:,|;|/|&|\s(?:feat|ft|featuring|with|x)\.?\s)\s*", RegexOptions.IgnoreCase)] private static partial Regex MoreArtists();
    /// <summary>What a bracket or a last "- part" says when the recording is the same.</summary>
    [GeneratedRegex(@"\b(?:remaster(?:ed)?|explicit|bonus track|feat|ft|featuring)\b", RegexOptions.IgnoreCase)] private static partial Regex SameRecording();
    [GeneratedRegex(@"<\d{1,3}:\d{1,2}(?:[.:]\d{1,3})?>")] private static partial Regex WordStamp();
    [GeneratedRegex(@"\[offset:\s*([+-]?\d{1,6})\s*\]", RegexOptions.IgnoreCase)] private static partial Regex OffsetTag();
    [GeneratedRegex(@"\[ar:\s*([^\]\r\n]+)\]", RegexOptions.IgnoreCase)] private static partial Regex ArtistTag();
    /// <summary>A line that is one tag, as [ar:…] or [length:…]; [00:12.00] is not one.</summary>
    [GeneratedRegex(@"^\s*\[[a-z#][a-z_#]*:[^\]]*\]\s*$", RegexOptions.IgnoreCase)] private static partial Regex Tag();
    [GeneratedRegex(@"\[(\d{1,3}):(\d{1,2}(?:[.:]\d{1,3})?)\]")] private static partial Regex Stamp();
    [GeneratedRegex(@"^\s*(?:\[\d{1,3}:\d{1,2}(?:[.:]\d{1,3})?\]\s*)+")] private static partial Regex Stamped();
}
