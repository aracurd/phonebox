using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http;
using PhoneBox.Agent;
using Xunit;

/// <summary>The keys and tokens that only the desktop settings page gets back, and that a save without them keeps.</summary>
public class SettingsSecretsTests
{
    private const string Full = """
        {
          "lan": { "enabled": true, "token": "secret-1", "webhookToken": "secret-2" },
          "homeAssistant": { "url": "http://ha.local:8123", "token": "secret-3" },
          "obs": { "url": "ws://127.0.0.1:4455", "password": "secret-4" },
          "discord": { "clientId": "1", "clientSecret": "secret-5" },
          "steam": { "apiKey": "secret-6" },
          "controls": { "spotifyToken": "secret-7", "spotifyRefreshToken": "secret-8", "plexUrl": "http://plex.local:32400", "plexToken": "secret-9" },
          "photos": { "immichUrl": "http://immich.local", "immichKey": "secret-10" }
        }
        """;

    private static AgentConfig Read(string json) => JsonSerializer.Deserialize<AgentConfig>(json, ConfigStore.ReadOpts)!;
    private static JsonObject Json(AgentConfig c) => JsonSerializer.SerializeToNode(c, ConfigStore.WriteOpts)!.AsObject();

    private static string Redacted()
    {
        var json = Json(Read(Full));
        SettingsSecrets.Redact(json);
        return json.ToJsonString(ConfigStore.WriteOpts);
    }

    [Fact]
    public void RedactLeavesNoSecretAndKeepsTheRest()
    {
        Assert.Contains("secret-10", Json(Read(Full)).ToJsonString());
        var redacted = Redacted();
        Assert.DoesNotContain("secret-", redacted);
        Assert.Contains("ha.local", redacted);
        Assert.Contains("plex.local", redacted);
    }

    [Fact]
    public void ARedactedCopySavedBackKeepsEverySecret()
    {
        var body = Redacted();
        var proposed = Read(body);
        Assert.True(SettingsSecrets.Keep(proposed, Read(Full), body));
        Assert.Equal(Json(Read(Full)).ToJsonString(), Json(proposed).ToJsonString());
    }

    [Fact]
    public void AnEmptySecretClearsIt()
    {
        var body = Full;
        for (var i = 10; i >= 1; i--) body = body.Replace($"\"secret-{i}\"", "\"\"");
        var proposed = Read(body);
        Assert.False(SettingsSecrets.Keep(proposed, Read(Full), body));
        Assert.DoesNotContain("secret-", Json(proposed).ToJsonString());
    }

    [Fact]
    public void ANewSecretReplacesTheStoredOne()
    {
        var body = Full.Replace("secret-", "other-");
        var proposed = Read(body);
        Assert.False(SettingsSecrets.Keep(proposed, Read(Full), body));
        Assert.DoesNotContain("secret-", Json(proposed).ToJsonString());
        Assert.Equal("other-10", proposed.Photos.ImmichKey);
    }

    // A save from a client that never had the secret (a script, an add-on) changes the address the secret is sent to: the
    // stored secret is dropped, not kept for the new address. Everything else in the body is the redacted copy, so the
    // other secrets show that only the one tied to the changed address goes.
    [Theory]
    [InlineData("http://ha.local:8123", "http://elsewhere.example:8123", "secret-3")]
    [InlineData("ws://127.0.0.1:4455", "ws://elsewhere.example:4455", "secret-4")]
    [InlineData("http://plex.local:32400", "http://elsewhere.example:32400", "secret-9")]
    [InlineData("http://immich.local", "http://elsewhere.example", "secret-10")]
    public void ChangingTheAddressWithoutTheSecretClearsIt(string from, string to, string dropped)
    {
        var body = Redacted();
        Assert.Contains(from, body);
        body = body.Replace(from, to);
        var proposed = Read(body);
        SettingsSecrets.Keep(proposed, Read(Full), body);
        var saved = Json(proposed).ToJsonString();
        Assert.Contains(to, saved);
        Assert.DoesNotContain($"\"{dropped}\"", saved);
        foreach (var other in new[] { "secret-1", "secret-2", "secret-3", "secret-4", "secret-5", "secret-6", "secret-7", "secret-8", "secret-9", "secret-10" }.Where(s => s != dropped))
            Assert.Contains($"\"{other}\"", saved);
    }

