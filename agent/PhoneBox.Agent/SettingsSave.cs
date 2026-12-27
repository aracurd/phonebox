using System.Text.Json;

namespace PhoneBox.Agent;

/// <summary>
/// The part of the settings page's save (PUT /api/settings) that depends on the stored settings: the keys, tokens and
/// trusted USB phones a save without them keeps, and the checks that read them. Kept separate from the HTTP endpoint
/// so it can run again on the settings read under the commit lock, and be tested directly.
/// </summary>
internal static class SettingsSave
{
    /// <summary>How often an unversioned save is prepared again when a change made without the commit lock came between
    /// its read and its write.</summary>
    internal const int Attempts = 3;

    /// <summary>A Steam profile URL that has to be looked up before the save, with the API key to look it up with.</summary>
    internal sealed record SteamLookup(string Profile, string ApiKey);

    /// <summary>The body to write and the settings it holds; or the error to answer with (400); or the Steam lookup the
    /// save needs first.</summary>
    internal sealed record Prepared(string Body, AgentConfig? Proposed, string? Error = null, SteamLookup? Steam = null);

    /// <summary>
    /// The body as it is written: with the stored keys and tokens back in for a client that left them out (a page that
    /// got them redacted, or an older one), checked against <paramref name="current"/>. <paramref name="steamId"/> is
    /// the account id already looked up for the body's Steam profile URL; without it, a profile URL asks for a lookup.
    /// </summary>
    internal static Prepared Prepare(string rawBody, AgentConfig current, string? steamId = null)
    {
        AgentConfig? proposed = null;
        try { proposed = JsonSerializer.Deserialize<AgentConfig>(rawBody, ConfigStore.ReadOpts); }
        catch (JsonException) { }
        var body = rawBody;
        // /api/settings redacts the keys and tokens for callers that are not the same-origin desktop page.
        // Keep the configured ones if that redacted (or older) client sends them back as missing/null.
        if (SettingsSecrets.Keep(proposed, current, body))
            body = JsonSerializer.Serialize(proposed, ConfigStore.WriteOpts);
        // a calendar, feed or website row left without an address that none could be kept for: said, not saved empty
        if (SettingsSecrets.MissingAddress(proposed, current, rawBody) is { } addressError)
            return new(body, proposed, addressError);
        // the trusted USB phones change only through Trust (UsbTrustApi): a save from a page that loaded them earlier, or from a
        // script that leaves them out, keeps them as they are
        if (UsbTrustApi.KeepTrusted(proposed, current))
            body = JsonSerializer.Serialize(proposed, ConfigStore.WriteOpts);
        // after the stored keys are back in: a webhook key equal to a Wi-Fi key that was left out counts too
        if (Program.LanKeysShared(body))
            return new(body, proposed, "The Wi-Fi key and the webhook key must be different: make a new key for one of them");
        // the page never has the MQTT password, the Slack token, the Ollama or Jellyfin key or the printers' keys and codes: a save without one keeps it
        // (a printer's or Jellyfin's only for the address it was saved for), an empty one removes it
        if (ConfigStore.KeepWriteOnly(proposed, current))
            body = JsonSerializer.Serialize(proposed, ConfigStore.WriteOpts);
        // a typed site that cannot be used must not be dropped on save: report it while the user can still fix it
        if (WebsiteConfig.Invalid(proposed?.Websites) is { } siteError)
            return new(body, proposed, siteError);
        if (JellyfinConfig.Invalid(proposed?.Jellyfin, current.Jellyfin) is { } jellyfinError)
            return new(body, proposed, jellyfinError);
        if (GameManagerConfig.Invalid(proposed?.GameManager, current.GameManager) is { } gameManagerError)
            return new(body, proposed, gameManagerError);
        if (KodiConfig.Invalid(proposed?.Kodi, current.Kodi) is { } kodiError)
            return new(body, proposed, kodiError);
        if (proposed?.MediaArtworkOrigin is { } artOrigin && !string.IsNullOrWhiteSpace(artOrigin)
            && ConfigStore.NormalizeMediaArtworkOrigin(artOrigin) is null)
            return new(body, proposed, "Enter an HTTP(S) artwork server origin with only a scheme, host and optional port.");
        if (ComputerTimeConfig.Invalid(proposed?.ComputerTime) is { } timeError)
            return new(body, proposed, timeError);
        // a translation correction that breaks the rules is refused, never dropped
        if (TranslationOverrides.Invalid(proposed?.Translations) is { } translationError)
            return new(body, proposed, translationError);
        if (proposed?.Steam is { } steam)
        {
            steam.SteamId = string.IsNullOrWhiteSpace(steam.SteamId) ? null : steam.SteamId.Trim();
            if (steam.SteamId is { } profile && (profile.Length != 17 || !profile.All(char.IsAsciiDigit)))
            {
                if (!steam.Enabled || !SteamMonitor.WidgetWanted(proposed))
                    return new(body, proposed, "Add a Steam widget to an enabled page and enable Steam before saving a profile URL");
                if (string.IsNullOrWhiteSpace(steam.ApiKey))
                    return new(body, proposed, "Enter your Steam Web API key before saving a profile URL");
                if (steamId is null) return new(body, proposed, Steam: new(profile, steam.ApiKey));
                steam.SteamId = steamId;
                body = JsonSerializer.Serialize(proposed, ConfigStore.WriteOpts);
            }
        }
        return new(body, proposed);
    }

