using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using PhoneBox.Agent;
using Xunit;

/// <summary>
/// Which USB phones the agent sets up (<see cref="UsbTrust"/>): one nobody trusted on this computer waits, the one "Phone
/// to use" names and the trusted ones are used, and the first start after an update keeps the phones used before.
/// </summary>
public sealed class UsbTrustTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "phonebox-usbtrust-" + Guid.NewGuid().ToString("N"));
    public UsbTrustTests() => Directory.CreateDirectory(_dir);
    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    private string ConfigPath => Path.Combine(_dir, "config.json");

    private ConfigStore Store(string json)
    {
        File.WriteAllText(ConfigPath, json);
        return new ConfigStore(ConfigPath);
    }

    private static UsbTrust Trust(ConfigStore store, Func<long>? clock = null) =>
        new(store, NullLogger<UsbTrust>.Instance) { Clock = clock ?? (() => Environment.TickCount64) };

    [Fact]
    public void OnlyTheTrustedThePhoneToUseAndNetworkSerialsAreTrusted()
    {
        var c = new AgentConfig { TrustedUsbSerials = ["MINE"], DeviceSerial = "PINNED" };
        Assert.True(UsbTrust.IsTrusted(c, "MINE"));
        Assert.True(UsbTrust.IsTrusted(c, "PINNED"));
        Assert.True(UsbTrust.IsTrusted(c, "192.168.1.20:41000")); // only after adb connect on this computer
        Assert.True(UsbTrust.IsTrusted(c, "adb-R58M12345-AbCdEf._adb-tls-connect._tcp"));
        Assert.False(UsbTrust.IsTrusted(c, "STRANGER"));
        Assert.False(UsbTrust.IsTrusted(c, "mine")); // exact
        Assert.False(UsbTrust.IsTrusted(new AgentConfig(), "STRANGER")); // no list (an unreadable file): nobody
        Assert.False(UsbTrust.IsTrusted(new AgentConfig { DeviceSerial = "" }, ""));
    }

    [Theory]
    [InlineData("R58M12345", true)]
    [InlineData("emulator-5554", true)]
    [InlineData("", false)]
    [InlineData("two words", false)]
    [InlineData("tab\there", false)]
    [InlineData("192.168.1.20:5555", false)]
    public void ASerialTheListsMayHold(string serial, bool valid) => Assert.Equal(valid, UsbTrust.IsValidSerial(serial));

    [Fact]
    public void ANewSerialWaitsAndIsAnnouncedOncePerAttach()
    {
        var store = Store("{\"trustedUsbSerials\":[\"MINE\"]}");
        var trust = Trust(store);
        var said = new List<string>();
        trust.Waiting += said.Add;

        Assert.Equal(["MINE"], trust.Filter(["MINE", "STRANGER"], store.Get()));
        Assert.Equal(["STRANGER"], trust.Pending);
        trust.Filter(["MINE", "STRANGER"], store.Get());
        Assert.Equal(["STRANGER"], said);

        trust.Filter(["MINE"], store.Get()); // unplugged: no longer asked about
        Assert.Empty(trust.Pending);
        trust.Filter(["MINE", "STRANGER"], store.Get()); // plugged in again: asked again
        Assert.Equal(["STRANGER", "STRANGER"], said);
        Assert.DoesNotContain("STRANGER", store.Get().TrustedUsbSerials!); // waiting trusts nothing
    }

    [Fact]
    public void TrustTakesOnlyASerialThatWaits()
    {
        var store = Store("{\"trustedUsbSerials\":[]}");
        var trust = Trust(store);
        Assert.Equal(404, trust.Trust("STRANGER", null).Status); // not on the cable now
        Assert.Equal(400, trust.Trust("two words", null).Status);
        Assert.Equal(400, trust.Trust(null, null).Status);
        Assert.Empty(store.Get().TrustedUsbSerials!);

        trust.Filter(["STRANGER"], store.Get());
        Assert.Equal(409, trust.Trust("STRANGER", store.Version - 1).Status); // a page that loaded older settings
        var ok = trust.Trust("STRANGER", store.Version);
        Assert.Equal(200, ok.Status);
        Assert.Equal(["STRANGER"], ok.TrustedUsbSerials);
        Assert.Equal(store.VersionText, ok.Version);
        Assert.Equal(["STRANGER"], store.Get().TrustedUsbSerials);
        Assert.Empty(trust.Pending);
        Assert.Equal(["STRANGER"], trust.Filter(["STRANGER"], store.Get()));
    }

    [Fact]
    public void IgnoreAddsTheSerialToTheIgnoredDevices()
    {
        var store = Store("{\"trustedUsbSerials\":[],\"ignoredDeviceSerials\":[\"OLD\"]}");
        var trust = Trust(store);
        trust.Filter(["STRANGER"], store.Get());
        var r = trust.Ignore("STRANGER", null);
        Assert.Equal(200, r.Status);
        Assert.Equal(["OLD", "STRANGER"], r.IgnoredDeviceSerials);
        Assert.Equal(["OLD", "STRANGER"], store.Get().IgnoredDeviceSerials);
        Assert.Empty(store.Get().TrustedUsbSerials!);
        Assert.Empty(trust.Pending);
    }

    [Fact]
    public void TheListKeepsTheNewestWhenItIsFull()
    {
        var full = Enumerable.Range(0, UsbTrust.MaxTrusted).Select(i => "P" + i).ToArray();
        var store = Store(JsonSerializer.Serialize(new { trustedUsbSerials = full }));
        var trust = Trust(store);
        trust.Filter(["NEW"], store.Get());
        Assert.Equal(200, trust.Trust("NEW", null).Status);
        var list = store.Get().TrustedUsbSerials!;
        Assert.Equal(UsbTrust.MaxTrusted, list.Count);
        Assert.Equal("NEW", list[^1]);
        Assert.DoesNotContain("P0", list);
    }

    [Fact]
    public void TheSettingsFileKeepsTheListAndAMissingOneStaysMissing()
    {
        var store = Store("{\"trustedUsbSerials\":[\" A \",\"A\",\"\",\"1.2.3.4:5555\",\"B\"]}");
        Assert.Equal(["A", "B"], store.Get().TrustedUsbSerials);
        Assert.Null(Store("{}").Get().TrustedUsbSerials);
    }

    // ---------------------------------------------------------------- the first start after an update

    private void WriteRemembered(params string[] serials) => File.WriteAllText(Path.Combine(_dir, "wifi-adb-phones.json"),
        JsonSerializer.Serialize(serials.Select(s => new { hwSerial = s, endpoint = "192.168.1.20:41000" })));

    [Fact]
    public void AnUpdateKeepsThePhonesUsedBeforeButNotBlockedOrIgnoredOnes()
    {
        var store = Store("{\"deviceSerial\":\"PINNED\",\"ignoredDeviceSerials\":[\"IGNORED\"]}");
        WriteRemembered("WIFI1");
        var known = new[] { "USED1", "USED2", "BLOCKED", "IGNORED", "10.0.0.2:5555" }.Concat(UsbTrust.RememberedSerials(_dir));
        var earlier = UsbTrust.Migrate(store, fileExistedBefore: true, ranBefore: true, known, s => s == "BLOCKED", NullLogger.Instance);
        Assert.True(earlier);
        Assert.Equal(["USED1", "USED2", "WIFI1", "PINNED"], store.Get().TrustedUsbSerials);
        Assert.Contains("\"trustedUsbSerials\"", File.ReadAllText(ConfigPath));
        // done once: the next start finds the list and changes nothing, even when the list was emptied by hand since
        // (a new store reads the file: one written within the same timestamp tick may not be noticed by the old one)
        store = Store("{\"trustedUsbSerials\":[]}");
        Assert.False(UsbTrust.Migrate(store, true, true, ["USED1"], _ => false, NullLogger.Instance));
        Assert.Empty(store.Get().TrustedUsbSerials!);
    }

    [Fact]
    public void AFreshInstallTrustsNothing()
    {
        // the defaults have the key: nothing is taken from before, and no window opens
        var store = Store("{\"trustedUsbSerials\":[]}");
        Assert.False(UsbTrust.Migrate(store, true, true, ["USED1"], _ => false, NullLogger.Instance));
        Assert.Empty(store.Get().TrustedUsbSerials!);
        // a file written in this start, not left by an earlier one
        var fresh = Store("{}");
        Assert.False(UsbTrust.Migrate(fresh, fileExistedBefore: false, ranBefore: false, ["USED1"], _ => false, NullLogger.Instance));
        Assert.Empty(fresh.Get().TrustedUsbSerials!);
        // the key there, even as null, was written by a version with the list
        var nulled = Store("{\"trustedUsbSerials\":null}");
        Assert.False(UsbTrust.Migrate(nulled, true, true, ["USED1"], _ => false, NullLogger.Instance));
        Assert.Empty(nulled.Get().TrustedUsbSerials!);
    }

    [Fact]
    public void AnUnreadableSettingsFileIsLeftAloneAndTrustsNothing()
    {
        const string broken = "{\"pages\": [ this is not JSON";
        var store = Store(broken);
        Assert.False(UsbTrust.Migrate(store, true, true, ["USED1"], _ => false, NullLogger.Instance));
        Assert.Equal(broken, File.ReadAllText(ConfigPath));
        Assert.False(UsbTrust.RanBefore(ConfigPath));
        Assert.False(UsbTrust.IsTrusted(store.Get(), "USED1"));
    }

    /// <summary>
    /// A settings file written before the first start (by hand, a script, a dotfiles copy) has no key but no agent ran with
    /// it: whatever is on the cable then must not be trusted. Only a file an agent wrote its Wi-Fi key into opens the window.
    /// </summary>
    [Fact]
    public void AHandWrittenFileOpensNoWindow()
    {
        var store = Store("{\"display\":{\"language\":\"de\"}}");
        Assert.False(UsbTrust.RanBefore(ConfigPath));
        Assert.False(UsbTrust.Migrate(store, fileExistedBefore: true, ranBefore: false, [], _ => false, NullLogger.Instance));
        Assert.Empty(store.Get().TrustedUsbSerials!);
        Assert.Equal("de", store.Get().Display.Language); // the rest of the file is kept
    }

    [Fact]
    public void AnEarlierAgentLeftItsWiFiKey()
    {
        Store("{\"lan\":{\"enabled\":false,\"token\":\"abc123\"}}");
        Assert.True(UsbTrust.RanBefore(ConfigPath));
        Store("{\"lan\":{\"token\":\"\"}}");
        Assert.False(UsbTrust.RanBefore(ConfigPath));
        Assert.False(UsbTrust.RanBefore(Path.Combine(_dir, "missing.json")));
    }

    /// <summary>The start writes the settings before the list is filled in: that write must not make the file look new.</summary>
    [Fact]
    public void TheStartsOwnWriteKeepsAnEarlierFileWithoutTheList()
    {
        var store = Store("{\"pages\":[]}");
        store.PersistGenerated(); // makes and writes the Wi-Fi key, as every start does
        Assert.True(UsbTrust.RanBefore(ConfigPath));
        Assert.DoesNotContain("trustedUsbSerials", File.ReadAllText(ConfigPath), StringComparison.OrdinalIgnoreCase);
        Assert.True(UsbTrust.Migrate(store, true, true, ["USED1"], _ => false, NullLogger.Instance));
        Assert.Equal(["USED1"], store.Get().TrustedUsbSerials);
    }

    [Fact]
    public void ThePendingListIsNotAPhonePath() => Assert.False(Lan.AllowedOverLan(new PathString("/api/info")));

    [Fact]
    public void AfterAnUpdateThePhonesOnTheCableNowAreKeptButNotOneThatComesLater()
    {
        var now = 1_000L;
        var store = Store("{\"trustedUsbSerials\":[]}");
        var trust = Trust(store, () => now);
        trust.StartGrace();
        Assert.Equal(["ONCABLE"], trust.Filter(["ONCABLE"], store.Get()));
        Assert.Equal(["ONCABLE"], store.Get().TrustedUsbSerials);
        Assert.Empty(trust.Pending);
        // the window closed with that round: a phone plugged in a moment later waits
        Assert.Equal(["ONCABLE"], trust.Filter(["ONCABLE", "LATER"], store.Get()));
        Assert.Equal(["LATER"], trust.Pending);
    }

    [Fact]
    public void TheWindowAfterAnUpdateEndsByItself()
    {
        var now = 1_000L;
        var store = Store("{\"trustedUsbSerials\":[]}");
        var trust = Trust(store, () => now);
        trust.StartGrace();
        Assert.Empty(trust.Filter([], store.Get())); // no phone yet: still open
        Assert.True(trust.GraceOpen);
        now += UsbTrust.GraceMs;
        Assert.Empty(trust.Filter(["LATE"], store.Get()));
        Assert.Equal(["LATE"], trust.Pending);
        Assert.Empty(store.Get().TrustedUsbSerials!);
    }

    [Fact]
    public void AWirelessConnectionDoesNotCloseTheWindow()
    {
        var store = Store("{\"trustedUsbSerials\":[]}");
        var trust = Trust(store, () => 1_000);
        trust.StartGrace();
        trust.Filter(["192.168.1.20:41000"], store.Get());
        Assert.True(trust.GraceOpen);
    }

    [Fact]
    public void AnInvalidSerialIsNeverTrustedDuringTheGraceWindow()
    {
        var store = Store("{\"trustedUsbSerials\":[]}");
        var trust = Trust(store, () => 1_000);
        var tooLong = new string('X', UsbTrust.MaxSerialLength + 1);
        trust.StartGrace();
        Assert.Equal(["GOOD"], trust.Filter(["GOOD", tooLong, "bad serial"], store.Get()));
        Assert.Equal(["GOOD"], store.Get().TrustedUsbSerials);
    }

    // ---------------------------------------------------------------- the defaults and the installer write the key

    [Theory]
    [InlineData("config.default.json")]
    [InlineData("config.default.macos.json")]
    [InlineData("config.default.linux.json")]
    public void EveryDefaultSettingsFileHasTheList(string resource)
    {
        using var stream = typeof(AgentConfig).Assembly.GetManifestResourceStream(resource)!;
        var text = new StreamReader(stream).ReadToEnd();
        if (resource.Contains("linux")) text = LinuxDefaultShortcuts.Filter(text, _ => false);
        var list = Assert.IsType<JsonArray>(JsonNode.Parse(text, null, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true })!["trustedUsbSerials"]);
        Assert.Empty(list);
    }

    [Fact]
    public void ThePortTheInstallerSavesInANewFileComesWithTheList()
    {
        var path = Path.Combine(_dir, "installer.json");
        Assert.Null(InstallerPort.Save(path, 8799));
        Assert.Empty(new ConfigStore(path).Get().TrustedUsbSerials!);
    }

    // ---------------------------------------------------------------- what else the list touches

    [Fact]
    public void ASaveOfTheSettingsKeepsTheStoredList()
    {
        var current = new AgentConfig { TrustedUsbSerials = ["MINE"] };
        var stale = new AgentConfig { TrustedUsbSerials = [] };
        Assert.True(UsbTrustApi.KeepTrusted(stale, current));
        Assert.Equal(["MINE"], stale.TrustedUsbSerials);
        var script = new AgentConfig(); // a script that leaves the list out
        Assert.True(UsbTrustApi.KeepTrusted(script, current));
        Assert.Equal(["MINE"], script.TrustedUsbSerials);
        var added = new AgentConfig { TrustedUsbSerials = ["MINE", "STRANGER"] };
        Assert.True(UsbTrustApi.KeepTrusted(added, current));
        Assert.Equal(["MINE"], added.TrustedUsbSerials);
        Assert.False(UsbTrustApi.KeepTrusted(new AgentConfig { TrustedUsbSerials = ["MINE"] }, current));
    }

    [Fact]
    public void AnUntrustedSerialCannotRegisterAKey()
    {
        var c = new AgentConfig { TrustedUsbSerials = ["MINE"] };
        var usb = new UsbLink(45678, "pin") { Trusted = s => UsbTrust.IsTrusted(c, s) };
        usb.SetKey("STRANGER", "stranger-key-0123456789abcdef0123456789");
        usb.SetKey("MINE", "mine-key-0123456789abcdef0123456789abcd");
        Assert.False(usb.HasKey("STRANGER"));
        Assert.True(usb.HasKey("MINE"));
        Assert.Equal(UsbLink.Access.Unauthorized, usb.Authorize("GET", "/api/pair", "", "Bearer stranger-key-0123456789abcdef0123456789"));
    }

    [Theory]
    [InlineData(UsbTrustApi.TrustPath)]
    [InlineData(UsbTrustApi.IgnorePath)]
    public void TrustAndIgnoreAreNotPhonePaths(string path)
    {
        Assert.False(Lan.AllowedOverLan(new PathString(path)));
        Assert.False(UsbLink.Allowed("POST", new PathString(path)));
        Assert.False(UsbLink.Allowed("GET", new PathString(path)));
        Assert.False(BrowserPanel.AllowedForBrowser(new PathString(path), "POST"));
    }

    [Fact]
    public void ThePhoneNeverSeesTheList()
    {
        var json = JsonSerializer.Serialize(new AgentConfig { TrustedUsbSerials = ["SECRETSERIAL"] }.ToPublic());
        Assert.DoesNotContain("SECRETSERIAL", json);
        Assert.DoesNotContain("trustedUsb", json, StringComparison.OrdinalIgnoreCase);
    }
}
