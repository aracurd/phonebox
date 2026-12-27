using PhoneBox.Agent;
using Xunit;

/// <summary>Pairing by QR code (#2317) with a made-up adb: what is looked for, paired and connected, and when it stops.</summary>
public sealed class WifiAdbQrTests
{
    private sealed class Adb : WifiAdbQr.IAdb
    {
        public Func<int, string> List = _ => "List of discovered mdns services";
        public Func<string, WifiAdb.Outcome> PairAnswer = _ => new(true) { Guid = "adb-R58M12345-AbCdEf" };
        public Func<string, WifiAdb.Outcome> ConnectAnswer = _ => new(true);
        public readonly List<(string Address, string Password)> Paired = [];
        public readonly List<(string Address, bool Remember, string? Serial)> Connected = [];
        public int Looks;

        public Task<string> Services(CancellationToken ct) { ct.ThrowIfCancellationRequested(); return Task.FromResult(List(Interlocked.Increment(ref Looks))); }
        public Task<WifiAdb.Outcome> Pair(string address, string password, CancellationToken ct) { Paired.Add((address, password)); return Task.FromResult(PairAnswer(address)); }
        public Task<WifiAdb.Outcome> Connect(string address, bool remember, string? serial, CancellationToken ct) { Connected.Add((address, remember, serial)); return Task.FromResult(ConnectAnswer(address)); }
    }

    private static WifiAdbQr Quick(double life = 10, double unwatched = 10, double connect = 10) => new()
    {
        Every = TimeSpan.FromMilliseconds(5), Life = TimeSpan.FromSeconds(life),
        Unwatched = TimeSpan.FromSeconds(unwatched), ConnectLimit = TimeSpan.FromSeconds(connect),
    };

    private static async Task<WifiAdbQr.Status> End(WifiAdbQr qr, string id)
    {
        await qr.Settled().WaitAsync(TimeSpan.FromSeconds(20));
        return qr.Look(id)!;
    }

    /// <summary>Any pairing service with our prefix is ours here: the random name is read from the list the agent looks for.</summary>
    private static string Line(string name, string type, string address) => $"{name}\t{type}\t{address}\n";

    [Fact]
    public void AListGivesOnlyTheNamedServiceAtAnAllowedAddress()
    {
        const string list = "List of discovered mdns services\nphonebox-Abc\t_adb-tls-pairing._tcp.\t192.168.1.20:37000\r\n"
            + "phonebox-Abc\t_adb-tls-pairing._tcp\t[fe80::1]:37000\nphonebox-Abc\t_adb-tls-pairing._tcp\t8.8.8.8:37000\n"
            + "phonebox-Abcd\t_adb-tls-pairing._tcp\t192.168.1.21:37000\nphonebox-Abc\t_adb-tls-connect._tcp\t192.168.1.20:41000\n";
        Assert.Equal(["192.168.1.20:37000", "[fe80::1]:37000"], WifiAdbQr.Addresses(list, "phonebox-Abc", "_adb-tls-pairing._tcp"));
        Assert.Equal(["192.168.1.20:41000"], WifiAdbQr.Addresses(list, null, "_adb-tls-connect._tcp"));
        Assert.Empty(WifiAdbQr.Addresses("adb: unknown command mdns", null, "_adb-tls-connect._tcp"));
    }

    [Fact]
    public void TheCodeIsTheTextAndroidReads() => Assert.Equal("WIFI:T:ADB;S:phonebox-x;P:Secret1;;", WifiAdbQr.CodeText("phonebox-x", "Secret1"));

