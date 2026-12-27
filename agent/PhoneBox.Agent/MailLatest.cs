using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using MailKit;
using MailKit.Search;

namespace PhoneBox.Agent;

/// <summary>One of an account's newest unread messages as the phone gets it: who sent it, its subject, its folder and
/// when it arrived (Unix ms). Never the body, the recipients or a header beyond these.</summary>
public sealed record MailMessage(string Sender, string Subject, string Folder, long Date);

/// <summary>An unread message as read: what the phone may get, and who sent it, cleaned, for the rules on this computer.</summary>
internal sealed record MailHeader(MailMessage Message, string Name, string Address);

/// <summary>
/// The latest unread senders and subjects of the Mail widget (#981), behind its option "Show the latest unread senders
/// and subjects" (off by default). Read only for the accounts a widget with the option on lists, from headers alone:
/// the folder is opened read-only (EXAMINE), the newest unread messages found with UID SEARCH among the newest UIDs, and
/// their ENVELOPE and INTERNALDATE fetched, which marks nothing read. Kept in memory, never logged.
/// </summary>
internal static partial class MailLatest
{
    internal const string Option = "latest", CountOption = "latestCount";
    internal const int DefaultCount = 3, MaxCount = 10, SenderMax = 100, SubjectMax = 200, AddressMax = 320;
    /// <summary>How many of the newest unread messages of an account a "there is unread mail from" rule looks through.</summary>
    internal const int RuleCount = 50;
    /// <summary>The newest UIDs searched first, and once more, wider, when they hold too few unread messages: a folder
    /// with tens of thousands of unread messages is never searched whole.</summary>
    internal const uint FirstWindow = 500, SecondWindow = 20_000;

    /// <summary>How many a widget shows: 0 with its option off, else its "How many" (1 to 10, 3 when unset).</summary>
    internal static int Count(IReadOnlyDictionary<string, JsonElement>? options)
    {
        if (options is null || !options.TryGetValue(Option, out var on) || on.ValueKind != JsonValueKind.True) return 0;
        var n = options.TryGetValue(CountOption, out var count) && count.ValueKind == JsonValueKind.Number && count.TryGetDouble(out var d)
            && double.IsFinite(d) ? (int)Math.Round(d) : DefaultCount;
        return Math.Clamp(n, 1, MaxCount);
    }

