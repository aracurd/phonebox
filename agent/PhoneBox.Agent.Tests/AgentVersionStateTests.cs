using System.Text.RegularExpressions;
using PhoneBox.Agent;
using Xunit;

/// <summary>The agent's version in the state the phone gets (#2210): one read-only field, nothing else added to the frame.</summary>
public sealed class AgentVersionStateTests
{
    private static string Source(string file)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "agent", "PhoneBox.Agent", file))) dir = dir.Parent;
        return File.ReadAllText(Path.Combine(dir!.FullName, "agent", "PhoneBox.Agent", file));
    }

    [Fact]
    public void TheStateFrameCarriesTheAgentVersionFromAppPaths()
    {
        var program = Source("Program.cs");
        var from = program.IndexOf("object State(IServiceProvider sp", StringComparison.Ordinal);
        Assert.True(from > 0);
        var to = program.IndexOf("\n}\n", from, StringComparison.Ordinal);
        Assert.True(to > from);
        Assert.Contains("agentVersion = AppPaths.Version", program[from..to]);
    }

    [Fact]
    public void TheVersionTheFrameCarriesIsAPlainVersionNumber()
    {
        // the panel compares the leading numbers, so the field has to start with them
        Assert.Matches(new Regex(@"^\d+(\.\d+)+"), AppPaths.Version);
    }

    [Fact]
    public void TheVersionIsNotOnTheAllowListOfAnotherPath()
    {
        // it rides in /api/state, which the phone already reaches; no new path opens for it
        Assert.False(Lan.AllowedOverLan("/api/agent-version"));
        Assert.True(Lan.AllowedOverLan("/api/state"));
    }
}
