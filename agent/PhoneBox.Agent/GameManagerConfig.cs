using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace PhoneBox.Agent;

/// <summary>
/// The GameManager API and image proxy of the GameManager widget (Settings › General › GameManager). Off by default. The
/// addresses, the API key and the proxy's key and salt stay on this computer: none of them is in
/// <see cref="AgentConfig.ToPublic"/> or the log, and the three secrets are write-only even for the settings page, which gets
/// "apiKeySet", "imageProxyKeySet" and "imageProxySaltSet" instead.
/// </summary>
public sealed class GameManagerConfig
{
    internal const int MaxUrl = 2048, MaxKey = 256, MaxHex = 256;
    internal const string DefaultBucket = "m-images";

    /// <summary>Only <c>true</c> turns it on; any other value a hand edit leaves turns it off.</summary>
    [JsonConverter(typeof(OptInBoolJsonConverter))]
    public bool Enabled { get; set; }
    /// <summary>The API's https address, such as https://api.example:8443.</summary>
    public string? Url { get; set; }
    /// <summary>Sent as X-Api-Key. Settings may write it but never read it.</summary>
    public string? ApiKey { get; set; }
    /// <summary>The https address of the image proxy that serves the covers; without it the widget shows initials.</summary>
    public string? ImageProxyUrl { get; set; }
    /// <summary>The proxy's signing key, in hex. Write-only.</summary>
    public string? ImageProxyKey { get; set; }
    /// <summary>The proxy's signing salt, in hex. Write-only.</summary>
    public string? ImageProxySalt { get; set; }
    /// <summary>The storage bucket the covers are in.</summary>
    public string? ImageBucket { get; set; } = DefaultBucket;

    /// <summary>
    /// An address as a base for relative calls; null unless it is https without a login, a query or a fragment. The key goes
    /// in a header, so plain http is never used, not even on the local network.
    /// </summary>
    internal static Uri? ParseServer(string? url)
    {
        var text = (url ?? "").Trim();
        if (text.Length is 0 or > MaxUrl || text.Any(c => c <= ' ' || c is '?' or '#' or '\\')) return null;
        if (!Uri.TryCreate(text.TrimEnd('/') + "/", UriKind.Absolute, out var u)) return null;
        return u.Scheme == "https" && u.Host.Length > 0 && u.UserInfo.Length == 0 ? u : null;
    }

    /// <summary>A key that can go in a header as it is: visible ASCII only.</summary>
    internal static bool UsableKey(string? key) => key is { Length: > 0 and <= MaxKey } && key.All(c => c is > ' ' and < (char)127);

    /// <summary>The bytes of a hex key or salt; null when it is not an even run of hex digits.</summary>
    internal static byte[]? Hex(string? hex) =>
        hex is { Length: > 0 and <= MaxHex } && hex.Length % 2 == 0 && hex.All(char.IsAsciiHexDigit) ? Convert.FromHexString(hex) : null;

    /// <summary>A bucket name as storage services accept it: 3 to 63 lowercase letters, digits, dots and hyphens, a letter or digit at each end.</summary>
    internal static bool UsableBucket(string? b) => b is { Length: >= 3 and <= 63 }
        && b.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c is '.' or '-')
        && char.IsAsciiLetterOrDigit(b[0]) && char.IsAsciiLetterOrDigit(b[^1]) && !b.Contains("..");

    /// <summary>
    /// What is wrong with a typed value, for the save to refuse; null when all are usable or empty. One that is stored already
    /// (a hand edit) is refused only when GameManager is turned on, so it does not block saving other settings.
    /// </summary>
    internal static string? Invalid(GameManagerConfig? c, GameManagerConfig stored)
    {
        if (c is null) return null;
        var turnedOn = c.Enabled && !stored.Enabled;
        bool Check(string? sent, string? kept, Func<string, bool> ok) =>
            Trimmed(sent) is { } v && (turnedOn || v != Trimmed(kept)) && !ok(v);
        if (Check(c.Url, stored.Url, v => ParseServer(v) is not null))
            return "The GameManager API address must start with https://";
        if (Check(c.ApiKey, stored.ApiKey, UsableKey))
            return "The GameManager API key can only have letters, digits and symbols, without spaces";
        if (Check(c.ImageProxyUrl, stored.ImageProxyUrl, v => ParseServer(v) is not null))
            return "The GameManager image proxy address must start with https://";
        if (Check(c.ImageProxyKey, stored.ImageProxyKey, v => Hex(v) is not null) || Check(c.ImageProxySalt, stored.ImageProxySalt, v => Hex(v) is not null))
            return "The GameManager image proxy key and salt must be hex digits";
        if (Check(c.ImageBucket, stored.ImageBucket, UsableBucket))
            return "The GameManager image bucket can only have lowercase letters, digits, dots and hyphens (3 to 63)";
        return null;
    }

    /// <summary>Trims only: a value a hand edit got wrong stays to be corrected, and is never used.</summary>
    internal static GameManagerConfig Normalized(GameManagerConfig? c)
    {
        c ??= new();
        c.Url = Trimmed(c.Url);
        c.ApiKey = Trimmed(c.ApiKey);
        c.ImageProxyUrl = Trimmed(c.ImageProxyUrl);
        c.ImageProxyKey = Trimmed(c.ImageProxyKey);
        c.ImageProxySalt = Trimmed(c.ImageProxySalt);
        c.ImageBucket = Trimmed(c.ImageBucket) ?? DefaultBucket;
        return c;
    }

    private static string? Trimmed(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    private static readonly string[] Secrets = ["apiKey", "imageProxyKey", "imageProxySalt"];

    /// <summary>The settings page's copy: "apiKeySet", "imageProxyKeySet" and "imageProxySaltSet" instead of the secrets.</summary>
    internal static void Redact(JsonObject config)
    {
        if (config["gameManager"] is not JsonObject g) return;
        foreach (var name in Secrets)
        {
            var set = g[name] is JsonValue v && v.TryGetValue<string>(out var s) && s.Length > 0;
            g.Remove(name);
            g[name + "Set"] = set;
        }
    }

    /// <summary>
    /// A save without a secret (the page never had it) keeps the stored one, but only for the address it was saved for: the
    /// API key for the API address, the proxy key and salt for the proxy address. "" clears it.
    /// </summary>
    internal static bool KeepSecrets(AgentConfig? proposed, GameManagerConfig stored)
    {
        if (proposed?.GameManager is not { } g) return false;
        var kept = false;
        if (g.ApiKey is null && stored.ApiKey is { } key && SettingsSecrets.SameAddress(g.Url, stored.Url)) { g.ApiKey = key; kept = true; }
        if (SettingsSecrets.SameAddress(g.ImageProxyUrl, stored.ImageProxyUrl))
        {
            if (g.ImageProxyKey is null && stored.ImageProxyKey is { } k) { g.ImageProxyKey = k; kept = true; }
            if (g.ImageProxySalt is null && stored.ImageProxySalt is { } s) { g.ImageProxySalt = s; kept = true; }
        }
        return kept;
    }
}