    [Fact]
    public void ChangingTheAddressAndSendingTheSecretKeepsTheNewOne()
    {
        var body = Redacted().Replace("http://ha.local:8123", "http://elsewhere.example:8123")
            .Replace("\"homeAssistant\": {", "\"homeAssistant\": { \"token\": \"typed-again\",");
        var proposed = Read(body);
        SettingsSecrets.Keep(proposed, Read(Full), body);
        Assert.Equal("typed-again", proposed.HomeAssistant.Token);
    }

    [Fact]
    public void ATrailingSlashAndLetterCaseAreTheSameAddress()
    {
        const string body = """{"HomeAssistant":{"url":"http://HA.local:8123/"},"Photos":{"immichUrl":"http://immich.local/","ImmichKey":null}}""";
        var proposed = Read(body);
        Assert.True(SettingsSecrets.Keep(proposed, Read(Full), body));
        Assert.Equal("secret-3", proposed.HomeAssistant.Token);
        Assert.Equal("secret-10", proposed.Photos.ImmichKey);
    }

    [Theory]
    [InlineData("", "secret-4")] // an empty address is the default one OBS is at already
    [InlineData("ws://other.local:4455", null)] // another address: the stored password stays behind
    public void AnEmptyObsAddressIsTheDefaultOne(string url, string? kept)
    {
        var body = $$"""{ "obs": { "url": "{{url}}" } }""";
        var proposed = Read(body);
        SettingsSecrets.Keep(proposed, Read(Full), body);
        Assert.Equal(kept, string.IsNullOrEmpty(proposed.Obs.Password) ? null : proposed.Obs.Password);
    }

    [Theory]
    [InlineData("http://ha.local:8123", "http://HA.LOCAL:8123/", true)]
    [InlineData(" HTTP://ha.local:8123 ", "http://ha.local:8123", true)]
    [InlineData("http://ha.local:8123/api", "http://ha.local:8123/API", false)]
    [InlineData("http://ha.local:8123/?a=1", "http://ha.local:8123/?A=1", false)]
    [InlineData("http://ha.local:8123", "http://ha.local:8124", false)]
    [InlineData("http://user@ha.local", "http://USER@ha.local", false)]
    [InlineData("not a url", "NOT A URL", false)]
    [InlineData("http://ha.local/?tenant=a", "http://ha.local/?tenant=a/", false)] // a / in the query is part of it
    [InlineData("http://ha.local/api/?x=1", "http://ha.local/api?x=1", true)] // a / at the end of the path is not
    public void OnlyTheSchemeAndHostIgnoreLetterCase(string a, string b, bool same) =>
        Assert.Equal(same, SettingsSecrets.SameAddress(a, b));


    [Theory]
    [InlineData("{}")]
    [InlineData("""{"lan":null,"steam":{"apiKey":null}}""")]
    public void MissingSectionsKeepTheWiFiKeysAndTheSteamKey(string body)
    {
        var proposed = Read(body);
        Assert.True(SettingsSecrets.Keep(proposed, Read(Full), body));
        Assert.Equal("secret-1", proposed.Lan.Token);
        Assert.Equal("secret-2", proposed.Lan.WebhookToken);
        Assert.Equal("secret-6", proposed.Steam.ApiKey);
    }

