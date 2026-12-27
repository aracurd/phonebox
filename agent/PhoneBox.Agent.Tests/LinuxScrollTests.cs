using PhoneBox.Agent;
using Xunit;
using static PhoneBox.Agent.LinuxGestures;

namespace PhoneBox.Agent.Tests;

/// <summary>Two-finger scrolling on Linux's virtual touchpad (#2313): the events for each scroll, tested without a device.</summary>
public class LinuxScrollTests
{
    private sealed class Pad
    {
        public readonly ScrollFingers Fingers = new();
        public readonly List<Input[]> Written = [];
        private int _id = 1;
        public int Ids() { var id = _id; _id += 2; return id; }
        public List<Input[]> Scroll(double dx, double dy) { var f = Fingers.Move(dx, dy, Ids); Written.AddRange(f); return f; }
    }

    private static bool Has(Input[] frame, ushort type, ushort code, int value) => frame.Any(e => e.Type == type && e.Code == code && e.Value == value);
    private static bool PutsDown(Input[] f) => Has(f, EV_KEY, BTN_TOUCH, 1) && Has(f, EV_KEY, BTN_TOOL_DOUBLETAP, 1);
    private static bool Lifts(Input[] f) => Has(f, EV_KEY, BTN_TOUCH, 0) && f.Count(e => e.Code == ABS_MT_TRACKING_ID && e.Value == -1) == 2;

    [Fact]
    public void TheFirstScrollPutsTwoFingersDownAndMovesThem()
    {
        var pad = new Pad();
        var frames = pad.Scroll(0, -120);
        Assert.Equal(2, frames.Count);
        Assert.True(PutsDown(frames[0]));
        Assert.Equal(2, frames[0].Count(e => e.Code == ABS_MT_TRACKING_ID && e.Value > 0));
        Assert.All(frames, f => Assert.Equal(new Input(EV_SYN, SYN_REPORT, 0), f[^1]));
        Assert.False(PutsDown(frames[1]));
        Assert.True(pad.Fingers.Down);
    }

    [Theory]
    [InlineData(0, 120, 0, -1)]   // scroll up: fingers move up the pad, as on a touchpad without natural scrolling
    [InlineData(0, -120, 0, 1)]   // scroll down: down
    [InlineData(120, 0, 1, 0)]    // right: right
    [InlineData(-120, 0, -1, 0)]  // left: left
    public void FingersMoveTheWayTheScrollGoes(int dx, int dy, int signX, int signY)
    {
        var pad = new Pad();
        pad.Scroll(0, 0);
        var (x, y) = (pad.Fingers.X, pad.Fingers.Y);
        pad.Scroll(dx, dy);
        Assert.Equal(signX, Math.Sign(pad.Fingers.X - x));
        Assert.Equal(signY, Math.Sign(pad.Fingers.Y - y));
        Assert.Equal((int)Math.Truncate(Math.Abs(dx + dy) * ScrollFingers.PadPerDelta), Math.Abs(pad.Fingers.X - x) + Math.Abs(pad.Fingers.Y - y));
    }

    [Fact]
    public void ATouchWithNoAmountOnlyPutsTheFingersDown()
    {
        var pad = new Pad();
        var frames = pad.Scroll(0, 0);
        Assert.Single(frames);
        Assert.True(PutsDown(frames[0]));
        Assert.Empty(pad.Scroll(0, 0)); // already down: nothing to write
    }

    [Fact]
    public void SmallAmountsAddUpInsteadOfBeingLost()
    {
        var pad = new Pad();
        pad.Scroll(0, 0);
        var y = pad.Fingers.Y;
        for (var i = 0; i < 10; i++) pad.Scroll(0, -0.5);
        Assert.Equal(y + (int)Math.Truncate(10 * 0.5 * ScrollFingers.PadPerDelta), pad.Fingers.Y);
    }

    [Fact]
    public void ALongScrollStartsAgainBeforeTheEdgeAndStaysOnThePad()
    {
        var pad = new Pad();
        var replaced = 0;
        for (var i = 0; i < 400; i++)
        {
            var frames = pad.Scroll(0, -120);
            if (frames.Any(Lifts)) { replaced++; Assert.True(PutsDown(frames[frames.FindIndex(Lifts) + 1])); }
            Assert.InRange(pad.Fingers.Y, ScrollFingers.Margin, Height - ScrollFingers.Margin);
            Assert.InRange(pad.Fingers.X - Spacing / 2, ScrollFingers.Margin, Width - ScrollFingers.Margin);
        }
        Assert.True(replaced > 0);
        // each stroke covers most of the pad, so starting again is seldom
        Assert.True(400 * 120 * ScrollFingers.PadPerDelta / (replaced + 1) > Height / 2);
    }

