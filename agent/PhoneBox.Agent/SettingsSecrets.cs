using System.Text.Json;
using System.Text.Json.Nodes;

namespace PhoneBox.Agent;

/// <summary>
/// The keys and tokens in the settings that only the desktop settings page gets back. Every other caller of
/// GET /api/settings gets the settings without them, and a save that leaves them out keeps the stored ones.
/// <para>
/// This keeps secrets out of plain reads (scripts, add-ons, tools that fetch local addresses). It is not a login: a
/// program on this computer can send the page's headers itself, and can save settings. The local port has no password
/// (SECURITY.md). The MQTT password and the Slack token are write-only for the page too and are handled on their own.
/// </para>
/// </summary>
internal static class SettingsSecrets
{
    private static readonly (string Section, string Field)[] Fields =
    [
        ("lan", "token"), ("lan", "webhookToken"),
        ("homeAssistant", "token"),
        ("obs", "password"),
        ("discord", "clientSecret"),
        ("steam", "apiKey"),
        ("controls", "spotifyToken"), ("controls", "spotifyRefreshToken"), ("controls", "plexToken"),
        ("photos", "immichKey"),
    ];

    /// <summary>A same-origin fetch by the settings page, as browsers mark it. The phone's proxy and scripts send no such headers.</summary>
    internal static bool IsSettingsPage(bool localPort, IHeaderDictionary headers) =>
        localPort && headers["Sec-Fetch-Site"] == "same-origin" && headers["Sec-Fetch-Mode"] == "cors" && headers["Sec-Fetch-Dest"] == "empty";

    /// <summary>
    /// Takes the keys and tokens out of the settings before they are sent. A new secret in the settings needs a line here:
    /// <c>SettingsSecretsTests</c> looks for one that was left out.
    /// </summary>
    internal static void RedactFor(JsonObject settings, bool settingsPage)
    {
        // Only a same-origin browser fetch from the desktop settings page gets the keys and tokens.
        if (!settingsPage) Redact(settings);
        // the MQTT password is write-only for everyone, the desktop settings page included: it gets "passwordSet" instead
        MqttConfig.Redact(settings);
        SlackConfig.Redact(settings); // the Slack token too: "tokenSet" instead
        OllamaConfig.Redact(settings); // and the Ollama API key: "apiKeySet" instead
        BasaltConfig.Redact(settings); // and the Basalt engine API key: "apiKeySet" instead
        ZaiConfig.Redact(settings); // and the Z.ai API key: "apiKeySet" instead
        MiniMaxConfig.Redact(settings); // and the MiniMax subscription key: "apiKeySet" instead
        OpenCodeGoConfig.Redact(settings); // and the OpenCode Go API key: "apiKeySet" instead
        KimiConfig.Redact(settings); // and the Kimi for Coding API key: "apiKeySet" instead
        StepFunConfig.Redact(settings); // and the StepFun API key: "apiKeySet" instead
        NanConfig.Redact(settings); // and the NaN Builders API key: "apiKeySet" instead
        QuotaAccountsConfig.Redact(settings); // and the keys of the other accounts: "apiKeySet" instead
        KlipperConfig.Redact(settings); // and each Klipper printer's API key: "apiKeySet" instead
        BambuConfig.Redact(settings); // and each Bambu printer's access code: "accessCodeSet" instead
        OctoPrintConfig.Redact(settings); // and each OctoPrint printer's API key: "apiKeySet" instead
        TrueNasConfig.Redact(settings); // and each TrueNAS server's API key: "apiKeySet" instead
        TrelloConfig.Redact(settings); // and the Trello key and token: "keySet" and "tokenSet" instead
        GiteaConfig.Redact(settings); // and the Gitea access token: "tokenSet" instead
        MailConfig.Redact(settings); // and each mail account's password: "passwordSet" instead
        JellyfinConfig.Redact(settings); // and the Jellyfin API key: "apiKeySet" instead
        GameManagerConfig.Redact(settings);
        KodiConfig.Redact(settings); // and the Kodi password: "passwordSet" instead
    }