    // Why Program checks for a shared Wi-Fi and webhook key after Keep, not on the raw body: a redacted copy has no Wi-Fi key,
    // so a webhook key set to the stored Wi-Fi key looks fine until Keep puts the Wi-Fi key back.
    [Fact]
    public void TheSharedKeyCheckSeesTheKeysKeepPutsBack()
    {
        var body = Redacted().Replace("\"lan\": {", "\"lan\": { \"webhookToken\": \"secret-1\",");
        Assert.False(Program.LanKeysShared(body));
        var proposed = Read(body);
        Assert.True(SettingsSecrets.Keep(proposed, Read(Full), body));
        Assert.True(Program.LanKeysShared(System.Text.Json.JsonSerializer.Serialize(proposed, ConfigStore.WriteOpts)));
    }

    private const string Cams = """
        {
          "cameras": { "sources": [
            { "id": "c1", "name": "Door", "kind": "rtsp", "url": "rtsp://admin:secret-c1@10.0.0.5/stream" },
            { "id": "c2", "name": "Yard", "kind": "rtsp", "url": "rtsp://admin:secret-c2@10.0.0.6/stream" },
            { "id": "s1", "name": "Screen", "kind": "desktop", "url": "" }
          ] }
        }
        """;

    private static JsonObject RedactedCams()
    {
        var json = Json(Read(Cams));
        SettingsSecrets.Redact(json);
        return json;
    }

    [Fact]
    public void ACameraAddressStaysOutOfAPlainRead()
    {
        var json = RedactedCams();
        Assert.DoesNotContain("secret-c", json.ToJsonString());
        Assert.Equal(["c1", "c2", "s1"], json["cameras"]!["sources"]!.AsArray().Select(c => (string)c!["id"]!));
    }

    [Fact]
    public void APlainReadSavedBackKeepsEveryCameraAddress()
    {
        var body = RedactedCams().ToJsonString(ConfigStore.WriteOpts);
        var proposed = Read(body);
        Assert.True(SettingsSecrets.Keep(proposed, Read(Cams), body));
        Assert.Equal(Read(Cams).Cameras.Sources.Select(c => c.Url), proposed.Cameras.Sources.Select(c => c.Url));
    }

    [Fact]
    public void CamerasMovedRemovedOrAddedKeepTheirOwnAddresses()
    {
        var json = RedactedCams();
        var sources = json["cameras"]!["sources"]!.AsArray();
        var yard = sources[1]!.DeepClone();
        sources.Clear();
        sources.Add(yard); // the yard first, the door removed
        sources.Add(JsonNode.Parse("""{ "id": "c9", "name": "New", "kind": "rtsp" }"""));
        sources.Add(JsonNode.Parse("""{ "id": "c3", "name": "Typed", "kind": "rtsp", "url": "rtsp://new" }"""));
        var body = json.ToJsonString(ConfigStore.WriteOpts);
        var proposed = Read(body);
        SettingsSecrets.Keep(proposed, Read(Cams), body);
        Assert.Equal(["rtsp://admin:secret-c2@10.0.0.6/stream", "", "rtsp://new"], proposed.Cameras.Sources.Select(c => c.Url));
    }

    [Theory]
    [InlineData("""{ "id": "c1", "kind": "rtsp", "url": "rtsp://other" }""", "rtsp://other")] // a typed address replaces it
    [InlineData("""{ "id": "c1", "kind": "rtsp", "url": "" }""", "")] // an empty one clears it
    [InlineData("""{ "id": "c1", "kind": "desktop" }""", "")] // another kind of camera gets no address
    [InlineData("""{ "id": "", "kind": "rtsp" }""", "")]
    [InlineData("""{ "id": null, "kind": "rtsp" }""", "")]
    [InlineData("""{ "id": "c1", "kind": " rtsp " }""", "rtsp://admin:secret-c1@10.0.0.5/stream")] // read as the settings store it
    [InlineData("""{ "id": "c1" }""", "rtsp://admin:secret-c1@10.0.0.5/stream")] // no kind is an IP camera
    [InlineData("""{ "id": " C1 ", "kind": "rtsp" }""", "rtsp://admin:secret-c1@10.0.0.5/stream")] // the id as the settings store it
    public void OnlyACameraWithoutAnAddressOfTheSameIdAndKindKeepsIt(string row, string url)
    {
        var body = $$"""{ "cameras": { "sources": [ {{row}} ] } }""";
        var proposed = Read(body);
        SettingsSecrets.Keep(proposed, Read(Cams), body);
        Assert.Equal(url, proposed.Cameras.Sources[0].Url);
    }

