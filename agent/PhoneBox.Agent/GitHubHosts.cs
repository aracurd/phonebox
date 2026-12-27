using System.ComponentModel;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace PhoneBox.Agent;

public sealed record GitHubHost(string Host, string? User);
public sealed record GitHubHostsSnapshot(bool Supported, IReadOnlyList<GitHubHost> Hosts, string? Error);
internal sealed record GitHubHostTarget(string Host, string? User, bool SignedIn);

public sealed record GitHubHostView(string Host, string? User);
public sealed record GitHubHostsResponse(bool Supported, string DefaultHost,
    IReadOnlyList<GitHubHostView> Hosts, IReadOnlyList<string>? Selected, string? Error)
{
    public static GitHubHostsResponse From(GitHubHostsSnapshot state, AgentConfig cfg) =>
        new(state.Supported, GitHubHosts.DefaultHost,
            state.Hosts.Select(host => new GitHubHostView(host.Host, host.User)).ToArray(),
            cfg.GitHub.Hosts, state.Error);
}

public sealed class GitHubHosts
{
    public const string DefaultHost = "github.com";
    private static readonly Version MinimumVersion = new(2, 81, 0);
    private static readonly Regex VersionPattern = new(@"gh version (\d+)\.(\d+)\.(\d+)");
    private const string HostLabel = "[A-Za-z0-9](?:[A-Za-z0-9-]{0,61}[A-Za-z0-9])?";
    private static readonly Regex HostPattern = new($@"\A{HostLabel}(?:\.{HostLabel})*\.?(?::([0-9]{{1,5}}))?\z");

    private readonly SemaphoreSlim _refreshGate = new(1);
    private bool? _supported;
    // Each successful discovery replaces the immutable snapshot. Hold this lock through
    // launch/publication so a Settings refresh cannot overtake the selection check.
    internal Lock DiscoveryLock { get; } = new();
    internal GitHubHostsSnapshot? Latest { get; private set; }

    internal Func<string[], CancellationToken, Task<GhRun>> Run { get; init; } = GitHubCli.RunAsync;

    internal async Task<GitHubHostsSnapshot> RefreshAsync(CancellationToken ct)
    {
        await _refreshGate.WaitAsync(ct);
        try
        {
            if (_supported is not true)
            {
                var result = await Run(["--version"], ct);
                var match = VersionPattern.Match(result.Output);
                if (result.ExitCode != 0 || !match.Success ||
                    !Version.TryParse(match.Value.AsSpan("gh version ".Length), out var version))
                    return DiscoveryFailure();
                _supported = version >= MinimumVersion;
            }

            if (_supported == false)
                return Publish(new(false, [new(DefaultHost, null)], null));

            var status = await Run(["auth", "status", "--json", "hosts", "--no-refresh"], ct);
            if (status.ExitCode != 0 && status.Error.Contains("unknown flag", StringComparison.OrdinalIgnoreCase))
                status = await Run(["auth", "status", "--json", "hosts"], ct);

            if (status.ExitCode != 0) return DiscoveryFailure();
            return Publish(new(true, ParseAuthStatus(status.Output), null));
        }
        catch (Exception ex) when (ex is Win32Exception or IOException or TimeoutException or JsonException)
        {
            return DiscoveryFailure();
        }
        finally
        {
            _refreshGate.Release();
        }
    }

    private GitHubHostsSnapshot Publish(GitHubHostsSnapshot snapshot)
    {
        lock (DiscoveryLock) return Latest = snapshot;
    }

    private GitHubHostsSnapshot DiscoveryFailure() =>
        new(_supported == true, Latest?.Hosts ?? [], "Could not list GitHub hosts.");

    internal static IReadOnlyList<GitHubHost> ParseAuthStatus(string json)
    {
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Object ||
            !doc.RootElement.TryGetProperty("hosts", out var hosts) || hosts.ValueKind != JsonValueKind.Object)
            throw new JsonException("Expected a GitHub hosts object.");

        var discovered = new Dictionary<string, GitHubHost>(StringComparer.Ordinal);
        foreach (var entry in hosts.EnumerateObject())
        {
            if (!TryNormalizeHost(entry.Name, out var host)) continue;
            if (entry.Value.ValueKind != JsonValueKind.Array)
                throw new JsonException("Expected a GitHub accounts array.");

            foreach (var account in entry.Value.EnumerateArray())
            {
                if (account.ValueKind != JsonValueKind.Object ||
                    !account.TryGetProperty("state", out var state) || state.ValueKind != JsonValueKind.String ||
                    !state.ValueEquals("success") ||
                    !account.TryGetProperty("active", out var active) || active.ValueKind != JsonValueKind.True)
                    continue;

                var user = account.TryGetProperty("login", out var login) && login.ValueKind == JsonValueKind.String
                    ? login.GetString() : null;
                discovered.TryAdd(host, new GitHubHost(host, user));
                break;
            }
        }

        return Array.AsReadOnly(discovered.Values.OrderBy(entry => entry.Host != DefaultHost)
            .ThenBy(entry => entry.Host, StringComparer.Ordinal).ToArray());
    }

    internal static bool TryNormalizeHost(string? raw, out string host)
    {
        host = "";
        if (string.IsNullOrEmpty(raw)) return false;
        var match = HostPattern.Match(raw);
        if (!match.Success) return false;
        var port = match.Groups[1];
        var name = raw.AsSpan(0, port.Success ? port.Index - 1 : raw.Length);
        if (name.TrimEnd('.').Length > 253) return false;
        if (port.Success && (!ushort.TryParse(port.ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture, out var number) || number == 0))
            return false;

        host = raw.ToLowerInvariant();
        return true;
    }

    internal static IReadOnlyList<string> SelectedHostNames(AgentConfig? cfg)
    {
        if (cfg?.GitHub?.Hosts is not { } configured) return [DefaultHost];
        var names = new List<string>();
        foreach (var raw in configured)
            if (TryNormalizeHost(raw, out var host) && !names.Contains(host, StringComparer.Ordinal)) names.Add(host);
        return names;
    }

    internal static IReadOnlyList<GitHubHostTarget> Targets(GitHubHostsSnapshot state, AgentConfig? cfg)
    {
        var requested = SelectedHostNames(cfg);
        var requestedSet = requested.ToHashSet(StringComparer.Ordinal);
        var available = state.Hosts.Where(host => requestedSet.Contains(host.Host)).ToList();
        if (!state.Supported)
            return available.Select(host => new GitHubHostTarget(host.Host, host.User, true)).ToArray();

        var availableNames = available.Select(host => host.Host).ToHashSet(StringComparer.Ordinal);
        return available.Select(host => new GitHubHostTarget(host.Host, host.User, true))
            .Concat(requested.Where(host => !availableNames.Contains(host))
                .Select(host => new GitHubHostTarget(host, null, false)))
            .ToArray();
    }

    internal static IReadOnlyList<GitHubHost> Select(GitHubHostsSnapshot state, AgentConfig? cfg) =>
        Targets(state, cfg).Where(target => target.SignedIn)
            .Select(target => new GitHubHost(target.Host, target.User)).ToArray();
}