    /// <summary>
    /// For each account, the most any Mail widget on an enabled page (or an enabled Smart Stack card) with the option on
    /// shows of it: those are the only accounts whose headers are read, and only that many.
    /// </summary>
    internal static Dictionary<string, int> Wanted(AgentConfig c)
    {
        var wanted = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var w in c.Widgets(enabledPagesOnly: true).Where(w => w.Type == MailMonitor.WidgetType))
        {
            var n = Count(w.Options);
            if (n == 0) continue;
            var names = MailMonitor.Split(w.Str("accounts"), ',');
            foreach (var a in c.Mail.Accounts.Where(a => names.Length == 0 || names.Contains(a.Name!, StringComparer.OrdinalIgnoreCase)))
                wanted[a.Name!] = Math.Max(wanted.GetValueOrDefault(a.Name!), n);
        }
        return wanted;
    }

    /// <summary>
    /// The widget a request comes from (its page and its id; "stack:card" for a Smart Stack card), on an enabled page that
    /// the asking phone shows (<paramref name="deviceId"/>; a phone with its own page selection gets nothing from the
    /// others): the accounts it lists (empty = all) and how many it shows. Null for any other request, which then gets none.
    /// </summary>
    internal static (string[] Accounts, int Count)? ForWidget(AgentConfig c, string? deviceId, string? page, string? widget)
    {
        if (string.IsNullOrEmpty(page) || string.IsNullOrEmpty(widget)
            || PanelWidgets.Find(c, deviceId, page + "/" + widget, MailMonitor.WidgetType) is not { } w) return null;
        return (MailMonitor.Split(w.Str("accounts"), ','), Count(w.Options));
    }

    /// <summary>
    /// Who a message is from: the display name, else the address. A display name that is itself an address other than the
    /// real one ("boss@company.example" &lt;x@elsewhere.example&gt;) gives the real address.
    /// </summary>
    internal static string Sender(string? name, string? address)
    {
        var real = Clean(address, SenderMax);
        var shown = Clean(name, SenderMax);
        if (shown.Length == 0) return real;
        if (LooksLikeAddress().IsMatch(shown) && !string.Equals(shown.Trim('<', '>', '"', '\''), real, StringComparison.OrdinalIgnoreCase))
            return real.Length > 0 ? real : shown;
        return shown;
    }

    [GeneratedRegex(@"[^\s@]+@[^\s@]+\.[^\s@]+")]
    private static partial Regex LooksLikeAddress();

    /// <summary>
    /// A sender or subject the phone can show as it is: without control, bidirectional or zero-width characters (which could
    /// reorder or hide part of the line), spaces collapsed, cut to <paramref name="max"/> characters.
    /// A single joiner between two characters outside ASCII stays: Persian and Indic words and joined emoji need it.
    /// </summary>
    internal static string Clean(string? text, int max)
    {
        if (string.IsNullOrEmpty(text)) return "";
        var sb = new StringBuilder(Math.Min(text.Length, max + 1));
        var space = false;
        int prev = 0, joiner = 0; // a joiner is written only once a character it joins follows
        foreach (var r in text.EnumerateRunes())
        {
            if (Rune.IsWhiteSpace(r) || Rune.IsControl(r)) { space = sb.Length > 0; continue; }
            if (r.Value is 0x200C or 0x200D) { joiner = !space && prev > 0x7F ? r.Value : 0; continue; }
            if (Hidden(r.Value)) continue;
            if (space) { sb.Append(' '); space = false; }
            else if (joiner != 0 && r.Value > 0x7F) sb.Append((char)joiner);
            sb.Append(r.ToString());
            (prev, joiner) = (r.Value, 0);
            if (sb.Length >= max) break;
        }
        var s = sb.ToString();
        // a cut never leaves half of a character pair
        return s.Length > max ? s[..(char.IsHighSurrogate(s[max - 1]) ? max - 1 : max)] : s;
    }

    /// <summary>Bidirectional marks, embeddings, overrides and isolates; zero-width characters; the byte order mark.</summary>
    private static bool Hidden(int c) => c is 0x061C or (>= 0x200B and <= 0x200F) or (>= 0x202A and <= 0x202E)
        or (>= 0x2060 and <= 0x2069) or 0xFEFF or 0x180E || CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.Format;

    /// <summary>The newest <paramref name="n"/> of them, across the account's folders.</summary>
    internal static List<MailHeader> Newest(IEnumerable<MailHeader> all, int n) =>
        all.OrderByDescending(m => m.Message.Date).Take(n).ToList();

    /// <summary>
    /// Whether a message is from <paramref name="who"/>, one name of a "there is unread mail from" rule, any letter case: a
    /// whole address ("ana@example.com"), everyone at a domain ("@example.com"), or a part of the sender's name or address.
    /// </summary>
    internal static bool From(MailHeader m, string who) => who.IndexOf('@') switch
    {
        < 0 => m.Name.Contains(who, StringComparison.OrdinalIgnoreCase) || m.Address.Contains(who, StringComparison.OrdinalIgnoreCase),
        0 => who.Length > 1 && m.Address.EndsWith(who, StringComparison.OrdinalIgnoreCase),
        _ => string.Equals(m.Address, who, StringComparison.OrdinalIgnoreCase),
    };

    /// <summary>
    /// The newest unread messages of a folder that has some: EXAMINE, UID SEARCH UNSEEN among the newest UIDs (widened once),
    /// UID FETCH of ENVELOPE and INTERNALDATE for the newest <paramref name="n"/>.
    /// </summary>
    internal static async Task<List<MailHeader>> ReadAsync(IMailFolder folder, string name, int n, CancellationToken ct)
    {
        // EXAMINE: read-only, so nothing in it can be marked read or expunged
        await folder.OpenAsync(FolderAccess.ReadOnly, ct);
        if (folder.UidNext is not { } next || next.Id <= 1) return [];
        var top = next.Id - 1;
        IList<UniqueId> found = [];
        foreach (var window in new[] { FirstWindow, SecondWindow })
        {
            var low = top > window ? top - window + 1 : 1;
            found = await folder.SearchAsync(SearchQuery.Uids(new UniqueIdRange(new UniqueId(low), new UniqueId(top))).And(SearchQuery.NotSeen), ct);
            if (found.Count >= n || low == 1) break;
        }
        var uids = found.OrderByDescending(u => u.Id).Take(n).ToList();
        if (uids.Count == 0) return [];
        var items = await folder.FetchAsync(uids, MessageSummaryItems.UniqueId | MessageSummaryItems.Envelope | MessageSummaryItems.InternalDate, ct);
        return items.Select(m =>
        {
            var from = m.Envelope?.From?.Mailboxes.FirstOrDefault();
            var date = m.InternalDate ?? m.Envelope?.Date;
            return new MailHeader(new MailMessage(Sender(from?.Name, from?.Address), Clean(m.Envelope?.Subject, SubjectMax), name,
                date?.ToUnixTimeMilliseconds() ?? 0), Clean(from?.Name, SenderMax), Clean(from?.Address, AddressMax));
        }).ToList();
    }
}
