using Xunit;
using static PhoneBox.Agent.SessionWindow;

namespace PhoneBox.Agent.Tests;

/// <summary>Finding the window an AI session runs in, from its process (#1164).</summary>
public class SessionWindowTests
{
    private static readonly DateTime T = new(2026, 12, 25, 12, 0, 0);
    private static Dictionary<int, Proc> Procs(params (int Pid, int Parent, string Name, int Min)[] all) =>
        all.ToDictionary(p => p.Pid, p => new Proc(p.Parent, p.Name, p.Min < 0 ? null : T.AddMinutes(p.Min)));

    [Fact]
    public void TheTerminalAboveTheShellIsFound()
    {
        var procs = Procs((1, 0, "explorer", 0), (10, 1, "WindowsTerminal", 1), (11, 10, "pwsh", 2), (12, 11, "claude", 3));
        Assert.Equal(7, Find(12, "phonebox", procs, [new(5, 1, "Downloads"), new(7, 10, "pwsh")])!.Value.Handle);
    }

    [Fact]
    public void AnEditorsWindowIsTheOneWithTheProject()
    {
        var procs = Procs((1, 0, "explorer", 0), (10, 1, "Code", 1), (11, 10, "Code", 2), (12, 11, "claude", 3));
        Window[] windows = [new(5, 10, "a.js - other - Visual Studio Code"), new(6, 10, "main.js - PhoneBox - Visual Studio Code")];
        Assert.Equal(6, Find(12, "phonebox", procs, windows)!.Value.Handle);
        Assert.Equal(5, Find(12, "gone", procs, windows)!.Value.Handle); // none names it: the front one
        Assert.Equal(5, Find(12, "", procs, windows)!.Value.Handle);
        // a short name inside another word doesn't count
        Assert.Equal(4, Find(12, "ui", procs, [new(3, 10, "guide.md - docs"), new(4, 10, "app.ts - ui - Visual Studio Code")])!.Value.Handle);
        Assert.Equal(3, Find(12, "ui", procs, [new(3, 10, "guide.md - docs"), new(4, 10, "build")])!.Value.Handle);
    }

    [Fact]
    public void AFolderWindowIsNeverTaken()
    {
        var procs = Procs((1, 0, "explorer", 0), (11, 1, "cmd", 2), (12, 11, "claude", 3), (20, 1, "WindowsTerminal", 1));
        Assert.Null(Find(12, "phonebox", procs, [new(5, 1, "phonebox")]));
        // a console handed to the terminal: the terminal is not among the parents
        Assert.Equal(8, Find(12, "phonebox", procs, [new(5, 1, "phonebox"), new(8, 20, "Claude")])!.Value.Handle);
    }

    [Fact]
    public void AParentsNumberTakenByAYoungerProcessIsNotFollowed()
    {
        Window[] windows = [new(5, 11, "Notepad")];
        Assert.Null(Find(12, "", Procs((11, 1, "notepad", 9), (12, 11, "claude", 3)), windows));
        Assert.Equal(5, Find(12, "", Procs((11, 1, "admin-console", -1), (12, 11, "claude", 3)), windows)!.Value.Handle); // start time not told
    }

    [Fact]
    public void ALoopOrAGoneProcessEnds()
    {
        Assert.Null(Find(12, "", Procs((11, 12, "a", 1), (12, 11, "b", 1)), []));
        Assert.Null(Find(99, "", Procs((1, 1, "x", 1)), [new(5, 1, "x")]));
    }

    private const string Ps =
        "29701 96099    00:07 /Users/me/.vscode/extensions/anthropic.claude-code-2.1.0-darwin-arm64/resources/native-binary/claude\n"
        + "96099 95858 01:02:03 /Applications/Visual Studio Code.app/Contents/Frameworks/Code Helper (Plugin).app/Contents/MacOS/Code Helper (Plugin)\n"
        + "95858     1 01-02:03:04 /Applications/Visual Studio Code.app/Contents/MacOS/Code\n";

    [Fact]
    public void TheRunningTimeOfPsIsRead()
    {
        Assert.Equal(TimeSpan.FromSeconds(7), Elapsed("00:07"));
        Assert.Equal(new TimeSpan(1, 2, 3), Elapsed("01:02:03"));
        Assert.Equal(new TimeSpan(2, 1, 2, 3), Elapsed("2-01:02:03"));
        Assert.Null(Elapsed(""));
        Assert.Null(Elapsed("x"));
        Assert.Null(Elapsed("1:2:3:4"));
    }

    [Fact]
    public void TheProcessesOfPsAreRead()
    {
        var procs = ParsePs(Ps + "not a process line at all\n\n", T);
        Assert.Equal(3, procs.Count);
        Assert.Equal(new Proc(96099, "claude", T - new TimeSpan(0, 0, 7)), procs[29701]);
        Assert.Equal(new Proc(95858, "Code Helper (Plugin)", T - new TimeSpan(1, 2, 3)), procs[96099]);
        Assert.Equal(new Proc(1, "Code", T - new TimeSpan(1, 2, 3, 4)), procs[95858]);
    }

    [Fact]
    public void AMacEditorsWindowIsTheOneWithTheProject()
    {
        var procs = ParsePs(Ps, T);
        var windows = ParseWindows("95858\u001fnotes.md — home\u001e95858\u001fmain.js — phonebox\u001e\n");
        Assert.Equal(2, Find(29701, "phonebox", procs, windows)!.Value.Handle);
        Assert.Equal(1, Find(29701, "home", procs, windows)!.Value.Handle);
        Assert.Equal(1, Find(29701, "gone", procs, windows)!.Value.Handle); // none names it: the front one
    }

