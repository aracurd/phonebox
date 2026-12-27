using System.Text.RegularExpressions;

namespace PhoneBox.Agent;

/// <summary>
/// One correction of the shipped interface text (Settings › System › Translations): the user's text, and the English
/// text and the shipped translation it was made against, so the page can point out an update that changed either.
/// </summary>
public sealed class TranslationOverride
{
    public string Text { get; set; } = "";
    /// <summary>The English text when the correction was made: its placeholders are the ones the text must hold.</summary>
    public string Source { get; set; } = "";
    /// <summary>The shipped translation when the correction was made (null when the language shipped none).</summary>
    public string? Shipped { get; set; }
}

/// <summary>
/// The rules for <see cref="AgentConfig.Translations"/>. A correction is text only: it holds exactly the placeholders
/// ({n}) of its English text and nothing that could open markup, and a text whose English holds a tag (the hints drawn
/// as HTML, and the few that show one such as /api/push/&lt;key&gt;) cannot be corrected: those go through pull requests.
/// The agent checks the text against the English it was saved with; the panel and the settings page check it again
/// against the English they ship (a hand-edited config.json could claim any English) and show the shipped text instead.
/// </summary>
public static partial class TranslationOverrides
{
    /// <summary>The longest English text that can be corrected has 961 characters, and its longest translation 984.</summary>
    public const int MaxText = 1500;
    /// <summary>Corrections in all, every language together.</summary>
    public const int MaxCount = 1000;
    private const int MaxKey = 200;

    // a placeholder such as {n}
    [GeneratedRegex(@"\{\w+\}", RegexOptions.ECMAScript)]
    private static partial Regex PlaceholderRegex();
    // a tag such as <b>, </code> or <key>
    [GeneratedRegex(@"</?[A-Za-z][^<>]*>")]
    private static partial Regex TagRegex();
    // a dictionary key ("s.tr.title")
    [GeneratedRegex(@"^[A-Za-z0-9_][A-Za-z0-9_.\-]*$")]
    private static partial Regex KeyRegex();

    /// <summary>Why <paramref name="text"/> cannot stand for <paramref name="english"/>, or null.</summary>
    public static string? Problem(string? english, string? text)
    {
        english ??= ""; text ??= "";
        if (TagRegex().IsMatch(english)) return "This text holds HTML: correct it in a pull request";
        if (text.Length == 0) return "Empty";
        if (text.Length > MaxText) return $"At most {MaxText} characters";
        var want = Count(PlaceholderRegex().Matches(english).Select(m => m.Value));
        var have = Count(PlaceholderRegex().Matches(text).Select(m => m.Value));
        var lost = want.Where(w => have.GetValueOrDefault(w.Key) < w.Value).Select(w => w.Key).ToList();
        if (lost.Count > 0) return $"Keep {string.Join(", ", lost)} from the English text";
        var extra = have.Where(h => want.GetValueOrDefault(h.Key) < h.Value).Select(h => h.Key).ToList();
        if (extra.Count > 0) return $"Remove {string.Join(", ", extra)}: only the placeholders of the English text are allowed";
        var rest = PlaceholderRegex().Replace(text, "");
        if (OpensMarkup(rest)) return "Text only: remove the tag";
        // a brace of its own would make a placeholder the English text does not have once the next one is joined to it
        if (rest.Count(c => c is '{' or '}') > PlaceholderRegex().Replace(english, "").Count(c => c is '{' or '}'))
            return "A placeholder is not closed";
        return null;
    }

    // "<" followed by a letter, "/", "!" or "?" starts markup in HTML; "a < b" does not
    private static bool OpensMarkup(string s)
    {
        for (var i = s.IndexOf('<'); i >= 0; i = s.IndexOf('<', i + 1))
            if (i == s.Length - 1 || char.IsAsciiLetter(s[i + 1]) || s[i + 1] is '/' or '!' or '?') return true;
        return false;
    }

    private static Dictionary<string, int> Count(IEnumerable<string> tokens)
    {
        var d = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var t in tokens) d[t] = d.GetValueOrDefault(t) + 1;
        return d;
    }

    /// <summary>Why one correction cannot be kept, or null.</summary>
    public static string? Problem(string? language, string? key, TranslationOverride? o)
    {
        if (language is null || language == "en" || !PluginIds.Languages.Contains(language)) return $"Translations: \"{Short(language)}\" is not a language of the interface";
        var entry = key is not null && (key.StartsWith("tc:", StringComparison.Ordinal) || key.StartsWith("tp:", StringComparison.Ordinal));
        if (key is null || (entry ? key.Length is <= 3 or > MaxText + 3 : key.Length > MaxKey || !KeyRegex().IsMatch(key)))
            return $"Translations ({language}): \"{Short(key)}\" is not a text of the interface";
        if (o is null) return $"Translations ({language}): \"{Short(key)}\" has no text";
        if (o.Source?.Length > MaxText || o.Shipped?.Length > MaxText) return $"Translations ({language}): \"{Short(key)}\" is too long";
        // a catalog or panel entry is keyed by its English text: that is the English it must match
        var english = entry ? key[3..] : o.Source;
        return Problem(english, o.Text) is { } p ? $"Translations ({language}): \"{Short(key)}\": {p}" : null;
    }

    private static string Short(string? s) => s is null ? "" : s.Length > 60 ? s[..60] + "…" : s;

    /// <summary>Why the corrections a settings save brings cannot be saved, or null: a broken one is refused, never dropped.</summary>
    public static string? Invalid(Dictionary<string, Dictionary<string, TranslationOverride>>? all)
    {
        if (all is null) return null;
        if (all.Values.Sum(m => m?.Count ?? 0) > MaxCount) return $"Translations: at most {MaxCount} corrections in all";
        foreach (var (language, map) in all)
            foreach (var (key, o) in map ?? [])
                if (Problem(language, key, o) is { } problem) return problem;
        return null;
    }

    /// <summary>The corrections that follow the rules, the first <see cref="MaxCount"/> of them; the others (a hand-edited
    /// file) are left out and counted in <paramref name="dropped"/>.</summary>
    public static Dictionary<string, Dictionary<string, TranslationOverride>> Normalized(
        Dictionary<string, Dictionary<string, TranslationOverride>>? all, out int dropped)
    {
        dropped = 0;
        var kept = 0;
        var result = new Dictionary<string, Dictionary<string, TranslationOverride>>(StringComparer.Ordinal);
        foreach (var (language, map) in all ?? [])
        {
            var mine = new Dictionary<string, TranslationOverride>(StringComparer.Ordinal);
            foreach (var (key, o) in map ?? [])
            {
                if (kept >= MaxCount || Problem(language, key, o) is not null) { dropped++; continue; }
                o.Source ??= "";
                mine[key] = o;
                kept++;
            }
            if (mine.Count > 0) result[language] = mine;
        }
        return result;
    }

    /// <summary>What the panel gets in /api/config: the text of each correction that follows the rules, by language and
    /// key. The English text and the shipped translation it was made against stay here: only the settings page uses them.
    /// The panel checks each text again against the English it ships, and shows the shipped text for one that fails (an
    /// app older than the corrections ignores them).</summary>
    public static Dictionary<string, Dictionary<string, string>> ForPhone(Dictionary<string, Dictionary<string, TranslationOverride>>? all)
    {
        var result = new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);
        var kept = 0;
        foreach (var (language, map) in all ?? [])
        {
            var mine = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var (key, o) in map ?? [])
                if (kept < MaxCount && Problem(language, key, o) is null) { mine[key] = o.Text; kept++; }
            if (mine.Count > 0) result[language] = mine;
        }
        return result;
    }
}
