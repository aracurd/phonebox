using PhoneBox.Agent;
using Xunit;

public sealed class StreamTimelineTests
{
    private const string Src = "Chrome._crx_app";

    // A session timeline as Apple Music in Chrome reports it (measured): the position is a clock that keeps counting
    // across tracks; the length is that clock as of the last update plus about 281 s, and is updated every ten seconds.
    private static (long Pos, long Dur) Poll(StreamTimeline t, string track, long sessionMs, long clock0 = 2_000_000)
    {
        var pos = clock0 + sessionMs;
        var dur = clock0 + sessionMs / 10_000 * 10_000 + 281_000;
        return t.Apply(Src, (track, null), pos, dur, true);
    }

    [Fact]
    public void ANormalTimelineIsPassedThrough()
    {
        var t = new StreamTimeline();
        for (var s = 0; s <= 400; s++)
            Assert.Equal((s * 1000L, 200_000L), t.Apply(Src, ("a|b|c", null), s * 1000L, 200_000, true));
        Assert.Equal(0, t.Base);
    }

    [Fact]
    public void ASessionTimelineIsReportedFromTheStartOfTheTrack()
    {
        var t = new StreamTimeline();
        (long Pos, long Dur) last = default;
        for (var s = 0; s <= 100_000; s += 1000) last = Poll(t, "begged", s);
        Assert.Equal((100_000L, 0L), last);
        Assert.Equal(2_000_000, t.Base);
    }

    [Fact]
    public void TheNextTrackStartsFromZeroAgain()
    {
        var t = new StreamTimeline();
        for (var s = 0; s < 194_000; s += 1000) Poll(t, "less", s);
        Assert.Equal((0L, 0L), Poll(t, "expectations", 194_000));
        Assert.Equal((12_000L, 0L), Poll(t, "expectations", 206_000));
        Assert.Equal(2_194_000, t.Base);
    }

    [Fact]
    public void ATimelineThatStopsUpdatingForAWhileStaysASessionTimeline()
    {
        var t = new StreamTimeline();
        for (var s = 0; s <= 60_000; s += 1000) Poll(t, "a", s);
        // the player sends no update for 95 s: the position goes on, the length stands still
        var frozen = 2_000_000 + 60_000 / 10_000 * 10_000 + 281_000;
        (long Pos, long Dur) last = default;
        for (var s = 61_000; s <= 155_000; s += 1000)
            last = t.Apply(Src, ("a", null), 2_000_000 + s, frozen, true);
        Assert.Equal((155_000L, 0L), last);
    }

    [Fact]
    public void BeforeItIsRecognisedTheValuesAreTheirOwn()
    {
        var t = new StreamTimeline();
        var first = Poll(t, "a", 0);
        Assert.Equal((2_000_000L, 2_281_000L), first);
        Assert.Equal((2_010_000L, 2_291_000L), Poll(t, "a", 10_000));
    }

    [Fact]
    public void APausedTrackIsNotJudged()
    {
        var t = new StreamTimeline();
        for (var s = 0; s <= 100_000; s += 1000)
            Assert.Equal((2_000_000L, 2_281_000L), t.Apply(Src, ("a", null), 2_000_000, 2_281_000, false));
        Assert.Equal(0, t.Base);
    }

    [Fact]
    public void ASeekBackKeepsATrackOnItsOwnTimeline()
    {
        var t = new StreamTimeline();
        for (var s = 0; s <= 100_000; s += 1000) t.Apply(Src, ("a", null), s, 200_000, true);
        Assert.Equal((20_000L, 200_000L), t.Apply(Src, ("a", null), 20_000, 200_000, true));
        Assert.Equal(0, t.Base);
    }

    [Fact]
    public void ThePositionIsKnownOnceATracksStartWasSeen()
    {
        var t = new StreamTimeline();
        for (var s = 0; s <= 100_000; s += 1000) Poll(t, "begged", s);
        Assert.False(t.PositionKnown); // it was playing already: nobody knows since when
        Poll(t, "less", 101_000);
        Assert.True(t.PositionKnown);
    }

    [Fact]
    public void ANormalTimelineNeedsNoWordOnItsPosition()
    {
        var t = new StreamTimeline();
        for (var s = 0; s <= 100_000; s += 1000) t.Apply(Src, ("a", null), s, 200_000, true);
        for (var s = 0; s <= 100_000; s += 1000) t.Apply(Src, ("b", null), s, 180_000, true);
        Assert.False(t.PositionKnown);
    }

    [Fact]
    public void AnotherPageOfTheSameBrowserHasItsOwnTimeline()
    {
        var t = new StreamTimeline();
        for (var s = 0; s <= 100_000; s += 1000) Poll(t, "a", s);
        Assert.NotEqual(0, t.Base);
        Assert.Equal((3_000L, 240_000L), t.Apply(Src, ("a video", null), 3_000, 240_000, true));
        Assert.Equal(0, t.Base);
    }

