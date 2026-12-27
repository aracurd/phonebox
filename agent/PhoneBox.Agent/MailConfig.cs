using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace PhoneBox.Agent;

/// <summary>
/// One IMAP account whose unread messages the Mail widget counts. The address, the user name and the password stay on this
/// computer: the phone gets the account's name and its counts (and the latest senders and subjects only for a widget with that option on). The password (an app password for Gmail and most
/// providers) is write-only: Settings gets "passwordSet".
/// </summary>
public sealed class MailAccount
{
    /// <summary>The name on the phone, and what a Mail widget's "Accounts" option and a rule match.</summary>
    public string? Name { get; set; }
    /// <summary>The IMAP server's host name, for example imap.gmail.com.</summary>
    public string? Host { get; set; }
    /// <summary>993 by default (TLS from the start); with <see cref="StartTls"/>, usually 143.</summary>
    public int Port { get; set; } = MailConfig.DefaultPort;
    /// <summary>Upgrade a plain connection with STARTTLS instead of TLS from the start. TLS is required either way.</summary>
    public bool StartTls { get; set; }
    public string? Username { get; set; }
    /// <summary>Write-only: Settings gets "passwordSet".</summary>
    public string? Password { get; set; }
    /// <summary>The folders to count, separated by commas; INBOX when empty.</summary>
    public string? Folders { get; set; }
}

/// <summary>Mail accounts (Settings › General › Mail). Off by default.</summary>
public sealed partial class MailConfig
{
    public const int MaxAccounts = 4;
    public const int MaxFolders = 5;
    public const int DefaultPort = 993;
    public const int MinEverySec = 60;
    internal const int MaxName = 40;

    /// <summary>Only <c>true</c> turns it on; any other value a hand edit leaves turns it off.</summary>
    [JsonConverter(typeof(OptInBoolJsonConverter))]
    public bool Enabled { get; set; }
    /// <summary>How often each account is counted, in seconds: 120 by default, never less than 60.</summary>
    public int EverySec { get; set; } = 120;
    public List<MailAccount> Accounts { get; set; } = [];

    /// <summary>The folders of an account, as the agent asks for them: INBOX when none is set, at most <see cref="MaxFolders"/>.</summary>
    internal static IReadOnlyList<string> FoldersOf(MailAccount a)
    {
        var list = (a.Folders ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(f => f.Length <= 200 && !f.Any(char.IsControl))
            // INBOX is the one name IMAP compares without case: "inbox" is the same folder and is counted once
            .Select(f => string.Equals(f, "INBOX", StringComparison.OrdinalIgnoreCase) ? "INBOX" : f)
            .Distinct(StringComparer.Ordinal).Take(MaxFolders).ToList();
        return list.Count > 0 ? list : ["INBOX"];
    }

    internal static MailConfig Normalized(MailConfig? c)
    {
        c ??= new();
        c.EverySec = Math.Clamp(c.EverySec <= 0 ? 120 : c.EverySec, MinEverySec, 3600);
        var list = new List<MailAccount>();
        foreach (var a in c.Accounts ?? [])
        {
            if (list.Count >= MaxAccounts) break;
            if (a is not null && Normalized(a) is { } n) list.Add(n);
        }
        // two accounts with one name could not be told apart by a widget or a rule: the later one gets a number that no
        // account has as its own name, so an account a widget or a rule already names keeps its name. An unnamed account
        // is "Mail", never its user name: the name reaches the phone and the log
        static string Fit(string s) => s.Length > MaxName ? s[..MaxName].TrimEnd() : s;
        var wanted = list.Select(n => Fit(n.Name ?? "Mail")).ToList();
        var reserved = new HashSet<string>(wanted, StringComparer.OrdinalIgnoreCase);
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var k = 0; k < list.Count; k++)
        {
            var stem = wanted[k];
            var name = stem;
            for (var i = 2; !names.Add(name); i++)
            {
                var suffix = $" {i}";
                name = stem[..Math.Min(stem.Length, MaxName - suffix.Length)].TrimEnd() + suffix;
                if (reserved.Contains(name)) name = stem; // another account's own name: try the next number
            }
            list[k].Name = name;
        }
        c.Accounts = list;
        return c;
    }

