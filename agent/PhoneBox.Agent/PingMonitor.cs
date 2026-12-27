using System.Net.NetworkInformation;

namespace PhoneBox.Agent;

public sealed record PingSnapshot(string Host, double? Ms, double? AvgMs, double LossPct);

/// <summary>
/// Measures internet latency to <see cref="PingConfig.Host"/> (1.1.1.1 by default) every 5 s; reports the 5-minute
/// average and packet loss. An empty host turns it off (no packets, no snapshot).
/// </summary>
public sealed class PingMonitor(ConfigStore? config = null) : BackgroundService
{
    internal const string DefaultHost = "1.1.1.1";
    private readonly Lock _gate = new(); // the samples, the snapshot and the host they belong to change together
    private readonly Queue<double?> _samples = new();
    private volatile PingSnapshot? _snap;
    private string? _host;

    public PingSnapshot? Snapshot()
    {
        var wanted = WantedHost();
        // nothing reads it any more: what was measured goes now, not only when the loop next looks
        if (string.IsNullOrEmpty(wanted)) { Drop(null); return null; }
        var snapshot = _snap;
        return snapshot is not null && snapshot.Host == wanted ? snapshot : null;
    }

    /// <summary>The host to ping now: none while nothing reads the ping (AgentConfig.ShowsPing). Both from one
    /// reading of the settings, so a save in between cannot pair one's readers with the other's host.</summary>
    private string? WantedHost()
    {
        if (config is null) return DefaultHost;
        var c = config.Get();
        return c.ShowsPing() ? c.Ping.Host : null;
    }

    /// <summary>A new target, or none: the average and the loss must not mix two hosts, and what nobody reads is not kept.</summary>
    private void Drop(string? host)
    {
        lock (_gate)
        {
            _host = host;
            _samples.Clear();
            _snap = null;
        }
    }

    /// <summary>For tests: what is sent in place of a real ping.</summary>
    internal Func<string, Task<double?>>? PingOverride { get; init; }

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        using var ping = new Ping();
        while (!ct.IsCancellationRequested)
        {
            var host = WantedHost();
            string? held;
            lock (_gate) held = _host;
            if (host != held) Drop(host);
            if (string.IsNullOrEmpty(host))
            {
                // looked at every second, so a widget or rule that starts reading it has a value within a few seconds
                await Task.Delay(1000, ct);
                continue;
            }
            Sample(await (PingOverride?.Invoke(host) ?? PingOnce(ping, host)), host);
            // 5 s to the next ping, but the readers are looked at every second: a reader removed meanwhile drops the
            // samples at once, even when it comes back before the next ping
            for (var i = 0; i < 5 && WantedHost() == host; i++) await Task.Delay(1000, ct);
        }
    }

    private static async Task<double?> PingOnce(Ping ping, string host)
    {
        try
        {
            var r = await ping.SendPingAsync(host, 2000);
            return r.Status == IPStatus.Success ? r.RoundtripTime : null;
        }
        catch { return null; }
    }

    internal void Sample(double? ms, string host)
    {
        lock (_gate)
        {
            _samples.Enqueue(ms);
            while (_samples.Count > 60) _samples.Dequeue();
            var ok = _samples.Where(s => s is not null).Select(s => s!.Value).ToList();
            _snap = new PingSnapshot(host, ms, ok.Count > 0 ? Math.Round(ok.Average(), 1) : null,
                Math.Round(100.0 * (_samples.Count - ok.Count) / _samples.Count, 1));
        }
    }
}
