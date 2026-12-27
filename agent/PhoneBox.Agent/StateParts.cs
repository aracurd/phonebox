using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;

namespace PhoneBox.Agent;

/// <summary>
/// The parts of the phone's state that call into Windows, a sound server or a lock another thread holds (the volume, the
/// mixer, the shortcut keys' lit state...), read so that one that never returns cannot stop the state (#2139). A part
/// read by a build that has been inside it for longer than <see cref="StuckMs"/> is left out of every later build (its
/// field is null, as when it has nothing to say) until that read returns: the rest of the panel stays live, and a second
/// thread does not queue up behind the first on the same lock. The first build that finds it stuck says so in the log,
/// with the part's name, so the next report shows what hung; its return is logged too.
/// </summary>
internal static class StateParts
{
    /// <summary>How long a part may take before later builds leave it out. Each one normally answers in milliseconds.</summary>
    internal const long StuckMs = 5000;
    private static long Now() => Environment.TickCount64;
    internal static ILogger? Log;

    private sealed class OpenRead(string part, long since)
    {
        public readonly string Part = part;
        public readonly long Since = since;
        public int State; // 0 reading, 1 reported stuck by a later build, 2 returned: each moves only forward, once
    }

    private static readonly ConcurrentDictionary<OpenRead, byte> Open = new();

    /// <summary>The part's value, or default when an earlier read of the same part is stuck.</summary>
    public static T? Read<T>(string part, Func<T?> read) => Read(part, read, StuckMs);

    /// <summary><see cref="Read{T}(string, Func{T})"/> with its own limit and clock, for tests.</summary>
    internal static T? Read<T>(string part, Func<T?> read, long stuckMs, Func<long>? clock = null)
    {
        var now = clock ?? Now;
        if (StuckRead(part, stuckMs, now()) is { } stuck)
        {
            // reported once, and only while it is still reading: one that returned meanwhile is not called stuck
            if (Interlocked.CompareExchange(ref stuck.State, 1, 0) == 0)
                Log?.LogWarning("state: the {Part} read has not returned for {Seconds} s; the phone's state goes on without it until it does",
                    part, (now() - stuck.Since) / 1000);
            return default;
        }
        var mine = new OpenRead(part, now());
        Open[mine] = 0;
        try { return read(); }
        finally
        {
            Open.TryRemove(mine, out _);
            if (Interlocked.Exchange(ref mine.State, 2) == 1) // its stuck warning went out: so does its return
                Log?.LogWarning("state: the {Part} read returned after {Seconds} s", part, (now() - mine.Since) / 1000);
        }
    }

    private static OpenRead? StuckRead(string part, long stuckMs, long now)
    {
        foreach (var r in Open.Keys)
            if (r.Part == part && now - r.Since >= stuckMs) return r;
        return null;
    }

    /// <summary>For tests: the parts being read right now.</summary>
    internal static IReadOnlyList<string> Reading() => [.. Open.Keys.Select(r => r.Part)];
}
