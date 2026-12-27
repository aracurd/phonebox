namespace PhoneBox.Agent;

internal static class CopilotSessions
{
    /// <summary>How often the WSL homes are read. A read there is a round trip into the VM that copies whole database
    /// files (SQLite cannot lock across the share), and a live Copilot CLI changes its store all the time, so the WSL
    /// rows are refreshed on their own, slower clock and the last good rows are shown in between.</summary>
    internal const long WslRefreshMs = 20_000;

    internal sealed class StoreCache(Func<long>? clock = null, Func<string, string, bool, bool, bool, CopilotSourceRead>? reader = null)
    {
        private readonly record struct Stamp(long DbTicks, long DbLength, long WalTicks, long WalLength);
        private sealed record Entry(Stamp Stamp, bool Store, bool Titles, IReadOnlyList<CopilotSessionData> Rows);
        private readonly Dictionary<string, Entry> _entries = new(StringComparer.Ordinal);
        // the archived session ids of each home's app database, so a store row cannot bring an archived session back
        // after the app database is gone. Ids only, in memory, forgotten with the home.
        private readonly Dictionary<string, HashSet<string>> _archived = new(StringComparer.OrdinalIgnoreCase);
        private readonly Func<long> _clock = clock ?? (() => Environment.TickCount64);
        private long? _wslNext;
        private bool _wslTitles;
        internal HomeRead Wsl { get; private set; } = HomeRead.Empty;

        internal void Clear()
        {
            _entries.Clear();
            _archived.Clear();
            ForgetWsl();
        }

        /// <summary>WSL is off: its rows go, and turning it on again reads at once.</summary>
        internal void ForgetWsl()
        {
            _wslNext = null;
            Wsl = HomeRead.Empty;
        }

        internal void HideTitles()
        {
            foreach (var (path, entry) in _entries.ToArray())
                _entries[path] = entry with { Titles = false, Rows = entry.Rows.Select(row => row with { Title = null }).ToArray() };
            Wsl = Wsl with
            {
                App = Wsl.App.Select(row => row with { Title = null }).ToArray(),
                Store = Wsl.Store.Select(row => row with { Title = null }).ToArray(),
            };
        }

        /// <summary>Whether the WSL homes are due a read: their clock ran out, or the title setting changed since.</summary>
        internal bool WslDue(bool titles) => _wslNext is not { } next || _clock() >= next || titles != _wslTitles;

        internal void SetWsl(HomeRead read, bool titles)
        {
            Wsl = read;
            _wslTitles = titles;
            _wslNext = _clock() + WslRefreshMs;
        }

        internal void Retain(IReadOnlySet<string> keepPaths, IReadOnlySet<string> keepHomes)
        {
            foreach (var path in _entries.Keys.Where(path => !keepPaths.Contains(path)).ToArray()) _entries.Remove(path);
            foreach (var home in _archived.Keys.Where(home => !keepHomes.Contains(home)).ToArray()) _archived.Remove(home);
        }

        internal void SetArchived(string home, IEnumerable<string> ids) => _archived[home] = ids.ToHashSet(StringComparer.Ordinal);

        internal IReadOnlySet<string> Archived(string home) => _archived.TryGetValue(home, out var ids) ? ids : new HashSet<string>();

        internal CopilotSourceRead Read(string path, string temp, bool store, bool includeTitle, bool remote = false)
        {
            var before = StampOf(path);
            if (_entries.TryGetValue(path, out var hit) && hit.Store == store && hit.Titles == includeTitle && hit.Stamp == before)
                return new(hit.Rows, true);
            var result = reader is not null ? reader(path, temp, store, includeTitle, remote)
                : store ? CopilotDb.ReadStoreSource(path, temp, includeTitle, remote) : CopilotDb.ReadAppSource(path, temp, includeTitle, remote);
            if (!result.Available)
            {
                // A file that changed during every copy is busy, not broken: keep showing what it held last. The
                // entry keeps its old stamp, so the next read tries again.
                if (result.Changed && hit is not null && hit.Store == store && hit.Titles == includeTitle) return new(hit.Rows, true);
                _entries.Remove(path);
                return result;
            }
            // Kept under the stamp seen before the read: if the file moved during it, the next round reads again, and
            // these rows are still there to show should that read find the file busy.
            _entries[path] = new Entry(before, store, includeTitle, result.Rows);
            return result;
        }