    // ---------------------------------------------------------------- calendar, feed and website addresses

    private const string Rows = """
        {
          "calendars": [ { "id": "cal001", "name": "Work", "url": "https://cal.example/private/secret-cal1.ics" },
                         { "id": "cal002", "name": "Home", "url": "https://cal.example/private/secret-cal2.ics" } ],
          "feeds": [ { "id": "feed01", "name": "News", "url": "https://feeds.example/rss?token=secret-feed1" } ],
          "websites": { "enabled": true, "sites": [ { "id": "router", "name": "Router", "url": "https://admin:secret-site1@10.0.0.1/" } ] }
        }
        """;

    private static string RedactedRows()
    {
        var json = Json(Read(Rows));
        SettingsSecrets.Redact(json);
        return json.ToJsonString(ConfigStore.WriteOpts);
    }

    [Fact]
    public void CalendarFeedAndWebsiteAddressesStayOutOfAPlainRead()
    {
        var json = RedactedRows();
        Assert.DoesNotContain("secret-", json);
        Assert.Contains("\"Work\"", json); // the rest of each row stays
        Assert.Contains("\"feed01\"", json);
    }

    [Fact]
    public void APlainReadSavedBackKeepsEveryAddress_ReorderedToo()
    {
        var json = JsonNode.Parse(RedactedRows())!.AsObject();
        var calendars = json["calendars"]!.AsArray();
        var home = calendars[1]!.DeepClone();
        calendars.RemoveAt(1);
        calendars.Insert(0, home); // Home first now
        var body = json.ToJsonString(ConfigStore.WriteOpts);
        var proposed = Read(body);
        Assert.True(SettingsSecrets.Keep(proposed, Read(Rows), body));
        Assert.Equal(["https://cal.example/private/secret-cal2.ics", "https://cal.example/private/secret-cal1.ics"], proposed.Calendars.Select(c => c.Url));
        Assert.Equal("https://feeds.example/rss?token=secret-feed1", proposed.Feeds[0].Url);
        Assert.Equal("https://admin:secret-site1@10.0.0.1/", proposed.Websites.Sites[0].Url);
        Assert.Null(SettingsSecrets.MissingAddress(proposed, Read(Rows), body));
    }

    [Theory]
    [InlineData("""{ "calendars": [ { "name": "Old page", "url": "https://cal.example/typed.ics" } ] }""", null)] // an older page: no id, its address
    [InlineData("""{ "calendars": [ { "id": "cal001", "name": "Work", "url": "" } ] }""", null)] // "" clears it
    [InlineData("""{ "calendars": [ { "id": "cal999", "name": "New" } ] }""", "The calendar \"New\" has no address")]
    [InlineData("""{ "calendars": [ { "name": "" } ] }""", "The calendar \"#1\" has no address")]
    [InlineData("""{ "feeds": [ { "id": "feed99", "name": "Other", "url": null } ] }""", "The feed \"Other\" has no address")]
    [InlineData("""{ "websites": { "sites": [ { "id": "renamed", "name": "Renamed" } ] } }""", "The website \"Renamed\" has no address: send it with its url, or remove the row")]
    public void ARowThatGetsNoAddressIsRefusedByName(string body, string? error)
    {
        var proposed = Read(body);
        SettingsSecrets.Keep(proposed, Read(Rows), body);
        var said = SettingsSecrets.MissingAddress(proposed, Read(Rows), body);
        if (error is null) Assert.Null(said); else Assert.StartsWith(error, said);
    }

