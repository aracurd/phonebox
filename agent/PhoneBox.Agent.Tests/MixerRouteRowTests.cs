using System.Diagnostics;
using PhoneBox.Agent;
using Xunit;

// Application mixer output (#2009): a row routes exactly its own streams, every process of the app on Windows (through
// SoundVolumeView, within one time budget), and never another app that shares its process name.
public sealed class MixerRouteRowTests
{
    private static DeckSession S(string id, string name, int pid, string? process = null, bool active = true) =>
        new(id, name, pid, "speakers", 50, false, 0, process, active);

    private static DeckAudio Audio(params DeckSession[] sessions) =>
        new(true, null, [new DeckDevice("speakers", "Speakers", "output", true, 50, false, 0, 2)], sessions);

    [Fact]
    public void ARowIsEveryProcessOfItsApp_PlayingOrNot_AndNoOtherAppWithTheSameProcessName()
    {
        var audio = Audio(
            S("a", "Chrome", 10, "chrome"), S("b", "Chrome", 11, "chrome", active: false), S("c", "Chrome", 10, "chrome"),
            S("d", "Mixing desk", 20, "python3"), S("e", "Game server", 21, "python3"));
        var chrome = ControlDeck.RowSessions(audio, "application:chrome");
        Assert.Equal(["a", "b", "c"], chrome.Select(s => s.Id));
        Assert.Equal([10, 11], ControlDeck.RowPids(chrome));
        Assert.Equal(["d"], ControlDeck.RowSessions(audio, "application:mixing desk").Select(s => s.Id));
    }

    [Fact]
    public void AtMost16ProcessesOfOneRow_AndARowWithMoreIsNotASuccess()
    {
        var row = Enumerable.Range(1, 30).Select(i => S($"s{i}", "Chrome", i)).ToList();
        Assert.Equal(Enumerable.Range(1, ControlDeck.MaxRoutePids), ControlDeck.RowPids(row));
        Assert.True(ControlDeck.RowOverCap(row));
        Assert.False(ControlDeck.RowOverCap(row.Take(ControlDeck.MaxRoutePids)));
    }

    [Fact]
    public async Task EachProcessIsRouted_AndOneThatFailsMakesTheAnswerAFailure_TheOthersStayMoved()
    {
        var calls = new List<string>();
        Task<ToolProcess.Result> Run(ProcessStartInfo start, TimeSpan timeout, CancellationToken ct)
        {
            calls.Add(string.Join(' ', start.ArgumentList));
            return Task.FromResult(new ToolProcess.Result(start.ArgumentList[^1] == "11" ? 1 : 0, "", ""));
        }
        Assert.True(await ControlDeck.SetAppDefault("svv.exe", "speakers", [10], CancellationToken.None, Run));
        calls.Clear();
        Assert.False(await ControlDeck.SetAppDefault("svv.exe", "speakers", [10, 11, 12], CancellationToken.None, Run));
        Assert.Equal(["/SetAppDefault speakers all 10", "/SetAppDefault speakers all 11", "/SetAppDefault speakers all 12"], calls);
    }

    [Fact]
    public async Task AllTheCallsShareOneTimeBudget()
    {
        var now = 1_000_000L; // each call takes 200 ms of a clock the test moves, not the machine's
        var timeouts = new List<TimeSpan>();
        Task<ToolProcess.Result> Slow(ProcessStartInfo start, TimeSpan timeout, CancellationToken ct)
        {
            timeouts.Add(timeout);
            now += 200;
            return Task.FromResult(new ToolProcess.Result(0, "", ""));
        }
        var ok = await ControlDeck.SetAppDefault("svv.exe", "speakers", [1, 2, 3, 4, 5, 6], CancellationToken.None, Slow,
            TimeSpan.FromMilliseconds(500), () => now);
        Assert.False(ok); // the budget ran out before every process was asked
        Assert.Equal([500, 300, 100], timeouts.Select(t => (int)t.TotalMilliseconds)); // each call gets only what is left
        // the last call ends past the budget: not in time, though it did run
        now = 1_000_000L;
        Assert.False(await ControlDeck.SetAppDefault("svv.exe", "speakers", [1, 2, 3], CancellationToken.None, Slow,
            TimeSpan.FromMilliseconds(500), () => now));
        now = 1_000_000L;
        Assert.True(await ControlDeck.SetAppDefault("svv.exe", "speakers", [1, 2], CancellationToken.None, Slow,
            TimeSpan.FromMilliseconds(500), () => now));
    }
}
