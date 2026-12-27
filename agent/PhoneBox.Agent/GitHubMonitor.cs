using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace PhoneBox.Agent;

internal sealed class GhProcessException(string output, string message) : Exception(message)
{
    public string Output { get; } = output;
}

public sealed record GhPr(string Repo, int Number, string Title, string? Author, bool Draft, string? Review, string? Ci, long Updated, string Host = "github.com");

/// <summary>An unread GitHub notification: what it is about (PullRequest, Issue, Release, ...), why it came and when.</summary>
public sealed record GhNote(string Repo, string Title, string Type, string? Reason, int Number, long Updated, string Host = "github.com");

public sealed record GhHostView(string Host, string? User);

public sealed record GhHostError(string Host, string Error);

public sealed record GhToReview(int Me, int Team, bool Available);

public sealed record GhNeedsMe(int? ChangesRequested, int UnansweredThreads);

/// <summary>Review-inbox counters. A null counter means "unavailable" (its data was missing or errored), never 0.</summary>
public sealed record GhCounters
{
    public GhToReview ToReview { get; init; } = new GhToReview(0, 0, true);
    public int? MyPrs { get; init; }
    public GhNeedsMe NeedsMe { get; init; } = new GhNeedsMe(0, 0);
    public int? CiFailed { get; init; }
    public int? Mentions { get; init; }
}

public sealed record GhSnapshot(string? User, int Notifications, IReadOnlyList<GhPr> ReviewRequests, IReadOnlyList<GhPr> MyPrs,
    long? UpdatedAt, string? Error)
{
    /// <summary>
    /// The newest unread notifications themselves (the bell shows how many there are). Empty unless a GitHub widget on an
    /// enabled page has "List the unread notifications" on (off by default): the titles can come from private repositories.
    /// </summary>
    public IReadOnlyList<GhNote> NotificationItems { get; init; } = [];
    public IReadOnlyList<GhHostView> Hosts { get; init; } = [];
    public IReadOnlyList<GhHostError> Errors { get; init; } = [];

    /// <summary>Counter values for the GitHub widget. Null when no counter option is enabled — and not serialized at all then, so an all-off payload is exactly today's.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public GhCounters? Counters { get; init; }
}

/// <summary>Collects a pull request and notification summary through the GitHub CLI (gh) every 3 minutes, while something shows or watches it.</summary>
public sealed class GitHubMonitor(ILogger<GitHubMonitor> log, ConfigStore? config = null, GitHubHosts? hosts = null) : BackgroundService
{
    private const string Query = """
        query {
          viewer {
            login
            pullRequests(states: OPEN, first: 8, orderBy: {field: UPDATED_AT, direction: DESC}) {
              nodes {
                number title isDraft reviewDecision updatedAt
                repository { nameWithOwner }
                commits(last: 1) { nodes { commit { statusCheckRollup { state } } } }
              }
            }
          }
          search(query: "is:pr is:open archived:false review-requested:@me", type: ISSUE, first: 8) {
            nodes {
              ... on PullRequest { number title isDraft updatedAt author { login } repository { nameWithOwner } }
            }
          }
        }
        """;

    private const string RequestFailed = "GitHub request failed.";
    internal const string SignInNeeded = "Run gh auth login to sign in to GitHub.";
    internal const string DiscoveryFailed = "Could not list GitHub hosts.";
    private volatile GhSnapshot? _snap;
    private Task? _refresh;
    private GitHubHostsSnapshot? _lastRefresh;
    private GitHubHostsSnapshot? _publishedDiscovery;
    private IReadOnlyList<string>? _publishedSelected;
    private readonly GitHubHosts _hosts = hosts ?? new();
    private readonly Lock _snapshotLock = config?.GitHubSelectionLock ?? new();
    private readonly Dictionary<string, HostState> _states = new(StringComparer.Ordinal);

    private sealed class HostDeselectedException : Exception;

    private sealed class HostState(GitHubHost host)
    {
        public GitHubHost Host { get; } = host;
        public GhSnapshot? Data { get; set; }
        public string? Error { get; set; }
        public (IReadOnlyList<string> Teams, string? Login, bool Known) Teams { get; set; } = ([], null, false);
    }

