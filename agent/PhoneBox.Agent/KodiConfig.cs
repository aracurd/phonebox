using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace PhoneBox.Agent;

/// <summary>
/// The Kodi whose playback Now playing shows too (Settings › Now playing › Kodi, #1278). Off by default. The address, the
/// user name and the password stay on this computer: none of them is in <see cref="AgentConfig.ToPublic"/> or the log, and
/// the password is write-only even for the settings page, which gets "passwordSet" instead.
/// </summary>
public sealed class KodiConfig
{
    internal const int DefaultPort = 8080, MaxUser = 128, MaxPassword = 256;

    /// <summary>Only <c>true</c> turns it on; any other value a hand edit leaves turns it off.</summary>
    [JsonConverter(typeof(OptInBoolJsonConverter))]
    public bool Enabled { get; set; }
    /// <summary>The name or address of the computer Kodi runs on. Only the local network: the password is sent over http.</summary>
    public string? Host { get; set; }
    /// <summary>The port of Kodi's web server.</summary>
    public int Port { get; set; } = DefaultPort;
    public string? User { get; set; }
    /// <summary>Settings may write it but never read it.</summary>
    public string? Password { get; set; }

    /// <summary>Kodi's web server as a base for relative calls; null unless the host is a name or a local address.</summary>
    internal static Uri? Server(KodiConfig? c)
    {
        if (c is null || c.Port is <= 0 or > 65535 || MqttConfig.CleanHost(c.Host) is not { } host || KlipperConfig.IsPublicLiteral(host)) return null;
        var literal = IPAddress.TryParse(host, out var ip) && ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6;
        return Uri.TryCreate($"http://{(literal ? $"[{host}]" : host)}:{c.Port}/", UriKind.Absolute, out var u) ? u : null;
    }

    /// <summary>What goes after "Basic " in the sign-in header; null without a user name and a password.</summary>
    internal static string? Login(string? user, string? password) =>
        string.IsNullOrEmpty(user) && string.IsNullOrEmpty(password) ? null : Convert.ToBase64String(Encoding.UTF8.GetBytes($"{user}:{password}"));

    /// <summary>
    /// What is wrong with a typed address, for the save to refuse; null when it is usable or empty. One that is stored
    /// already (a hand edit) is refused only when Kodi is turned on, so it does not block saving other settings.
    /// </summary>
    internal static string? Invalid(KodiConfig? c, KodiConfig stored)
    {
        if (c is null || Trimmed(c.Host) is null) return null;
        c.Port = PortOf(c); // an emptied field is Kodi's own port, not a wrong address
        var changed = Trimmed(c.Host) != Trimmed(stored.Host) || c.Port != stored.Port;
        return (changed || (c.Enabled && !stored.Enabled)) && Server(c) is null
            ? "The Kodi address must be the name or the address of a computer on your local network, without http://" : null;
    }

    /// <summary>Trims only: an address a hand edit got wrong stays to be corrected, and is never used (see <see cref="Server"/>).</summary>
    internal static KodiConfig Normalized(KodiConfig? c)
    {
        c ??= new();
        c.Host = Trimmed(c.Host);
        c.Port = PortOf(c);
        c.User = Usable(Trimmed(c.User), MaxUser) is { } user && !user.Contains(':') ? user : null; // ":" ends the name in the header
        c.Password = Usable(c.Password, MaxPassword);
        return c;
    }

    private static int PortOf(KodiConfig c) => c.Port is > 0 and <= 65535 ? c.Port : DefaultPort;
    private static string? Trimmed(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
    private static string? Usable(string? s, int max) => s is { Length: > 0 } && s.Length <= max && !s.Any(char.IsControl) ? s : null;

    /// <summary>The settings page's copy: "passwordSet" instead of the password.</summary>
    internal static void Redact(JsonObject config)
    {
        if (config["kodi"] is not JsonObject k) return;
        var set = k["password"] is JsonValue v && v.TryGetValue<string>(out var password) && password.Length > 0;
        k.Remove("password");
        k["passwordSet"] = set;
    }

    /// <summary>
    /// A save without a password (the page never had it) keeps the stored one, but only for the address and the user name
    /// it was saved for, so it cannot be sent to another computer; "" clears it.
    /// </summary>
    internal static bool KeepPassword(AgentConfig? proposed, KodiConfig stored)
    {
        if (proposed?.Kodi is not { Password: null } k || PasswordFor(k, stored) is not { } password) return false;
        k.Password = password;
        return true;
    }

    /// <summary>The password to use for what the settings page sent: the typed one, or the stored one for the same Kodi.</summary>
    internal static string? PasswordFor(KodiConfig sent, KodiConfig stored)
    {
        if (sent.Password is not null) return Usable(sent.Password, MaxPassword);
        return string.Equals(Trimmed(sent.Host), Trimmed(stored.Host), StringComparison.OrdinalIgnoreCase) && PortOf(sent) == PortOf(stored)
            && Trimmed(sent.User) == Trimmed(stored.User) ? stored.Password : null;
    }
}