    internal static void Redact(JsonObject settings)
    {
        foreach (var (section, field) in Fields)
            if (settings[section] is JsonObject o) o.Remove(field);
        // each remote Claude Code machine's key; its id and name stay, so a save without the key keeps it (see Keep)
        if (settings["claude"] is JsonObject claude && claude["remoteMachines"] is JsonArray machines)
            foreach (var m in machines)
                if (m is JsonObject mo) mo.Remove("key");
        // each IP camera's address, which usually carries its user:password@; its id stays, so a save without it keeps it
        if (settings["cameras"] is JsonObject cameras && cameras["sources"] is JsonArray sources)
            foreach (var c in sources)
                if (c is JsonObject co) co.Remove("url");
        // and the calendar, feed and website addresses, a secret in themselves (a private calendar's address is its key):
        // ids, names and the rest stay, so a save without them keeps them the same way
        foreach (var rows in new[] { settings["calendars"], settings["feeds"], (settings["websites"] as JsonObject)?["sites"] })
            if (rows is JsonArray list)
                foreach (var row in list)
                    if (row is JsonObject ro) ro.Remove("url");
    }

    /// <summary>
    /// A calendar, feed or website row the body sends without its address (none, or null) that matches no stored row (its
    /// id is new, or it has none): the save is refused, naming the row, rather than kept without an address. A stored row
    /// of the same id keeps what it had, an empty address too (a row the settings page added and left blank). A calendar
    /// or feed is cleared with "", a website row only by removing it.
    /// </summary>
    internal static string? MissingAddress(AgentConfig? proposed, AgentConfig stored, string body)
    {
        if (proposed is null) return null;
        static string Id(string? id) => (id ?? "").Trim().ToLowerInvariant();
        string? Missing<T>(List<T>? rows, List<T>? oldRows, string[] path, Func<T, string?> id, Func<T, string?> url, Func<T, string?> name,
            string kind, string remove)
        {
            if (rows is null) return null;
            foreach (var i in RowsWithoutUrl(body, path))
                if (i < rows.Count && rows[i] is { } row && url(row) is null or ""
                    && !(Id(id(row)) is { Length: > 0 } rowId && (oldRows ?? []).Any(o => o is not null && Id(id(o)) == rowId)))
                    return $"The {kind} \"{(name(row) is { Length: > 0 } n ? n : $"#{i + 1}")}\" has no address: send it with its url, or {remove}";
            return null;
        }
        return Missing(proposed.Calendars, stored.Calendars, ["calendars"], c => c.Id, c => c.Url, c => c.Name, "calendar", "\"\" to remove it")
            ?? Missing(proposed.Feeds, stored.Feeds, ["feeds"], f => f.Id, f => f.Url, f => f.Name, "feed", "\"\" to remove it")
            ?? Missing(proposed.Websites?.Sites, stored.Websites?.Sites, ["websites", "sites"], w => w.Id, w => w.Url, w => w.Name, "website", "remove the row");
    }