    [Fact]
    public void EveryLandingCountsAnEdgeRestartToo()
    {
        var pad = new Pad();
        pad.Scroll(0, -120);
        Assert.Equal(1, pad.Fingers.Landings);
        var restarted = false;
        for (var i = 0; i < 200 && !restarted; i++) restarted = pad.Scroll(0, -120).Any(Lifts);
        Assert.True(restarted);
        Assert.Equal(2, pad.Fingers.Landings); // the agent starts the shortest touch again from here
    }

    [Fact]
    public void FingersGoDownWithRoomAheadOfThem()
    {
        var down = new Pad(); down.Scroll(0, -120);
        var up = new Pad(); up.Scroll(0, 120);
        Assert.True(down.Fingers.Y < Height / 2);
        Assert.True(up.Fingers.Y > Height / 2);
    }

    [Fact]
    public void AHugeAmountIsCappedToOneStep()
    {
        var pad = new Pad();
        pad.Scroll(0, 0);
        var y = pad.Fingers.Y;
        pad.Scroll(0, -100_000);
        Assert.True(pad.Fingers.Y - y <= ScrollFingers.MaxStep);
        Assert.InRange(pad.Fingers.Y, ScrollFingers.Margin, Height - ScrollFingers.Margin);
    }

    [Fact]
    public void UpLiftsOnceAndForgetIsSilent()
    {
        var pad = new Pad();
        Assert.Null(pad.Fingers.Up());
        pad.Scroll(0, -120);
        var lift = pad.Fingers.Up();
        Assert.NotNull(lift);
        Assert.True(Lifts(lift!));
        Assert.Null(pad.Fingers.Up());
        pad.Scroll(0, -120);
        pad.Fingers.Forget();
        Assert.False(pad.Fingers.Down);
        Assert.True(PutsDown(pad.Scroll(0, -120)[0]));
    }

    [Fact]
    public void EachTouchGetsNewTrackingIds()
    {
        var pad = new Pad();
        pad.Scroll(0, -120);
        pad.Fingers.Up();
        pad.Scroll(0, -120);
        var ids = pad.Written.SelectMany(f => f).Where(e => e.Code == ABS_MT_TRACKING_ID && e.Value > 0).Select(e => e.Value).ToList();
        Assert.Equal(4, ids.Count);
        Assert.Equal(ids.Count, ids.Distinct().Count());
    }

    [Fact]
    public void ThePauseAndTheShortestTouchKeepATapAway()
    {
        Assert.True(ScrollMinDownMs > 180); // libinput's tap timeout
        Assert.True(ScrollPauseMs >= 100 && ScrollPauseMs < ScrollMinDownMs);
    }
}

[Collection("Mouse sink")] // shares KeySender.TestMouseSink with TrackpadTests
public class FingerScrollRoutingTests
{
    [Fact]
    public void AFingerScrollGoesToTheTouchpadAndAWheelScrollDoesNot()
    {
        var calls = new List<KeySender.MouseCall>();
        KeySender.TestMouseSink = calls.Add;
        try
        {
            TrackpadHandler.Execute(new TrackpadPayload("fingerscroll", null, 10, -240, -240), null);
            TrackpadHandler.Execute(new TrackpadPayload("fingerscroll", null, 0, 0, 0), null); // two fingers landed
            TrackpadHandler.Execute(new TrackpadPayload("fingerscroll", null, 5000, double.NaN, null), null); // capped, NaN dropped
            TrackpadHandler.Execute(new TrackpadPayload("scroll", null, null, -240, -240), null); // an older panel
        }
        finally { KeySender.TestMouseSink = null; }
        Assert.Equal(new KeySender.MouseCall("fingerScroll", 10, -240, 0), calls[0]);
        Assert.Equal(new KeySender.MouseCall("fingerScroll", 0, 0, 0), calls[1]);
        Assert.Equal(new KeySender.MouseCall("fingerScroll", 1000, 0, 0), calls[2]);
        Assert.Equal(new KeySender.MouseCall("scroll", 0, 0, -240), calls[3]);
        Assert.Equal(4, calls.Count);
    }
}