    [Fact]
    public void TheParentsAskedForStopBeforeLaunchdAtALoopAndAtSixteen()
    {
        Assert.Equal([29701, 96099, 95858], Parents(29701, ParsePs(Ps + "    1     0 3-00:00:00 /sbin/launchd\n", T)));
        Assert.Equal([11, 12], Parents(11, Procs((11, 12, "a", 1), (12, 11, "b", 1))));
        var chain = Procs([.. Enumerable.Range(2, 30).Select(i => (i, i + 1, "sh", 1))]);
        Assert.Equal(Enumerable.Range(2, 16), Parents(2, chain));
        Assert.Empty(Parents(99, chain));
    }

    [Fact]
    public void TheWindowsOfEachProcessAreCountedOnTheirOwn()
    {
        // osascript ends its answer with a line break; a title may hold a tab or a line break of its own
        var windows = ParseWindows("10\u001fa\u001e20\u001fb\u001e10\u001fc\td\ne\u001e20\u001f\u001eno separator\u001ex\u001ftitle\u001e\n");
        Assert.Equal([new(1, 10, "a"), new(1, 20, "b"), new(2, 10, "c\td\ne"), new(2, 20, "")], windows);
    }

    [Fact]
    public void ASessionFileLeftBehindDoesNotLendItsNumberToALaterProcess()
    {
        static long Ms(DateTime utc) => new DateTimeOffset(utc, TimeSpan.Zero).ToUnixTimeMilliseconds();
        Assert.True(CanBeSession(T, Ms(T.AddSeconds(2)))); // the process starts, then writes the session's start
        Assert.True(CanBeSession(T.AddSeconds(1), Ms(T))); // ps rounds the running time down
        Assert.False(CanBeSession(T.AddSeconds(30), Ms(T))); // its number taken half a minute after it was gone
        Assert.False(CanBeSession(T.AddMinutes(10), Ms(T)));
        Assert.True(CanBeSession(null, Ms(T)));
        Assert.True(CanBeSession(T.AddMinutes(10), 0)); // a session file without a start
        Assert.True(CanBeSession(T.AddMinutes(10), long.MaxValue)); // or with one out of range: no exception
        Assert.True(CanBeSession(T, DateTimeOffset.MaxValue.AddSeconds(-3).ToUnixTimeMilliseconds())); // nor at the very end
    }

    [Fact]
    public void OnlyAClaudeSessionsStartIsCheckedAgainstItsProcess()
    {
        AgentSession Of(string tool) => new(tool + ":a", tool, "A", "proj", "idle", null, 0, StartedAt: 1_700_000_000_000, Pid: 42);
        Assert.Equal(1_700_000_000_000, ProcessCheckStart(Of("claude")));
        // a Kiro session's start is when it was made, older than the process that holds it now
        Assert.Equal(0, ProcessCheckStart(Of("kiro")));
        Assert.Equal(0, ProcessCheckStart(Of("workbuddy")));
    }

    [Fact]
    public void TheStepsShareOneBudgetAndStopWhenThePhoneGivesUp()
    {
        Assert.Equal(2000, Budget(2000, 0, cancelled: false));
        Assert.Equal(300, Budget(1500, 4200, cancelled: false)); // less than half a second: the step isn't started
        Assert.Equal(0, Budget(1500, 6000, cancelled: false));
        Assert.Equal(0, Budget(2000, 0, cancelled: true));
    }

    [Fact]
    public void ARequestThePhoneGaveUpOnRaisesNothing()
    {
        AgentSession[] sessions = [new("claude:a", "claude", "A", "proj", "idle", null, 0, 0, Pid: 42)];
        var asked = 0;
        bool Bring(int pid, string project) { asked++; return true; }
        var cfg = new AgentConfig();
        cfg.Display.SessionTap = true;
        Assert.NotNull(Show(cfg, sessions, "claude:a", Bring, new CancellationToken(canceled: true)));
        Assert.Equal(0, asked);
        Assert.Null(Show(cfg, sessions, "claude:a", Bring, CancellationToken.None));
        Assert.Equal(1, asked);
    }

    [Fact]
    public void AWindowTitleIsNeverPartOfTheScript()
    {
        const string title = "-e\" & (do shell script \"x\") & \"";
        var args = RaiseArgs(new Window(3, 95858, title));
        Assert.Equal(title, args[^1]);
        Assert.Equal(["-e", "--", "95858", "3", title], [args[0], .. args[2..]]);
        Assert.DoesNotContain("do shell script", args[1]);
    }

    [Fact]
    public void TheListScriptIsAskedForTheProcessesByTheirNumber()
    {
        var args = ListArgs([1, 2]);
        Assert.Equal(["--", "1", "2"], args[2..]);
        Assert.Equal("-e", args[0]);
        Assert.Contains("unix id", args[1]);
    }

    [Fact]
    public void OnlyAKnownSessionWithItsProcessAndTheSwitchOn()
    {
        AgentSession[] sessions = [new("claude:a", "claude", "A", "proj", "idle", null, 0, 0, Pid: 42), new("codex:b", "codex", "B", "b", "idle", null, 0, 0)];
        var asked = new List<(int, string)>();
        bool Bring(int pid, string project) { asked.Add((pid, project)); return true; }
        var cfg = new AgentConfig();
        Assert.NotNull(Show(cfg, sessions, "claude:a", Bring)); // off by default
        cfg.Display.SessionTap = true;
        Assert.Null(Show(cfg, sessions, "claude:a", Bring));
        Assert.NotNull(Show(cfg, sessions, "codex:b", Bring));
        Assert.NotNull(Show(cfg, sessions, "claude:zz", Bring));
        Assert.NotNull(Show(cfg, sessions, null, Bring));
        Assert.Equal([(42, "proj")], asked);
        Assert.NotNull(Show(cfg, sessions, "claude:a", (_, _) => false));
    }
}