    /// <summary>
    /// Puts back the stored secrets that <paramref name="proposed"/> (read from <paramref name="body"/>) leaves out; "" clears
    /// one. A secret that is sent to an address the user enters is kept only for that address, so a save that changes the
    /// address without knowing the secret cannot have it sent somewhere else.
    /// </summary>
    internal static bool Keep(AgentConfig? proposed, AgentConfig stored, string body)
    {
        if (proposed is null) return false;
        var kept = false;
        string? Or(string? value, string? old, bool allowed = true)
        {
            if (value is not null || string.IsNullOrEmpty(old) || !allowed) return value;
            kept = true;
            return old;
        }

        proposed.Lan ??= new();
        proposed.Lan.Token = Or(proposed.Lan.Token, stored.Lan.Token);
        proposed.Lan.WebhookToken = Or(proposed.Lan.WebhookToken, stored.Lan.WebhookToken);
        // a remote Claude Code machine sent without its key keeps the stored key of the same id ("" makes a new one)
        if (proposed.Claude?.RemoteMachines is { } machines && stored.Claude?.RemoteMachines is { } oldMachines)
            foreach (var m in machines)
                if (m is not null && m.Key is null && oldMachines.FirstOrDefault(o => o.Id.Length > 0 && o.Id == m.Id) is { } old)
                    m.Key = Or(m.Key, old.Key);
        if (proposed.HomeAssistant is { } ha && stored.HomeAssistant is { } oldHa)
            ha.Token = Or(ha.Token, oldHa.Token, SameAddress(ha.Url, oldHa.Url));
        if (proposed.Obs is { } obs && stored.Obs is { } oldObs)
            obs.Password = Or(obs.Password, oldObs.Password, SameAddress(ObsAddress(obs.Url), ObsAddress(oldObs.Url)));
        if (proposed.Discord is { } discord && stored.Discord is { } oldDiscord)
            discord.ClientSecret = Or(discord.ClientSecret, oldDiscord.ClientSecret);
        if (proposed.Steam is { } steam && stored.Steam is { } oldSteam)
            steam.ApiKey = Or(steam.ApiKey, oldSteam.ApiKey);
        if (proposed.Controls is { } controls && stored.Controls is { } oldControls)
        {
            controls.SpotifyToken = Or(controls.SpotifyToken, oldControls.SpotifyToken);
            controls.SpotifyRefreshToken = Or(controls.SpotifyRefreshToken, oldControls.SpotifyRefreshToken);
            controls.PlexToken = Or(controls.PlexToken, oldControls.PlexToken, SameAddress(controls.PlexUrl, oldControls.PlexUrl));
        }
        // the Immich key is never null once read, so whether the body had one decides
        if (proposed.Photos is { } photos && stored.Photos is { } oldPhotos)
            photos.ImmichKey = Or(HasValue(body, "photos", "immichKey") ? photos.ImmichKey ?? "" : null, oldPhotos.ImmichKey,
                SameAddress(photos.ImmichUrl, oldPhotos.ImmichUrl)) ?? "";
        // a calendar, feed or website sent without its address keeps the stored address of the same id; a row with a new
        // id, or none, gets none (MissingAddress then refuses the save). A row with its address is taken as it is, with or
        // without an id: an older settings page, a settings file from a backup or another computer.
        static string Id(string? id) => (id ?? "").Trim().ToLowerInvariant();
        void KeepUrls<T>(List<T>? rows, List<T>? oldRows, string[] path, Func<T, string?> id, Func<T, string?> url, Action<T, string> set)
        {
            if (rows is null || oldRows is null) return;
            foreach (var i in RowsWithoutUrl(body, path))
                if (i < rows.Count && rows[i] is { } row && string.IsNullOrEmpty(url(row)) && Id(id(row)) is { Length: > 0 } rowId
                    && oldRows.FirstOrDefault(o => o is not null && Id(id(o)) == rowId) is { } old && url(old) is { Length: > 0 } oldUrl)
                {
                    set(row, oldUrl);
                    kept = true;
                }
        }
        KeepUrls(proposed.Calendars, stored.Calendars, ["calendars"], c => c.Id, c => c.Url, (c, u) => c.Url = u);
        KeepUrls(proposed.Feeds, stored.Feeds, ["feeds"], f => f.Id, f => f.Url, (f, u) => f.Url = u);
        KeepUrls(proposed.Websites?.Sites, stored.Websites?.Sites, ["websites", "sites"], w => w.Id, w => w.Url, (w, u) => w.Url = u);
        // a camera sent without its address keeps the stored address of the same id and kind; a row with a new id gets none
        if (proposed.Cameras?.Sources is { } cameras && stored.Cameras?.Sources is { } oldCameras)
            foreach (var i in RowsWithoutUrl(body, ["cameras", "sources"]))
                // ids are compared as the settings store them (trimmed, lower case); a row with no id gets a new one later
                if (i < cameras.Count && cameras[i] is { } cam && string.IsNullOrEmpty(cam.Url) && (cam.Id ?? "").Trim().ToLowerInvariant() is { Length: > 0 } id
                    && oldCameras.FirstOrDefault(o => o.Id == id && CameraKind(o.Kind) == CameraFeeds.RtspKind && CameraKind(cam.Kind) == CameraFeeds.RtspKind) is { Url.Length: > 0 } old)
                {
                    cam.Url = old.Url;
                    kept = true;
                }
        return kept;
    }