    [Fact]
    public void APauseInASessionKeepsTheTracksPosition()
    {
        var t = new StreamTimeline();
        for (var s = 0; s <= 60_000; s += 1000) Poll(t, "a", s);
        for (var s = 0; s <= 300_000; s += 1000)
            Assert.Equal((60_000L, 0L), t.Apply(Src, ("a", null), 2_060_000, 2_341_000, false));
        Assert.Equal((61_000L, 0L), Poll(t, "a", 61_000));
    }

    [Fact]
    public void AVideoThatIsFollowedByALiveStreamIsNoticed()
    {
        var t = new StreamTimeline();
        for (var s = 0; s <= 100_000; s += 1000)
            Assert.Equal((s, 200_000L), t.Apply(Src, ("video", null), s, 200_000, true));
        (long Pos, long Dur) last = default;
        for (var s = 0; s <= 60_000; s += 1000) last = Poll(t, "live", s);
        Assert.Equal((60_000L, 0L), last);
    }

    [Fact]
    public void EveryPlayerHasItsOwnTimeline()
    {
        var all = new StreamTimelines();
        StreamTimelines.Reading music = default, video = default;
        for (var s = 0; s <= 100_000; s += 1000)
        {
            music = all.Read(Src, s < 50_000 ? "a" : "b", "x", 2_000_000 + s, 2_281_000 + s / 10_000 * 10_000, true, s);
            if (s == 49_000) Assert.Equal(new(0, 0, false), music); // nobody saw where "a" began
            video = all.Read("Other", "v", "y", s, 200_000, true, s);
        }
        Assert.Equal(new(50_000, 0, true), music);
        Assert.Equal(new(100_000, 200_000, false), video);
        Assert.Equal(2_050_000, all.StartOf(Src));
        Assert.Equal(0, all.StartOf("Other"));
        Assert.Equal(0, all.StartOf("never seen"));
    }

    [Fact]
    public void ATrackThatBeganWhileNobodyLookedHasNoKnownStart()
    {
        var all = new StreamTimelines();
        StreamTimelines.Reading Look(string title, long s) =>
            all.Read(Src, title, "x", 2_000_000 + s, 2_281_000 + s / 10_000 * 10_000, true, s);
        for (var s = 0; s <= 60_000; s += 1000) Look("a", s);
        Assert.Equal(new(0, 0, false), Look("b", 200_000)); // not looked at for 140 s: "b" can be anywhere
        Assert.Equal(new(0, 0, false), Look("b", 201_000));
        Assert.Equal(new(0, 0, true), Look("c", 202_000));
        Assert.Equal(new(5_000, 0, true), Look("c", 207_000));
    }

    [Fact]
    public void AVideoFoundAfterAGapIsNotTheSession()
    {
        var all = new StreamTimelines();
        for (var s = 0; s <= 60_000; s += 1000) all.Read(Src, "a", "x", 2_000_000 + s, 2_281_000 + s / 10_000 * 10_000, true, s);
        Assert.Equal(new(3_000, 120_000, false), all.Read(Src, "video", "y", 3_000, 120_000, true, 80_000));
    }

    [Fact]
    public void ASongThatWasPausedBehindAVideoHasNoKnownStart()
    {
        var t = new StreamTimeline();
        for (var s = 0; s <= 40_000; s += 1000) t.Apply(Src, ("video", null), s, 200_000, true);
        for (var s = 0; s <= 60_000; s += 1000) Poll(t, "song", s); // its clock is far from the video's
        Assert.NotEqual(0, t.Base);
        Assert.False(t.PositionKnown);
    }

    [Fact]
    public void AVideoJustBehindTheClockIsNotTheSession()
    {
        var t = new StreamTimeline();
        for (var s = 0; s <= 59_000; s += 1000) Poll(t, "a", s, clock0: 100_000);
        Assert.Equal((120_000L, 240_000L), t.Apply(Src, ("video", null), 120_000, 240_000, true));
    }

    [Fact]
    public void TitleAndArtistAreComparedOneByOne()
    {
        var t = new StreamTimeline();
        for (var s = 0; s <= 60_000; s += 1000) Poll(t, "a", s);
        t.Apply(Src, ("A|B", "C"), 2_061_000, 2_341_000, true);
        Assert.Equal((0L, 0L), t.Apply(Src, ("A", "B|C"), 2_070_000, 2_351_000, true));
    }

    [Fact]
    public void AChangeOfPlayerStartsOver()
    {
        var t = new StreamTimeline();
        for (var s = 0; s <= 100_000; s += 1000) Poll(t, "a", s);
        Assert.NotEqual(0, t.Base);
        Assert.Equal((5_000L, 200_000L), t.Apply("Other", ("x", null), 5_000, 200_000, true));
        Assert.Equal(0, t.Base);
    }
}
