namespace PhoneBox.Agent;

public sealed partial class QuotaMonitor
{
    /// <summary>
    /// Where the StepFun API key comes from: the key saved in Settings, else STEP_API_KEY. Tests give a key of their
    /// own instead of the settings and the environment.
    /// </summary>
    internal Func<string?> StepFunKeySource { get; init; } = () => StepFunQuota.PickKey(config?.Get().StepFun.ApiKey, StepFunQuota.ReadKey);

    /// <summary>StepFun's interval. The usage endpoint is asked every 3 minutes at most.</summary>
    internal const long StepFunHealthyMs = 180_000;
    internal const int StepFunOfflineRetries = KeyedQuotaReader.OfflineRetries;
    internal const string StepFunNoKeyMessage = "Add a StepFun API key in Settings › AI quotas & CodexBar, or set STEP_API_KEY";

    /// <summary>What StepFun's own: the address (the key is sent to api.stepfun.com and nowhere else) and what a reply holds.</summary>
    private static readonly KeyedQuotaSpec StepFunSpec = new()
    {
        Id = "stepfun",
        Name = "StepFun",
        DefaultPlan = "StepFun",
        NoKeyMessage = StepFunNoKeyMessage,
        Url = () => StepFunQuota.UsageUrl,
        HealthyMs = StepFunHealthyMs,
        Parse = (body, _) => StepFunQuota.Parse(body) is { } r ? new KeyedReading(r.Limits, r.Plan, r.Extra) : null,
    };

    /// <summary>The per-account refusal history shared with replacement readers when an Other-account key changes.</summary>
    internal Dictionary<string, long>? StepFunRefusalStore { get; init; }

    private KeyedQuotaReader? _stepFunReader;
    private KeyedQuotaReader StepFunReader => LazyInitializer.EnsureInitialized(ref _stepFunReader, () => new KeyedQuotaReader(StepFunSpec, () => Http, () => StepFunKeySource(), IsStepFunEnabled, log, StepFunRefusalStore));
    private QuotaProvider? _stepfun { get => _stepFunReader?.Current; set => StepFunReader.Current = value; }

    /// <summary>StepFun is polled only while an enabled page shows its quotas. Unit tests without a config poll it.</summary>
    internal bool IsStepFunEnabled() => config is null || config.Get().ShowStepFunQuota();

    private string? _stepFunKeyPrint;

    /// <summary>One pass of the usage loop for StepFun (see <see cref="KeyedQuotaReader"/>).</summary>
    internal Task StepFunTickAsync(long nowMs, CancellationToken ct)
    {
        // A reading belongs to the key it was fetched with. Drop it before a replacement key (or no key) is tried,
        // so a failed request cannot leave the previous account's limits on the primary card.
        var key = StepFunKeySource();
        var print = key is null ? null : Fingerprint(key);
        if (!string.Equals(print, _stepFunKeyPrint, StringComparison.Ordinal))
        {
            StepFunReader.ResetForCredentialChange();
            _stepFunKeyPrint = print;
        }
        return StepFunReader.TickAsync(nowMs, ct);
    }
}
