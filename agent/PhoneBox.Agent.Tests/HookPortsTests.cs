using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging.Abstractions;
using PhoneBox.Agent;
using Xunit;

/// <summary>HookPorts against hook files in a temporary folder and a fake Install (never the real ~/.claude and the others).</summary>
public sealed class HookPortsTests : IDisposable
{
    private const string Endpoint = "/api/hooks/claude/permission";
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"phonebox-hookports-{Guid.NewGuid():N}");
    private readonly List<int> _installs = [];
    private readonly List<string> _written = [];

    public HookPortsTests() => Directory.CreateDirectory(_dir);
    public void Dispose() => Directory.Delete(_dir, true);

    private string LastPort => Path.Combine(_dir, HookPorts.LastPortFile);
    private string OldPorts => Path.Combine(_dir, HookPorts.OldPortsFile);

    private string HookFile(int port, string endpoint = Endpoint)
    {
        var path = Path.Combine(_dir, $"settings-{Guid.NewGuid():N}.json");
        File.WriteAllText(path, $$$"""{"hooks":{"PermissionRequest":[{"hooks":[{"type":"command","command":"curl -s --noproxy 127.0.0.1 --max-time 3600 -X POST http://127.0.0.1:{{{port}}}{{{endpoint}}} -H \"Content-Type: application/json\" --data-binary \"@-\""}]}]}}""");
        return path;
    }

    private static bool PostsTo(string path, int port) => HookPorts.PostsTo(File.ReadAllText(path), port, [Endpoint]);

    /// <summary>Install points every hook in the kind's files that the filter accepts at the port, as the real ones do.
    /// With an error it changes nothing, unless <paramref name="writesAnyway"/> (it wrote, then failed, as when a WSL file
    /// could not be made owner-only again); with <paramref name="writes"/> false it never does.</summary>
    private HookPorts.Kind Kind(Func<IEnumerable<string>> files, string? error = null, int stopped = 0, bool writes = true,
        bool writesAnyway = false, string name = "Test") =>
        new(name, () => new([.. files()], stopped), [Endpoint], (port, only) =>
        {
            _installs.Add(port);
            if ((error is null || writesAnyway) && writes)
            {
                foreach (var f in files().Where(File.Exists).Where(only))
                {
                    _written.Add(f);
                    File.WriteAllText(f, Regex.Replace(File.ReadAllText(f), @"127\.0\.0\.1:\d+/", $"127.0.0.1:{port}/"));
                }
            }
            return error;
        });

    private void Move(int port, params HookPorts.Kind[] kinds) => HookPorts.Move(_dir, port, kinds, NullLogger.Instance);

    [Theory]
    [InlineData("curl -X POST http://127.0.0.1:8765/api/hooks/claude/permission -H x", 8765, true)]
    [InlineData("\"command\": \"curl http://127.0.0.1:8765/api/hooks/claude/permission\"", 8765, true)]
    [InlineData("-Uri 'http://127.0.0.1:8765/api/hooks/claude/permission' -Method Post", 8765, true)]
    [InlineData("http://127.0.0.1:8765/api/hooks/claude/permission", 8765, true)]
    [InlineData("curl http://127.0.0.1:18765/api/hooks/claude/permission", 8765, false)]
    [InlineData("curl http://127.0.0.1:8765/api/hooks/claude/permission", 18765, false)]
    [InlineData("curl http://127.0.0.1:8765/api/hooks/claude/permission-audit", 8765, false)]
    [InlineData("curl http://127.0.0.1:8765/api/hooks/claude/permission/x", 8765, false)]
    [InlineData("curl http://127.0.0.1:8765/api/hooks/codex/permission", 8765, false)]
    public void PostsToNeedsThePortAndTheWholeEndpoint(string text, int port, bool expected) =>
        Assert.Equal(expected, HookPorts.PostsTo(text, port, [Endpoint]));

    [Fact]
    public void FirstStartOnTheDefaultPortNotesItAndInstallsNothing()
    {
        var file = HookFile(8765);
        Move(8765, Kind(() => [file]));
        Assert.Empty(_installs);
        Assert.Equal(8765, HookPorts.ReadPort(LastPort));
        Assert.False(File.Exists(OldPorts));
    }

    [Fact]
    public void AfterAPortChangeTheHooksOnTheOldPortAreInstalledAgain()
    {
        File.WriteAllText(LastPort, "8765");
        var file = HookFile(8765);
        Move(18765, Kind(() => [file]));
        Assert.Equal(new[] { 18765 }, _installs);
        Assert.True(PostsTo(file, 18765));
        Assert.Equal(18765, HookPorts.ReadPort(LastPort));
        Assert.False(File.Exists(OldPorts));

        // the next start on the same port does nothing
        Move(18765, Kind(() => [file]));
        Assert.Equal(new[] { 18765 }, _installs);
    }

    [Fact]
    public void AnAgentFromBeforeThePortSettingCountsAs8765()
    {
        var file = HookFile(8765);
        Move(18765, Kind(() => [file]));
        Assert.Equal(new[] { 18765 }, _installs);
    }

    [Fact]
    public void AKindWithNoHookOnTheOldPortIsNotInstalledAgain()
    {
        File.WriteAllText(LastPort, "8765");
        // a development agent's (--port 18766), and a kind that is not installed at all
        var development = HookFile(18766);
        var missing = Path.Combine(_dir, "missing", "settings.json");
        Move(18765, Kind(() => [development]), Kind(() => [missing]));
        Assert.Empty(_installs);
        Assert.True(PostsTo(development, 18766));
        Assert.Equal(18765, HookPorts.ReadPort(LastPort));
        Assert.False(File.Exists(OldPorts));
    }

    [Fact]
    public void AHookThatCouldNotBeMovedIsTriedAgainAtTheNextStart()
    {
        File.WriteAllText(LastPort, "8765");
        var file = HookFile(8765);
        Move(18765, Kind(() => [file], error: "locked"));
        // the agent runs on 18765 (a second launch opens it), the hooks are still to move from 8765
        Assert.Equal(18765, HookPorts.ReadPort(LastPort));
        Assert.Equal(new[] { 8765 }, HookPorts.ReadPorts(OldPorts));
        Move(18765, Kind(() => throw new IOException("unreadable")));
        Assert.Equal(new[] { 8765 }, HookPorts.ReadPorts(OldPorts));
        Move(18765, Kind(() => [file]));
        Assert.Equal(new[] { 18765, 18765 }, _installs);
        Assert.True(PostsTo(file, 18765));
        Assert.False(File.Exists(OldPorts));
    }

    [Fact]
    public void OneKindFailingDoesNotStopTheOthers()
    {
        File.WriteAllText(LastPort, "8765");
        var file = HookFile(8765);
        Move(18765, Kind(() => throw new UnauthorizedAccessException()), Kind(() => [file]));
        Assert.Equal(new[] { 18765 }, _installs);
        Assert.Equal(new[] { 8765 }, HookPorts.ReadPorts(OldPorts));
    }

    [Fact]
    public void AHookFileThatCannotBeReadKeepsTheMoveToDo()
    {
        File.WriteAllText(LastPort, "8765");
        // a folder where the file should be: it cannot be read as one, so whether it posts to 8765 is not known
        var unreadable = Path.Combine(_dir, "settings.json");
        Directory.CreateDirectory(unreadable);
        Move(18765, Kind(() => [unreadable]));
        Assert.Empty(_installs);
        Assert.Equal(new[] { 8765 }, HookPorts.ReadPorts(OldPorts));
    }

    [Fact]
    public void AStoppedDistroKeepsTheMoveToDoUntilItIsRead()
    {
        File.WriteAllText(LastPort, "8765");
        var file = HookFile(8765);
        Move(18765, Kind(() => [file], stopped: 1));
        // the files that can be read are moved now; the distro's is looked at when it runs at a start
        Assert.Equal(new[] { 18765 }, _installs);
        Assert.Equal(new[] { 8765 }, HookPorts.ReadPorts(OldPorts));
        var inDistro = HookFile(8765);
        Move(18765, Kind(() => [file, inDistro]));
        Assert.Equal(new[] { 18765, 18765 }, _installs);
        Assert.True(PostsTo(inDistro, 18765));
        Assert.False(File.Exists(OldPorts));
    }

    [Fact]
    public void AFileInstallLeftOnTheOldPortKeepsTheMoveToDo()
    {
        File.WriteAllText(LastPort, "8765");
        var file = HookFile(8765);
        Move(18765, Kind(() => [file], writes: false));
        Assert.Equal(new[] { 18765 }, _installs);
        Assert.Equal(new[] { 8765 }, HookPorts.ReadPorts(OldPorts));
    }

    [Fact]
    public void AMoveLeftHalfDoneSurvivesAnotherPortChange()
    {
        File.WriteAllText(LastPort, "8765");
        var moved = HookFile(8765);
        var stuck = HookFile(8765);
        Move(18765, Kind(() => [moved], name: "First"), Kind(() => [stuck], error: "locked", name: "Second"));
        Assert.True(PostsTo(moved, 18765));
        Assert.True(PostsTo(stuck, 8765));

        // back to 8765 before the second kind moved: the first one's hooks post to 18765 now, and move back; the second
        // one, whose install failed, is installed again where it posts to 8765
        Move(8765, Kind(() => [moved], name: "First"), Kind(() => [stuck], name: "Second"));
        Assert.Equal(new[] { 18765, 18765, 8765, 8765 }, _installs);
        Assert.True(PostsTo(moved, 8765));
        Assert.True(PostsTo(stuck, 8765));
        Assert.Equal(8765, HookPorts.ReadPort(LastPort));
        Assert.False(File.Exists(OldPorts));
    }

    [Fact]
    public void EveryEarlierPortIsMovedFrom()
    {
        File.WriteAllText(LastPort, "18765");
        File.WriteAllText(OldPorts, "8765\n");
        var first = HookFile(8765);
        var second = HookFile(18765);
        Move(18766, Kind(() => [first]), Kind(() => [second]));
        Assert.True(PostsTo(first, 18766));
        Assert.True(PostsTo(second, 18766));
        Assert.False(File.Exists(OldPorts));
    }

    [Theory]
    [InlineData("18765", 18765)]
    [InlineData(" 18765\n", 18765)]
    [InlineData("80", null)]
    [InlineData("-18765", null)]
    [InlineData("port", null)]
    [InlineData("", null)]
    [InlineData("8765\n18765\n", null)]
    public void ReadPortTakesOnlyOneValidPort(string text, int? expected)
    {
        File.WriteAllText(LastPort, text);
        Assert.Equal(expected, HookPorts.ReadPort(LastPort));
    }

    [Theory]
    [InlineData("8765\n18765\n", new[] { 8765, 18765 })]
    [InlineData("8765\n\n", new[] { 8765 })]
    [InlineData("8765\nClaude Code\nport\n80\n", new[] { 8765 })]
    [InlineData("", new int[0])]
    public void ReadPortsTakesAPortALine(string text, int[] expected)
    {
        File.WriteAllText(OldPorts, text);
        Assert.Equal(expected, HookPorts.ReadPorts(OldPorts));
        Assert.Empty(HookPorts.ReadPorts(Path.Combine(_dir, "missing"))!);
        // there, but not readable as a file
        Assert.Null(HookPorts.ReadPorts(_dir));
    }

    [Fact]
    public void AFileWhoseHooksPostToAnotherPortIsLeftAsItIs()
    {
        File.WriteAllText(LastPort, "8765");
        // one kind's files: one on the old port, one a development agent's (--port 18766), in a WSL distro say
        var file = HookFile(8765);
        var development = HookFile(18766);
        Move(18765, Kind(() => [file, development]));
        Assert.Equal(new[] { file }, _written);
        Assert.True(PostsTo(file, 18765));
        Assert.True(PostsTo(development, 18766));
        Assert.False(File.Exists(OldPorts));
    }

    [Fact]
    public void AKindWhoseInstallFailedAfterWritingIsInstalledAgainOnThisPortToo()
    {
        File.WriteAllText(LastPort, "8765");
        var file = HookFile(8765);
        var development = HookFile(18766);
        // the hooks moved, then a WSL file could not be made owner-only again
        Move(18765, Kind(() => [file, development], error: "its mode could not be set to 600", writesAnyway: true));
        Assert.True(PostsTo(file, 18765));
        Assert.Equal(new[] { 8765 }, HookPorts.ReadPorts(OldPorts));

        // the next start installs it again, though it posts to this port now, and leaves the other agent's file alone
        Move(18765, Kind(() => [file, development]));
        Assert.Equal(new[] { 18765, 18765 }, _installs);
        Assert.Equal(new[] { file, file }, _written);
        Assert.True(PostsTo(development, 18766));
        Assert.False(File.Exists(OldPorts));

        // done: the start after that installs nothing
        Move(18765, Kind(() => [file, development]));
        Assert.Equal(new[] { 18765, 18765 }, _installs);
    }

    [Fact]
    public void AKindIsMarkedBeforeItsInstallWrites()
    {
        File.WriteAllText(LastPort, "8765");
        var file = HookFile(8765);
        string? during = null;
        var kind = Kind(() => [file]);
        // a start that ends inside Install, or before the last write, must still find the kind to install again
        Move(18765, kind with { Install = (port, only) => { during = File.ReadAllText(OldPorts); return kind.Install(port, only); } });
        Assert.Equal("8765\nTest\n", during);
        Assert.True(PostsTo(file, 18765));
        Assert.False(File.Exists(OldPorts));
    }

    [Fact]
    public void AKindWhoseMarkCannotBeWrittenIsNotInstalled()
    {
        File.WriteAllText(LastPort, "8765");
        var file = HookFile(8765);
        // the record is written once, then a folder takes the place the mark would be written beside
        Move(18765, Kind(() => { Directory.CreateDirectory(OldPorts + ".tmp"); return [file]; }));
        Assert.Empty(_installs);
        Assert.True(PostsTo(file, 8765));
        Assert.Equal("8765\n", File.ReadAllText(OldPorts));
    }

    [Theory]
    [InlineData(HookPorts.LastPortFile)]
    [InlineData(HookPorts.OldPortsFile)]
    public void PortsThatCannotBeReadAreLeftForTheNextStart(string unreadable)
    {
        File.WriteAllText(LastPort, "18765");
        File.WriteAllText(OldPorts, "8765\n");
        var file = HookFile(8765);
        var path = Path.Combine(_dir, unreadable);
        File.Delete(path);
        Directory.CreateDirectory(path); // there, but not readable as a file
        Move(18766, Kind(() => [file]));
        Assert.Empty(_installs);
        Assert.True(Directory.Exists(path));
        if (unreadable == HookPorts.LastPortFile) Assert.Equal("8765\n", File.ReadAllText(OldPorts));
        else Assert.Equal("18765", File.ReadAllText(LastPort));
    }

    [Fact]
    public void TheRunningPortIsNotedAlsoWhenTheMoveCannotGoOn()
    {
        var running = Path.Combine(_dir, HookPorts.RunningPortFile);
        File.WriteAllText(LastPort, "8765");
        Directory.CreateDirectory(OldPorts); // there, but not readable as a file
        HookPorts.NoteRunningPort(_dir, 18765, NullLogger.Instance);
        Move(18765, Kind(() => []));
        // a second launch opens the port the agent runs on; the move keeps its records for a later start
        Assert.Equal(18765, HookPorts.ReadPort(running));
        Assert.Equal(8765, HookPorts.ReadPort(LastPort));

        HookPorts.NoteRunningPort(_dir, 18766, NullLogger.Instance);
        Assert.Equal(18766, HookPorts.ReadPort(running));
    }

    [Fact]
    public void ARunningPortThatCannotBeWrittenTakesTheEarlierOneOff()
    {
        var running = Path.Combine(_dir, HookPorts.RunningPortFile);
        File.WriteAllText(running, "8765");
        // the new one cannot be written beside it (a folder in the way): 8765 would send a second launch to the
        // previous address, so it goes, and a second launch opens the saved port
        Directory.CreateDirectory(running + ".tmp");
        HookPorts.NoteRunningPort(_dir, 18765, NullLogger.Instance);
        Assert.False(File.Exists(running));
    }

    [Fact]
    public void AWriteThatFailsLeavesTheEarlierPortsWhole()
    {
        File.WriteAllText(LastPort, "18765");
        File.WriteAllText(OldPorts, "8765\n");
        // the new list cannot be written beside it (a folder in the way): the one there stays as it was
        Directory.CreateDirectory(OldPorts + ".tmp");
        var file = HookFile(8765);
        Move(18766, Kind(() => [file]));
        Assert.Empty(_installs);
        Assert.Equal("8765\n", File.ReadAllText(OldPorts));
        Assert.Equal("18765", File.ReadAllText(LastPort));
    }

    [Fact]
    public void AHookAddedByHandIsNotInstalledAgainAtEveryStart()
    {
        const string manual = "/api/hooks/test/by-hand";
        File.WriteAllText(LastPort, "8765");
        var both = HookFile(8765);
        File.AppendAllText(both, "\nhttp://127.0.0.1:8765" + manual + "\n");
        var byHandOnly = Path.Combine(_dir, "by-hand.json");
        File.WriteAllText(byHandOnly, "http://127.0.0.1:8765" + manual + "\n");
        // Install moves only the hook it writes, as WorkBuddy's leaves its Elicitation hook
        HookPorts.Kind Kind(string file) => new("Test", () => new([file]), [Endpoint], (port, only) =>
        {
            _installs.Add(port);
            if (only(file)) File.WriteAllText(file, File.ReadAllText(file).Replace("127.0.0.1:8765" + Endpoint, $"127.0.0.1:{port}{Endpoint}"));
            return null;
        }, [manual]);

        Move(18765, Kind(both));
        Assert.Equal(new[] { 18765 }, _installs);
        Assert.True(PostsTo(both, 18765));
        // the hook added by hand is left for the user (the log says so), and the move is done
        Assert.Contains("127.0.0.1:8765" + manual, File.ReadAllText(both));
        Assert.False(File.Exists(OldPorts));
        Move(18765, Kind(both));
        Assert.Equal(new[] { 18765 }, _installs);

        // a file with only a hook added by hand is not installed to
        File.WriteAllText(LastPort, "8765");
        Move(18765, Kind(byHandOnly));
        Assert.Equal(new[] { 18765 }, _installs);
        Assert.False(File.Exists(OldPorts));
    }

    [Fact]
    public void APendingPortStaysUntilTheLastPortIsWritten()
    {
        // a move left half done: the agent ran on 18765, a hook still posts to 8765
        File.WriteAllText(LastPort, "18765");
        File.WriteAllText(OldPorts, "8765\n");
        var file = HookFile(8765);
        // a start on 8765 that cannot write last-port (a folder in the way) must not lose 8765 from the pending ports
        Directory.CreateDirectory(LastPort + ".tmp");
        Move(8765, Kind(() => [file]));
        Assert.Equal("18765", File.ReadAllText(LastPort));
        Assert.Equal(new[] { 8765, 18765 }, HookPorts.ReadPorts(OldPorts));

        // the next start on 18765 still moves the hook on 8765
        Directory.Delete(LastPort + ".tmp");
        Move(18765, Kind(() => [file]));
        Assert.Equal(new[] { 18765 }, _installs);
        Assert.True(PostsTo(file, 18765));
        Assert.False(File.Exists(OldPorts));
    }

    [Fact]
    public void ARecordOfWslInstallsThatCannotBeReadKeepsTheMoveToDo()
    {
        var record = Path.Combine(_dir, "claude-hook-wsl.json");
        HookPorts.CheckRecord(record); // none: installed in no distro
        File.WriteAllText(record, """["\\\\wsl.localhost\\Ubuntu\\home\\me\\.claude\\settings.json"]""");
        HookPorts.CheckRecord(record);
        File.WriteAllText(record, "{");
        Assert.Throws<IOException>(() => HookPorts.CheckRecord(record));

        // taken as empty, the distros it names would be missed and the move counted as done
        File.WriteAllText(LastPort, "8765");
        var file = HookFile(8765);
        Move(18765, Kind(() =>
        {
            HookPorts.CheckRecord(record);
            return [file];
        }));
        Assert.Empty(_installs);
        Assert.Equal(new[] { 8765 }, HookPorts.ReadPorts(OldPorts));
    }

    [Fact]
    public void EveryKindOfHookIsCovered()
    {
        var kinds = HookPorts.Kinds(new AgentConfig());
        Assert.Equal(new[] { "Claude Code", "Codex", "Cursor", "WorkBuddy", "Pi", "Antigravity" }, kinds.Select(k => k.Name));
        Assert.Contains(ClaudeHook.StopEndpoint, kinds[0].Endpoints);
        // added by hand: reported, never installed again (Install does not write it)
        Assert.DoesNotContain(WorkBuddyHook.ElicitationEndpoint, kinds[3].Endpoints);
        Assert.Equal(new[] { WorkBuddyHook.ElicitationEndpoint }, kinds[3].Manual);
    }
}