    /// <summary>
    /// Prepares <paramref name="rawBody"/> against the settings stored right now and writes it, for a caller that holds
    /// <see cref="Program.IconCommit"/>. A save that ended while this one was on its way (another tab, a script) is then
    /// where the kept keys, tokens and trusted phones come from, not the settings read when the request arrived. The
    /// write is checked against the version just read, so a change made without that lock in between (a phone blocked,
    /// a USB phone trusted) is not overwritten either: an unversioned save is then prepared again, up to
    /// <see cref="Attempts"/> times, and a versioned one gets the conflict it gets anyway.
    /// </summary>
    /// <param name="steamId">The account id looked up for the body's Steam profile URL, if it has one. The body is the
    /// one the lookup was asked for, so its profile URL is the same here.</param>
    /// <param name="beforeWrite">Runs between the read and the write; tests change the settings there.</param>
    internal static (string? Error, long Version, AgentConfig? Proposed) Commit(ConfigStore cfg, string rawBody,
        long? expected, string? steamId = null, Action? beforeWrite = null, bool settingsPage = false)
    {
        for (var attempt = 1; ; attempt++)
        {
            var (current, liveVersion) = cfg.GetLive();
            // a versioned save that is already out of date gets its conflict first, as before: not a check failing on
            // settings it never saw. A key that only switched a setting meanwhile (builtin:notify-sound) is no conflict
            Action<AgentConfig>? switches = null;
            if (expected is { } version && version != liveVersion && (switches = cfg.SwitchesBetween(version, liveVersion)) is null)
            {
                // written again since the read above: that may have been such a key too, so look once more
                if (attempt < Attempts && cfg.Version != liveVersion) continue;
                return (ConfigStore.Conflict, 0, null);
            }
            var prepared = Prepare(rawBody, current, steamId);
            if (prepared.Error is { } error) return (error, 0, null);
            if (switches is not null) prepared = WithSwitches(prepared, switches);
            beforeWrite?.Invoke();
            var err = cfg.Save(prepared.Body, liveVersion, out var savedVersion, replaceUnreadable: settingsPage);
            // written in between: an unversioned save starts again, a versioned one is judged again above
            if (err == ConfigStore.Conflict && attempt < Attempts) continue;
            return (err, savedVersion, prepared.Proposed);
        }
    }

    private static Prepared WithSwitches(Prepared prepared, Action<AgentConfig> switches)
    {
        AgentConfig? page;
        try { page = JsonSerializer.Deserialize<AgentConfig>(prepared.Body, ConfigStore.ReadOpts); }
        catch (JsonException) { return prepared; } // the save says what is wrong with it
        if (page is null) return prepared;
        page.Display ??= new();
        page.PhoneMic ??= new();
        switches(page);
        return prepared with { Body = JsonSerializer.Serialize(page, ConfigStore.WriteOpts) };
    }
}
