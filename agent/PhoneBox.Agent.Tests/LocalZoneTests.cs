using PhoneBox.Agent;
using Xunit;

namespace PhoneBox.Agent.Tests;

public class LocalZoneTests
{
    private static readonly TimeZoneInfo Zone = TimeZoneInfo.CreateCustomTimeZone("test", TimeSpan.FromMinutes(-210), "test", "test", "test summer",
        [TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(DateTime.MinValue.Date, DateTime.MaxValue.Date, TimeSpan.FromHours(1),
            TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1, 2, 0, 0), 4, 1),
            TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1, 2, 0, 0), 10, 1))]);

    private static DateTimeOffset At(string at) => DateTimeOffset.Parse(at, System.Globalization.CultureInfo.InvariantCulture);

    [Theory]
    [InlineData("2026-01-15T12:00:00Z", -210, "2026-04-01T05:30:00Z", -150)] // half hours count; 02:00 at -3:30
    [InlineData("2026-07-15T12:00:00Z", -150, "2026-10-01T04:30:00Z", -210)] // and so does summer time; 02:00 at -2:30
    [InlineData("2026-04-01T05:29:59Z", -210, "2026-04-01T05:30:00Z", -150)]
    [InlineData("2026-04-01T05:30:00Z", -150, "2026-10-01T04:30:00Z", -210)]
    public void TheOffsetNowAndTheNextChange(string now, int minutes, string next, int then) =>
        Assert.Equal(new LocalZone.Offset(minutes, new(At(next).ToUnixTimeMilliseconds(), then)), LocalZone.At(Zone, At(now)));

    [Fact]
    public void AZoneThatNeverChangesHasNoNextOne() =>
        Assert.Equal(new LocalZone.Offset(0, null), LocalZone.At(TimeZoneInfo.Utc, At("2026-01-15T12:00:00Z")));

    [Fact]
    public void ThisComputersOffsetIsAPlausibleOne() => Assert.InRange(LocalZone.Now().Minutes, -14 * 60, 14 * 60);
}