    // Teams of the current gh viewer, discovered by the previous poll and reused to build the next team search
    // (the search qualifiers must be known before the query is sent). Instance-bound: they belong to one agent run.
    private volatile IReadOnlyList<string> _teams = [];
    private string? _lastViewerLogin;
    private bool _teamsKnown;
    internal TimeSpan StartDelay { get; init; } = TimeSpan.FromSeconds(3);
    internal TimeSpan DemandCheck { get; init; } = TimeSpan.FromSeconds(3);
    /// <summary>Injectable gh runner for tests; defaults to the real gh process.</summary>
    internal Func<string[], CancellationToken, Task<string>>? GhRunner { get; set; }

    /// <summary>The last summary; without the notification titles while no widget asks for them, and without counters when no widget asks for them.</summary>
    public GhSnapshot? Snapshot()
    {
        GhSnapshot? s;
        lock (_snapshotLock)
        lock (_hosts.DiscoveryLock)
        {
            // A warm refresh (including Settings) or a script save can change selection after the last poll.
            if (_hosts.Latest is { } discovery && _publishedDiscovery != null && _snap is not null)
            {
                var targets = GitHubHosts.Targets(discovery, config?.Get());
                var names = targets.Select(target => target.Host).ToArray();
                if (!ReferenceEquals(_publishedDiscovery, discovery) ||
                    _publishedSelected is null || !names.SequenceEqual(_publishedSelected))
                    ApplyTargets(targets);
            }
            s = _snap;
        }
        if (s == null || !Wanted) return null;
        if (s.NotificationItems.Count > 0 && !NotesWanted)
            s = s with { NotificationItems = [] };
        if (s.Counters != null && !CountersWanted)
            s = s with { Counters = null };
        return s;
    }

    /// <summary>Whether a summary is kept, shown or not (for the tests).</summary>
    internal bool HoldsSummary => _snap is not null;

    /// <summary>Whether anything uses the summary: GitHub is asked only then (PRIVACY.md).</summary>
    internal bool Wanted => config is null || WantedBy(config.Get());

    /// <summary>
    /// A GitHub widget, a Pet that reacts to CI (its default) or a Custom HTML widget (which may read it) on an enabled
    /// page, or an enabled rule on a review request or a failed CI run.
    /// </summary>
    internal static bool WantedBy(AgentConfig c) =>
        c.Widgets(enabledPagesOnly: true).Any(w => w.Type is "github" or "html" || w.Type == "pet" && w.Bool("reactCi") != false)
        || c.Rules.Any(r => r.Enabled && (r.Uses("review-requested") || r.Uses("ci-failed")));

    /// <summary>Whether a GitHub widget on an enabled page lists the unread notifications (its "notifications" option).</summary>
    internal bool NotesWanted => NotesWantedBy(config?.Get());

    internal static bool NotesWantedBy(AgentConfig? c) =>
        c?.Widgets(enabledPagesOnly: true).Any(w => w.Type == "github" && w.Bool("notifications") == true) == true;

    /// <summary>Whether a GitHub widget on an enabled page wants any counter.</summary>
    public bool CountersWanted => CountersWantedBy(config?.Get());

