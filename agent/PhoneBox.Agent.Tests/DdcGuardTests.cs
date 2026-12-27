using PhoneBox.Agent;
using Xunit;

/// <summary>A DDC/CI read that stopped the computer (blue screen 0x139 in win32kfull) is not made again after the restart.</summary>
public sealed class DdcGuardTests : IDisposable
{
    private static readonly DateTimeOffset Start = new(2026, 12, 22, 11, 41, 0, TimeSpan.Zero);
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ddc-guard-" + Guid.NewGuid().ToString("N"));
    private DateTimeOffset _now = Start;
    private TimeSpan _uptime = TimeSpan.FromHours(2);
    private string? _boot = "217";
    private DateTimeOffset? _shutdown = Start.AddDays(-1);
    private bool _ending;
    // the agent processes running now, by pid, with their start time
    private readonly Dictionary<int, long> _running = [];
    private int _nextPid = 100;

    public DdcGuardTests() => Directory.CreateDirectory(_dir);
    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    /// <summary>A new agent process and its guard.</summary>
    private DdcGuard Agent()
    {
        var pid = _nextPid++;
        _running[pid] = 1000 + pid;
        return new DdcGuard(_dir, () => _now, () => _uptime, () => _boot, pid, p => _running.TryGetValue(p, out var s) ? s : null,
            () => _shutdown, () => _ending);
    }
    private static string State(DdcGuard guard) => File.ReadAllText(guard.StatePath);
    private bool Off => File.Exists(Path.Combine(_dir, DdcGuard.OffName));
    private string[] StateFiles => Directory.GetFiles(_dir, DdcGuard.StatePrefix + "*");

    /// <summary>The agent is in a DDC/CI call when everything stops: its file says running, as it does during a call.</summary>
    private void StopDuringCall(DdcGuard guard)
    {
        string? during = null;
        guard.Run(() => { during = State(guard); return 0; }, 0);
        File.WriteAllText(guard.StatePath, during);
    }
    private void AgentsExit() => _running.Clear();
    private void RestartComputer()
    {
        AgentsExit();
        _now += TimeSpan.FromMinutes(1);
        _uptime = TimeSpan.FromSeconds(20);
        if (_boot is not null) _boot = (int.Parse(_boot) + 1).ToString();
    }

    [Fact]
    public void ACallRunsAndLeavesTheStateIdle()
    {
        var guard = Agent();
        string? during = null;
        Assert.Equal(42, guard.Run(() => { during = State(guard); return 42; }, -1));
        Assert.Equal($"running {Start.UtcTicks} 217 {Start.AddDays(-1).UtcTicks}", during);
        Assert.Equal("idle", State(guard));
        Assert.False(Off);
    }

    [Fact]
    public void AComputerRestartDuringACallTurnsDdcOff()
    {
        StopDuringCall(Agent());
        RestartComputer();

        var after = Agent();
        var ran = false;
        Assert.Equal(-1, after.Run(() => { ran = true; return 1; }, -1));
        Assert.False(ran);
        Assert.False(after.Allowed);
        Assert.True(Off);
        Assert.Empty(StateFiles); // the evidence goes once the off file is written

        // and it stays off at the starts after that
        RestartComputer();
        Assert.False(Agent().Allowed);
    }

    [Theory]
    [InlineData("217")]
    [InlineData(null)] // told by the boot time
    public void AnOrdinaryShutdownDuringACallIsNotACrash(string? boot)
    {
        _boot = boot;
        StopDuringCall(Agent());
        _shutdown = _now += TimeSpan.FromSeconds(5);
        RestartComputer();
        Assert.True(Agent().Allowed);
        Assert.False(Off);
        Assert.Empty(StateFiles);
    }

    [Fact]
    public void AnOlderShutdownDoesNotHideACrashAfterTheClockWentBack()
    {
        _shutdown = Start.AddHours(1); // noted before the clock was set back
        StopDuringCall(Agent());
        RestartComputer();
        Assert.False(Agent().Allowed);
        Assert.True(Off);
    }

    [Fact]
    public void WhileTheSessionEndsNoCallStartsAndTheOneUnderWayIsNoCrash()
    {
        var guard = Agent();
        string? left = null;
        guard.Run(() =>
        {
            guard.SessionEnds();
            left = State(guard);
            _ending = true;
            Assert.Equal(-1, guard.Run(() => 1, -1));
            // the shutdown was called off: a call made now is noted again, beside the one still running
            _ending = false;
            Assert.Equal(1, guard.Run(() => { Assert.StartsWith("running ", State(guard)); return 1; }, -1));
            return 0;
        }, 0);
        Assert.Equal("idle", left);
        Assert.Equal("idle", State(guard));
    }