    /// <summary>A camera's kind as the settings store it: only the screen and a tab are kinds of their own, anything else is an IP camera.</summary>
    private static string CameraKind(string? kind) => kind?.Trim() switch
    {
        CameraFeeds.DesktopKind => CameraFeeds.DesktopKind,
        CameraFeeds.TabKind => CameraFeeds.TabKind,
        _ => CameraFeeds.RtspKind,
    };

    /// <summary>
    /// The places in the list at <paramref name="path"/> (cameras.sources, calendars, …) of the JSON whose rows give no
    /// address (none, or null), names in any letter case and a repeated member read last-wins, as the settings are read.
    /// </summary>
    private static List<int> RowsWithoutUrl(string body, string[] path)
    {
        List<int> rows = [];
        try
        {
            using var doc = JsonDocument.Parse(body, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            JsonElement? sources = doc.RootElement;
            foreach (var name in path)
            {
                if (sources is not { ValueKind: JsonValueKind.Object } parent) return rows;
                sources = null;
                foreach (var s in parent.EnumerateObject())
                    if (s.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) sources = s.Value;
            }
            if (sources is not { ValueKind: JsonValueKind.Array } list) return rows;
            var i = 0;
            foreach (var row in list.EnumerateArray())
            {
                if (row.ValueKind == JsonValueKind.Object)
                {
                    var has = false;
                    foreach (var f in row.EnumerateObject())
                        if (f.Name.Equals("url", StringComparison.OrdinalIgnoreCase)) has = f.Value.ValueKind != JsonValueKind.Null;
                    if (!has) rows.Add(i);
                }
                i++;
            }
        }
        catch (JsonException) { }
        return rows;
    }

    /// <summary>OBS's address as it will be used: an empty one is the default the settings put back.</summary>
    private static string ObsAddress(string? url) => string.IsNullOrWhiteSpace(url) ? ObsConfig.DefaultUrl : url;

    /// <summary>
    /// Whether two addresses are the same destination: the scheme and the host in any letter case (DNS ignores it), the
    /// port, and the user part, path and query exactly, since a server can tell those apart. Spaces around it and a
    /// trailing / at the end of the path don't count; one in the query does.
    /// </summary>
    internal static bool SameAddress(string? a, string? b)
    {
        string x = (a ?? "").Trim(), y = (b ?? "").Trim();
        if (!Uri.TryCreate(x, UriKind.Absolute, out var ux) || !Uri.TryCreate(y, UriKind.Absolute, out var uy))
            return string.Equals(x.TrimEnd('/'), y.TrimEnd('/'), StringComparison.Ordinal);
        return string.Equals(ux.Scheme, uy.Scheme, StringComparison.OrdinalIgnoreCase)
            && string.Equals(ux.IdnHost, uy.IdnHost, StringComparison.OrdinalIgnoreCase)
            && ux.Port == uy.Port
            && string.Equals(ux.UserInfo, uy.UserInfo, StringComparison.Ordinal)
            && string.Equals(ux.AbsolutePath.TrimEnd('/'), uy.AbsolutePath.TrimEnd('/'), StringComparison.Ordinal)
            && string.Equals(ux.Query, uy.Query, StringComparison.Ordinal);
    }

    /// <summary>Whether the JSON gives section.field a value other than null, with names in any letter case, as the settings are read.</summary>
    private static bool HasValue(string body, string section, string field)
    {
        try
        {
            using var doc = JsonDocument.Parse(body, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return false;
            var has = false;
            foreach (var s in doc.RootElement.EnumerateObject())
            {
                if (!s.Name.Equals(section, StringComparison.OrdinalIgnoreCase)) continue;
                has = false; // a repeated member is read last-wins
                if (s.Value.ValueKind != JsonValueKind.Object) continue;
                foreach (var f in s.Value.EnumerateObject())
                    if (f.Name.Equals(field, StringComparison.OrdinalIgnoreCase)) has = f.Value.ValueKind != JsonValueKind.Null;
            }
            return has;
        }
        catch (JsonException) { return false; }
    }
}