        private static Stamp StampOf(string path)
        {
            var db = new FileInfo(path);
            var wal = new FileInfo(path + "-wal");
            return new Stamp(db.Exists ? db.LastWriteTimeUtc.Ticks : 0, db.Exists ? db.Length : -1,
                wal.Exists ? wal.LastWriteTimeUtc.Ticks : 0, wal.Exists ? wal.Length : -1);
        }
    }

    /// <summary>The rows read from a group of homes, and the files and homes they came from.</summary>
    internal sealed record HomeRead(IReadOnlyList<CopilotSessionData> App, IReadOnlyList<CopilotSessionData> Store,
        IReadOnlySet<string> Paths, IReadOnlySet<string> Homes)
    {
        internal static readonly HomeRead Empty = new([], [], new HashSet<string>(), new HashSet<string>());
    }

    /// <param name="running">The running WSL distros. SessionMonitor hands in one list per refresh, shared with the
    /// Claude Code and Cursor WSL reads, so `wsl.exe --list --running` starts at most once a round. It is asked only when
    /// the WSL homes are due a read, right before them.</param>
    internal static IReadOnlyList<AgentSession> ReadAll(CopilotConfig cfg, string home,
        Func<IReadOnlyList<WslHomes.Entry>>? running = null, bool isWindows = false, string? tempRoot = null, StoreCache? cache = null)
    {
        if (!cfg.Sessions && !(isWindows && cfg.WatchWsl))
        {
            cache?.Clear();
            return [];
        }
        if (!cfg.ShareSessionTitles) cache?.HideTitles();
        var temp = tempRoot ?? Path.GetTempPath();
        var host = cfg.Sessions ? ReadHomes([home], temp, cfg.ShareSessionTitles, remote: false, cache) : HomeRead.Empty;
        var wsl = HomeRead.Empty;
        if (isWindows && cfg.WatchWsl)
        {
            if (cache is null || cache.WslDue(cfg.ShareSessionTitles))
            {
                var homes = new List<string>();
                try
                {
                    foreach (var entry in CopilotDb.RunningForCopilot(running ?? (() => WslHomes.Running())))
                        homes.Add(entry.Home);
                }
                catch (Exception) { }
                // the host home is read above; a distro listed twice is read once
                var wslHomes = homes.Where(h => !cfg.Sessions || !string.Equals(h, home, StringComparison.OrdinalIgnoreCase));
                wsl = ReadHomes(wslHomes, temp, cfg.ShareSessionTitles, remote: true, cache);
                cache?.SetWsl(wsl, cfg.ShareSessionTitles);
            }
            else wsl = cache.Wsl;
        }
        else cache?.ForgetWsl();
        cache?.Retain(host.Paths.Concat(wsl.Paths).ToHashSet(StringComparer.Ordinal),
            host.Homes.Concat(wsl.Homes).ToHashSet(StringComparer.OrdinalIgnoreCase));
        return Merge(host.App.Concat(wsl.App).ToArray(), host.Store.Concat(wsl.Store).ToArray(), cfg.ShareSessionTitles);
    }