    [Fact]
    public void ACallThatCannotBeNotedIsNotMade()
    {
        var guard = Agent();
        Directory.CreateDirectory(guard.StatePath); // a folder where the state file goes
        Assert.Equal(-1, guard.Run(() => 1, -1));
        Directory.Delete(guard.StatePath);
        Assert.Equal(1, guard.Run(() => 1, -1));
    }

    [Fact]
    public void AStateFileThatCannotBeReadDoesNotHideACrash()
    {
        if (!OperatingSystem.IsWindows()) return; // a lock that keeps readers out
        StopDuringCall(Agent());
        File.WriteAllText(Path.Combine(_dir, DdcGuard.StatePrefix + "999-1"), "idle"); // read after the crash's
        RestartComputer();
        using var held = new FileStream(Path.Combine(_dir, DdcGuard.StatePrefix + "999-1"), FileMode.Open, FileAccess.Read, FileShare.None);
        Assert.False(Agent().Allowed);
        Assert.True(Off);
    }

    [Fact]
    public void AnOffFileWrittenByAnotherAgentDuringTheCheckCounts()
    {
        var guard = new DdcGuard(_dir, () => _now, () => _uptime, () => _boot, 1, _ => 1,
            () => { File.WriteAllText(Path.Combine(_dir, DdcGuard.OffName), "off"); return null; }, () => false);
        Assert.False(guard.Allowed);
    }

    [Fact]
    public void WithoutABootIdTheBootTimeTellsARestart()
    {
        _boot = null;
        StopDuringCall(Agent());
        RestartComputer();
        Assert.False(Agent().Allowed);
        Assert.True(Off);
    }

    [Fact]
    public void TheAgentEndingDuringACallWithoutARestartIsNotACrash()
    {
        StopDuringCall(Agent());
        AgentsExit();
        _now += TimeSpan.FromMinutes(1);
        _uptime += TimeSpan.FromMinutes(1);

        Assert.True(Agent().Allowed);
        Assert.False(Off);
        Assert.Empty(StateFiles);
    }

    [Fact]
    public void AClockCorrectionIsNotTakenForARestart()
    {
        StopDuringCall(Agent());
        AgentsExit();
        // UTC moves three hours ahead while the computer keeps running: the estimated boot time is now after the call
        _now += TimeSpan.FromHours(3);
        _uptime += TimeSpan.FromMinutes(1);

        Assert.True(Agent().Allowed);
        Assert.False(Off);
    }

    [Fact]
    public void ARestartAfterTheCallEndedIsNotACrash()
    {
        Agent().Run(() => 1, 0);
        RestartComputer();
        Assert.True(Agent().Allowed);
        Assert.False(Off);
        Assert.Empty(StateFiles);
    }

    [Fact]
    public void AnotherAgentsCallInProgressIsLeftAlone()
    {
        var installed = Agent();
        StopDuringCall(installed); // its call is still running: the process is alive
        var development = Agent();

        development.Run(() => 1, 0);
        Assert.StartsWith("running ", State(installed));
        Assert.Equal("idle", State(development));

        // the installed agent's call then stops the computer: the next start still sees it
        RestartComputer();
        Assert.False(Agent().Allowed);
        Assert.True(Off);
    }

    [Fact]
    public void AnOffFileThatCannotBeWrittenKeepsDdcOffAndTheEvidence()
    {
        StopDuringCall(Agent());
        RestartComputer();
        // a folder where the off file goes: writing it fails
        var blocker = Path.Combine(_dir, DdcGuard.OffName);
        Directory.CreateDirectory(blocker);

        Assert.False(Agent().Allowed);
        Assert.Single(StateFiles);

        Directory.Delete(blocker);
        Assert.False(Agent().Allowed);
        Assert.True(Off);
        Assert.Empty(StateFiles);
    }

    [Fact]
    public void DeletingTheOffFileTurnsDdcBackOn()
    {
        StopDuringCall(Agent());
        RestartComputer();
        Assert.False(Agent().Allowed);

        File.Delete(Path.Combine(_dir, DdcGuard.OffName));
        Assert.True(Agent().Allowed);
    }

    [Theory]
    [InlineData("")]
    [InlineData("running")]
    [InlineData("running soon")]
    [InlineData("running -5 217")]
    [InlineData("running 5 217 extra")]
    [InlineData("something else")]
    public void AnUnreadableStateDoesNotTurnDdcOff(string text)
    {
        File.WriteAllText(Path.Combine(_dir, DdcGuard.StatePrefix + "7-7"), text);
        RestartComputer();
        Assert.True(Agent().Allowed);
        Assert.False(Off);
        Assert.Empty(StateFiles);
    }

    [Fact]
    public void OverlappingCallsKeepTheStateRunningUntilTheLastEnds()
    {
        var guard = Agent();
        string? between = null;
        guard.Run(() =>
        {
            guard.Run(() => 1, 0);
            between = State(guard);
            return 1;
        }, 0);
        Assert.StartsWith("running ", between);
        Assert.Equal("idle", State(guard));
    }
}
