using System.Runtime.InteropServices;
using PhoneBox.Agent;
using Xunit;
using static PhoneBox.Agent.LinuxGestures;

namespace PhoneBox.Agent.Tests;

/// <summary>The Trackpad's gestures on Linux (#2286): the events played on the virtual touchpad, tested without a device.</summary>
public class LinuxGestureTests
{
    public static TheoryData<string> Names => new() { "swipe3up", "swipe3down", "swipe3left", "swipe3right", "swipe4up", "swipe4down", "swipe4left", "swipe4right", "spread", "pinch" };

    private static List<(int X, int Y)[]> Fingers(Plan plan)
    {
        // where each finger is after each frame, read back from the events as the kernel would
        var slot = 0;
        var at = new (int X, int Y)[plan.Fingers];
        var frames = new List<(int X, int Y)[]>();
        foreach (var frame in plan.Frames)
        {
            foreach (var e in frame.Events)
            {
                if (e.Type != EV_ABS) continue;
                if (e.Code == ABS_MT_SLOT) slot = e.Value;
                else if (e.Code == ABS_MT_POSITION_X) at[slot].X = e.Value;
                else if (e.Code == ABS_MT_POSITION_Y) at[slot].Y = e.Value;
            }
            frames.Add([.. at]);
        }
        return frames;
    }

    [Theory]
    [InlineData("nonsense")]
    [InlineData("swipe2up")]
    [InlineData("swipe5left")]
    [InlineData("")]
    public void AnythingButAGestureHasNoEvents(string type) => Assert.Null(Gesture(type));

    [Theory]
    [MemberData(nameof(Names))]
    public void EveryFrameIsOneReportAndStaysOnThePad(string type)
    {
        var plan = Gesture(type)!;
        Assert.Equal(Steps + 1, plan.Frames.Length);
        foreach (var frame in plan.Frames)
        {
            Assert.Equal(new Input(EV_SYN, SYN_REPORT, 0), frame.Events[^1]);
            Assert.Single(frame.Events, e => e.Type == EV_SYN);
        }
        foreach (var fingers in Fingers(plan))
            Assert.All(fingers, f => Assert.True(f.X is >= 0 and <= Width && f.Y is >= 0 and <= Height, $"{type}: {f} is off the pad"));
    }

    [Theory]
    [InlineData("swipe3up", 3, BTN_TOOL_TRIPLETAP)]
    [InlineData("swipe4left", 4, BTN_TOOL_QUADTAP)]
    [InlineData("spread", 4, BTN_TOOL_QUADTAP)]
    public void TheFingersGoDownTogetherWithTheirOwnTrackingIds(string type, int fingers, ushort tool)
    {
        var plan = Gesture(type, firstTrackingId: 40)!;
        Assert.Equal(fingers, plan.Fingers);
        var first = plan.Frames[0].Events;
        Assert.Equal(Enumerable.Range(40, fingers), first.Where(e => e.Code == ABS_MT_TRACKING_ID).Select(e => e.Value));
        Assert.Contains(new Input(EV_KEY, BTN_TOUCH, 1), first);
        Assert.Contains(new Input(EV_KEY, tool, 1), first);
        // later frames only move them
        Assert.All(plan.Frames.Skip(1), f => Assert.DoesNotContain(f.Events, e => e.Code == ABS_MT_TRACKING_ID || e.Type == EV_KEY));
    }

    [Theory]
    [InlineData("swipe3up", 0, -1)]
    [InlineData("swipe4down", 0, 1)]
    [InlineData("swipe3left", -1, 0)]
    [InlineData("swipe4right", 1, 0)]
    public void ASwipeMovesEveryFingerTheWayThePhoneSaid(string type, int dx, int dy)
    {
        var frames = Fingers(Gesture(type)!);
        for (var i = 0; i < frames[0].Length; i++)
        {
            var (start, end) = (frames[0][i], frames[^1][i]);
            Assert.Equal(dx, Math.Sign(end.X - start.X));
            Assert.Equal(dy, Math.Sign(end.Y - start.Y));
            // far enough to be a swipe: over 30 mm
            Assert.True(Math.Abs(end.X - start.X) + Math.Abs(end.Y - start.Y) > 30 * Resolution);
        }
    }

    [Theory]
    [InlineData("spread", 1)]
    [InlineData("pinch", -1)]
    public void SpreadAndPinchMoveTheFingersApartOrTogether(string type, int grows)
    {
        static double Size((int X, int Y)[] f) => f.Sum(p => Math.Sqrt(Math.Pow(p.X - Width / 2, 2) + Math.Pow(p.Y - Height / 2, 2)));
        var frames = Fingers(Gesture(type)!);
        Assert.Equal(grows, Math.Sign(Size(frames[^1]) - Size(frames[0])));
    }