    [Fact]
    public void AStoredRowLeftBlankIsSavedBackBlank_NotRefused()
    {
        // the settings page added a row and left its address empty; a plain read of it, saved back as it is
        var stored = Read("""{ "calendars": [ { "id": "blank1", "name": "", "url": "" } ], "feeds": [ { "id": "blank2", "name": "", "url": "" } ] }""");
        var json = Json(stored);
        SettingsSecrets.Redact(json);
        var body = json.ToJsonString(ConfigStore.WriteOpts);
        var proposed = Read(body);
        SettingsSecrets.Keep(proposed, stored, body);
        Assert.Null(SettingsSecrets.MissingAddress(proposed, stored, body));
        Assert.Equal("", proposed.Calendars[0].Url);
        Assert.Equal("", proposed.Feeds[0].Url);
    }

    [Fact]
    public void ARefusedRowIsSaidBySavingThroughTheSettingsSave()
    {
        var body = """{ "calendars": [ { "id": "cal999", "name": "New" } ] }""";
        Assert.StartsWith("The calendar \"New\" has no address", SettingsSave.Prepare(body, Read(Rows)).Error);
    }

    [Fact]
    public void RowIdsMadeAtLoadAreWrittenAtTheStartAndStay()
    {
        var dir = Directory.CreateTempSubdirectory("phonebox-row-ids-").FullName;
        try
        {
            var path = Path.Combine(dir, "config.json");
            // a file from before the ids, or written by hand: its rows have none (its keys are there, so only the ids are new)
            File.WriteAllText(path, """
                { "lan": { "token": "test-wifi-key-aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", "webhookToken": "test-hook-key-bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb" },
                  "calendars": [ { "name": "Work", "url": "https://cal.example/a.ics" } ],
                  "feeds": [ { "name": "News", "url": "https://feeds.example/rss" } ],
                  "cameras": { "sources": [ { "name": "Door", "url": "rtsp://10.0.0.5/stream" } ] } }
                """);
            var store = new ConfigStore(path);
            var ids = (store.Get().Calendars[0].Id, store.Get().Feeds[0].Id, store.Get().Cameras.Sources[0].Id);
            store.PersistGenerated();
            var again = new ConfigStore(path).Get(); // the next start
            Assert.Equal(ids, (again.Calendars[0].Id, again.Feeds[0].Id, again.Cameras.Sources[0].Id));
            Assert.All(new[] { ids.Item1, ids.Item2, ids.Item3 }, id => Assert.Matches("^[a-z0-9]{12}$", id));
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void InvalidJsonKeepsNothing() => Assert.False(SettingsSecrets.Keep(null, Read(Full), "not json"));

    [Theory]
    [InlineData(true, "same-origin", "cors", "empty", true)]
    [InlineData(false, "same-origin", "cors", "empty", false)]
    [InlineData(true, null, null, null, false)]
    [InlineData(true, "same-origin", "navigate", "document", false)]
    [InlineData(true, "cross-site", "cors", "empty", false)]
    public void OnlyTheSettingsPageGetsSecrets(bool localPort, string? site, string? mode, string? dest, bool expected)
    {
        var headers = new HeaderDictionary();
        if (site is not null) headers["Sec-Fetch-Site"] = site;
        if (mode is not null) headers["Sec-Fetch-Mode"] = mode;
        if (dest is not null) headers["Sec-Fetch-Dest"] = dest;
        Assert.Equal(expected, SettingsSecrets.IsSettingsPage(localPort, headers));
    }

    // ---- a secret nobody remembered: every setting is filled in, whatever classes the settings have by then ----

    private const string Marker = "S3CRET:";

    // named like a secret, but not one: what a key rule reacts to, and the names of pushed values
    private static readonly string[] NotSecret = ["RuleConfig.Key", "RuleCondition.Key", "Shortcut.StateKey", "MqttSubscription.Key", "MqttAction.StateKey"];

    private static bool SoundsSecret(PropertyInfo p) =>
        Regex.IsMatch(p.Name, "(Token|Secret|Password|Passphrase|Key|AccessCode)$") && !NotSecret.Contains(p.DeclaringType!.Name + "." + p.Name);

    // a value with nothing inside to look at
    private static bool Plain(Type t) => (Nullable.GetUnderlyingType(t) ?? t) is var v
        && (v.IsPrimitive || v.IsEnum || v == typeof(string) || v == typeof(decimal) || v == typeof(DateTime) || v == typeof(DateTimeOffset) || v == typeof(TimeSpan));

    /// <summary>An instance with every secret in it filled in; what the walk can't look into goes to <paramref name="skipped"/>.</summary>
    private static object Filled(Type type, string path, Type[] parents, List<string> secrets, List<string> skipped)
    {
        var o = Activator.CreateInstance(type)!;
        foreach (var p in type.GetProperties().Where(p => p.CanWrite && p.GetIndexParameters().Length == 0))
        {
            var here = path + p.Name;
            var item = p.PropertyType.IsArray ? p.PropertyType.GetElementType()
                : p.PropertyType.IsGenericType && p.PropertyType.GetGenericTypeDefinition() == typeof(List<>) ? p.PropertyType.GetGenericArguments()[0] : null;
            var inner = item ?? p.PropertyType;
            if (p.PropertyType == typeof(string) && SoundsSecret(p)) { secrets.Add(here); p.SetValue(o, Marker + here); }
            if (Plain(inner)) continue;
            if (parents.Contains(inner) || inner == type) continue; // a group inside a group: looked at one level up
            if (inner.Assembly != typeof(AgentConfig).Assembly || inner.GetConstructor([]) is null) { skipped.Add(here); continue; }
            var value = Filled(inner, here + (item is null ? "." : "[]."), [.. parents, type], secrets, skipped);
            if (item is null) { p.SetValue(o, value); continue; }
            System.Collections.IList list = p.PropertyType.IsArray ? Array.CreateInstance(item, 1) : (System.Collections.IList)Activator.CreateInstance(p.PropertyType)!;
            if (p.PropertyType.IsArray) list[0] = value; else list.Add(value);
            p.SetValue(o, list);
        }
        return o;
    }

    private static string[] Leaks(string json) => Regex.Matches(json, Marker + @"[\w.\[\]]+").Select(m => m.Value).Distinct().ToArray();

    [Fact]
    public void NoSettingNamedLikeASecretReachesAScriptOrThePhone()
    {
        List<string> secrets = [], skipped = [];
        var config = (AgentConfig)Filled(typeof(AgentConfig), "", [], secrets, skipped);
        // free-form values the walk can't fill in; look at a new one before adding it here
        Assert.Equal(["Controls.Profiles[].Defaults", "Controls.Profiles[].Levels", "Display.RotationPageSec", "Pages[].Options",
            "Pages[].Widgets[].Options", "Plugins", "Translations"], skipped.Order(StringComparer.Ordinal));
        // the walk finds them at every level: a section, a list in a section, and the Control Deck's
        Assert.Superset(new HashSet<string> { "Lan.Token", "Claude.RemoteMachines[].Key", "Mail.Accounts[].Password", "Controls.PlexToken" }, secrets.ToHashSet());
        Assert.Equal(secrets.Count, Leaks(Json(config).ToJsonString()).Length); // all of them are in the file

        var script = Json(config);
        SettingsSecrets.RedactFor(script, settingsPage: false);
        Assert.Empty(Leaks(script.ToJsonString()));
        Assert.Empty(Leaks(JsonSerializer.Serialize(config.ToPublic(), ConfigStore.WriteOpts)));
    }
}
