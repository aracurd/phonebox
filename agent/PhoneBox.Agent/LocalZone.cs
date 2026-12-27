namespace PhoneBox.Agent;

/// <summary>This computer's time zone as it is now: .NET keeps the one from the start until it is told to look again.</summary>
internal static class LocalZone
{
    private const long LookAgainMs = 60_000;
    private const int LookAheadDays = 366;

    /// <summary>Minutes ahead of UTC now, daylight saving time included, and the next moment that changes (null: not within a year).</summary>
    internal sealed record Offset(int Minutes, Change? Next);
    /// <summary>From <paramref name="At"/> (unix ms) on, the clock is <paramref name="Min"/> minutes ahead of UTC.</summary>
    internal sealed record Change(long At, int Min);

    private static (long Looked, Offset Value)? _last;
    private static readonly Lock Gate = new();

    internal static Offset Now()
    {
        lock (Gate)
        {
            var now = Environment.TickCount64;
            if (_last is { } l && now - l.Looked < LookAgainMs) return l.Value;
            TimeZoneInfo.ClearCachedData();
            var value = At(TimeZoneInfo.Local, DateTimeOffset.UtcNow);
            _last = (now, value);
            return value;
        }
    }

    // asked of the zone day by day, not read from its rules: those look different on each system
    internal static Offset At(TimeZoneInfo zone, DateTimeOffset now)
    {
        int Min(DateTimeOffset t) => (int)Math.Round(zone.GetUtcOffset(t).TotalMinutes);
        now = DateTimeOffset.FromUnixTimeSeconds(now.ToUnixTimeSeconds());
        var current = Min(now);
        for (var day = 1; day <= LookAheadDays; day++)
        {
            if (Min(now.AddDays(day)) == current) continue;
            long before = now.AddDays(day - 1).ToUnixTimeSeconds(), after = now.AddDays(day).ToUnixTimeSeconds();
            while (after - before > 1)
            {
                var middle = before + (after - before) / 2;
                if (Min(DateTimeOffset.FromUnixTimeSeconds(middle)) == current) before = middle; else after = middle;
            }
            return new(current, new(after * 1000, Min(DateTimeOffset.FromUnixTimeSeconds(after))));
        }
        return new(current, null);
    }
}
