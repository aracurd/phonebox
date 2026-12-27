using System.Globalization;
using System.Text.Json;

namespace PhoneBox.Agent;

public sealed partial class QuotaMonitor
{
    private const string CopilotId = "copilot";
    private const string CopilotName = "GitHub Copilot";
    private const string CopilotAuth = "Run gh auth login to sign in to GitHub.";
    private const string CopilotInvalid = "GitHub did not report usable Copilot quotas.";
    private const string CopilotNetwork = "Could not reach GitHub for Copilot quotas.";
    private static readonly TimeSpan CopilotInterval = TimeSpan.FromMinutes(5);
    private static readonly (string Key, string Label)[] CopilotWindows =
        [("premium_interactions", "Premium requests"), ("chat", "Chat"), ("completions", "Completions")];

    private sealed record CopilotState(QuotaProvider? Provider, long LastPoll, long? UnsupportedUntil, string? User = null)
    {
        public bool Unsupported => UnsupportedUntil.HasValue;
    }

    private readonly GitHubHosts _copilotHosts = hosts ?? new();
    private readonly Lock _copilotGate = new();
    private Dictionary<string, CopilotState> _copilotStates = [];
    private long? _copilotDiscovery;
    internal TimeProvider CopilotClock { get; init; } = TimeProvider.System;
    internal TimeSpan CopilotTimeout { get; init; } = TimeSpan.FromSeconds(15);

    internal static bool IsCopilotHost(string host) => host.Equals(GitHubHosts.DefaultHost, StringComparison.OrdinalIgnoreCase)
        || host.Length > ".ghe.com".Length && host.EndsWith(".ghe.com", StringComparison.OrdinalIgnoreCase);

    internal static string CopilotIdFor(string host) => host.Equals(GitHubHosts.DefaultHost, StringComparison.OrdinalIgnoreCase)
        ? CopilotId : $"{CopilotId}@{host}";

    internal static string CopilotNameFor(string host, int activeHostCount) =>
        activeHostCount == 1 ? CopilotName : $"{CopilotName} · {host}";

    internal static bool IsNoSeatCopilot403(GhApiResponse response)
    {
        const string noSeat = "unauthorized: not licensed to use Copilot";
        if (response.StatusCode != 403) return false;
        if (response.Message == noSeat) return true;
        if (response.Body is not { } body) return false;
        // ParseApi appends the gh diagnostic to stdout on failure.
        var text = body.Trim();
        if (!text.StartsWith('{')) return text == noSeat || text.StartsWith(noSeat + "\ngh:", StringComparison.Ordinal)
            || text.StartsWith(noSeat + "\nHTTP 403", StringComparison.Ordinal);
        try
        {
            var reader = new Utf8JsonReader(System.Text.Encoding.UTF8.GetBytes(text));
            using var doc = JsonDocument.ParseValue(ref reader);
            return doc.RootElement.TryGetProperty("message", out var message)
                && message.ValueKind == JsonValueKind.String && message.ValueEquals(noSeat);
        }
        catch (JsonException) { return false; }
    }

