using System.Reflection;
using Microsoft.Extensions.Logging.Abstractions;
using PhoneBox.Agent;
using Xunit;

/// <summary>A rule's night action that also turns the phone's screen off (#944): the decisions, and the phone side with a fake adb.</summary>
[Collection("adb session")] // the session-ending window (and WindowsSessionState) are static
public sealed class RuleScreenOffTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "phonebox-rulescreen-" + Guid.NewGuid().ToString("N"));
    public RuleScreenOffTests() { AdbReverse.ResetSessionEnding(); WindowsSessionState.Active = null; Directory.CreateDirectory(_dir); }
    public void Dispose() { AdbReverse.ResetSessionEnding(); WindowsSessionState.Active = null; try { Directory.Delete(_dir, true); } catch { } }

    // ---- the option

    [Fact]
    public void OnlyAnActiveNightRuleWithTheOptionAsksForIt()
    {
        AgentConfig Cfg(string then, bool screenOff, bool enabled = true) =>
            new() { Rules = [new RuleConfig { Id = "r", Then = then, ScreenOff = screenOff, Enabled = enabled }] };
        Assert.True(RuleScreenOff.Wanted(Cfg("night", true), ["r"]));
        Assert.False(RuleScreenOff.Wanted(Cfg("night", true), []));
        Assert.False(RuleScreenOff.Wanted(Cfg("night", true), ["other"]));
        Assert.False(RuleScreenOff.Wanted(Cfg("night", false), ["r"]));
        Assert.False(RuleScreenOff.Wanted(Cfg("notify", true), ["r"])); // left over from when the rule was a night one
        Assert.False(RuleScreenOff.Wanted(Cfg("night", true, enabled: false), ["r"]));
        Assert.False(new RuleConfig().ScreenOff);
    }

    [Fact]
    public void TheOptionIsReadStrictlyAndSurvivesASave()
    {
        var path = Path.Combine(_dir, "rules.json");
        bool[] Read(ConfigStore store) => [.. store.Get().Rules.Select(r => r.ScreenOff)];
        File.WriteAllText(path, """
            {"rules":[{"id":"a","name":"A","when":"idle","then":"night","screenOff":true},
                      {"id":"b","name":"B","when":"idle","then":"night","screenOff":"yes"},
                      {"id":"c","name":"C","when":"idle","then":"night"}]}
            """);
        var store = new ConfigStore(path);
        Assert.Equal([true, false, false], Read(store));
        Assert.Null(store.Save(System.Text.Json.JsonSerializer.Serialize(store.Get(), ConfigStore.WriteOpts), store.Version, out _));
        Assert.Equal([true, false, false], Read(new ConfigStore(path)));
    }

    // ---- when

    private sealed class Rig
    {
        public bool Wanted, Ending, LockHolds, Absent;
        public long Now;
        public string[] Lit = ["P1"];
        public List<string> Calls = [];
        public RuleScreenPolicy Policy;
        public Rig() => Policy = new(() => Wanted, () => Ending, _ => LockHolds,
            (ours, ct) => { Calls.Add("sleep"); foreach (var id in Lit) ours(id); ct.ThrowIfCancellationRequested(); return Task.CompletedTask; },
            (ids, _) => { Calls.Add("wake:" + string.Join(",", ids)); return Task.FromResult(Absent ? [] : ids.ToArray()); }) { Ticks = () => Now };
        public async Task Step(bool wanted, int times = 1) { Wanted = wanted; for (var i = 0; i < times; i++) { await Policy.StepAsync(default); Now += 1000; } }
    }

    [Fact]
    public async Task OneSleepKeyWhenTheRuleStartsAndOneWakeWhenItEnds()
    {
        var rig = new Rig();
        await rig.Step(false, 3);
        Assert.Empty(rig.Calls);
        await rig.Step(true, 5); // a phone switched on by hand meanwhile is not put to sleep again
        Assert.Equal(["sleep"], rig.Calls);
        Assert.Equal(["P1"], rig.Policy.Slept);
        await rig.Step(false, 3);
        Assert.Equal(["sleep", "wake:P1"], rig.Calls);
        Assert.Empty(rig.Policy.Slept);
    }

    [Fact]
    public async Task APhoneThatWasDarkAlreadyIsNotWoken()
    {
        var rig = new Rig { Lit = [] };
        await rig.Step(true);
        await rig.Step(false);
        Assert.Equal(["sleep"], rig.Calls);
    }

    [Fact]
    public async Task AWakeThatDoesNotReachThePhoneIsTriedAgainForAWhile()
    {
        var rig = new Rig { Absent = true };
        await rig.Step(true);
        await rig.Step(false, 2);
        Assert.Equal(["P1"], rig.Policy.Slept);
        await rig.Step(false, 100);
        Assert.Empty(rig.Policy.Slept);
        Assert.Equal(1 + RuleScreenPolicy.WakeForMs / 1000, rig.Calls.Count(c => c == "wake:P1"));

        // it starts over the next time
        rig.Absent = false;
        await rig.Step(true);
        await rig.Step(false);
        Assert.Empty(rig.Policy.Slept);
    }

    [Fact]
    public async Task WhileTheComputersLockKeepsThePhoneDarkItIsWokenAfterTheUnlock()
    {
        var rig = new Rig { LockHolds = true };
        await rig.Step(true);
        await rig.Step(false, 100); // the mouse moved on the lock screen
        Assert.Equal(["sleep"], rig.Calls);
        rig.LockHolds = false;
        await rig.Step(false);
        Assert.Equal(["sleep", "wake:P1"], rig.Calls);
    }

    [Fact]
    public async Task AnAgentThatStopsDoesNotWaitForTheUnlock()
    {
        var rig = new Rig { LockHolds = true };
        await rig.Step(true);
        await rig.Policy.ReleaseAsync(default, stopping: true);
        Assert.Equal(["sleep", "wake:P1"], rig.Calls);
    }

    [Fact]
    public async Task ASleepCutOffHalfwayStillLeavesThePhoneKnown()
    {
        var rig = new Rig { Wanted = true };
        await Assert.ThrowsAsync<OperationCanceledException>(() => rig.Policy.StepAsync(new CancellationToken(canceled: true)));
        await rig.Policy.ReleaseAsync(default, stopping: true);
        Assert.Equal(["sleep", "wake:P1"], rig.Calls);
    }

    [Fact]
    public async Task NothingIsStartedWhileTheSessionEnds()
    {
        var rig = new Rig();
        await rig.Step(true);
        rig.Ending = true;
        await rig.Step(false);
        await rig.Policy.ReleaseAsync(default);
        Assert.Equal(["sleep"], rig.Calls);
    }

    // ---- the phone

    [Theory]
    [InlineData("Power Manager State:\r\n  mWakefulness=Awake\r\n  mWakefulnessChanging=false", false)]
    [InlineData("  mWakefulness=Asleep\n", true)]
    [InlineData("  mWakefulness=Dozing\n", true)]
    [InlineData("  mWakefulness=Dreaming\n", false)]
    [InlineData("  mWakefulnessChanging=false\n", null)]
    [InlineData("", null)]
    public void ThePowerDumpTellsWhetherThePhoneSleeps(string dump, bool? asleep) => Assert.Equal(asleep, AdbReverse.Asleep(dump));

    private AdbReverse Adb(string[] devices, string? chosen, string wakefulness, string[]? ignored = null)
    {
        var win = OperatingSystem.IsWindows();
        var path = Path.Combine(_dir, win ? "adb.cmd" : "adb");
        File.WriteAllText(path, win
            ? string.Join("\r\n", "@echo off", ">>\"%~dp0calls.log\" echo %*", $"if \"%5\"==\"power\" echo   mWakefulness={wakefulness}", "exit /b 0", "")
            : string.Join("\n", "#!/bin/sh", "echo \"$*\" >> \"$(dirname \"$0\")/calls.log\"", $"if [ \"$5\" = power ]; then echo '  mWakefulness={wakefulness}'; fi", "exit 0", ""));
        if (!win) File.SetUnixFileMode(path, (UnixFileMode)0b111_101_101);
        var cfg = Path.Combine(_dir, "config.json");
        File.WriteAllText(cfg, System.Text.Json.JsonSerializer.Serialize(new { adbPath = path, deviceSerial = chosen ?? "", ignoredDeviceSerials = ignored ?? [] }));
        var adb = new AdbReverse(new ConfigStore(cfg), NullLogger<AdbReverse>.Instance) { Finder = _ => path };
        void Set(string field, string[] value) => typeof(AdbReverse).GetField(field, BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(adb, value);
        Set("_all", devices);
        Set("_devices", chosen is null ? devices : [.. devices.Where(d => d == chosen)]); // as a round leaves it: the chosen phone only
        return adb;
    }
    private string[] Calls() => File.Exists(Path.Combine(_dir, "calls.log")) ? [.. File.ReadAllLines(Path.Combine(_dir, "calls.log")).Select(l => l.Trim())] : [];

    [Fact]
    public async Task OnlyTheChosenPhoneOverUsbGetsTheSleepKey()
    {
        List<string> ours = [];
        await Adb(["P1", "P2"], "P1", "Awake").SleepLitUsbAsync(ours.Add, default);
        Assert.Equal(["P1"], ours);
        Assert.Equal(["-s P1 shell dumpsys power", "-s P1 shell input keyevent KEYCODE_SLEEP"], Calls());
    }

    [Theory]
    [InlineData("P1", null, "Awake")]                               // no phone chosen
    [InlineData("192.168.1.20:5555", "192.168.1.20:5555", "Awake")] // over Wi-Fi: only the night screen
    [InlineData("P1", "P1", "Asleep")]                              // dark already: not ours to wake later
    public async Task OtherwiseNoKeyIsSent(string device, string? chosen, string wakefulness)
    {
        await Adb([device], chosen, wakefulness).SleepLitUsbAsync(_ => Assert.Fail("not ours"), default);
        Assert.DoesNotContain(Calls(), c => c.Contains("keyevent"));
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(null, false)] // it can't be read: the rule's own end wakes the phone
    public void OnAMacAndLinuxTheUnlockWakesOnlyWhenThePhoneFollowsTheLock(bool? locked, bool holds)
    {
        var unix = OperatingSystem.IsMacOS() || OperatingSystem.IsLinux(); // Windows has its own follower
        foreach (var follow in new[] { true, false })
        {
            var cfg = Path.Combine(_dir, "lock.json");
            File.WriteAllText(cfg, System.Text.Json.JsonSerializer.Serialize(new { display = new { followComputerLock = follow } }));
            var adb = new AdbReverse(new ConfigStore(cfg), NullLogger<AdbReverse>.Instance) { ComputerLocked = _ => locked };
            Assert.Equal(unix && follow && holds, adb.ComputerLockHoldsPhone(default));
        }
    }

    [Fact]
    public async Task APhoneSwitchedOnByHandIsLeftAloneAtTheEnd()
    {
        Assert.Equal(["P1"], await Adb(["P1"], "P1", "Awake").WakeAsleepAsync(["P1"], default));
        Assert.Equal(["-s P1 shell dumpsys power"], Calls());
    }

    [Fact]
    public async Task ASleepingPhoneIsWokenWithThePanelInFront()
    {
        Assert.Equal(["P1"], await Adb(["P1"], "P1", "Asleep").WakeAsleepAsync(["P1"], default));
        Assert.Contains("-s P1 shell input keyevent KEYCODE_WAKEUP", Calls());
        Assert.Contains("-s P1 shell am start -n " + AdbReverse.PanelActivity, Calls());
        Assert.DoesNotContain(Calls(), c => c.Contains("input text") || c.Contains("input swipe"));
    }

    [Fact]
    public async Task ThePhoneThatWasPutToSleepIsWokenAlsoWhenAnotherOneIsChosenNow()
    {
        Assert.Equal(["P1"], await Adb(["P1", "P2"], "P2", "Asleep").WakeAsleepAsync(["P1"], default));
        Assert.Contains("-s P1 shell input keyevent KEYCODE_WAKEUP", Calls());
        Assert.DoesNotContain(Calls(), c => c.Contains("P2"));
    }

    [Theory]
    [InlineData("P1", "Unheard")] // no clear answer: somebody may be using it
    [InlineData("P2", "Asleep")]  // not connected right now
    public async Task WithoutAClearAnswerNothingIsSentAndItIsTriedAgain(string connected, string wakefulness)
    {
        Assert.Empty(await Adb([connected], "P1", wakefulness).WakeAsleepAsync(["P1"], default));
        Assert.DoesNotContain(Calls(), c => c.Contains("keyevent") || c.Contains("am start"));
    }

    [Fact]
    public async Task APhoneIgnoredMeanwhileGetsNothing()
    {
        Assert.Empty(await Adb(["P1"], "P1", "Asleep", ignored: ["P1"]).WakeAsleepAsync(["P1"], default));
        Assert.Empty(Calls());
    }

    // the fake adb from now on: the phone's state, and a word of "adb shell" that fails
    private void Phone(string wakefulness, string? fails = null)
    {
        var path = Path.Combine(_dir, OperatingSystem.IsWindows() ? "adb.cmd" : "adb");
        var text = _adb.Replace("Asleep", wakefulness);
        File.WriteAllText(path, fails is null ? text : OperatingSystem.IsWindows()
            ? text.Replace("exit /b 0", $"if \"%4\"==\"{fails}\" exit /b 1\r\nexit /b 0")
            : text.Replace("exit 0", $"if [ \"$4\" = {fails} ]; then exit 1; fi\nexit 0"));
    }
    private string _adb = "";
    private AdbReverse AsleepPhone()
    {
        var adb = Adb(["P1"], "P1", "Asleep");
        _adb = File.ReadAllText(Path.Combine(_dir, OperatingSystem.IsWindows() ? "adb.cmd" : "adb"));
        return adb;
    }
    private int Panels() => Calls().Count(c => c.Contains("am start"));

    [Fact]
    public async Task APanelThatDidNotOpenIsTriedAgainAlthoughThePhoneIsAwakeByThen()
    {
        var adb = AsleepPhone();
        Phone("Asleep", fails: "am");
        Assert.Empty(await adb.WakeAsleepAsync(["P1"], default));
        Phone("Awake");
        Assert.Equal(["P1"], await adb.WakeAsleepAsync(["P1"], default));
        Assert.Equal(2, Panels());
    }

    [Fact]
    public async Task AWakeKeyThatDidNotGetThroughLeavesALaterWakeToItsUser()
    {
        var adb = AsleepPhone();
        Phone("Asleep", fails: "input");
        Assert.Empty(await adb.WakeAsleepAsync(["P1"], default));
        Phone("Awake"); // switched on by hand meanwhile
        Assert.Equal(["P1"], await adb.WakeAsleepAsync(["P1"], default));
        Assert.Equal(0, Panels());
    }

    [Fact]
    public async Task APanelLeftOverFromAnEarlierWakeIsForgottenOnceThePhoneSleepsAgain()
    {
        var adb = AsleepPhone();
        Phone("Asleep", fails: "am");
        Assert.Empty(await adb.WakeAsleepAsync(["P1"], default));
        Phone("Asleep");
        await adb.SleepLitUsbAsync(_ => Assert.Fail("dark already"), default); // the next hold
        Phone("Awake"); // switched on by hand during it
        Assert.Equal(["P1"], await adb.WakeAsleepAsync(["P1"], default));
        Assert.Equal(1, Panels());
    }
}