    internal static bool CountersWantedBy(AgentConfig? c) =>
        c?.Widgets(enabledPagesOnly: true).Any(w => w.Type == "github" &&
            (w.Bool("countToReview") == true || w.Bool("countMyPrs") == true ||
             w.Bool("countNeedsMe") == true || w.Bool("countCiFailed") == true ||
             w.Bool("countMentions") == true)) == true;

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        await Task.Delay(StartDelay, ct);
        while (!ct.IsCancellationRequested)
        {
            if (!Wanted)
            {
                lock (_snapshotLock)
                lock (_hosts.DiscoveryLock)
                {
                    _snap = null;
                    _states.Clear();
                    _publishedDiscovery = null;
                    _publishedSelected = null;
                }
                await Task.Delay(DemandCheck, ct); // a widget or a rule added later is filled within seconds
                continue;
            }
            try { await PollAsync(ct); }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
            catch (Exception)
            {
                log.LogDebug("github: poll failed");
                _snap = new GhSnapshot(null, 0, [], [], null, RequestFailed);
            }
            // the next reading in 3 minutes, or at once after a refresh; when nothing wants it any more, it is forgotten above
            var (wake, next) = (Wake.Pending, Environment.TickCount64 + (long)TimeSpan.FromMinutes(3).TotalMilliseconds);
            while (Wanted && !wake.IsCompleted && Environment.TickCount64 < next) await Wake.Delay(DemandCheck, ct, wake);
        }
    }

    private async Task RefreshDiscoveryAsync(CancellationToken ct)
    {
        try
        {
            var result = await _hosts.RefreshAsync(ct);
            lock (_hosts.DiscoveryLock) _lastRefresh = result;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception) { log.LogDebug("github: discovery failed"); }
    }

    internal async Task PollAsync(CancellationToken ct)
    {
        // Wait for discovery on a cold start, or while no requested host is signed in yet.
        if (_refresh is not { IsCompleted: false }) _refresh = RefreshDiscoveryAsync(ct);
        bool wait;
        lock (_snapshotLock)
        lock (_hosts.DiscoveryLock)
        {
            ct.ThrowIfCancellationRequested();
            var cfg = config?.Get();
            var requested = GitHubHosts.SelectedHostNames(cfg);
            wait = _hosts.Latest is null ||
                (requested.Count > 0 && GitHubHosts.Targets(_hosts.Latest, cfg).All(target => !target.SignedIn));
        }
        if (wait) await _refresh;
        ct.ThrowIfCancellationRequested();

        bool withNotes, withCounters;
        HostState[] states;
        lock (_snapshotLock)
        lock (_hosts.DiscoveryLock)
        {
            ct.ThrowIfCancellationRequested();
            if (_lastRefresh is { Error: { } refreshError } && wait)
            {
                var currentCfg = config?.Get();
                ApplyTargets(_hosts.Latest is { } known ? GitHubHosts.Targets(known, currentCfg) : []);
                _snap = _snap! with { Error = refreshError };
                return;
            }
            if (_hosts.Latest is not { } discovery)
            {
                _snap = new GhSnapshot(null, 0, [], [], null, _lastRefresh?.Error ?? DiscoveryFailed);
                _publishedDiscovery = null;
                _publishedSelected = null;
                return;
            }
            var cfg = config?.Get();
            var targets = GitHubHosts.Targets(discovery, cfg);
            withNotes = NotesWantedBy(cfg);
            withCounters = CountersWantedBy(cfg);
            ApplyTargets(targets);
            states = targets.Where(target => target.SignedIn)
                .Select(target => _states[target.Host]).ToArray();
        }

        await Task.WhenAll(states.Select(PollHostAsync));

        Task<string> RunSelectedHostApi(string host, string[] apiArgs, CancellationToken token)
        {
            lock (_snapshotLock)
            lock (_hosts.DiscoveryLock)
            {
                token.ThrowIfCancellationRequested();
                if (!CurrentTargets().Any(target => target.Host == host && target.SignedIn))
                    throw new HostDeselectedException();
                // The runner starts the process synchronously; its completion is awaited outside this lock.
                return GhRunner is { } runner ? runner(["api", .. apiArgs], token) : RunHostApi(host, apiArgs, token);
            }
        }

        async Task PollHostAsync(HostState state)
        {
            // Keep team-cache updates local until this host's result can be published.
            var pending = new HostState(state.Host) { Teams = state.Teams };
            GhSnapshot? data = null;
            string? error = null;
            try
            {
                data = await Fetch(pending, withNotes, withCounters, RunSelectedHostApi, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (HostDeselectedException) { }
            catch (Exception)
            {
                error = RequestFailed;
            }

            lock (_snapshotLock)
            lock (_hosts.DiscoveryLock)
            {
                ct.ThrowIfCancellationRequested();
                var targets = CurrentTargets();
                var target = targets.FirstOrDefault(candidate => candidate.Host == state.Host.Host);
                if (target is { SignedIn: true })
                {
                    if (!_states.TryGetValue(state.Host.Host, out var current) || current.Data is null)
                        _states[state.Host.Host] = state;
                    if (error != null) log.LogDebug("github ({Host}): {Msg}", state.Host.Host, error);
                    ct.ThrowIfCancellationRequested();
                    state.Teams = pending.Teams;
                    if (error is null)
                    {
                        state.Data = data;
                        state.Error = null;
                    }
                    else state.Error = error;
                }
                ApplyTargets(targets);
            }
        }
    }

    // Called with both the configuration and discovery locks held after first discovery.
    private IReadOnlyList<GitHubHostTarget> CurrentTargets() => GitHubHosts.Targets(_hosts.Latest!, config?.Get());

    private void ApplyTargets(IReadOnlyList<GitHubHostTarget> targets)
    {
        var targetNames = targets.Select(target => target.Host).ToArray();
        var names = targetNames.ToHashSet(StringComparer.Ordinal);
        foreach (var state in _states.Values.Where(state => !names.Contains(state.Host.Host)).ToArray())
            _states.Remove(state.Host.Host);

        foreach (var target in targets)
        {
            if (target.SignedIn)
            {
                if (!_states.TryGetValue(target.Host, out var state) || state.Host.User != target.User)
                    _states[target.Host] = new HostState(new GitHubHost(target.Host, target.User));
                else if (state.Error == SignInNeeded)
                    state.Error = null;
            }
            else
            {
                if (!_states.TryGetValue(target.Host, out var state))
                    _states[target.Host] = state = new HostState(new GitHubHost(target.Host, null));
                state.Error = SignInNeeded;
            }
        }

        _snap = BuildSnapshot(targets.Select(target => _states[target.Host]).ToArray());
        _publishedDiscovery = _hosts.Latest;
        _publishedSelected = targetNames;
    }

    private async Task<string> RunHostApi(string host, string[] apiArgs, CancellationToken ct) =>
        ReadOutput(await _hosts.Run(["api", "--hostname", host, .. apiArgs], ct), keepOutput: apiArgs[0] == "graphql");

    private static GhSnapshot BuildSnapshot(HostState[] states)
    {
        var successes = states.Select(state => state.Data).OfType<GhSnapshot>().ToArray();
        var errors = states.Where(state => state.Error != null)
            .Select(state => new GhHostError(state.Host.Host, state.Error!)).ToArray();
        var single = states.Length == 1 ? states[0] : null;
        var error = errors.Length > 0 && errors.Length == states.Length ? RequestFailed : null;
        return new GhSnapshot(single?.Data?.User ?? single?.Host.User, successes.Sum(s => s.Notifications),
            successes.SelectMany(s => s.ReviewRequests).OrderByDescending(pr => pr.Updated).ToArray(),
            successes.SelectMany(s => s.MyPrs).OrderByDescending(pr => pr.Updated).ToArray(),
            successes.Max(s => s.UpdatedAt), error)
        {
            Hosts = states.Select(state => new GhHostView(state.Host.Host, state.Host.User)).ToArray(),
            Errors = errors,
            NotificationItems = successes.SelectMany(s => s.NotificationItems).OrderByDescending(note => note.Updated).ToArray(),
            Counters = MergeCounters(successes)
        };
    }

    private static GhCounters? MergeCounters(GhSnapshot[] successes)
    {
        if (successes.Length <= 1) return successes.SingleOrDefault()?.Counters;
        var counters = successes.Select(s => s.Counters).OfType<GhCounters>().ToArray();
        if (counters.Length != successes.Length) return null;

        int? SumKnown(Func<GhCounters, int?> select) => counters.All(c => select(c).HasValue) ? counters.Sum(select) : null;
        var reviewAvailable = counters.All(c => c.ToReview.Available);
        return new GhCounters
        {
            ToReview = new GhToReview(counters.Sum(c => c.ToReview.Me),
                reviewAvailable ? counters.Sum(c => c.ToReview.Team) : 0, reviewAvailable),
            MyPrs = SumKnown(c => c.MyPrs),
            NeedsMe = new GhNeedsMe(SumKnown(c => c.NeedsMe.ChangesRequested), counters.Sum(c => c.NeedsMe.UnansweredThreads)),
            CiFailed = SumKnown(c => c.CiFailed),
            Mentions = SumKnown(c => c.Mentions)
        };
    }

    // Keep the existing single-host fetch seam for the counter tests.
    internal async Task<GhSnapshot> Fetch(bool withNotes, bool withCounters, CancellationToken ct)
    {
        var state = new HostState(new GitHubHost(GitHubHosts.DefaultHost, null))
            { Teams = (_teams, _lastViewerLogin, _teamsKnown) };
        var result = await Fetch(state, withNotes, withCounters,
            GhRunner is { } run ? (_, args, token) => run(["api", .. args], token) : RunHostApi, ct);
        (_teams, _lastViewerLogin, _teamsKnown) = state.Teams;
        return result;
    }

    private async Task<GhSnapshot> Fetch(HostState state, bool withNotes, bool withCounters,
        Func<string, string[], CancellationToken, Task<string>> runApi, CancellationToken ct)
    {
        var host = state.Host.Host;
        var (teams, lastViewerLogin, _) = state.Teams;
        var allValidTeams = teams.Where(t => ValidTeamSlugRegex.IsMatch(t)).ToList();
        // GitHub search allows at most 5 OR operators (6 qualifiers): beyond that the team count would silently
        // leave teams out, so it is reported unavailable instead of partial.
        var teamsCapped = allValidTeams.Count > 6;
        var loginKnown = lastViewerLogin != null; // the query carries userLogins only when the login is known
        var query = withCounters ? BuildQuery(allValidTeams, lastViewerLogin) : Query;
        string graphqlResponse;
        bool usedFallback = false;

        Task<string> GraphQl(string q) => runApi(host, ["graphql", "-f", "query=" + q], ct);

        try
        {
            graphqlResponse = await GraphQl(query);
        }
        catch (GhProcessException ghex) when (withCounters)
        {
            // gh api graphql exits 1 on partial GraphQL errors but prints the full response (data+errors) on stdout.
            // Try to use it if it has a usable "data" property.
            if (TryParseJsonWithData(ghex.Output, out var errorDoc, out var errorRoot))
            {
                using (errorDoc)
                {
                    var errorData = errorRoot.GetProperty("data");
                    var errorViewer = errorData.GetProperty("viewer");
                    state.Teams = CacheTeams(state.Teams, errorData, Str(errorViewer, "login"), loginKnown);
                    var errorHasTeamsError = HasTeamsError(errorRoot);
                    return await BuildHostSnapshot(host, errorData, errorViewer, errorRoot, withNotes, withCounters, errorHasTeamsError, state.Teams.Known, teamsCapped, runApi, ct);
                }
            }
            // No usable JSON body from the failed GraphQL call, fall back to base query
            log.LogWarning("github counters: extended query failed; falling back to the base query for this poll");
            usedFallback = true;
            graphqlResponse = await GraphQl(Query);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw; // a stop is not a failure: never fall back on cancellation
        }
        catch (Exception ex) when (withCounters && ex is not HostDeselectedException)
        {
            log.LogWarning("github counters: extended query failed; falling back to the base query for this poll");
            usedFallback = true;
            graphqlResponse = await GraphQl(Query);
        }

        using var gqlDoc = JsonDocument.Parse(graphqlResponse);
        var root = gqlDoc.RootElement;
        var data = root.GetProperty("data");
        var viewer = data.GetProperty("viewer");

        if (withCounters && !usedFallback)
            state.Teams = CacheTeams(state.Teams, data, Str(viewer, "login"), loginKnown);

        var hasTeamsError = withCounters && !usedFallback && HasTeamsError(root);

        return await BuildHostSnapshot(host, data, viewer, root, withNotes, withCounters && !usedFallback, hasTeamsError, state.Teams.Known, teamsCapped, runApi, ct);
    }

    /// <summary>
    /// Cache the viewer's teams, bound to the gh identity. Only teams fetched WITH the userLogins filter are cached:
    /// on the first poll the login is not known yet, so that unfiltered result is discarded and the login is learned
    /// from the response for the next poll. An empty team list is a known answer (zero teams), not "unknown".
    /// </summary>
    internal void CacheTeams(JsonElement data, string? viewerLogin, bool loginKnown) =>
        (_teams, _lastViewerLogin, _teamsKnown) = CacheTeams((_teams, _lastViewerLogin, _teamsKnown), data, viewerLogin, loginKnown);

    private static (IReadOnlyList<string> Teams, string? Login, bool Known) CacheTeams(
        (IReadOnlyList<string> Teams, string? Login, bool Known) cache, JsonElement data, string? viewerLogin, bool loginKnown)
    {
        if (viewerLogin != null && viewerLogin != cache.Login)
            return ([], viewerLogin, false); // cached slugs belong to the previous identity
        var newTeams = ParseTeams(data);
        return newTeams != null && loginKnown ? (newTeams, cache.Login, true) : cache;
    }

    internal static bool TryParseJsonWithData(string json, out JsonDocument doc, out JsonElement root)
    {
        doc = null!;
        root = default;
        try
        {
            doc = JsonDocument.Parse(json);
            root = doc.RootElement;
            // Only a real payload counts: on a total GraphQL failure gh exits 1 with {"data": null, "errors": […]},
            // which must take the fallback path, not crash GetProperty("viewer") below.
            return root.TryGetProperty("data", out var d)
                && d.ValueKind == JsonValueKind.Object
                && d.TryGetProperty("viewer", out var v)
                && v.ValueKind == JsonValueKind.Object;
        }
        catch
        {
            doc?.Dispose();
            return false;
        }
    }

    private static async Task<GhSnapshot> BuildHostSnapshot(string host, JsonElement data, JsonElement viewer, JsonElement root, bool withNotes, bool withCounters, bool hasTeamsError, bool teamsKnown, bool teamsCapped, Func<string, string[], CancellationToken, Task<string>> runApi, CancellationToken ct)
    {
        var mine = viewer.GetProperty("pullRequests").GetProperty("nodes").EnumerateArray().Select(n =>
        {
            string? ci = null;
            var commits = n.GetProperty("commits").GetProperty("nodes");
            if (commits.GetArrayLength() > 0 && commits[0].GetProperty("commit").GetProperty("statusCheckRollup") is { ValueKind: JsonValueKind.Object } r)
                ci = r.GetProperty("state").GetString();
            return Pr(n, null, ci, Str(n, "reviewDecision"), host);
        }).ToList();

        var reviews = data.GetProperty("search").GetProperty("nodes").EnumerateArray()
            .Where(n => n.TryGetProperty("number", out _))
            .Select(n => Pr(n, n.TryGetProperty("author", out var a) && a.ValueKind == JsonValueKind.Object ? Str(a, "login") : null, null, null, host))
            .ToList();

        var notifications = 0;
        IReadOnlyList<GhNote> notes = [];
        int? mentions = null; // null = the notifications read failed: unavailable, never a fake 0
        try
        {
            using var nd = JsonDocument.Parse(await runApi(host, ["notifications?per_page=50"], ct));
            var notifs = nd.RootElement;
            notifications = notifs.GetArrayLength();
            if (withNotes) notes = ParseNotifications(notifs, 12, host);
            if (withCounters) mentions = CountMentions(notifs);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (HostDeselectedException) { throw; }
        catch { }

        GhCounters? counters = null;
        if (withCounters)
        {
            var parsedCounters = ParseCounters(data, root, hasTeamsError, teamsKnown, teamsCapped);
            if (parsedCounters != null)
                parsedCounters = parsedCounters with { Mentions = mentions };
            counters = parsedCounters;
        }

        return new GhSnapshot(Str(viewer, "login"), notifications, reviews, mine, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), null)
            { NotificationItems = notes, Counters = counters };
    }

    /// <summary>The REST notifications list (newest first) as widget rows; the number comes from the subject's API url.</summary>
    internal static List<GhNote> ParseNotifications(JsonElement list, int max, string host)
    {
        var notes = new List<GhNote>();
        if (list.ValueKind != JsonValueKind.Array) return notes;
        foreach (var n in list.EnumerateArray())
        {
            if (notes.Count >= max) break;
            if (!n.TryGetProperty("subject", out var s) || s.ValueKind != JsonValueKind.Object) continue;
            var repo = n.TryGetProperty("repository", out var r) && r.ValueKind == JsonValueKind.Object ? Str(r, "full_name") ?? "" : "";
            var url = Str(s, "url") ?? "";
            var tail = url[(url.LastIndexOf('/') + 1)..];
            var number = (Str(s, "type") is "PullRequest" or "Issue") && int.TryParse(tail, out var num) ? num : 0;
            notes.Add(new GhNote(repo, Str(s, "title") ?? "", Str(s, "type") ?? "", Str(n, "reason"), number,
                DateTimeOffset.TryParse(Str(n, "updated_at"), out var u) ? u.ToUnixTimeMilliseconds() : 0, host));
        }
        return notes;
    }

    private static GhPr Pr(JsonElement n, string? author, string? ci, string? review, string host) => new(
        n.GetProperty("repository").GetProperty("nameWithOwner").GetString() ?? "",
        n.GetProperty("number").GetInt32(),
        Str(n, "title") ?? "",
        author,
        n.TryGetProperty("isDraft", out var d) && d.ValueKind == JsonValueKind.True,
        review, ci,
        DateTimeOffset.TryParse(Str(n, "updatedAt"), out var u) ? u.ToUnixTimeMilliseconds() : 0, host);

    internal static string BuildQuery(IReadOnlyList<string> teams, string? viewerLogin = null)
    {
        var sb = new StringBuilder();
        // Only the viewer's own teams count (teams of the org the viewer is not a member of are irrelevant
        // for team-review-requested). The login is a GitHub login; validate it before putting it in the query.
        var loginFilter = viewerLogin != null && Regex.IsMatch(viewerLogin, @"^[A-Za-z0-9-]+$")
            ? $", userLogins: [\"{viewerLogin}\"]"
            : "";
        sb.Append("""
            query {
              viewer {
                login
                pullRequests(states: OPEN, first: 8, orderBy: {field: UPDATED_AT, direction: DESC}) {
                  nodes {
                    number title isDraft reviewDecision updatedAt
                    repository { nameWithOwner }
                    commits(last: 1) { nodes { commit { statusCheckRollup { state } } } }
                    reviewThreads(first: 10) { nodes { isResolved comments(last: 1) { nodes { viewerDidAuthor } } } }
                  }
                }
                organizations(first: 100) { nodes { login teams(first: 100PLACEHOLDER) { nodes { slug } } } }
              }
            """.Replace("PLACEHOLDER", loginFilter));

        // GitHub search query allows at most 5 OR operators (6 qualifiers max)
        var validTeams = teams.Where(t => ValidTeamSlugRegex.IsMatch(t)).Take(6).ToList();
        if (validTeams.Count > 0)
        {
            var teamQualifiers = "team-review-requested:" + string.Join(" OR team-review-requested:", validTeams);
            sb.Append("  toReviewTeam: search(query: \"is:pr is:open archived:false " + teamQualifiers + "\", type: ISSUE) { issueCount }\n");
        }

        sb.Append("""
              toReviewMe: search(query: "is:pr is:open archived:false user-review-requested:@me", type: ISSUE) { issueCount }
              myPrsCount: search(query: "is:pr is:open author:@me", type: ISSUE) { issueCount }
              needsMeChanges: search(query: "is:pr is:open author:@me review:changes-requested", type: ISSUE) { issueCount }
              ciFailed: search(query: "is:pr is:open author:@me status:failure", type: ISSUE) { issueCount }
              search(query: "is:pr is:open archived:false review-requested:@me", type: ISSUE, first: 8) {
                nodes {
                  ... on PullRequest { number title isDraft updatedAt author { login } repository { nameWithOwner } }
                }
              }
            }
            """);

        return sb.ToString();
    }

    internal static IReadOnlyList<string>? ParseTeams(JsonElement root)
    {
        // Accepts either the GraphQL `data` element (viewer.organizations) or the viewer element itself (organizations).
        if (root.TryGetProperty("viewer", out var viewerEl) && viewerEl.ValueKind == JsonValueKind.Object)
            root = viewerEl;
        if (!root.TryGetProperty("organizations", out var orgs))
            return null;
        if (orgs.ValueKind != JsonValueKind.Object || !orgs.TryGetProperty("nodes", out var orgNodes))
            return [];

        var result = new List<string>();
        foreach (var org in orgNodes.EnumerateArray())
        {
            if (org.ValueKind != JsonValueKind.Object) continue;
            var login = org.GetProperty("login").GetString();
            if (login == null) continue;
            if (!org.TryGetProperty("teams", out var teams) || teams.ValueKind != JsonValueKind.Object)
                continue;
            if (!teams.TryGetProperty("nodes", out var teamNodes) || teamNodes.ValueKind != JsonValueKind.Array)
                continue;
            foreach (var team in teamNodes.EnumerateArray())
            {
                if (team.ValueKind != JsonValueKind.Object) continue;
                var slug = team.GetProperty("slug").GetString();
                if (slug != null && ValidTeamSlugRegex.IsMatch(login + "/" + slug))
                    result.Add(login + "/" + slug);
            }
        }
        return result.Count > 0 ? result : [];
    }

    /// <summary>Top-level aliases whose search failed in this response (first string element of each error path).</summary>
    internal static HashSet<string> ErroredAliases(JsonElement root)
    {
        var set = new HashSet<string>();
        if (root.TryGetProperty("errors", out var errors) && errors.ValueKind == JsonValueKind.Array)
        {
            foreach (var err in errors.EnumerateArray())
            {
                if (err.TryGetProperty("path", out var path) && path.ValueKind == JsonValueKind.Array)
                {
                    foreach (var p in path.EnumerateArray())
                    {
                        if (p.ValueKind == JsonValueKind.String) { set.Add(p.GetString()!); break; }
                    }
                }
            }
        }
        return set;
    }

    internal static GhCounters? ParseCounters(JsonElement data, JsonElement root, bool hasTeamsError, bool teamsKnown = true, bool teamsCapped = false)
    {
        // A missing or errored alias means "unavailable" (null), never 0.
        var errored = ErroredAliases(root);
        int? Count(string alias) =>
            !errored.Contains(alias)
            && data.TryGetProperty(alias, out var el)
            && el.ValueKind == JsonValueKind.Object
            && el.TryGetProperty("issueCount", out var c)
            && c.ValueKind == JsonValueKind.Number ? c.GetInt32() : null;

        var toReviewMe = Count("toReviewMe");
        var toReviewTeam = Count("toReviewTeam");
        var myPrs = Count("myPrsCount");
        var needsMeChanges = Count("needsMeChanges");
        var ciFailed = Count("ciFailed");
        // To review is available only when its "me" count parsed and the team side is known and not capped
        // (a missing read:org scope, an empty team cache on the first poll, or >6 teams all mean unavailable).
        var available = !hasTeamsError && teamsKnown && !teamsCapped && toReviewMe != null;

        var unansweredThreads = 0;
        if (data.TryGetProperty("viewer", out var viewer) && viewer.TryGetProperty("pullRequests", out var prs) && prs.TryGetProperty("nodes", out var prNodes))
        {
            foreach (var pr in prNodes.EnumerateArray())
            {
                if (pr.ValueKind != JsonValueKind.Object) continue;
                var reviewDecision = Str(pr, "reviewDecision");
                if (reviewDecision == "CHANGES_REQUESTED") continue;

                if (pr.TryGetProperty("reviewThreads", out var threads) && threads.TryGetProperty("nodes", out var threadNodes))
                {
                    bool hasUnanswered = false;
                    foreach (var thread in threadNodes.EnumerateArray())
                    {
                        if (thread.ValueKind != JsonValueKind.Object) continue;
                        var isResolved = thread.TryGetProperty("isResolved", out var ir) && ir.ValueKind == JsonValueKind.True;
                        if (isResolved) continue;
                        if (thread.TryGetProperty("comments", out var comments) && comments.TryGetProperty("nodes", out var commentNodes) && commentNodes.GetArrayLength() > 0)
                        {
                            var lastComment = commentNodes[0];
                            var viewerDidAuthor = lastComment.TryGetProperty("viewerDidAuthor", out var vda) && vda.ValueKind == JsonValueKind.True;
                            if (!viewerDidAuthor)
                            {
                                hasUnanswered = true;
                                break;
                            }
                        }
                    }
                    if (hasUnanswered) unansweredThreads++;
                }
            }
        }

        return new GhCounters
        {
            ToReview = new GhToReview(toReviewMe ?? 0, available ? toReviewTeam ?? 0 : 0, available),
            MyPrs = myPrs,
            NeedsMe = new GhNeedsMe(needsMeChanges, unansweredThreads),
            CiFailed = ciFailed,
            Mentions = null // set by BuildSnapshot from the notifications call; null when that read failed
        };
    }

    internal static int CountMentions(JsonElement list)
    {
        if (list.ValueKind != JsonValueKind.Array) return 0;
        var count = 0;
        foreach (var n in list.EnumerateArray())
        {
            var reason = Str(n, "reason");
            if (reason == "mention" || reason == "team_mention")
                count++;
        }
        return count;
    }

    internal static async Task<string> Gh(string[] args, CancellationToken ct) =>
        ReadOutput(await GitHubCli.RunAsync(args, ct));

    private static string ReadOutput(GhRun result, bool keepOutput = false) => result.ExitCode == 0 ? result.Output
        : throw new GhProcessException(keepOutput ? result.Output : "", RequestFailed);

    // gh writes UTF-8 whatever the console's code page. Left unset, the Windows agent decodes it with a legacy code page,
    // so "relatório" in a pull request title showed as "relatÃ³rio" (#1203). Only gh is pinned here: other tools run
    // through ToolProcess, such as netstat, can write the system code page.
    private static readonly UTF8Encoding GhEncoding = new(encoderShouldEmitUTF8Identifier: false);

    internal static async Task<string> RunGh(ProcessStartInfo psi, CancellationToken ct)
    {
        psi.StandardOutputEncoding ??= GhEncoding;
        psi.StandardErrorEncoding ??= GhEncoding;
        var result = await ToolProcess.RunAsync(psi, TimeSpan.FromSeconds(20), ct);
        return ReadOutput(new GhRun(result.ExitCode, result.Output, result.Error));
    }

    private static string? Str(JsonElement e, string p) => e.TryGetProperty(p, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    internal static bool HasTeamsError(JsonElement root)
    {
        if (!root.TryGetProperty("errors", out var errors)) return false;
        foreach (var err in errors.EnumerateArray())
        {
            if (err.TryGetProperty("path", out var path) && path.ValueKind == JsonValueKind.Array)
            {
                // A path can hold numeric list indexes (["viewer","organizations","nodes",0,"teams"]): compare only the string elements.
                var pathList = path.EnumerateArray()
                    .Select(x => x.ValueKind == JsonValueKind.String ? x.GetString() : null)
                    .ToList();
                if (pathList.Contains("viewer") && (pathList.Contains("organizations") || pathList.Contains("teams")))
                    return true;
            }
        }
        return false;
    }

    private static readonly Regex ValidTeamSlugRegex = new Regex(@"^[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+$");
}