    private static HomeRead ReadHomes(IEnumerable<string> homes, string temp, bool titles, bool remote, StoreCache? cache)
    {
        var app = new List<CopilotSessionData>();
        var store = new List<CopilotSessionData>();
        var paths = new HashSet<string>(StringComparer.Ordinal);
        var kept = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var sourceHome in homes.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            kept.Add(sourceHome);
            try
            {
                var appPath = Path.Combine(sourceHome, ".copilot", "data.db");
                var storePath = Path.Combine(sourceHome, ".copilot", "session-store.db");
                var hasAppFile = File.Exists(appPath);
                if (hasAppFile) paths.Add(appPath);
                var appRead = hasAppFile
                    ? (cache is null ? Direct(appPath, temp, store: false, titles, remote)
                        : cache.Read(appPath, temp, store: false, titles, remote))
                    : new CopilotSourceRead([], true);
                if (!appRead.Available)
                {
                    // The app database is the archive authority. Without it, a store row could resurrect an
                    // archived session; leave this home's rows out until the app database can be read again.
                    continue;
                }
                // Without an app database the archive marks read from it before still hold: an archived session
                // stays hidden when the app is uninstalled or its database is removed while the CLI store remains.
                if (hasAppFile) cache?.SetArchived(sourceHome, appRead.Rows.Where(row => row.Archived).Select(row => row.Id));
                var archived = cache?.Archived(sourceHome) ?? new HashSet<string>();
                app.AddRange(appRead.Rows);
                if (!File.Exists(storePath)) continue;
                paths.Add(storePath);
                var storeRead = cache is null ? Direct(storePath, temp, store: true, titles, remote)
                    : cache.Read(storePath, temp, store: true, titles, remote);
                if (storeRead.Available) store.AddRange(storeRead.Rows.Where(row => !archived.Contains(row.Id)));
            }
            catch (Exception) { /* one unreadable home must not stop the other sources */ }
        }
        return new(app, store, paths, kept);
    }

    private static CopilotSourceRead Direct(string path, string temp, bool store, bool titles, bool remote) =>
        store ? CopilotDb.ReadStoreSource(path, temp, titles, remote) : CopilotDb.ReadAppSource(path, temp, titles, remote);

    internal static IReadOnlyList<AgentSession> Merge(IReadOnlyList<CopilotSessionData> app,
        IReadOnlyList<CopilotSessionData> store, bool shareTitles)
    {
        var sessions = new Dictionary<string, CopilotSessionData>(StringComparer.Ordinal);
        foreach (var row in app.Concat(store)) sessions.TryAdd(row.Id, row);
        return sessions.Values.Where(row => !row.Archived)
            .OrderByDescending(row => row.IsRunning || row.LastActivity == "agent_asking")
            .ThenByDescending(row => row.UpdatedAtMs)
            .Take(10).Select(row => Project(row, shareTitles)).ToArray();
    }

    internal static AgentSession Project(CopilotSessionData data, bool shareTitles)
    {
        var cwd = data.Cwd?.TrimEnd('/', '\\');
        var basename = cwd is null ? null : cwd[(cwd.LastIndexOfAny(['/', '\\']) + 1)..];
        var project = new[] { data.Project, data.WorkspaceName, basename }.FirstOrDefault(s => !string.IsNullOrWhiteSpace(s)) ?? "";
        var name = shareTitles && !string.IsNullOrWhiteSpace(data.Title) ? data.Title :
            string.IsNullOrWhiteSpace(project) ? "Copilot" : project;
        var waiting = !data.IsRunning && data.LastActivity == "agent_asking";
        var context = data.ContextTokens is { } tokens && data.ContextLimit is > 0
            ? Math.Clamp((double)tokens / data.ContextLimit.Value * 100, 0, 100) : (double?)null;
        return new AgentSession("copilot:" + data.Id, "copilot", name, project,
            data.IsRunning ? "busy" : waiting ? "waiting" : "idle", waiting ? "question" : null,
            data.LastActivityAtMs ?? data.UpdatedAtMs, data.CreatedAtMs, Model: data.Model,
            TotalTokens: data.InputTokens is null && data.OutputTokens is null ? null : (data.InputTokens ?? 0) + (data.OutputTokens ?? 0),
            // a blank title is no title: it must not reach the phone as an empty heading
            Title: shareTitles && !string.IsNullOrWhiteSpace(data.Title) ? data.Title : null, ContextPercent: context);
    }
}
