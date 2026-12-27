namespace PhoneBox.Agent;

public sealed partial class QuotaMonitor
{
    /// <summary>
    /// Where the NaN Builders API key comes from: the key saved in Settings, else NAN_API_KEY. Tests give a key of their
    /// own instead of the settings and the environment.
    /// </summary>
    internal Func<string?> NanKeySource { get; init; } = () => NanQuota.PickKey(config?.Get().Nan.ApiKey, NanQuota.ReadKey);

    /// <summary>NaN Builders' interval. The usage endpoint is asked every 3 minutes at most.</summary>
    internal const long NanHealthyMs = 180_000;
    internal const int NanOfflineRetries = KeyedQuotaReader.OfflineRetries;
    internal const string NanNoKeyMessage = "Add a NaN Builders API key in Settings › AI quotas & CodexBar, or set NAN_API_KEY";

    /// <summary>What NaN Builders' own: the address (the key is sent to api.nan.builders and nowhere else) and what a reply holds.</summary>
    private static readonly KeyedQuotaSpec NanSpec = new()
    {
        Id = "nan",
        Name = "NaN Builders",
        DefaultPlan = "NaN Builders",
        NoKeyMessage = NanNoKeyMessage,
        Url = () => NanQuota.UsageUrl,
        HealthyMs = NanHealthyMs,
        Parse = (body, _) => NanQuota.Parse(body) is { } r ? new KeyedReading(r.Limits, r.Plan, r.Extra) : null,
    };

    /// <summary>The per-account refusal history shared with replacement readers when an Other-account key changes.</summary>
    internal Dictionary<string, long>? NanRefusalStore { get; init; }

    private KeyedQuotaReader? _nanReader;
    private KeyedQuotaReader NanReader => LazyInitializer.EnsureInitialized(ref _nanReader, () => new KeyedQuotaReader(NanSpec, () => Http, () => NanKeySource(), IsNanEnabled, log, NanRefusalStore));
    private QuotaProvider? _nan { get => _nanReader?.Current; set => NanReader.Current = value; }

    /// <summary>NaN Builders is polled only while an enabled page shows its quotas. Unit tests without a config poll it.</summary>
    internal bool IsNanEnabled() => config is null || config.Get().ShowNanQuota();

    private string? _nanKeyPrint;

    /// <summary>One pass of the usage loop for NaN Builders (see <see cref="KeyedQuotaReader"/>).</summary>
    internal Task NanTickAsync(long nowMs, CancellationToken ct)
    {
        // A reading belongs to the key it was fetched with. Drop it before a replacement key (or no key) is tried,
        // so a failed request cannot leave the previous account's limits on the primary card.
        var key = NanKeySource();
        var print = key is null ? null : Fingerprint(key);
        if (!string.Equals(print, _nanKeyPrint, StringComparison.Ordinal))
        {
            NanReader.ResetForCredentialChange();
            _nanKeyPrint = print;
        }
        return NanReader.TickAsync(nowMs, ct);
    }
}