    internal static bool IsNoCopilotAccess(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.TryGetProperty("access_type_sku", out var sku)
                && sku.ValueKind == JsonValueKind.String
                && string.Equals(sku.GetString(), "no_access", StringComparison.OrdinalIgnoreCase);
        }
        catch (JsonException) { return false; }
    }

    private static bool CopilotVisible(string host, AgentConfig? cfg) =>
        IsCopilotHost(host) && (cfg is null || cfg.ShowsQuota(CopilotIdFor(host)));

    private static GitHubHost[] CopilotHosts(GitHubHostsSnapshot snapshot, AgentConfig? cfg) =>
        GitHubHosts.Select(snapshot, cfg).Where(entry => CopilotVisible(entry.Host, cfg)).ToArray();

    private static string[] CopilotSelection(GitHubHostsSnapshot snapshot, AgentConfig? cfg) =>
        CopilotHosts(snapshot, cfg).Select(entry => entry.Host).ToArray();

    private static string[] CopilotRequested(AgentConfig? cfg) =>
        GitHubHosts.SelectedHostNames(cfg).Where(host => CopilotVisible(host, cfg)).ToArray();

    private bool CopilotDue(string host, long now) => !_copilotStates.TryGetValue(host, out var state)
        || (state.Unsupported ? now >= state.UnsupportedUntil : CopilotClock.GetElapsedTime(state.LastPoll, now) >= CopilotInterval);

    internal async Task CopilotTickAsync(CancellationToken ct)
    {
        var cfg = config?.Get();
        if (cfg?.ShowCopilotQuota() != true) return;
        using var consent = CancellationTokenSource.CreateLinkedTokenSource(ct);
        Dictionary<string, CancellationTokenSource> probes = [];
        Dictionary<string, CopilotState>? previous = null;
        GitHubHostsSnapshot? snapshot = null;
        var lastDiscovery = _copilotDiscovery;
        bool done = false;
        void OnReplaced(AgentConfig next)
        {
            lock (_copilotGate)
            {
                if (done) return;
                if (next.ShowCopilotQuota())
                {
                    cfg = next;
                    if (previous is null) return;
                    var selected = snapshot is { Hosts.Count: > 0 } ? CopilotSelection(snapshot, next) : CopilotRequested(next);
                    foreach (var host in probes.Keys.Except(selected)) _ = probes[host].CancelAsync();
                    foreach (var host in _copilotStates.Keys.Except(selected).ToArray())
                    {
                        if (!_copilotStates[host].Unsupported) _copilotStates.Remove(host);
                        if (previous.GetValueOrDefault(host) is { Unsupported: false }) previous.Remove(host);
                    }
                    return;
                }
                _ = consent.CancelAsync(); // callbacks must run outside the settings lock
                if (previous is not null) _copilotStates = previous;
            }
        }
        if (config is not null) config.Replaced += OnReplaced;
        try
        {
            if (config is not null && !ReferenceEquals(cfg, config.GetLive().Config)) return;
            lock (_copilotHosts.DiscoveryLock) snapshot = _copilotHosts.Latest;
            var now = CopilotClock.GetTimestamp();
            if (lastDiscovery is null || CopilotClock.GetElapsedTime(lastDiscovery.Value, now) >= CopilotInterval)
            {
                snapshot = await _copilotHosts.RefreshAsync(consent.Token);
                _copilotDiscovery = now = CopilotClock.GetTimestamp();
            }
            if (snapshot is null) return;
            string[] active;
            lock (_copilotGate)
            {
                if (consent.IsCancellationRequested) return;
                var noHosts = snapshot.Hosts.Count == 0;
                Dictionary<string, string?>? users = null;
                if (noHosts) active = CopilotRequested(cfg);
                else
                {
                    var selectedHosts = CopilotHosts(snapshot, cfg);
                    active = selectedHosts.Select(entry => entry.Host).ToArray();
                    users = selectedHosts.ToDictionary(entry => entry.Host, entry => entry.User, StringComparer.Ordinal);
                }
                // Unsupported states have no card to clear. Keep their cooldown if the host is reselected.
                foreach (var host in _copilotStates.Keys.Except(active).ToArray())
                    if (_copilotStates[host].UnsupportedUntil is not { } until || now >= until) _copilotStates.Remove(host);
                if (users is not null)
                    foreach (var host in active)
                        if (users.TryGetValue(host, out var user)
                            && _copilotStates.TryGetValue(host, out var state)
                            && !string.Equals(state.User, user, StringComparison.OrdinalIgnoreCase))
                            _copilotStates.Remove(host);
                if (noHosts)
                {
                    if (active.Length > 0)
                    {
                        var message = snapshot.Error is null ? CopilotAuth : CopilotNetwork;
                        foreach (var host in active)
                            _copilotStates[host] = new(
                                new QuotaProvider(CopilotIdFor(host), CopilotNameFor(host, active.Length), "", [], null, null, message),
                                now, null);
                    }
                    return;
                }
                foreach (var host in active.Where(host => CopilotDue(host, now)))
                    probes[host] = CancellationTokenSource.CreateLinkedTokenSource(consent.Token);
                if (probes.Count == 0) return;
                previous = new(_copilotStates);
            }

            // Caller holds the selection gate and excludes discovery replacement.
            bool StillSelected(string host)
            {
                if (_copilotHosts.Latest is { } latest && GitHubHosts.Select(latest, cfg).Any(entry =>
                    entry.Host == host && snapshot.Hosts.Contains(entry) && CopilotVisible(host, cfg))) return true;
                _copilotStates.Remove(host);
                previous?.Remove(host);
                return false;
            }

            async Task PublishAsync(string host)
            {
                var token = probes[host].Token;
                lock (_copilotHosts.DiscoveryLock)
                lock (_copilotGate)
                {
                    if (consent.IsCancellationRequested || token.IsCancellationRequested || !StillSelected(host)) return;
                }
                QuotaProvider? provider;
                try { provider = await ProbeCopilotAsync(host, active.Length, token); }
                catch (OperationCanceledException) when (token.IsCancellationRequested && !ct.IsCancellationRequested) { return; }
                var completed = CopilotClock.GetTimestamp();
                lock (_copilotHosts.DiscoveryLock)
                lock (_copilotGate)
                {
                    if (token.IsCancellationRequested || consent.IsCancellationRequested || !StillSelected(host)) return;
                    var user = _copilotHosts.Latest is { } latest
                        ? GitHubHosts.Select(latest, cfg).FirstOrDefault(entry => entry.Host == host)?.User
                        : null;
                    _copilotStates[host] = new(provider, completed,
                        provider is null ? completed + 86400L * CopilotClock.TimestampFrequency : null, user);
                }
            }
            await Task.WhenAll(probes.Keys.Select(PublishAsync));
        }
        catch (OperationCanceledException) when (consent.IsCancellationRequested && !ct.IsCancellationRequested) { }
        finally
        {
            // A quick off/on can miss the listener while it is detached. Roll back readings and schedules together.
            var version = config?.GetLive().Version;
            lock (_copilotGate) done = true;
            foreach (var probe in probes.Values) probe.Dispose();
            if (config is not null) config.Replaced -= OnReplaced;
            if (consent.IsCancellationRequested || config?.GetLive().Version != version)
            {
                lock (_copilotGate)
                {
                    if (previous is not null) _copilotStates = previous;
                    _copilotDiscovery = lastDiscovery;
                }
            }
        }
    }

    private async Task<QuotaProvider?> ProbeCopilotAsync(string host, int count, CancellationToken ct)
    {
        var id = CopilotIdFor(host);
        var name = CopilotNameFor(host, count);
        QuotaProvider Error(string message) => new(id, name, "", [], null, null, message);
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(ct);
        budget.CancelAfter(CopilotTimeout);
        try
        {
            var response = await GitHubCli.ApiAsync(host, "copilot_internal/user", budget.Token, _copilotHosts.Run)
                .WaitAsync(budget.Token);
            return response.StatusCode switch
            {
                200 when response.Body is { } json => IsNoCopilotAccess(json)
                    ? null
                    : ParseCopilotQuota(json, CopilotClock.GetUtcNow().ToUnixTimeMilliseconds(), id, name)
                        ?? Error(CopilotInvalid),
                200 => Error(CopilotInvalid),
                404 => null,
                403 when IsNoSeatCopilot403(response) => null,
                401 => Error(CopilotAuth),
                null => Error(new[] { "auth login", "no oauth token", "not logged in" }.Any(marker =>
                    response.Body?.Contains(marker, StringComparison.OrdinalIgnoreCase) == true) ? CopilotAuth : CopilotNetwork),
                _ => Error("GitHub refused the Copilot quota request.")
            };
        }
        catch (Exception ex) when (ex is JsonException or InvalidDataException) { return Error(CopilotInvalid); }
        catch (Exception ex) when (ex is IOException or TimeoutException or System.ComponentModel.Win32Exception
            || ex is OperationCanceledException && !ct.IsCancellationRequested) { return Error(CopilotNetwork); }
    }

    private IReadOnlyList<QuotaProvider> CopilotSnapshot(QuotaProvider? external, long now)
    {
        var cfg = config?.Get();
        GitHubHostsSnapshot? snapshot;
        lock (_copilotHosts.DiscoveryLock) snapshot = _copilotHosts.Latest;
        var active = (cfg is null || cfg.ShowCopilotQuota())
            ? (snapshot is { Hosts.Count: > 0 } ? CopilotSelection(snapshot, cfg) : CopilotRequested(cfg))
            : [];
        List<QuotaProvider> cards = [];
        lock (_copilotGate)
        {
            foreach (var host in active)
                if (_copilotStates.GetValueOrDefault(host)?.Provider is { } card)
                    cards.Add(card with { Name = CopilotNameFor(host, active.Length) });
            if (active.Contains(GitHubHosts.DefaultHost) && _copilotStates.GetValueOrDefault(GitHubHosts.DefaultHost) is { Unsupported: true })
                return cards;
        }
        var local = cards.FirstOrDefault(p => p.Id == CopilotId);
        if (local is { Error: not null } && !CodexBar.IsFreshReading(external, now)) return cards;
        if (CodexBar.Select(local, external, now) is { } selected)
        {
            if (local is null) cards.Insert(0, selected);
            else cards[cards.IndexOf(local)] = selected with { Name = local.Name };
        }
        return cards;
    }

    internal static QuotaProvider? ParseCopilotQuota(string json, long now, string id = CopilotId, string name = CopilotName)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("quota_snapshots", out var snapshots)
            || snapshots.ValueKind != JsonValueKind.Object) return null;

        long? resetAt = null;
        if (root.TryGetProperty("quota_reset_date", out var reset) && reset.ValueKind != JsonValueKind.Null)
        {
            if (reset.ValueKind != JsonValueKind.String) return null;
            if (DateOnly.TryParseExact(reset.GetString(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
                resetAt = new DateTimeOffset(date.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero).ToUnixTimeMilliseconds();
            else if (reset.TryGetDateTimeOffset(out var timestamp))
                resetAt = timestamp.ToUnixTimeMilliseconds();
            else
                return null;
        }

        List<QuotaLimit> limits = [];
        foreach (var (key, label) in CopilotWindows)
        {
            if (!snapshots.TryGetProperty(key, out var quota)) continue;
            if (quota.ValueKind != JsonValueKind.Object) return null;
            if (quota.TryGetProperty("unlimited", out var unlimited))
            {
                if (unlimited.ValueKind == JsonValueKind.True) continue;
                if (unlimited.ValueKind != JsonValueKind.False) return null;
            }
            if (Num(quota, "entitlement") is not { } entitlement || entitlement < 0) return null;
            if (entitlement == 0) continue; // e.g. Copilot Free has no premium allowance

            double percentRemaining;
            if (quota.TryGetProperty("percent_remaining", out _))
            {
                if (Num(quota, "percent_remaining") is not { } pct) return null;
                percentRemaining = Math.Clamp(pct, 0, 100);
            }
            else
            {
                if (Num(quota, "remaining") is not { } remaining) return null;
                percentRemaining = 100 * (Math.Clamp(remaining, 0, entitlement) / entitlement);
            }
            limits.Add(new QuotaLimit(label, 100 - percentRemaining, resetAt, null, "normal"));
        }
        return limits.Count == 0 ? null : new(id, name, "", limits, null, now, null);
    }
}