    /// <summary>A usable account (a host and a user name), cleaned; null when it is not one.</summary>
    internal static MailAccount? Normalized(MailAccount a)
    {
        var host = MqttConfig.CleanHost(a.Host);
        var user = Clean(a.Username, 320);
        if (host is null || user is null) return null;
        return new MailAccount
        {
            // "," and "|" separate names in a widget's and a rule's list: a name cannot hold them
            Name = Clean(a.Name is null ? null : Separators().Replace(a.Name, " "), MaxName),
            Host = host,
            Port = a.Port is > 0 and <= 65535 ? a.Port : a.StartTls ? 143 : DefaultPort,
            StartTls = a.StartTls,
            Username = user,
            // "" is kept as is: a password removed on the page, until KeepPasswords has seen it
            Password = a.Password is null ? null : !ValidPassword(a.Password) && a.Password.Length > 0 ? null : a.Password,
            Folders = Clean(a.Folders, 400),
        };
    }

    private static string? Clean(string? text, int max)
    {
        var t = new string((text ?? "").Where(ch => !char.IsControl(ch)).ToArray()).Trim();
        return t.Length == 0 ? null : t.Length > max ? t[..max].TrimEnd() : t;
    }

    /// <summary>The settings page's copy: each account's "passwordSet" instead of its password, as for the MQTT password.</summary>
    internal static void Redact(JsonObject config)
    {
        if (config["mail"]?["accounts"] is not JsonArray accounts) return;
        foreach (var node in accounts)
        {
            if (node is not JsonObject a) continue;
            a["passwordSet"] = a["password"] is JsonValue v && v.TryGetValue<string>(out var p) && p.Length > 0;
            a.Remove("password");
        }
    }

    /// <summary>
    /// A save that leaves an account's password out (the page never had it) keeps the stored one; "" clears it. The password
    /// stays only with the account it was saved for (the same server, port and user name), so it never follows a changed
    /// server to somewhere else.
    /// </summary>
    internal static bool KeepPasswords(AgentConfig? proposed, MailConfig stored)
    {
        if (proposed?.Mail?.Accounts is not { } accounts) return false;
        var kept = false;
        foreach (var a in accounts)
        {
            // a replacement that could not be stored (a control character, only an Apply JSON can bring one) does not
            // replace a working password: it counts as none typed, so the saved one stays. "" still removes it
            if (a?.Password is { Length: > 0 } typed && !ValidPassword(typed)) a.Password = null;
            if (a is { Password: null } && Stored(a, stored)?.Password is { } password) { a.Password = password; kept = true; }
        }
        return kept;
    }

    /// <summary>The account to test: the password typed on the page, or the stored one for the same account.</summary>
    internal static MailAccount? ForTest(MailAccount sent, MailConfig stored)
    {
        var typed = sent.Password is not null;
        var test = Normalized(sent);
        if (test is null || typed) return test;
        test.Password = Stored(test, stored)?.Password;
        return test;
    }

    private static MailAccount? Stored(MailAccount a, MailConfig stored)
    {
        var host = MqttConfig.CleanHost(a.Host);
        var port = a.Port is > 0 and <= 65535 ? a.Port : a.StartTls ? 143 : DefaultPort;
        bool Same(MailAccount s) => s.Port == port && s.StartTls == a.StartTls
            && string.Equals(s.Host, host, StringComparison.OrdinalIgnoreCase) && string.Equals(s.Username, a.Username?.Trim(), StringComparison.Ordinal);
        return stored.Accounts.FirstOrDefault(s => Same(s) && string.Equals(s.Name, a.Name?.Trim(), StringComparison.OrdinalIgnoreCase))
            ?? stored.Accounts.FirstOrDefault(Same);
    }

    /// <summary>A "," or "|" with the spaces around it: one space in its place, other spaces kept as typed.</summary>
    [System.Text.RegularExpressions.GeneratedRegex(@"\s*[,|]\s*")]
    private static partial System.Text.RegularExpressions.Regex Separators();

    /// <summary>A password the agent stores as typed: at most 256 characters, none of them a control character.</summary>
    internal static bool ValidPassword(string p) => p.Length <= 256 && !p.Any(char.IsControl);
}