    [Theory]
    [InlineData(3, BTN_TOOL_TRIPLETAP)]
    [InlineData(4, BTN_TOOL_QUADTAP)]
    public void LiftingTakesEveryFingerOff(int fingers, ushort tool)
    {
        var lift = Lift(fingers);
        Assert.Equal(Enumerable.Range(0, fingers), lift.Where(e => e.Code == ABS_MT_SLOT).Select(e => e.Value));
        Assert.Equal(fingers, lift.Count(e => e == new Input(EV_ABS, ABS_MT_TRACKING_ID, -1)));
        Assert.Contains(new Input(EV_KEY, BTN_TOUCH, 0), lift);
        Assert.Contains(new Input(EV_KEY, tool, 0), lift);
        Assert.Equal(new Input(EV_SYN, SYN_REPORT, 0), lift[^1]);
    }

    [Fact]
    public void AWholeGestureIsPlayedThenLifted()
    {
        var plan = Gesture("swipe4right")!;
        var written = new List<Input[]>();
        var paused = 0;
        Assert.True(Play(plan, e => { written.Add(e); return true; }, ms => paused += ms, () => false));
        Assert.Equal(plan.Frames.Select(f => f.Events).Append(plan.Lift), written);
        Assert.Equal(plan.Frames.Sum(f => f.PauseMs), paused);
    }

    [Fact]
    public void AGestureCutShortStillLiftsItsFingers()
    {
        // the Trackpad closed (or the agent stops) after three frames
        var plan = Gesture("swipe3up")!;
        var written = new List<Input[]>();
        Assert.False(Play(plan, e => { written.Add(e); return true; }, _ => { }, () => written.Count >= 3));
        Assert.Equal(4, written.Count);
        Assert.Same(plan.Lift, written[^1]);
    }

    [Fact]
    public void AFailedWriteStillTriesToLiftTheFingers()
    {
        var plan = Gesture("spread")!;
        var written = new List<Input[]>();
        Assert.False(Play(plan, e => { written.Add(e); return written.Count < 5; }, _ => { }, () => false));
        Assert.Same(plan.Lift, written[^1]);
    }

    [Fact]
    public void ALiftThatFailsIsReportedSoTheDeviceCanGo()
    {
        // the caller removes the device then, which releases every contact the lift could not
        var plan = Gesture("swipe3up")!;
        Assert.True(Play(plan, e => !ReferenceEquals(e, plan.Lift), _ => { }, () => false, out var failed));
        Assert.True(failed);
        Assert.True(Play(plan, e => ReferenceEquals(e, plan.Lift) ? throw new IOException("gone") : true, _ => { }, () => false, out failed));
        Assert.True(failed);
        Assert.True(Play(plan, _ => true, _ => { }, () => false, out failed));
        Assert.False(failed);
        Assert.False(Play(plan, _ => true, _ => { }, () => true, out failed)); // nothing went down: nothing to lift
        Assert.False(failed);
    }

    [Fact]
    public void NothingTouchedNothingLifted()
    {
        var written = new List<Input[]>();
        Assert.False(Play(Gesture("pinch")!, e => { written.Add(e); return true; }, _ => { }, () => true));
        Assert.Empty(written);
    }

    [Fact]
    public void EventsAreWrittenAsTheKernelReadsThem()
    {
        var bytes = Encode([new Input(EV_ABS, ABS_MT_TRACKING_ID, -1), new Input(EV_SYN, SYN_REPORT, 0)]);
        var size = 2 * IntPtr.Size + 8; // struct input_event: a timeval, then type, code, value
        Assert.Equal(2 * size, bytes.Length);
        Assert.True(bytes.AsSpan(0, 2 * IntPtr.Size).ToArray().All(b => b == 0)); // the kernel stamps the time
        Assert.Equal(EV_ABS, BitConverter.ToUInt16(bytes, 2 * IntPtr.Size));
        Assert.Equal(ABS_MT_TRACKING_ID, BitConverter.ToUInt16(bytes, 2 * IntPtr.Size + 2));
        Assert.Equal(-1, BitConverter.ToInt32(bytes, 2 * IntPtr.Size + 4));
    }

    [Fact]
    public void TheDeviceSetupMatchesLinuxUinputH()
    {
        // the sizes and request numbers of <linux/uinput.h> (gcc on x86_64; the same on arm64)
        Assert.Equal(92, Marshal.SizeOf<UinputSetup>());
        Assert.Equal(28, Marshal.SizeOf<UinputAbsSetup>());
        Assert.Equal((nuint)0x405c5503, UI_DEV_SETUP);
        Assert.Equal((nuint)0x401c5504, UI_ABS_SETUP);
        Assert.Equal((nuint)0x40045564, UI_SET_EVBIT);
        Assert.Equal((nuint)0x40045565, UI_SET_KEYBIT);
        Assert.Equal((nuint)0x40045567, UI_SET_ABSBIT);
        Assert.Equal((nuint)0x4004556e, UI_SET_PROPBIT);
    }
}