    [Fact]
    public async Task ThePhoneThatScannedTheCodeIsPairedAndConnected()
    {
        var qr = Quick();
        var adb = new Adb();
        string? name = null;
        // another phone's pairing dialog is open too: its service is left alone
        adb.List = n => Line("studio-other", "_adb-tls-pairing._tcp", "192.168.1.9:1111")
            + (n >= 3 && name is not null ? Line(name, "_adb-tls-pairing._tcp", "192.168.1.20:37000") : "")
            + Line("adb-OTHER-x", "_adb-tls-connect._tcp", "192.168.1.9:2222")
            // and another device says it is the paired phone, at its own address
            + (adb.Paired.Count > 0 ? Line("adb-R58M12345-AbCdEf", "_adb-tls-connect._tcp", "192.168.1.66:41000") : "")
            + (adb.Paired.Count > 0 ? Line("adb-R58M12345-AbCdEf", "_adb-tls-connect._tcp", "192.168.1.20:41000") : "");
        adb.ConnectAnswer = _ => new(true, Remembered: true);
        var shown = qr.Start(adb, remember: true);
        Assert.StartsWith("<svg", shown.Svg);
        Assert.Equal(WifiAdbQr.Waiting, qr.Look(shown.Id)!.State);
        name = qr.ShownName;
        var end = await End(qr, shown.Id);
        Assert.Equal((WifiAdbQr.Done, null, true), (end.State, end.ErrorKind, end.Remembered));
        var paired = Assert.Single(adb.Paired);
        Assert.Equal("192.168.1.20:37000", paired.Address);
        Assert.True(paired.Password.Length == 16 && paired.Password.All(char.IsAsciiLetterOrDigit));
        Assert.Equal([("192.168.1.20:41000", true, "R58M12345")], adb.Connected);
    }

    [Fact]
    public async Task WithoutANameFromAdbThePortAtThePairedAddressIsUsed()
    {
        var qr = Quick();
        var adb = new Adb { PairAnswer = _ => new(true) };
        adb.List = _ => Line(qr.ShownName ?? "?", "_adb-tls-pairing._tcp", "192.168.1.20:37000")
            + Line("adb-OTHER-x", "_adb-tls-connect._tcp", "192.168.1.200:2222") + Line("adb-R5-y", "_adb-tls-connect._tcp", "192.168.1.20:41000");
        var end = await End(qr, qr.Start(adb, remember: false).Id);
        Assert.Equal(WifiAdbQr.Done, end.State);
        Assert.Equal([("192.168.1.20:41000", false, null)], adb.Connected);
    }

    [Fact]
    public async Task TheSecondAddressIsTriedWhenTheFirstDoesNotAnswer()
    {
        var qr = Quick();
        var adb = new Adb { PairAnswer = a => a.StartsWith('[') ? new(false, "unreachable") : new(true) { Guid = "adb-A-b" } };
        adb.List = _ => Line(qr.ShownName ?? "?", "_adb-tls-pairing._tcp", "[fe80::1]:37000") + Line(qr.ShownName ?? "?", "_adb-tls-pairing._tcp", "192.168.1.20:37000")
            + Line("adb-A-b", "_adb-tls-connect._tcp", "192.168.1.20:41000");
        Assert.Equal(WifiAdbQr.Done, (await End(qr, qr.Start(adb, false).Id)).State);
        Assert.Equal(["[fe80::1]:37000", "192.168.1.20:37000"], adb.Paired.Select(p => p.Address));
    }

    [Fact]
    public async Task ARefusedPairingIsNotTriedAgain()
    {
        var qr = Quick();
        var adb = new Adb { PairAnswer = _ => new(false, "wrongCode") };
        adb.List = _ => Line(qr.ShownName ?? "?", "_adb-tls-pairing._tcp", "192.168.1.20:37000");
        var end = await End(qr, qr.Start(adb, false).Id);
        Assert.Equal((WifiAdbQr.Failed, "wrongCode"), (end.State, end.ErrorKind));
        Assert.Single(adb.Paired);
    }

    [Fact]
    public async Task AnotherDeviceAtThePhonesAddressIsNotTakenForIt()
    {
        var qr = Quick();
        var adb = new Adb { ConnectAnswer = _ => new(false, "identityMismatch") };
        adb.List = _ => Line(qr.ShownName ?? "?", "_adb-tls-pairing._tcp", "192.168.1.20:37000")
            + Line("adb-R58M12345-AbCdEf", "_adb-tls-connect._tcp", "192.168.1.20:41000");
        var end = await End(qr, qr.Start(adb, true).Id);
        Assert.Equal((WifiAdbQr.Failed, "identityMismatch"), (end.State, end.ErrorKind));
        Assert.Single(adb.Connected);
    }

