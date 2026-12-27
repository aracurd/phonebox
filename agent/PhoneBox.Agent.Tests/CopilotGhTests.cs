using System.Diagnostics;
using System.Text.Json;
using PhoneBox.Agent;
using Xunit;

[Collection("Process deadline")]
public sealed class CopilotGhTests
{
    private const string Paid = """
        {"copilot_plan":"business","quota_snapshots":{"premium_interactions":{"percent_remaining":59.9}}}
        """;






    [Fact]
    public async Task DefaultApiPreservesCallerCancellation()
    {
        if (OperatingSystem.IsWindows()) return;
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));
        await WithFakeGhAsync("exec sleep 18", async () =>
        {
            var failure = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                GitHubCli.ApiAsync("example.ghe.com", "copilot_internal/user", cts.Token));
            Assert.Equal(cts.Token, failure.CancellationToken);
        });
    }

    [Theory]
    [InlineData(false, 0, 200)]
    [InlineData(true, 1, 403)]
    public async Task OversizedGhApiKeepsTheStatusButDropsTheBody(bool useDiscoveryRunner, int exitCode, int status)
    {
        if (OperatingSystem.IsWindows()) return;
        await WithFakeGhAsync($"head -c 262144 /dev/zero; printf 'gh: Forbidden (HTTP 403)\\n' >&2; exit {exitCode}", async () =>
        {
            var response = await GitHubCli.ApiAsync("example.ghe.com", "copilot_internal/user", default,
                useDiscoveryRunner ? GitHubCli.RunAsync : null);
            Assert.Equal(status, response.StatusCode);
            Assert.Null(response.Body);
        });
    }

    [Fact]
    public async Task ApiUsesTheSelectedHostAndReturnsTheSuccessfulBody()
    {
        using var cts = new CancellationTokenSource();
        var response = await GitHubCli.ApiAsync("example.ghe.com", "copilot_internal/user", cts.Token, (args, ct) =>
        {
            Assert.Equal(["api", "--hostname", "example.ghe.com", "copilot_internal/user"], args);
            Assert.Equal(cts.Token, ct);
            return Task.FromResult(new GhRun(0, Paid, ""));
        });

        Assert.Equal(200, response.StatusCode);
        Assert.Equal(Paid, response.Body);
        Assert.True(string.IsNullOrEmpty(response.Message));
    }

    [Fact]
    public void SuccessfulBodyLimitUsesUtf8Bytes()
    {
        var atLimit = new string('é', 32 * 1024);
        Assert.Equal(atLimit, GitHubCli.ParseApi(new GhRun(0, atLimit, "")).Body);

        var oversized = GitHubCli.ParseApi(new GhRun(0, atLimit + "a", ""));
        Assert.Equal(200, oversized.StatusCode);
        Assert.Null(oversized.Body);
    }


    [Fact]
    public void ForbiddenRetainsTheRecordedNoSeatMessage()
    {
        var fixtureBody = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "copilot-no-seat-403.json"));
        using var json = JsonDocument.Parse(fixtureBody);
        var fixtureMessage = json.RootElement.GetProperty("message").GetString();
        Assert.Equal("unauthorized: not licensed to use Copilot", fixtureMessage);

        var response = GitHubCli.ParseApi(new GhRun(1, fixtureBody, "gh: " + fixtureMessage + " (HTTP 403)"));
        Assert.Equal(403, response.StatusCode);
        Assert.Contains(fixtureBody, response.Body);
        Assert.Equal(fixtureMessage, response.Message);
    }

    [Fact]
    public void GenericForbiddenDoesNotAcquireTheNoSeatMessage()
    {
        const string output = """{"message":"Resource not accessible by integration"}""";
        const string error = "gh: Resource not accessible by integration (HTTP 403)";
        var response = GitHubCli.ParseApi(new GhRun(1, output, error));
        Assert.Equal(403, response.StatusCode);
        Assert.Contains(output, response.Body);
        Assert.Contains(error, response.Body);
        Assert.Equal("Resource not accessible by integration", response.Message);
    }

    [Fact]
    public void ErrorBodyLimitAppliesToCombinedStreams()
    {
        const string error = "gh: Forbidden (HTTP 403)";
        var output = new string('é', 32 * 1024);
        var response = GitHubCli.ParseApi(new GhRun(1, output, error));
        Assert.Equal(403, response.StatusCode);
        Assert.Null(response.Body);
    }

    [Theory]
    [InlineData("gh: Authorization: Bearer synthetic-secret (HTTP 401)", 401)]
    [InlineData("gh: synthetic-secret", null)]
    [InlineData("gh: dial tcp 192.0.2.1:443: connection refused", null)]
    public void UnrecognizedDiagnosticsAreNotCopiedIntoMessage(string error, int? status)
    {
        var response = GitHubCli.ParseApi(new GhRun(1, "", error));
        Assert.Equal(status, response.StatusCode);
        Assert.Null(response.Message);
    }

    [Fact]
    public async Task LauncherExceptionsPropagateUnchanged()
    {
        foreach (var failure in new Exception[] { new TimeoutException(), new OperationCanceledException(), new IOException() })
        {
            var actual = await Record.ExceptionAsync(() => GitHubCli.ApiAsync("example.ghe.com", "copilot_internal/user",
                default, (_, _) => Task.FromException<GhRun>(failure)));
            Assert.Same(failure, actual);
        }
    }

    internal static async Task WithFakeGhAsync(string script, Func<Task> test)
    {
        if (OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        var directory = Directory.CreateTempSubdirectory("pb-gh-api-");
        var oldPath = Environment.GetEnvironmentVariable("PATH");
        try
        {
            var gh = Path.Combine(directory.FullName, "gh");
            File.WriteAllText(gh, "#!/bin/sh\n" + script + "\n");
            File.SetUnixFileMode(gh, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            Environment.SetEnvironmentVariable("PATH", directory.FullName + Path.PathSeparator + oldPath);
            await test();
        }
        finally
        {
            Environment.SetEnvironmentVariable("PATH", oldPath);
            directory.Delete(recursive: true);
        }
    }
}
