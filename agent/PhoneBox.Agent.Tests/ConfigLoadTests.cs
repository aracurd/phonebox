using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using PhoneBox.Agent;
using Xunit;

namespace PhoneBox.Agent.Tests;

/// <summary>
/// A hand-edited value of the wrong JSON type in config.json (ConfigLoad): in a section it is left out and the setting
/// keeps its default; an entry of a list with one anywhere inside is left out whole; the settings that decide who may
/// connect stay strict, so the file is unreadable then, as before.
/// </summary>
public sealed class ConfigLoadTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("phonebox-configload-").FullName;
    private string FilePath => Path.Combine(_dir, "config.json");

    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    private static readonly JsonDocumentOptions Doc = new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

    private static JsonObject Defaults()
    {
        using var stream = AppPaths.Resource("config.default.json")!;
        var doc = JsonNode.Parse(stream, documentOptions: Doc)!.AsObject();
        // keys a load makes when there are none would differ between two loads
        var lan = doc["lan"] as JsonObject ?? (JsonObject)(doc["lan"] = new JsonObject());
        lan["token"] = "fixed-wifi-key-for-the-test";
        lan["webhookToken"] = "fixed-webhook-key-for-the-test";
        return doc;
    }

    /// <summary>The settings as the agent holds them after a load, to compare two files by what they mean.</summary>
    private static string Loaded(JsonNode doc) =>
        JsonSerializer.Serialize(ConfigStore.Normalize(ConfigLoad.Read(doc.ToJsonString()).Config), ConfigStore.WriteOpts);

    // the settings whose wrong value makes the file unreadable, as config.json names them
    private static readonly string[] StrictPaths =
        ["trustedUsbSerials", "ignoredDeviceSerials", "blockedPhoneIds", "lan", "plugins", "deviceSerial", "phones", "updates",
         "computerTime.ignore"];

    // the sections that must be objects: left out, they would bring back a careful switch's less careful default
    private static readonly string[] GuardedSections = ["claude", "opencode", "display"];

    // the switches a value that isn't true or false sets to their careful side, as config.json names them
    private static readonly Dictionary<string, bool> CarefulPaths = new(StringComparer.OrdinalIgnoreCase)
    {
        ["claude.phoneApprovals"] = false, ["claude.onlyWhenAway"] = true, ["workBuddy.onlyWhenAway"] = true,
        ["dsh.onlyWhenAway"] = true, ["opencode.onlyWhenAway"] = true, ["mqtt.tls"] = true, ["photos.subfolders"] = false,
        ["computerNotifications.titleOnly"] = true, ["phoneMic.startMuted"] = true, ["display.followComputerLock"] = true,
        ["display.lockPhoneWithShortcut"] = true,
    };

    private static bool IsStrict(string path) => GuardedSections.Contains(path, StringComparer.OrdinalIgnoreCase) || StrictPaths.Any(s =>
        path.Equals(s, StringComparison.OrdinalIgnoreCase) || path.StartsWith(s + ".", StringComparison.OrdinalIgnoreCase)
        || path.StartsWith(s + "[", StringComparison.OrdinalIgnoreCase));

    /// <summary>Every value in the document with its path (a.b[2].c) and its parent.</summary>
    private static IEnumerable<(string Path, JsonNode Parent, string? Key, int Index)> Values(JsonNode node, string path = "")
    {
        if (node is JsonObject o)
            foreach (var (key, child) in o.ToList())
            {
                var p = path.Length == 0 ? key : $"{path}.{key}";
                yield return (p, o, key, -1);
                if (child is not null) foreach (var x in Values(child, p)) yield return x;
            }
        else if (node is JsonArray a)
            for (var i = 0; i < a.Count; i++)
            {
                var p = $"{path}[{i}]";
                yield return (p, a, null, i);
                if (a[i] is { } child) foreach (var x in Values(child, p)) yield return x;
            }
    }

    /// <summary>The list entry a value belongs to: the outermost one, or a page's widget, whose entries stand alone.</summary>
    private static string? EntryOf(string path)
    {
        // A partially readable quota schedule could opt the user into hours they did not choose.
        if (path.StartsWith("codexBar.activeHours.", StringComparison.OrdinalIgnoreCase)) return "codexBar.activeHours";
        var first = path.IndexOf('[');
        if (first < 0) return null;
        var entry = path[..(path.IndexOf(']', first) + 1)];
        var widget = System.Text.RegularExpressions.Regex.Match(path, @"^pages\[\d+\]\.widgets\[\d+\]");
        return widget.Success ? widget.Value : entry;
    }

    private static JsonNode Without(JsonObject root, string path)
    {
        var copy = JsonNode.Parse(root.ToJsonString())!;
        var target = Values(copy).First(v => v.Path == path);
        if (target.Parent is JsonObject o) o.Remove(target.Key!);
        else ((JsonArray)target.Parent).RemoveAt(target.Index);
        return copy;
    }

    private static JsonNode With(JsonObject root, string path, JsonNode? value)
    {
        var copy = JsonNode.Parse(root.ToJsonString())!;
        var target = Values(copy).First(v => v.Path == path);
        if (target.Parent is JsonObject o) o[target.Key!] = value;
        else ((JsonArray)target.Parent)[target.Index] = value;
        return copy;
    }

    /// <summary>A value of another JSON type than the one written there; for a null, one that no setting takes.</summary>
    private static JsonNode Wrong(JsonNode? value) => value is null ? JsonNode.Parse("[[7]]")!
        : value is JsonValue v && v.GetValueKind() == JsonValueKind.String ? JsonValue.Create(7)! : JsonValue.Create("x")!;

    [Fact]
    public void EveryValueOfTheDefaultSettingsWithTheWrongTypeIsLeftOutAsDesigned()
    {
        var defaults = Defaults();
        var checkedValues = 0;
        foreach (var (path, _, _, _) in Values(defaults).ToList())
        {
            var target = Values(defaults).First(v => v.Path == path);
            var original = target.Parent is JsonObject po ? po[target.Key!] : ((JsonArray)target.Parent)[target.Index];
            var bad = With(defaults, path, Wrong(original));
            if (IsStrict(path))
            {
                if (path.StartsWith("plugins", StringComparison.OrdinalIgnoreCase)) continue; // its own converter: a bad approval is no approval
                var thrown = Record.Exception(() => ConfigLoad.Read(bad.ToJsonString()));
                Assert.True(thrown is JsonException, $"{path} with a wrong type did not make the file unreadable");
                continue;
            }
            var (_, ignored) = ConfigLoad.Read(bad.ToJsonString());
            if (ignored.Count == 0) continue; // a converter of its own read it (OptInBool, the lenient sections, ...)
            if (original is null) continue; // [[7]] in place of a null is a list with a bad entry of its own: loaded, reported
            checkedValues++;
            var entry = EntryOf(path);
            // nothing else changed: a careful switch is its careful value, anything else as if it were not there
            Assert.Equal(Loaded(CarefulPaths.TryGetValue(path, out var careful) ? With(defaults, path, JsonValue.Create(careful))
                : Without(defaults, entry ?? path)), Loaded(bad));
            var report = Assert.Single(ignored);
            Assert.Equal(entry ?? path, report.Entry ?? report.Path, StringComparer.OrdinalIgnoreCase);
            Assert.NotNull(report.Line);
        }
        Assert.True(checkedValues > 100, $"only {checkedValues} values were checked");
    }

    [Theory]
    [InlineData("""{"blockedPhoneIds":"phone-a"}""")]
    [InlineData("""{"blockedPhoneIds":null}""")]
    [InlineData("""{"blockedPhoneIds":{"id":"phone-a"}}""")]
    [InlineData("""{"trustedUsbSerials":"R58A"}""")]
    [InlineData("""{"ignoredDeviceSerials":["R58A",7]}""")]
    [InlineData("""{"ignoredDeviceSerials":null}""")]
    [InlineData("""{"deviceSerial":7}""")]
    [InlineData("""{"lan":{"extraHosts":"192.168.1.5"}}""")]
    [InlineData("""{"lan":{"browserPanel":"yes"}}""")]
    [InlineData("""{"phones":[{"id":"p1","pages":"home"}]}""")]
    [InlineData("""{"phones":null}""")]
    [InlineData("""{"updates":{"auto":"no"}}""")]
    [InlineData("""{"updates":null}""")]
    [InlineData("""{"computerTime":{"ignore":"chrome"}}""")]
    [InlineData("""{"computerTime":{"ignore":["chrome",7]}}""")]
    [InlineData("""{"computerTime":{"ignore":null}}""")]
    [InlineData("""{"claude":"off"}""")]
    [InlineData("""{"claude":null}""")]
    [InlineData("""{"opencode":[]}""")]
    [InlineData("""{"display":7}""")]
    public void ASettingThatDecidesWhoMayConnectStaysStrict(string json)
    {
        Assert.ThrowsAny<JsonException>(() => ConfigLoad.Read(json));
        File.WriteAllText(FilePath, json);
        var store = new ConfigStore(FilePath);
        Assert.True(store.Unreadable);
        // and the card names it, by the top of its name in the file
        var setting = store.WhyUnreadable?.Setting;
        Assert.NotNull(setting);
        Assert.StartsWith(JsonNode.Parse(json)!.AsObject().First().Key, setting);
        Assert.Equal(1, store.WhyUnreadable?.Line);
    }

    [Fact]
    public void ASectionThatIsNoObjectNeverBringsBackALessCarefulSwitch()
    {
        foreach (var (path, careful) in CarefulPaths)
        {
            var section = path[..path.IndexOf('.')];
            var json = $"{{\"{section}\":7}}";
            if (GuardedSections.Contains(section, StringComparer.OrdinalIgnoreCase))
            {
                Assert.ThrowsAny<JsonException>(() => ConfigLoad.Read(json));
                continue;
            }
            var node = JsonSerializer.SerializeToNode(ConfigLoad.Read(json).Config, ConfigStore.WriteOpts)![section]!;
            // off: the section's feature, or what "only when away" gates (approvals and answers from the phone)
            var off = node["enabled"] is { } enabled ? !enabled.GetValue<bool>()
                : path.EndsWith(".onlyWhenAway", StringComparison.OrdinalIgnoreCase) && node.AsObject()
                    .Where(p => p.Key == "phoneApprovals" || p.Key.StartsWith("answer", StringComparison.Ordinal))
                    .All(p => p.Value is JsonValue v && v.GetValueKind() == JsonValueKind.False)
                || node["folder"] is JsonValue folder && folder.GetValue<string>() == ""; // no folder: no photos, none below it
            Assert.True(off || node[path[(section.Length + 1)..]]!.GetValue<bool>() == careful,
                $"{section} left out turns {path} to its less careful side while the feature is on");
        }
    }

    [Fact]
    public void AFileTheStrictReaderTakesStillLoadsSaveWhatWasAgreed()
    {
        // what loaded before this reader must still load, but for null where a list allows more than any value could
        // and a section whose defaults are the less careful side being no object
        var defaults = Defaults();
        var agreed = ConfigLoad.Strict.Where(ConfigLoad.NoNull.Contains).Select(Json).Concat(ConfigLoad.Guarded.Select(Json)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var checkedFiles = 0;
        foreach (var (path, _, _, _) in Values(defaults).ToList())
            foreach (var value in new JsonNode?[] { null, JsonValue.Create(true), JsonValue.Create(7), JsonValue.Create("x"), new JsonArray(), new JsonObject() })
            {
                var json = With(defaults, path, value?.DeepClone()).ToJsonString();
                try { JsonSerializer.Deserialize<AgentConfig>(json, ConfigStore.ReadOpts); }
                catch (JsonException) { continue; } // unreadable before too
                checkedFiles++;
                if (agreed.Contains(path)) continue;
                var thrown = Record.Exception(() => ConfigLoad.Read(json));
                Assert.True(thrown is null, $"{path} = {value?.ToJsonString() ?? "null"} loaded before and no longer does");
            }
        Assert.True(checkedFiles > 500, $"only {checkedFiles} files were checked");

        static string Json(string member)
        {
            var name = member[(member.IndexOf('.') + 1)..];
            var path = char.ToLowerInvariant(name[0]) + name[1..];
            return member.StartsWith("AgentConfig.", StringComparison.Ordinal) ? path : $"computerTime.{path}";
        }
    }

    [Theory]
    [InlineData("""{"trustedUsbSerials":null}""")] // a file from before the list
    [InlineData("""{"lan":null}""")] // its defaults are all off
    [InlineData("""{"computerNotifications":false}""")] // off, as its own converter has always read it
    [InlineData("""{"phoneMic":"x"}""")] // its defaults are off
    public void ASectionOrListWhoseDefaultsAreTheCarefulSideStillLoads(string json) => ConfigLoad.Read(json);

    [Theory]
    [InlineData("claude", "phoneApprovals", false)]
    [InlineData("claude", "onlyWhenAway", true)]
    [InlineData("dsh", "onlyWhenAway", true)]
    [InlineData("opencode", "onlyWhenAway", true)]
    [InlineData("workBuddy", "onlyWhenAway", true)]
    [InlineData("mqtt", "tls", true)]
    [InlineData("photos", "subfolders", false)]
    [InlineData("computerNotifications", "titleOnly", true)]
    [InlineData("phoneMic", "startMuted", true)]
    [InlineData("display", "followComputerLock", true)]
    [InlineData("display", "lockPhoneWithShortcut", true)]
    public void ASwitchWhoseOnOrOffIsTheCarefulSideReadsAValueThatIsNoBoolAsThatSide(string section, string name, bool careful)
    {
        foreach (var value in new[] { "\"yes\"", "\"false\"", "1", "null", "{}", "[]" })
        {
            var (config, ignored) = ConfigLoad.Read($"{{\"{section}\":{{\"{name}\":{value}}}}}");
            var node = JsonSerializer.SerializeToNode(config, ConfigStore.WriteOpts)!;
            Assert.Equal(careful, node[section]![name]!.GetValue<bool>());
            var report = Assert.Single(ignored);
            Assert.Equal($"{section}.{name}", report.Path);
            Assert.Equal(careful ? "bool-on" : "bool-off", report.Expected);
        }
        // true and false as written, and a missing one keeps its normal default
        var (written, none) = ConfigLoad.Read($"{{\"{section}\":{{\"{name}\":{(careful ? "false" : "true")}}}}}");
        Assert.Equal(!careful, JsonSerializer.SerializeToNode(written, ConfigStore.WriteOpts)![section]![name]!.GetValue<bool>());
        Assert.Empty(none);
    }

    [Fact]
    public void AnUnreadableFileIsReportedByTheSettingThatStoppedItAndItsLineNeverItsValue()
    {
        const string marker = "SECRET-7f3a9c";
        File.WriteAllText(FilePath, $$"""
            {
              "weather": { "city": "Izmir" },
              "lan": { "extraHosts": "{{marker}}" }
            }
            """);
        var log = new StringWriter();
        var before = Console.Error;
        Console.SetError(log);
        try
        {
            var store = new ConfigStore(FilePath);
            Assert.Equal(("lan", (int?)3), store.WhyUnreadable); // the strict setting, not what is inside it
            Assert.Empty(store.Ignored);
        }
        finally { Console.SetError(before); }
        Assert.Contains("lan has a value", log.ToString());
        Assert.DoesNotContain(marker, log.ToString());

        var other = Path.Combine(_dir, "broken.json");
        File.WriteAllText(other, "{\n  \"weather\": {\n    \"city\": \"Izmir\",,\n  }\n}");
        var broken = new ConfigStore(other).WhyUnreadable;
        Assert.NotNull(broken);
        Assert.Null(broken.Value.Setting);
        Assert.Equal(3, broken.Value.Line);
        Assert.Null(new ConfigStore(Path.Combine(_dir, "missing.json")).WhyUnreadable);
    }

    [Fact]
    public void EveryNameOnTheListsIsARealSetting()
    {
        var real = new HashSet<string>(StringComparer.Ordinal);
        void Walk(Type type, HashSet<Type> seen)
        {
            if (!seen.Add(type)) return;
            foreach (var p in type.GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance))
            {
                real.Add($"{type.Name}.{p.Name}");
                var t = Nullable.GetUnderlyingType(p.PropertyType) ?? p.PropertyType;
                var inner = t.IsArray ? t.GetElementType()! : t.IsGenericType ? t.GetGenericArguments()[^1] : t;
                if (inner.Assembly == typeof(AgentConfig).Assembly && inner.IsClass) Walk(inner, seen);
            }
        }
        Walk(typeof(AgentConfig), []);
        foreach (var name in ConfigLoad.Strict.Concat(ConfigLoad.NoNull).Concat(ConfigLoad.Careful.Keys).Concat(ConfigLoad.Guarded).Concat(ConfigLoad.IndependentEntries))
            Assert.Contains(name, real);
        Assert.Subset(ConfigLoad.Strict, ConfigLoad.NoNull);
    }

    [Fact]
    public void ABlockedPhoneEntryThatIsNoTextIsStillLeftOutAlone()
    {
        var (config, ignored) = ConfigLoad.Read("""{"blockedPhoneIds":["phone1",7,null,{"x":1},"phone2"]}""");
        Assert.Equal(["phone1", "phone2"], config.BlockedPhoneIds);
        Assert.Empty(ignored);
    }

    [Fact]
    public void ASectionValueKeepsItsDefaultAndTheRestOfTheSection()
    {
        var (config, ignored) = ConfigLoad.Read("""
            {
              "weather": { "city": "Izmir", "lat": "north" },
              "display": { "rotationSec": "15" }
            }
            """);
        Assert.Equal("Izmir", config.Weather.City);
        Assert.Equal(new WeatherConfig().Lat, config.Weather.Lat);
        Assert.Equal(new DisplayConfig().RotationSec, config.Display.RotationSec);
        Assert.Equal(["weather.lat", "display.rotationSec"], ignored.Select(i => i.Path));
        Assert.Equal([2, 3], ignored.Select(i => i.Line));
        Assert.Equal(["number", "number"], ignored.Select(i => i.Expected));
        Assert.All(ignored, i => Assert.Null(i.Entry));
    }

    [Fact]
    public void ARuleTurnedOffByHandIsLeftOutRatherThanTurnedOn()
    {
        var (config, ignored) = ConfigLoad.Read("""
            {"rules":[
              {"id":"a","when":"night.on","then":"shortcut","enabled":"no"},
              {"id":"b","when":"night.on","then":"shortcut"}
            ]}
            """);
        Assert.Equal(["b"], config.Rules.Select(r => r.Id));
        var report = Assert.Single(ignored);
        Assert.Equal("rules[0].enabled", report.Path);
        Assert.Equal("rules[0]", report.Entry);
        Assert.Equal("value", report.Expected);
        Assert.Equal(2, report.Line);
    }

    [Fact]
    public void ARuleWithABadConditionInAGroupIsLeftOutWholeNotWithFewerConditions()
    {
        var (config, ignored) = ConfigLoad.Read("""
            {"rules":[{"id":"a","when":"night.on","then":"shortcut",
              "conditions":[{"when":"night.on"},{"conditions":[{"when":"night.on","value":{"x":1}},{"when":"night.on"}]}]}]}
            """);
        Assert.Empty(config.Rules);
        Assert.Equal("rules[0]", Assert.Single(ignored).Entry);
    }

    [Fact]
    public void APageLosesOnlyItsBadWidget()
    {
        var (config, ignored) = ConfigLoad.Read("""
            {"pages":[{"id":"home","title":"Home","widgets":[
              {"id":"w1","type":"clock","x":0,"y":0,"w":6,"h":3},
              {"id":"w2","type":"media","x":"left","y":0,"w":6,"h":3}
            ]}]}
            """);
        var page = Assert.Single(config.Pages);
        Assert.Equal(["w1"], page.Widgets!.Select(w => w.Id));
        var report = Assert.Single(ignored);
        Assert.Equal("pages[0].widgets[1].x", report.Path);
        Assert.Equal("pages[0].widgets[1]", report.Entry);
    }

    [Fact]
    public void AShortcutIsNeverRunWithoutPartOfWhatWasWritten()
    {
        var (config, ignored) = ConfigLoad.Read("""
            {"shortcuts":[
              {"id":"s1","label":"Backup","cmd":"robocopy","args":["C:\\a","D:\\b"],"toggle":"maybe"},
              {"id":"s2","label":"Calc","cmd":"calc.exe"}
            ]}
            """);
        Assert.Equal(["s2"], config.Shortcuts.Select(s => s.Id));
        Assert.Equal("shortcuts[0]", Assert.Single(ignored).Entry);
    }

    [Fact]
    public void AnEntryGoesWholeForAWrongValueDeepInsideIt()
    {
        var (config, ignored) = ConfigLoad.Read("""
            {
              "controls": { "profiles": [
                { "id": "p1", "label": "Work", "levels": [ { "kind": "device", "id": "spk", "volume": "loud", "muted": false } ] },
                { "id": "p2", "label": "Play" } ] },
              "mqtt": { "actions": [ { "id": "a1", "name": "Lamp", "topic": "home/lamp", "qos": "high" }, { "id": "a2", "name": "Fan", "topic": "home/fan" } ] },
              "console": { "profiles": [ { "id": "c1", "label": "Game", "keys": [ { "label": 7, "keys": "w" } ] }, { "id": "c2", "label": "Edit" } ] }
            }
            """);
        Assert.Equal(["p2"], config.Controls.Profiles.Select(p => p.Id)); // a record read through its constructor
        Assert.Equal(["a2"], config.Mqtt.Actions.Select(a => a.Id));
        Assert.Equal(["c2"], config.Console.Profiles.Select(p => p.Id)); // a list inside an entry
        Assert.Equal(["controls.profiles[0]", "mqtt.actions[0]", "console.profiles[0]"], ignored.Select(i => i.Entry));
        Assert.All(ignored, i => Assert.NotNull(i.Line));
    }

    [Fact]
    public void AnEntryOfTheWrongShapeIsReportedByItsOwnPath()
    {
        var (config, ignored) = ConfigLoad.Read("""{"feeds":["https://example.org/a.xml",{"name":"B","url":"https://example.org/b.xml"}]}""");
        Assert.Single(config.Feeds);
        var report = Assert.Single(ignored);
        Assert.Equal("feeds[0]", report.Path);
        Assert.Equal("feeds[0]", report.Entry);
        Assert.Equal("entry", report.Expected);
    }

    [Fact]
    public void ADictionaryKeyIsShownOnlyWhenItLooksLikeAnId()
    {
        var (_, ignored) = ConfigLoad.Read("""{"display":{"rotationPageSec":{"home":"x","Bank PIN 4711":"y","work":20}}}""");
        Assert.Equal(["display.rotationPageSec[home]", "display.rotationPageSec[1]"], ignored.Select(i => i.Path));
    }

    [Fact]
    public void NoValueIsEverRepeatedInTheReportOrTheLog()
    {
        const string marker = "SECRET-7f3a9c";
        var json = $$"""{"weather":{"lat":"{{marker}}"},"mqtt":{"port":"{{marker}}"},"feeds":[{"name":"{{marker}}","url":7}]}""";
        File.WriteAllText(FilePath, json);
        var log = new StringWriter();
        var before = Console.Error;
        Console.SetError(log);
        try
        {
            var store = new ConfigStore(FilePath);
            Assert.Equal(3, store.Ignored.Count);
            Assert.DoesNotContain(marker, JsonSerializer.Serialize(store.Ignored));
        }
        finally { Console.SetError(before); }
        Assert.Contains("3 value(s) of the wrong type", log.ToString());
        Assert.DoesNotContain(marker, log.ToString());
    }

    [Fact]
    public void TheReportIsNotPartOfTheSettings()
    {
        // what the phone and a browser panel get (/api/config) and /api/settings are made from AgentConfig alone
        Assert.DoesNotContain(typeof(AgentConfig).GetProperties(), p => p.PropertyType == typeof(IReadOnlyList<IgnoredValue>) || p.Name.Contains("Ignored", StringComparison.Ordinal) && p.PropertyType != typeof(string[]));
        Assert.False(Lan.AllowedOverLan(new PathString("/api/settings/file")));
        Assert.False(BrowserPanel.AllowedForBrowser(new PathString("/api/settings/file")));
    }

    [Fact]
    public void TheFirstWriteKeepsTheFileAsItWasThenWritesItWhole()
    {
        const string hand = """{"weather":{"city":"Izmir","lat":"north"},"display":{"rotationSec":"15"}}""";
        File.WriteAllText(FilePath, hand);
        var store = new ConfigStore(FilePath);
        Assert.Equal(2, store.Ignored.Count);
        Assert.Null(store.Save(JsonSerializer.Serialize(store.Get(), ConfigStore.WriteOpts), store.Version));
        Assert.Equal(hand, File.ReadAllText(store.UnreadableCopy));
        Assert.Empty(store.Ignored); // the file has every value now
        Assert.Equal("Izmir", store.Get().Weather.City);
        Assert.Null(store.Save("""{"weather":{"city":"Riga"}}""", store.Version));
        Assert.Equal(hand, File.ReadAllText(store.UnreadableCopy)); // only the next such file replaces it
        if (!OperatingSystem.IsWindows()) Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(store.UnreadableCopy)); // it holds keys
    }

    [Fact]
    public void WhatTheAgentWritesOnItsOwnKeepsTheFileFirstToo()
    {
        // a file from before the trusted phones list: the first start writes the list (UsbTrust.Migrate)
        const string hand = """{"weather":{"lat":"north"},"ignoredDeviceSerials":["R58BAD"]}""";
        File.WriteAllText(FilePath, hand);
        var store = new ConfigStore(FilePath);
        UsbTrust.Migrate(store, fileExistedBefore: true, ranBefore: true, ["R58AAA", "R58BAD"], _ => false, NullLogger.Instance);
        Assert.Equal(hand, File.ReadAllText(store.UnreadableCopy));
        Assert.Equal(["R58AAA"], store.Get().TrustedUsbSerials ?? []); // the ignored phone is still ignored
        Assert.Equal(["R58BAD"], store.Get().IgnoredDeviceSerials);

        File.Delete(store.UnreadableCopy);
        File.WriteAllText(FilePath, hand);
        File.SetLastWriteTimeUtc(FilePath, DateTime.UtcNow.AddSeconds(5));
        Assert.Null(store.UpdatePlugins(_ => new Dictionary<string, PluginApproval>()));
        Assert.Equal(hand, File.ReadAllText(store.UnreadableCopy));
    }

    [Fact]
    public void AWriteThatCannotKeepTheFileWritesNothing()
    {
        const string hand = """{"weather":{"lat":"north"},"trustedUsbSerials":[]}""";
        File.WriteAllText(FilePath, hand);
        var store = new ConfigStore(FilePath);
        Directory.CreateDirectory(store.UnreadableCopy); // in the way of the copy
        Assert.Contains("nothing was saved", store.Save("""{"weather":{"city":"Riga"}}""", store.Version));
        Assert.NotNull(store.UpdatePlugins(_ => new Dictionary<string, PluginApproval>()));
        Assert.Null(store.UpdatePlugins(_ => null)); // nothing to write: nothing to keep either
        Assert.Contains("nothing was saved", InstallerPort.Save(FilePath, 18765));
        Assert.Equal(hand, File.ReadAllText(FilePath));
        Assert.False(File.Exists(store.UnreadableCopy + ".tmp"));
    }

    [Fact]
    public void SetupSavesThePortInAFileWithAValueOfTheWrongTypeAndKeepsTheFileFirst()
    {
        const string hand = """{"weather":{"city":"Izmir","lat":"north"},"trustedUsbSerials":[]}""";
        File.WriteAllText(FilePath, hand);
        Assert.Null(InstallerPort.Save(FilePath, 18765));
        Assert.Equal(18765, AgentEndpoint.SavedPort(FilePath));
        var store = new ConfigStore(FilePath);
        Assert.Equal("Izmir", store.Get().Weather.City);
        Assert.Equal(hand, File.ReadAllText(store.UnreadableCopy));

        // a number the reader takes and the writer does not: an error for setup, and the file as it was
        const string infinite = """{"weather":{"lat":1e400},"trustedUsbSerials":[]}""";
        File.WriteAllText(FilePath, infinite);
        Assert.Contains("Could not save the settings", InstallerPort.Save(FilePath, 18766));
        Assert.Equal(infinite, File.ReadAllText(FilePath));

        // the save's own checks see the file's rows, not what normalizing them would keep
        const string twice = """{"quotaAccounts":[{"provider":"zai","label":"work","apiKey":"k"},{"provider":"zai","label":"Work","apiKey":"k2"}],"trustedUsbSerials":[]}""";
        File.WriteAllText(FilePath, twice);
        Assert.NotNull(InstallerPort.Save(FilePath, 18766));
        Assert.Equal(twice, File.ReadAllText(FilePath));

        // and what the save puts back itself still saves (a "lan": null)
        File.WriteAllText(FilePath, """{"lan":null,"trustedUsbSerials":[]}""");
        Assert.Null(InstallerPort.Save(FilePath, 18767));
        Assert.Equal(18767, AgentEndpoint.SavedPort(FilePath));
    }

    [Fact]
    public void ADictionaryInsideAnEntryReportsTheEntryAndItsLineAndKeysDifferingInCaseFindTheirOwnLine()
    {
        var (config, ignored) = ConfigLoad.Read("""
            {
              "translations": {
                "fr": { "s.foo": { "text": 7, "source": "Foo" } },
                "de": { "s.foo": { "text": "Foo", "source": "Foo" } }
              },
              "display": { "rotationPageSec": {
                "home": 20,
                "HOME": "bad"
              } }
            }
            """);
        Assert.Equal(["de"], config.Translations.Keys);
        Assert.Equal([("translations[fr]", (int?)3, "entry"), ("display.rotationPageSec[HOME]", (int?)8, "entry")],
            ignored.Select(i => (i.Path, i.Line, i.Expected)));

        // with the setting's name in another case the place is found in any case only, where both keys are one: no line
        var (_, odd) = ConfigLoad.Read("{\n\"display\": { \"RotationPageSec\": {\n\"home\": 20,\n\"HOME\": \"bad\" } }\n}");
        var report = Assert.Single(odd);
        Assert.Equal("display.rotationPageSec[HOME]", report.Path);
        Assert.Null(report.Line);
    }

    [Fact]
    public void ARequestBodyWithAValueOfTheWrongTypeIsStillRefused()
    {
        var store = new ConfigStore(FilePath);
        Assert.StartsWith("Invalid JSON", store.Save("""{"display":{"rotationSec":"15"}}"""));
    }

    // Every switch that is on by default, every list whose absence (null) means "all" or "every", and by its name every
    // switch whose on is the careful side and every list of what to leave out or block: each is decided
    // here, strict (ConfigLoad.Strict) or careful (ConfigLoad.Careful) when its default allows more, or sends something
    // less protected, than the user's value could have. A new one fails this test until it is decided.
    private static readonly Dictionary<string, string> Decided = new()
    {
        ["AgentConfig.TrustedUsbSerials"] = "strict",
        ["ClaudeConfig.OnlyWhenAway"] = "careful",
        ["WorkBuddyConfig.OnlyWhenAway"] = "careful",
        ["DshConfig.OnlyWhenAway"] = "careful",
        ["OpenCodeConfig.OnlyWhenAway"] = "careful",
        ["ComputerNotificationsConfig.TitleOnly"] = "careful",
        ["ComputerTimeConfig.Ignore"] = "strict",
        ["PhoneMicConfig.StartMuted"] = "careful",
        ["DisplayConfig.FollowComputerLock"] = "careful",
        ["DisplayConfig.LockPhoneWithShortcut"] = "careful",
        ["AgentConfig.IgnoredDeviceSerials"] = "strict",
        ["AgentConfig.BlockedPhoneIds"] = "strict",
        ["GitHubConfig.Hosts"] = "a list entry: left out whole",
        ["ControlDeckConfig.HiddenOutputs"] = "which outputs the deck lists: nothing about who may connect",
        ["WidgetConfig.LandscapeHidden"] = "a widget is a list entry: left out whole",
        ["DeckLevel.Muted"] = "a list entry: left out whole",
        ["ClaudeConfig.PhoneApprovals"] = "careful",
        ["UpdateConfig.Auto"] = "strict (AgentConfig.Updates)",
        ["PhotoFrameConfig.Subfolders"] = "careful",
        ["PhoneConfig.Pages"] = "strict (AgentConfig.Phones)",
        ["DeckAction.Enabled"] = "a list entry: left out whole",
        ["MqttAction.AskFirst"] = "a list entry: left out whole",
        ["PageConfig.Enabled"] = "a list entry: left out whole",
        ["PageConfig.Widgets"] = "a list entry: left out whole",
        ["PageConfig.Options"] = "a list entry: left out whole",
        ["WidgetConfig.Options"] = "a list entry: left out whole",
        ["RuleConfig.Enabled"] = "a list entry: left out whole",
        ["RuleConfig.WhileActive"] = "a list entry: left out whole",
        ["RuleConfig.Conditions"] = "a list entry: left out whole",
        ["RuleCondition.Conditions"] = "a list entry: left out whole",
        ["Shortcut.Cycle"] = "a list entry: left out whole",
        ["Shortcut.Folder"] = "a list entry: left out whole",
        ["Shortcut.Steps"] = "a list entry: left out whole",
        ["DisplayConfig.RotationPages"] = "which pages rotate: nothing about who may connect",
        ["DisplayConfig.RotationPageSec"] = "how long a page stays: nothing about who may connect",
        ["AgentConfig.NvidiaSmi"] = "a sensor reading on this computer",
        ["CodexBarConfig.Rotate"] = "how the card rotates",
        ["DisplayConfig.ConfirmHighRiskSecondTap"] = "on is the safer side",
        ["DisplayConfig.FinishToast"] = "the panel's look",
        ["DisplayConfig.KeepAwake"] = "the phone's screen",
        ["DisplayConfig.NewYearShow"] = "the panel's look",
        ["DisplayConfig.OpenOnConnect"] = "the phone's screen",
        ["DisplayConfig.ProximityWake"] = "the phone's screen",
        ["DisplayConfig.ShowSeconds"] = "the panel's look",
        ["DisplayConfig.Vibrate"] = "the phone's feedback",
        ["DisplayConfig.VibratePageWrap"] = "the phone's feedback",
        ["DisplayConfig.VolumeKeys"] = "the phone's keys",
        ["MqttConfig.CleanSession"] = "the broker's session, not who may connect",
        ["NightConfig.Enabled"] = "the panel's look",
    };

    private static readonly System.Text.RegularExpressions.Regex CarefulOn =
        new("Only|Mute|Hide|Hidden|Private|Redact|Mask|Require|Confirm|Lock|Block|Deny|Away|Silent|Protect", System.Text.RegularExpressions.RegexOptions.CultureInvariant);
    private static readonly System.Text.RegularExpressions.Regex LeaveOut =
        new("Ignore|Block|Hidden|Hide|Exclude|Deny|Skip|Mute|Private", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    [Fact]
    public void EverySwitchThatIsOnByDefaultAndEveryListWhoseAbsenceMeansAllIsDecided()
    {
        var found = new SortedSet<string>(StringComparer.Ordinal);
        var nullability = new NullabilityInfoContext();
        void Walk(Type type, HashSet<Type> seen)
        {
            if (!seen.Add(type)) return;
            object? instance = null;
            try { instance = Activator.CreateInstance(type); } catch (MissingMethodException) { }
            foreach (var p in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                if (p.GetIndexParameters().Length > 0 || p.SetMethod is not { IsPublic: true } || p.GetCustomAttribute<JsonIgnoreAttribute>() is not null) continue;
                var t = p.PropertyType;
                var collection = t != typeof(string) && (t.IsArray || t.IsGenericType && t.GetGenericTypeDefinition() is var g
                    && (g == typeof(List<>) || g == typeof(Dictionary<,>) || g == typeof(HashSet<>)));
                if (t == typeof(bool) && instance is not null && p.GetValue(instance) is true) found.Add($"{type.Name}.{p.Name}");
                if ((t == typeof(bool) || t == typeof(bool?)) && CarefulOn.IsMatch(p.Name)) found.Add($"{type.Name}.{p.Name}");
                if (collection && LeaveOut.IsMatch(p.Name)) found.Add($"{type.Name}.{p.Name}");
                if (collection && nullability.Create(p).WriteState == NullabilityState.Nullable) found.Add($"{type.Name}.{p.Name}");
                var inner = collection ? (t.IsArray ? t.GetElementType()! : t.GetGenericArguments()[^1]) : Nullable.GetUnderlyingType(t) ?? t;
                if (inner.Assembly == typeof(AgentConfig).Assembly && inner.IsClass) Walk(inner, seen);
            }
        }
        Walk(typeof(AgentConfig), []);
        Assert.Empty(found.Except(Decided.Keys)); // new: decide them above
        Assert.Empty(Decided.Keys.Except(found)); // gone: take them out
        // what is decided is what the load does
        foreach (var (member, decision) in Decided.Where(d => d.Value == "strict"))
            Assert.Contains(member, ConfigLoad.Strict);
        foreach (var (member, decision) in Decided.Where(d => d.Value == "careful"))
            Assert.Contains(member, ConfigLoad.Careful.Keys);
    }
}
