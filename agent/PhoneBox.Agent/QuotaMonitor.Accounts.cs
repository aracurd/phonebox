namespace PhoneBox.Agent;

/// <summary>
/// The other accounts of a provider: the plans that are read with an API key (Z.ai, Ollama Cloud, the MiniMax Token
/// Plan, OpenCode Go, Kimi for Coding, StepFun, NaN Builders) and the ones read from a sign-in folder or file (Cline, Command Code).
/// <para>
/// Each account is read by a monitor of its own (its own key or file, schedule, back-off and reading), so that one
/// account that is refused or rate limited never stands in for another. Its card is the provider's card with the
/// account's label on it: "Z.ai · work". The widget shows every account of a provider when it is set to that
/// provider, the way it shows every Claude Code account.
/// </para>
/// </summary>
public sealed partial class QuotaMonitor
{
    private readonly Dictionary<string, QuotaMonitor> _extraAccounts = [];
    private readonly Dictionary<string, string?> _extraAccountKeys = []; // the key or path each reader was made with
    private readonly Dictionary<string, Dictionary<string, long>> _extraStepFunRefusals = []; // per account, across reader replacement
    private readonly Dictionary<string, Dictionary<string, long>> _extraNanRefusals = []; // per account, across reader replacement
    private volatile IReadOnlyList<QuotaProvider> _extraAccountView = [];