    [Theory]
    [InlineData("adb-R58M12345-AbCdEf", "R58M12345")]
    [InlineData("adb-emu-5554-x1", "emu-5554")]
    [InlineData("something", null)]
    [InlineData(null, null)]
    public void TheSerialIsInTheNameAdbGives(string? guid, string? serial) => Assert.Equal(serial, WifiAdbQr.SerialOf(guid));

    [Fact]
    public async Task APairedPhoneWhosePortIsNotFoundSaysWhatIsLeft()
    {
        var qr = Quick(connect: 0.05);
        var adb = new Adb();
        adb.List = _ => Line(qr.ShownName ?? "?", "_adb-tls-pairing._tcp", "192.168.1.20:37000");
        var end = await End(qr, qr.Start(adb, false).Id);
        Assert.Equal((WifiAdbQr.Failed, "qrNoPort"), (end.State, end.ErrorKind));
        Assert.True(WifiAdb.Messages.ContainsKey("qrNoPort"));
    }

    [Theory]
    [InlineData(0.05, 10)] // its time is over
    [InlineData(10, 0.05)] // the settings page was closed
    public async Task NothingIsLookedForOnceTheCodeIsGone(double life, double unwatched)
    {
        var qr = Quick(life, unwatched);
        var adb = new Adb();
        var end = await End(qr, qr.Start(adb, false).Id);
        Assert.Equal(WifiAdbQr.Expired, end.State);
        var looks = adb.Looks;
        await Task.Delay(100);
        Assert.Equal(looks, adb.Looks);
    }

    [Fact]
    public async Task ASlowListDoesNotPairOnceTheTimeIsOver()
    {
        var qr = Quick(life: 0.05);
        var adb = new Adb();
        adb.List = _ => { Thread.Sleep(150); return Line(qr.ShownName ?? "?", "_adb-tls-pairing._tcp", "192.168.1.20:37000"); };
        Assert.Equal(WifiAdbQr.Expired, (await End(qr, qr.Start(adb, false).Id)).State);
        Assert.Empty(adb.Paired);
    }

    [Fact]
    public async Task APageThatWasClosedAfterThePairingGetsNoConnection()
    {
        var qr = Quick(unwatched: 0.1);
        var adb = new Adb { PairAnswer = _ => { Thread.Sleep(200); return new(true) { Guid = "adb-A-b" }; } };
        adb.List = _ => Line(qr.ShownName ?? "?", "_adb-tls-pairing._tcp", "192.168.1.20:37000") + Line("adb-A-b", "_adb-tls-connect._tcp", "192.168.1.20:41000");
        Assert.Equal(WifiAdbQr.Expired, (await End(qr, qr.Start(adb, true).Id)).State);
        Assert.Empty(adb.Connected);
    }

    [Fact]
    public async Task HidingItOrShowingAnotherEndsACode()
    {
        var qr = Quick();
        var first = new Adb();
        var a = qr.Start(first, false);
        var firstDone = qr.Settled();
        var second = new Adb();
        var b = qr.Start(second, false);
        await firstDone.WaitAsync(TimeSpan.FromSeconds(20));
        Assert.Null(qr.Look(a.Id));
        qr.Hide(a.Id); // an old page's id takes nothing away
        Assert.Equal(WifiAdbQr.Waiting, qr.Look(b.Id)!.State);
        var secondDone = qr.Settled();
        qr.Hide(b.Id);
        await secondDone.WaitAsync(TimeSpan.FromSeconds(20));
        Assert.Null(qr.Look(b.Id));
        Assert.NotEqual(a.Svg, b.Svg);
    }

    [Theory]
    [InlineData("/api/adb/wifi/qr")]
    [InlineData("/api/adb/wifi/qr/hide")]
    public void ThePhoneCannotStartOne(string path) => Assert.False(Lan.AllowedOverLan(new Microsoft.AspNetCore.Http.PathString(path)));
}
