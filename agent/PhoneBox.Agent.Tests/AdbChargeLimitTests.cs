using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using PhoneBox.Agent;
using Xunit;

/// <summary>
/// Android's own charge limit, read for the settings page, against a fake adb that logs its calls, never the real adb
/// or a phone.
/// </summary>
[Collection("adb session")] // this one sets the static clock too
public sealed class AdbChargeLimitTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "phonebox-adb-charge-" + Guid.NewGuid().ToString("N"));
    private readonly Func<long> _clock = AdbReverse.Clock;
    private long _now = 1_000_000;

    public AdbChargeLimitTests()
    {
        Directory.CreateDirectory(_dir);
        AdbReverse.Clock = () => _now;
    }

    public void Dispose()
    {
        AdbReverse.Clock = _clock;
        try { Directory.Delete(_dir, true); } catch { }
    }

    /// <summary>The phones named attached; each one's charge_optimization_mode is what its file says ("null" without one).</summary>
    private string FakeAdb(params string[] phones)
    {
        if (OperatingSystem.IsWindows())
        {
            var cmd = Path.Combine(_dir, "adb.cmd");
            File.WriteAllText(cmd, string.Join("\r\n",
                "@echo off",
                "if \"%1\"==\"devices\" (echo List of devices attached" + string.Concat(phones.Select(p => $"& echo {p}\tdevice")) + "& exit /b 0)",
                "if \"%4 %5 %6 %7\"==\"settings get secure charge_optimization_mode\" (",
                "  >>\"%~dp0calls.log\" echo %2",
                "  if exist \"%~dp0%2.mode\" (type \"%~dp0%2.mode\") else (echo null)",
                "  exit /b 0",
                ")",
                "if \"%4\"==\"pm\" (echo package:/data/app/base.apk& exit /b 0)",
                "exit /b 0", ""));
            return cmd;
        }
        var sh = Path.Combine(_dir, "adb");
        File.WriteAllText(sh, string.Join("\n",
            "#!/bin/sh",
            "dir=$(dirname \"$0\")",
            "if [ \"$1\" = devices ]; then printf 'List of devices attached\\n" + string.Concat(phones.Select(p => $"{p}\\tdevice\\n")) + "'; exit 0; fi",
            "if [ \"$4 $5 $6 $7\" = 'settings get secure charge_optimization_mode' ]; then",
            "  echo \"$2\" >> \"$dir/calls.log\"",
            "  if [ -f \"$dir/$2.mode\" ]; then cat \"$dir/$2.mode\"; else echo null; fi",
            "  exit 0",
            "fi",
            "if [ \"$4\" = pm ]; then echo package:/data/app/base.apk; exit 0; fi",
            "exit 0", ""));
        File.SetUnixFileMode(sh, (UnixFileMode)0b111_101_101);
        return sh;
    }

    private void Mode(string phone, string answer) => File.WriteAllText(Path.Combine(_dir, phone + ".mode"), answer + "\n");
    private string[] AskedPhones() => File.Exists(Path.Combine(_dir, "calls.log")) ? File.ReadAllLines(Path.Combine(_dir, "calls.log")).Select(l => l.Trim()).ToArray() : [];
    private int Asked() => AskedPhones().Length;

    private Task<AdbReverse> Connected(params string[] phones) => Connected(phones, phones);

    /// <param name="used">The phones the agent uses once Ignore and Trust are applied.</param>
    /// <param name="trusted">With a list, the USB phones trusted on this computer, as with the real Trust gate.</param>
    private async Task<AdbReverse> Connected(string[] phones, string[] used, string[]? trusted = null, string[]? ignored = null)
    {
        var path = Path.Combine(_dir, "config.json");
        var fake = FakeAdb(phones);
        var settings = new Dictionary<string, object> { ["adbPath"] = fake, ["display"] = new { homeScreen = false, keepAwake = false, followComputerLock = false } };
        if (trusted is not null) settings["trustedUsbSerials"] = trusted;
        if (ignored is not null) settings["ignoredDeviceSerials"] = ignored;
        File.WriteAllText(path, JsonSerializer.Serialize(settings));
        var store = new ConfigStore(path);
        Assert.Equal(fake, AdbReverse.FindAdb(store.Get().AdbPath)); // never reach the real adb
        var adb = new AdbReverse(store, NullLogger<AdbReverse>.Instance, trust: trusted is null ? null : new UsbTrust(store, NullLogger<UsbTrust>.Instance));
        await (Task)typeof(AdbReverse).GetMethod("Ensure", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
            .Invoke(adb, [CancellationToken.None])!;
        Assert.Equal(used, adb.DeviceList);
        return adb;
    }

    [Theory]
    [InlineData("1", true)]
    [InlineData("0", false)]
    [InlineData("null", false)]               // a phone without this setting
    [InlineData("error: device offline", false)]
    public async Task OnlyASettingThatIsOnCountsAsALimit(string answer, bool limited)
    {
        Mode("FAKE1", answer);
        using var adb = await Connected("FAKE1");
        Assert.Equal(limited, await adb.AndroidLimitsChargeAsync(CancellationToken.None));
        Assert.Equal(1, Asked());
    }

    [Fact]
    public async Task ThePhoneIsAskedAgainOnlyOnceTheAnswerIsOld()
    {
        Mode("FAKE1", "1");
        using var adb = await Connected("FAKE1");
        Assert.True(await adb.AndroidLimitsChargeAsync(CancellationToken.None));
        Mode("FAKE1", "0"); // turned off on the phone
        _now += AdbReverse.ChargeLimitMs - 1;
        Assert.True(await adb.AndroidLimitsChargeAsync(CancellationToken.None));
        Assert.Equal(1, Asked());
        _now += 1;
        Assert.False(await adb.AndroidLimitsChargeAsync(CancellationToken.None));
        Assert.Equal(2, Asked());
    }

    [Fact]
    public async Task WithSeveralPhonesEachOneNeedsItsLimit()
    {
        Mode("FAKE1", "1");
        using var adb = await Connected("FAKE1", "FAKE2"); // FAKE2 has no such setting
        Assert.False(await adb.AndroidLimitsChargeAsync(CancellationToken.None));
        Mode("FAKE2", "1");
        _now += AdbReverse.ChargeLimitMs;
        Assert.True(await adb.AndroidLimitsChargeAsync(CancellationToken.None));
    }

    [Fact]
    public async Task APhoneNotTrustedOnThisComputerIsNeverAsked()
    {
        Mode("FAKE1", "1");
        Mode("FAKE2", "0"); // asked, it would turn the answer to false
        using var adb = await Connected(["FAKE1", "FAKE2"], used: ["FAKE1"], trusted: ["FAKE1"]);
        Assert.True(await adb.AndroidLimitsChargeAsync(CancellationToken.None));
        Assert.Equal(new[] { "FAKE1" }, AskedPhones());
    }

    [Fact]
    public async Task AnIgnoredPhoneIsNeverAsked()
    {
        Mode("FAKE1", "1");
        Mode("FAKE2", "0");
        using var adb = await Connected(["FAKE1", "FAKE2"], used: ["FAKE1"], ignored: ["FAKE2"]);
        Assert.True(await adb.AndroidLimitsChargeAsync(CancellationToken.None));
        Assert.Equal(new[] { "FAKE1" }, AskedPhones());
    }

    [Fact]
    public async Task WithoutAPhoneNothingIsLimitedOrAsked()
    {
        using var adb = await Connected();
        Assert.False(await adb.AndroidLimitsChargeAsync(CancellationToken.None));
        Assert.Equal(0, Asked());
    }
}