    /// <summary>
    /// One pass of the usage loop for the other accounts. Nothing is asked for a provider that no enabled page
    /// shows, and an account without a key or folder gets a card that says so, like a Claude Code folder without a
    /// sign-in.
    /// </summary>
    internal async Task ExtraAccountsTickAsync(IReadOnlyList<QuotaAccount> accounts, long nowMs, CancellationToken ct)
    {
        var view = new List<(QuotaAccount Account, QuotaProvider Card)>();
        var keep = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var clock = System.Diagnostics.Stopwatch.StartNew(); // each account gets the time its own request starts
        foreach (var a in accounts)
        {
            if (!QuotaAccount.Providers.Contains(a.Provider)) continue;
            var pathAccount = QuotaAccount.PathProviders.Contains(a.Provider, StringComparer.OrdinalIgnoreCase);
            if (pathAccount && string.IsNullOrWhiteSpace(a.Path))
            {
                if (IsAccountEnabled(a))
                    view.Add((a, AccountCard(a, "This account has no folder or file. Add one in Settings › AI quotas & CodexBar.")));
                continue;
            }
            // only a full path: a relative one would be resolved against the agent's working directory, which depends
            // on how the agent was started (the rule the Claude Code credential folders follow too). The row stays in the
            // settings so it can be fixed, but nothing is read for it.
            if (pathAccount && !Path.IsPathFullyQualified(a.Path.Trim()))
            {
                if (IsAccountEnabled(a))
                    view.Add((a, AccountCard(a, "This account needs a full folder or file path. Fix it in Settings › AI quotas & CodexBar.")));
                continue;
            }
            // one reader per account, kept across a rename and while its provider is hidden, so a refused key is not
            // asked again just because a label changed or a widget was switched off and on; a new key or path starts a
            // new reader
            var key = a.Provider + "|" + (a.Id.Length > 0 ? a.Id : a.Label);
            keep.Add(key);
            var credential = pathAccount ? a.Path : a.ApiKey;
            if (!_extraAccounts.TryGetValue(key, out var m) || !_extraAccountKeys.TryGetValue(key, out var made) || !string.Equals(made, credential, StringComparison.Ordinal))
            {
                Dictionary<string, long>? stepFunRefusals = null;
                if (a.Provider == "stepfun")
                {
                    if (!_extraStepFunRefusals.TryGetValue(key, out stepFunRefusals))
                        _extraStepFunRefusals[key] = stepFunRefusals = new();
                }
                Dictionary<string, long>? nanRefusals = null;
                if (a.Provider == "nan")
                {
                    if (!_extraNanRefusals.TryGetValue(key, out nanRefusals))
                        _extraNanRefusals[key] = nanRefusals = new();
                }
                // each reader asks its own provider with the key or the folder/file of this account
                m = a.Provider switch
                {
                    "zai" => new QuotaMonitor(log) { HttpHandler = HttpHandler, SharedHttp = Http, ZaiKeySource = () => a.ApiKey },
                    "ollama" => new QuotaMonitor(log) { HttpHandler = HttpHandler, SharedHttp = Http, OllamaKeySource = () => a.ApiKey },
                    "minimax" => new QuotaMonitor(log)
                    {
                        HttpHandler = HttpHandler,
                        SharedHttp = Http,
                        MiniMaxKeySource = () => string.IsNullOrWhiteSpace(a.ApiKey)
                            ? null
                            : new MiniMaxQuota.KeyInfo(a.ApiKey.Trim(), false),
                    },
                    "opencodego" => new QuotaMonitor(log) { HttpHandler = HttpHandler, SharedHttp = Http, OpenCodeGoKeySource = () => a.ApiKey },
                    "kimi" => new QuotaMonitor(log) { HttpHandler = HttpHandler, SharedHttp = Http, KimiKeySource = () => a.ApiKey },
                    "stepfun" => new QuotaMonitor(log) { HttpHandler = HttpHandler, SharedHttp = Http, StepFunKeySource = () => a.ApiKey, StepFunRefusalStore = stepFunRefusals },
                    "nan" => new QuotaMonitor(log) { HttpHandler = HttpHandler, SharedHttp = Http, NanKeySource = () => a.ApiKey, NanRefusalStore = nanRefusals },
                    "cline" => new QuotaMonitor(log)
                    {
                        HttpHandler = HttpHandler,
                        SharedHttp = Http,
                        ClineSettingsPath = ClineQuota.ResolveSettingsPath(a.Path),
                        // the reader has no settings of its own: the plan lookup that follows a balance asks this monitor
                        // whether the account and its provider are still wanted, so a row removed mid-request sends nothing more
                        ClineStillWanted = () =>
                        {
                            var current = CurrentAccount(a);
                            return current is not null && IsAccountEnabled(current) && StillConfigured(a);
                        },
                    },
                    "commandcode" => new QuotaMonitor(log) { HttpHandler = HttpHandler, SharedHttp = Http, CommandCodeStatePath = CommandCodeQuota.ResolveStatePath(a.Path) },
                    _ => new QuotaMonitor(log) { HttpHandler = HttpHandler, SharedHttp = Http },
                };
                _extraAccounts[key] = m;
                _extraAccountKeys[key] = credential;
            }
            if (!IsAccountEnabled(a)) continue;
            if (!pathAccount && string.IsNullOrWhiteSpace(a.ApiKey))
            {
                // an account without a key is asked nothing: its card says so
                view.Add((a, AccountCard(a, "This account has no API key. Add one in Settings › AI quotas & CodexBar.")));
                continue;
            }
            // the settings are read again before each request: an account removed (or given another key or path) while
            // this pass was waiting on an earlier one is not asked
            if (!StillConfigured(a)) continue;
            try { await TickAccountAsync(m, a.Provider, nowMs + clock.ElapsedMilliseconds, ct); }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception ex) { log.LogWarning("quota ({Provider} {Label}): {Msg}", a.Provider, a.Label, ex.Message); }
            // The account may have been removed, renamed or hidden while its request was in flight.
            if (!StillConfigured(a) || !IsAccountEnabled(a)) continue;
            if (AccountReading(m, a.Provider) is not { } reading) continue;
            view.Add((a, reading with { Id = a.Provider + "@" + a.Label, Name = reading.Name + " · " + a.Label }));
        }
        foreach (var gone in _extraAccounts.Keys.Where(k => !keep.Contains(k)).ToList())
        {
            _extraAccounts.Remove(gone);
            _extraAccountKeys.Remove(gone);
            _extraStepFunRefusals.Remove(gone);
            _extraNanRefusals.Remove(gone);
        }
        _extraAccountView = view
            .Where(x => StillConfigured(x.Account) && IsAccountEnabled(x.Account))
            .Select(x => x.Card)
            .ToList();
    }

    /// <summary>The card of an account that has nothing to ask yet, with the reason beside it.</summary>
    private static QuotaProvider AccountCard(QuotaAccount a, string error) =>
        new(a.Provider, QuotaAccount.NameOf(a.Provider), "", [], null, null, error)
        { Id = a.Provider + "@" + a.Label, Name = QuotaAccount.NameOf(a.Provider) + " · " + a.Label };

    /// <summary>
    /// Whether the saved settings (read from the file, not from the short stat cache) still hold this account with this
    /// key or path; always true without settings, as in unit tests. The account counts as the same by its id or by its
    /// label: a hand-edited row without an id gets a new generated id on every reload, and the exact provider and key or
    /// path are what decide that this request may still be sent.
    /// </summary>
    private bool StillConfigured(QuotaAccount a) =>
        config is null || config.GetLive().Config.QuotaAccounts.Any(c =>
            c.Provider == a.Provider
            && (QuotaAccount.PathProviders.Contains(a.Provider, StringComparer.OrdinalIgnoreCase)
                ? string.Equals(c.Path ?? "", a.Path ?? "", StringComparison.Ordinal)
                : string.Equals(c.ApiKey, a.ApiKey, StringComparison.Ordinal))
            && ((a.Id.Length > 0 && c.Id == a.Id) || string.Equals(c.Label, a.Label, StringComparison.OrdinalIgnoreCase)));

    /// <summary>The live row for a retained reader, so a rename keeps its plan lookup enabled under the new label.</summary>
    private QuotaAccount? CurrentAccount(QuotaAccount a)
    {
        if (config is null) return a;
        var live = config.GetLive().Config.QuotaAccounts;
        if (a.Id.Length > 0)
        {
            var byId = live.FirstOrDefault(c => c.Id == a.Id);
            if (byId is not null) return byId;
        }
        return live.FirstOrDefault(c => c.Provider == a.Provider
            && string.Equals(c.Label, a.Label, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Asks the provider of this account for its quota.</summary>
    private static Task TickAccountAsync(QuotaMonitor m, string provider, long nowMs, CancellationToken ct) => provider switch
    {
        "zai" => m.ZaiTickAsync(nowMs, ct),
        "ollama" => m.OllamaTickAsync(nowMs, ct),
        "minimax" => m.MiniMaxTickAsync(nowMs, ct),
        "opencodego" => m.OpenCodeGoTickAsync(nowMs, ct),
        "kimi" => m.KimiTickAsync(nowMs, ct),
        "stepfun" => m.StepFunTickAsync(nowMs, ct),
        "nan" => m.NanTickAsync(nowMs, ct),
        "cline" => m.ClineTickAsync(nowMs, ct),
        "commandcode" => m.CommandCodeTickAsync(nowMs, ct),
        _ => Task.CompletedTask,
    };

    /// <summary>The reading of this account's provider, or null when there is none yet.</summary>
    private static QuotaProvider? AccountReading(QuotaMonitor m, string provider) => provider switch
    {
        "zai" => m._zai,
        "ollama" => m._ollama,
        "minimax" => m._minimax,
        "opencodego" => m._openCodeGo,
        "kimi" => m._kimi,
        "stepfun" => m._stepfun,
        "nan" => m._nan,
        "cline" => m._cline,
        "commandcode" => m._commandCode,
        _ => null,
    };

    /// <summary>
    /// Whether an enabled page shows this exact account, or its provider (which shows every account). While a quota rule is
    /// on, another account of a shown provider is read for it too, unless a widget hides it.
    /// </summary>
    private bool IsAccountEnabled(QuotaAccount a)
    {
        if (config is null) return true;
        var c = config.Get();
        var id = a.Provider + "@" + a.Label;
        return c.ShowsQuota(id) || (c.HasQuotaRule() && c.ShowProviderQuota(a.Provider) && !c.HidesQuota(id));
    }
}
