using System.Runtime.InteropServices;

namespace PhoneBox.Agent;

/// <summary>
/// The Trackpad widget's multi-finger gestures on Linux (#2286). Each one is played on a virtual multi-touch touchpad made
/// through <c>/dev/uinput</c>, so libinput sees an ordinary touchpad gesture and the desktop does what its own touchpad
/// gestures do (Hyprland's <c>gesture</c> lines, say): PhoneBox decides nothing about what a gesture means.
/// It needs write access to <c>/dev/uinput</c>, the same access ydotool's service has. PhoneBox never asks for root nor
/// changes permissions: without that access the gestures are ignored, with one line in the log.
/// Two-finger scrolling can go through the same pad (#2313): two fingers go down on the first scroll, move by each one and
/// lift after a short pause, so the desktop and the apps get touchpad scrolling (back/forward swipes, their own coasting).
/// The device exists while the Trackpad is in use: it is removed when the last Trackpad socket closes (unless a phone on USB
/// used it lately), after a minute without any Trackpad input, and when the agent stops (and by the kernel if the agent dies).
/// Everything that touches the device runs under one lock; closing the Trackpad starts a new session, and work queued in an
/// earlier one is dropped.
/// </summary>
internal static class LinuxGestures
{
    /// <summary>One input event as written to the device.</summary>
    internal readonly record struct Input(ushort Type, ushort Code, int Value);

    /// <summary>Events written together (the last one a SYN_REPORT), then a pause before the next frame.</summary>
    internal readonly record struct Frame(Input[] Events, int PauseMs);

    /// <summary>A gesture: the frames that put the fingers down and move them, and the frame that lifts them all.</summary>
    internal sealed record Plan(int Fingers, Frame[] Frames, Input[] Lift);

    // linux/input-event-codes.h
    internal const ushort EV_SYN = 0, EV_KEY = 1, EV_ABS = 3, SYN_REPORT = 0;
    internal const ushort BTN_LEFT = 0x110, BTN_TOOL_FINGER = 0x145, BTN_TOOL_QUINTTAP = 0x148, BTN_TOUCH = 0x14a,
        BTN_TOOL_DOUBLETAP = 0x14d, BTN_TOOL_TRIPLETAP = 0x14e, BTN_TOOL_QUADTAP = 0x14f;
    internal const ushort ABS_X = 0x00, ABS_Y = 0x01, ABS_MT_SLOT = 0x2f, ABS_MT_POSITION_X = 0x35, ABS_MT_POSITION_Y = 0x36,
        ABS_MT_TRACKING_ID = 0x39;
    private const int INPUT_PROP_POINTER = 0, INPUT_PROP_BUTTONPAD = 2;

    // The pad: 200 × 133 mm at 30 units per mm, about a large laptop's, so a long scroll seldom has to start again at the edge.
    // libinput needs the resolution to measure how far the fingers went.
    internal const int Width = 6000, Height = 4000, Resolution = 30, Slots = 5;
    internal const int Steps = 24, StepMs = 12, Spacing = 300; // a swipe takes about 0.3 s; fingers 10 mm apart
    private const int Travel = 1200; // 40 mm: far past what libinput and the desktops need to take it as a swipe

    /// <summary>
    /// The events of a gesture the phone names (<c>swipe3up</c>, <c>swipe4left</c>, <c>spread</c>, <c>pinch</c>), or null for
    /// any other name. Fingers move as the phone's did: "up" moves them up the pad. Spread and pinch use four fingers.
    /// </summary>
    internal static Plan? Gesture(string type, int firstTrackingId = 1)
    {
        var m = TrackpadHandler.GestureName.Match(type);
        if (!m.Success) return null;
        Func<double, (int X, int Y)[]> at; // where the fingers are, from 0 (down) to 1 (end of the gesture)
        int n;
        if (m.Groups["pinch"].Success)
        {
            n = 4;
            var spread = m.Groups["pinch"].Value == "spread";
            at = t =>
            {
                var radius = spread ? 300 + 600 * t : 900 - 600 * t;
                return Enumerable.Range(0, n).Select(i =>
                {
                    var angle = Math.PI / 4 + i * Math.PI / 2;
                    return ((int)Math.Round(Width / 2 + radius * Math.Cos(angle)), (int)Math.Round(Height / 2 + radius * Math.Sin(angle)));
                }).ToArray();
            };
        }
        else
        {
            n = m.Groups["n"].Value == "3" ? 3 : 4;
            var (dx, dy) = m.Groups["dir"].Value switch { "up" => (0, -1), "down" => (0, 1), "left" => (-1, 0), _ => (1, 0) };
            at = t => Enumerable.Range(0, n).Select(i =>
            {
                var row = (int)Math.Round((i - (n - 1) / 2.0) * Spacing); // side by side, as fingers lie on a pad
                var shift = (int)Math.Round((t - 0.5) * Travel);
                return (Width / 2 + row + dx * shift, Height / 2 + dy * shift);
            }).ToArray();
        }

        var frames = new List<Frame>();
        for (var step = 0; step <= Steps; step++)
        {
            var points = at(step / (double)Steps);
            var events = new List<Input>();
            for (var i = 0; i < n; i++)
            {
                events.Add(new(EV_ABS, ABS_MT_SLOT, i));
                if (step == 0) events.Add(new(EV_ABS, ABS_MT_TRACKING_ID, firstTrackingId + i));
                events.Add(new(EV_ABS, ABS_MT_POSITION_X, points[i].X));
                events.Add(new(EV_ABS, ABS_MT_POSITION_Y, points[i].Y));
            }
            if (step == 0)
            {
                events.Add(new(EV_KEY, BTN_TOUCH, 1));
                events.Add(new(EV_KEY, Tool(n), 1));
            }
            events.Add(new(EV_ABS, ABS_X, points[0].X)); // the single-touch position follows the first finger
            events.Add(new(EV_ABS, ABS_Y, points[0].Y));
            events.Add(new(EV_SYN, SYN_REPORT, 0));
            frames.Add(new([.. events], step == 0 ? 30 : StepMs));
        }
        return new Plan(n, [.. frames], Lift(n));
    }

    /// <summary>Every finger off the pad.</summary>
    internal static Input[] Lift(int fingers)
    {
        var events = new List<Input>();
        for (var i = 0; i < fingers; i++)
        {
            events.Add(new(EV_ABS, ABS_MT_SLOT, i));
            events.Add(new(EV_ABS, ABS_MT_TRACKING_ID, -1));
        }
        events.Add(new(EV_KEY, BTN_TOUCH, 0));
        events.Add(new(EV_KEY, Tool(fingers), 0));
        events.Add(new(EV_SYN, SYN_REPORT, 0));
        return [.. events];
    }

    /// <summary>How the kernel says how many fingers touch.</summary>
    internal static ushort Tool(int fingers) => fingers switch
    {
        1 => BTN_TOOL_FINGER, 2 => BTN_TOOL_DOUBLETAP, 3 => BTN_TOOL_TRIPLETAP, 4 => BTN_TOOL_QUADTAP, _ => BTN_TOOL_QUINTTAP,
    };

    /// <summary>
    /// Plays a gesture through <paramref name="write"/> (false: the device is gone), pausing between frames, and stops early when
    /// <paramref name="stop"/> says so. Whatever happens, once a frame was written the fingers are lifted again, so the desktop
    /// is never left with fingers down. True when the whole gesture was played.
    /// </summary>
    internal static bool Play(Plan plan, Func<Input[], bool> write, Action<int> pause, Func<bool> stop) =>
        Play(plan, write, pause, stop, out _);

    /// <param name="liftFailed">True when fingers went down and lifting them failed: the caller removes the device, which
    /// releases every contact.</param>
    internal static bool Play(Plan plan, Func<Input[], bool> write, Action<int> pause, Func<bool> stop, out bool liftFailed)
    {
        var touched = false;
        liftFailed = false;
        try
        {
            foreach (var frame in plan.Frames)
            {
                if (stop() || !write(frame.Events)) return false;
                touched = true;
                if (frame.PauseMs > 0) pause(frame.PauseMs);
            }
            return true;
        }
        finally
        {
            if (touched)
                try { liftFailed = !write(plan.Lift); }
                catch { liftFailed = true; }
        }
    }

    /// <summary>The bytes of <c>struct input_event</c>s: a zero time (the kernel stamps them), type, code and value.</summary>
    internal static byte[] Encode(Input[] events)
    {
        var time = 2 * IntPtr.Size; // struct timeval: two longs
        var size = time + 8;
        var bytes = new byte[events.Length * size];
        for (var i = 0; i < events.Length; i++)
        {
            var at = i * size + time;
            BitConverter.TryWriteBytes(bytes.AsSpan(at), events[i].Type);
            BitConverter.TryWriteBytes(bytes.AsSpan(at + 2), events[i].Code);
            BitConverter.TryWriteBytes(bytes.AsSpan(at + 4), events[i].Value);
        }
        return bytes;
    }

    /// <summary>
    /// Two fingers scrolling on the pad: what to write for each scroll the phone sends. Amounts are the phone's, in wheel
    /// terms (120 a notch; positive <paramref name="dy"/> scrolls up, positive dx right), and the fingers move as fingers on a
    /// touchpad without natural scrolling would for that: up for up. The desktop's own natural-scrolling setting then applies.
    /// Fingers go down where they have the most room in the direction they move, and near an edge they are lifted and put down
    /// again at once, so a long scroll goes on.
    /// </summary>
    internal sealed class ScrollFingers
    {
        internal const double PadPerDelta = 1.3; // a notch (120) moves the fingers about 5 mm, which scrolls about as far
        internal const int Margin = 300, MaxStep = 900;
        private double _restX, _restY;

        public bool Down { get; private set; }
        /// <summary>How many times fingers went down, an edge restart included: each landing starts the shortest touch again.</summary>
        public int Landings { get; private set; }
        public int X { get; private set; } = Width / 2;
        public int Y { get; private set; } = Height / 2;

        /// <summary>The frames for one scroll; with no amount, the fingers only go down (a touch stops the desktop's coasting).</summary>
        public List<Input[]> Move(double dx, double dy, Func<int> nextTrackingId)
        {
            var frames = new List<Input[]>();
            var mx = dx * PadPerDelta + _restX;
            var my = -dy * PadPerDelta + _restY;
            var stepX = Math.Clamp((int)Math.Truncate(mx), -MaxStep, MaxStep);
            var stepY = Math.Clamp((int)Math.Truncate(my), -MaxStep, MaxStep);
            _restX = mx - Math.Truncate(mx);
            _restY = my - Math.Truncate(my);
            if (!Down) frames.Add(PutDown(stepX, stepY, nextTrackingId()));
            if (stepX == 0 && stepY == 0) return frames;
            if (!Fits(X + stepX, Y + stepY))
            {
                frames.Add(Lift(2));
                Down = false;
                frames.Add(PutDown(stepX, stepY, nextTrackingId()));
            }
            X += stepX;
            Y += stepY;
            frames.Add(At(X, Y, null));
            return frames;
        }

        /// <summary>Lifts the fingers, if they are down.</summary>
        public Input[]? Up()
        {
            if (!Down) return null;
            Down = false;
            _restX = _restY = 0;
            return Lift(2);
        }

        /// <summary>The device went: its fingers went with it.</summary>
        public void Forget() { Down = false; _restX = _restY = 0; }

        private static bool Fits(int x, int y) =>
            x - Spacing / 2 >= Margin && x + Spacing / 2 <= Width - Margin && y >= Margin && y <= Height - Margin;

        // the far side from where the fingers are going, in each direction they move
        private Input[] PutDown(int stepX, int stepY, int trackingId)
        {
            X = Width / 2 - Math.Sign(stepX) * (Width / 2 - Margin - Spacing / 2 - MaxStep);
            Y = Height / 2 - Math.Sign(stepY) * (Height / 2 - Margin - MaxStep);
            Down = true;
            Landings++;
            return At(X, Y, trackingId);
        }

        private static Input[] At(int x, int y, int? trackingId)
        {
            var events = new List<Input>();
            for (var i = 0; i < 2; i++)
            {
                events.Add(new(EV_ABS, ABS_MT_SLOT, i));
                if (trackingId is int id) events.Add(new(EV_ABS, ABS_MT_TRACKING_ID, id + i));
                events.Add(new(EV_ABS, ABS_MT_POSITION_X, x + (i == 0 ? -Spacing / 2 : Spacing / 2)));
                events.Add(new(EV_ABS, ABS_MT_POSITION_Y, y));
            }
            if (trackingId is not null)
            {
                events.Add(new(EV_KEY, BTN_TOUCH, 1));
                events.Add(new(EV_KEY, BTN_TOOL_DOUBLETAP, 1));
            }
            events.Add(new(EV_ABS, ABS_X, x - Spacing / 2));
            events.Add(new(EV_ABS, ABS_Y, y));
            events.Add(new(EV_SYN, SYN_REPORT, 0));
            return [.. events];
        }
    }

    internal const string NoAccess =
        "Trackpad gestures are ignored: they need write access to /dev/uinput, as ydotool has (see docs/SETUP.md)";

    private static readonly object Gate = new();
    private static int _fd = -1;
    private static long _createdAt, _lastUsedAt, _lastRequestAt, _checkedAt, _failedAt;
    private static bool _canOpen, _reported;
    private static string _failure = NoAccess;
    private static int _nextTrackingId = 1, _session, _queued, _creating;
    private static volatile bool _stopping;
    private static Timer? _idle;
    private const int ReadyMs = 500, IdleMs = 60_000, RetryMs = 30_000, MaxQueued = 2;
    private static readonly ScrollFingers Scrolling = new();
    private static long _scrollDownAt, _lastScrollAt;
    private static Timer? _scrollLift;
    private const int ScrollChunk = 600;     // wheel units per step, under MaxStep / PadPerDelta, so a large amount is not cut
    private const int ScrollWaitMs = 1500;   // how long a scroll waits for a pad being made before it becomes wheel steps
    // lifted after this long without a scroll (the scroll stop), and never sooner than this after going down, so even the
    // shortest scroll is no two-finger tap (libinput's tap ends at 180 ms)
    internal const int ScrollPauseMs = 150, ScrollMinDownMs = 250;

    /// <summary>
    /// Whether gestures work here, so the phone vibrates for one: the device is there, or <c>/dev/uinput</c> opens for writing
    /// (checked at most every 10 s) and making the device has not just failed.
    /// </summary>
    public static bool Available =>
        OperatingSystem.IsLinux() && (Volatile.Read(ref _fd) >= 0 || (Volatile.Read(ref _failedAt) == 0 && CanOpen()));

    private static bool CanOpen()
    {
        var now = Environment.TickCount64;
        if (_checkedAt == 0 || now - _checkedAt >= 10_000)
        {
            var fd = Open();
            if (fd >= 0) close(fd);
            _canOpen = fd >= 0;
            _checkedAt = now;
        }
        return _canOpen;
    }

    private static bool RetryLater(long now)
    {
        var failed = Volatile.Read(ref _failedAt);
        return failed != 0 && now - failed < RetryMs;
    }

    /// <summary>
    /// Any Trackpad input: makes the device ahead of a gesture (libinput takes a moment to see it) and keeps it.
    /// <paramref name="byRequest"/>: it came by HTTP request (USB, or Wi-Fi without its socket), which no socket close covers.
    /// </summary>
    public static void Touch(bool byRequest)
    {
        if (!OperatingSystem.IsLinux()) return;
        var now = Environment.TickCount64;
        Volatile.Write(ref _lastUsedAt, now);
        if (byRequest) Volatile.Write(ref _lastRequestAt, now);
        // one attempt at a time, and after a failure none for a while: not one per message
        if (Volatile.Read(ref _fd) >= 0 || RetryLater(now) || !CanOpen() || Interlocked.Exchange(ref _creating, 1) == 1) return;
        var session = Volatile.Read(ref _session);
        Task.Run(() =>
        {
            try { lock (Gate) if (session == _session && !_stopping) Create(out _); }
            catch { }
            finally { Volatile.Write(ref _creating, 0); }
        });
    }

    /// <summary>Plays the gesture the phone sent; false for a name that is no gesture.</summary>
    public static bool Run(string type, Action<Exception>? onFailure)
    {
        if (!OperatingSystem.IsLinux() || Gesture(type) is null) return false;
        Volatile.Write(ref _lastUsedAt, Environment.TickCount64);
        // the phone sends one gesture per touch; at most one plays and one waits, so no client can pile up work here
        if (Interlocked.Increment(ref _queued) > MaxQueued)
        {
            Interlocked.Decrement(ref _queued);
            return true;
        }
        var session = Volatile.Read(ref _session);
        Task.Run(() =>
        {
            try
            {
                lock (Gate)
                {
                    // sent before the Trackpad closed (or the phone lost its permission, which closes it): dropped
                    if (session != _session || _stopping) return;
                    if (!Create(out var why))
                    {
                        if (!_reported) { _reported = true; onFailure?.Invoke(new LinuxGesturesUnavailable(why)); }
                        return;
                    }
                    LiftScroll(); // a gesture never starts with the scroll's fingers still down
                    if (_fd < 0) return;
                    var wait = ReadyMs - (Environment.TickCount64 - _createdAt);
                    if (wait > 0) Thread.Sleep((int)wait);
                    var plan = Gesture(type, _nextTrackingId)!;
                    _nextTrackingId = _nextTrackingId > 60_000 ? 1 : _nextTrackingId + plan.Fingers;
                    var fd = _fd;
                    Play(plan, events => Write(fd, events), Thread.Sleep, () => _stopping || session != Volatile.Read(ref _session), out var liftFailed);
                    if (liftFailed) Destroy(); // removing the device releases every contact the lift could not
                }
            }
            catch (Exception ex) { onFailure?.Invoke(ex); }
            finally { Interlocked.Decrement(ref _queued); }
        });
        return true;
    }

    /// <summary>
    /// A two-finger scroll from the phone, on the pad. A pad still being made, or not yet ready for libinput, is waited for
    /// here (as a gesture waits), so the scroll and the ones after it, which queue behind it on the same connection, play in
    /// order and none is lost. False when the pad can't be had (no access, or not made within <see cref="ScrollWaitMs"/>)
    /// and nothing was written: the caller then sends the whole scroll as wheel steps, in the fingers' own direction, since
    /// the panel no longer applies its Natural scrolling to these. If writing fails partway, the part not written goes out
    /// as wheel steps here, and the part already played is not sent again.
    /// </summary>
    public static bool Scroll(int dx, int dy)
    {
        if (!OperatingSystem.IsLinux() || _stopping) return false;
        var start = Environment.TickCount64;
        Volatile.Write(ref _lastUsedAt, start);
        if (Volatile.Read(ref _fd) < 0 && !Available) return false;
        while (true)
        {
            var left = ScrollWaitMs - (Environment.TickCount64 - start);
            if (left <= 0 || _stopping || !Monitor.TryEnter(Gate, (int)left)) return false;
            try
            {
                if (_fd >= 0)
                {
                    var warm = ReadyMs - (Environment.TickCount64 - _createdAt);
                    if (warm > 0) Thread.Sleep((int)warm);
                    var (restX, restY, wrote) = ScrollBy(dx, dy, Environment.TickCount64);
                    if (!wrote) return false;
                    if (restX != 0) KeySender.MouseHorizontalScroll(restX);
                    if (restY != 0) KeySender.MouseScroll(restY);
                    return true;
                }
            }
            finally { Monitor.Exit(Gate); }
            Thread.Sleep(50); // Touch is making the pad: look again
        }
    }

    /// <summary>
    /// Under the lock, the pad ready: the fingers moved by a scroll, in steps no larger than one move may be. Returns what
    /// was not written (all of it after a failed write, which removes the pad) and whether any frame was.
    /// </summary>
    private static (int RestX, int RestY, bool Wrote) ScrollBy(int dx, int dy, long now)
    {
        var landings = Scrolling.Landings;
        var fd = _fd;
        var wrote = false;
        do
        {
            var (cx, cy) = (Math.Clamp(dx, -ScrollChunk, ScrollChunk), Math.Clamp(dy, -ScrollChunk, ScrollChunk));
            foreach (var frame in Scrolling.Move(cx, cy, NextTrackingIds))
            {
                if (!Write(fd, frame)) { Destroy(); return (dx, dy, wrote); }
                wrote = true;
            }
            dx -= cx;
            dy -= cy;
        } while (dx != 0 || dy != 0);
        if (Scrolling.Landings != landings) _scrollDownAt = now; // an edge restart is a new touch too
        _lastScrollAt = now;
        _scrollLift ??= new Timer(_ => LiftScrollWhenQuiet());
        _scrollLift.Change(ScrollPauseMs, Timeout.Infinite);
        return (0, 0, true);
    }

    private static int NextTrackingIds()
    {
        var id = _nextTrackingId;
        _nextTrackingId = _nextTrackingId > 60_000 ? 1 : _nextTrackingId + 2;
        return id;
    }

    private static void LiftScrollWhenQuiet()
    {
        lock (Gate)
        {
            if (!Scrolling.Down) return;
            var now = Environment.TickCount64;
            var wait = Math.Max(ScrollPauseMs - (now - _lastScrollAt), ScrollMinDownMs - (now - _scrollDownAt));
            if (wait > 0) { _scrollLift?.Change(wait, Timeout.Infinite); return; }
            LiftScroll();
        }
    }

    /// <summary>
    /// Under the lock: the scroll fingers off the pad. Before a gesture they first stay down for the shortest touch, so the
    /// first two fingers of a gesture are no tap either.
    /// </summary>
    private static void LiftScroll()
    {
        if (!Scrolling.Down) return;
        var held = Environment.TickCount64 - _scrollDownAt;
        if (held < ScrollMinDownMs) Thread.Sleep((int)(ScrollMinDownMs - held));
        if (Scrolling.Up() is { } lift && _fd >= 0 && !Write(_fd, lift)) Destroy();
    }

    /// <summary>
    /// The last Trackpad socket closed: gestures still waiting are dropped, one under way lifts its fingers, and the device goes.
    /// A phone that used the Trackpad by HTTP request lately (USB) has no socket to close: then the idle timer removes it.
    /// </summary>
    public static void SessionClosed()
    {
        if (!OperatingSystem.IsLinux() || Environment.TickCount64 - Volatile.Read(ref _lastRequestAt) < IdleMs) return;
        Interlocked.Increment(ref _session);
        lock (Gate) Destroy();
    }

    /// <summary>The agent stops: nothing plays any more, a gesture under way lifts its fingers, and the device goes.</summary>
    public static void Stop()
    {
        if (!OperatingSystem.IsLinux()) return;
        _stopping = true;
        Interlocked.Increment(ref _session);
        lock (Gate) Destroy();
    }

    private static bool Create(out string why)
    {
        why = _failure;
        if (_fd >= 0) return true;
        if (RetryLater(Environment.TickCount64)) return false;
        var fd = Open();
        if (fd < 0) { why = NoAccess; return false; }
        try
        {
            Set(fd, UI_SET_EVBIT, EV_SYN);
            Set(fd, UI_SET_EVBIT, EV_KEY);
            Set(fd, UI_SET_EVBIT, EV_ABS);
            foreach (var key in new[] { BTN_LEFT, BTN_TOUCH, BTN_TOOL_FINGER, BTN_TOOL_DOUBLETAP, BTN_TOOL_TRIPLETAP, BTN_TOOL_QUADTAP, BTN_TOOL_QUINTTAP })
                Set(fd, UI_SET_KEYBIT, key);
            Set(fd, UI_SET_PROPBIT, INPUT_PROP_POINTER);
            Set(fd, UI_SET_PROPBIT, INPUT_PROP_BUTTONPAD); // a clickpad, as most laptops have: libinput then counts it a touchpad
            foreach (var (code, max, resolution) in new (ushort, int, int)[]
                     {
                         (ABS_X, Width, Resolution), (ABS_Y, Height, Resolution), (ABS_MT_SLOT, Slots - 1, 0),
                         (ABS_MT_TRACKING_ID, 65535, 0), (ABS_MT_POSITION_X, Width, Resolution), (ABS_MT_POSITION_Y, Height, Resolution),
                     })
            {
                Set(fd, UI_SET_ABSBIT, code);
                var abs = new UinputAbsSetup { Code = code, Maximum = max, Resolution = resolution };
                if (ioctl(fd, UI_ABS_SETUP, ref abs) < 0) throw Failed("UI_ABS_SETUP");
            }
            var setup = new UinputSetup { BusType = 0x18 /* BUS_I2C, as a laptop's touchpad */, Vendor = 0x1209, Product = 0x7070, Version = 1, Name = "PhoneBox Trackpad" };
            if (ioctl(fd, UI_DEV_SETUP, ref setup) < 0) throw Failed("UI_DEV_SETUP");
            if (ioctl(fd, UI_DEV_CREATE, 0) < 0) throw Failed("UI_DEV_CREATE");
        }
        catch (Exception ex)
        {
            close(fd);
            // gestures count as unavailable until a later try (after RetryMs) works
            why = _failure = "Trackpad gestures are ignored: the virtual touchpad could not be made (" + ex.Message + ")";
            Volatile.Write(ref _failedAt, Math.Max(1, Environment.TickCount64));
            return false;
        }
        Volatile.Write(ref _failedAt, 0);
        _fd = fd;
        _createdAt = Environment.TickCount64;
        _idle = new Timer(_ => CloseWhenIdle(), null, 15_000, 15_000);
        return true;
    }

    /// <summary>Idle for a minute: decided under the lock, so input that came meanwhile (and a gesture playing) keeps it.</summary>
    private static void CloseWhenIdle()
    {
        lock (Gate)
            if (Environment.TickCount64 - Volatile.Read(ref _lastUsedAt) >= IdleMs) Destroy();
    }

    private static void Destroy()
    {
        if (_fd < 0) return;
        Scrolling.Forget(); // removing the device releases its contacts: no lift that could read as a tap
        _idle?.Dispose();
        _idle = null;
        ioctl(_fd, UI_DEV_DESTROY, 0);
        close(_fd);
        _fd = -1;
    }

    private static bool Write(int fd, Input[] events)
    {
        var bytes = Encode(events);
        return fd >= 0 && write(fd, bytes, (nuint)bytes.Length) == bytes.Length;
    }

    private static int Open() => open("/dev/uinput", O_WRONLY | O_NONBLOCK | O_CLOEXEC);

    private static void Set(int fd, nuint request, int value)
    {
        if (ioctl(fd, request, value) < 0) throw Failed("ioctl " + request.ToString("x"));
    }

    private static Exception Failed(string what) => new IOException(what + " failed, errno " + Marshal.GetLastPInvokeError());

    // linux/uinput.h: _IO('U', n) and _IOW('U', n, size)
    internal static nuint Iow(int nr, int size) => (nuint)((1u << 30) | ((uint)size << 16) | ('U' << 8) | (uint)nr);
    private static readonly nuint UI_DEV_CREATE = 0x5501, UI_DEV_DESTROY = 0x5502;
    internal static readonly nuint UI_DEV_SETUP = Iow(3, Marshal.SizeOf<UinputSetup>()), UI_ABS_SETUP = Iow(4, Marshal.SizeOf<UinputAbsSetup>()),
        UI_SET_EVBIT = Iow(100, sizeof(int)), UI_SET_KEYBIT = Iow(101, sizeof(int)), UI_SET_ABSBIT = Iow(103, sizeof(int)), UI_SET_PROPBIT = Iow(110, sizeof(int));
    private const int O_WRONLY = 1, O_NONBLOCK = 0x800, O_CLOEXEC = 0x80000;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Ansi)]
    internal struct UinputSetup
    {
        public ushort BusType, Vendor, Product, Version;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string Name;
        public uint FfEffectsMax;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct UinputAbsSetup
    {
        public ushort Code;
        public int Value, Minimum, Maximum, Fuzz, Flat, Resolution;
    }

    [DllImport("libc", SetLastError = true)] private static extern int open([MarshalAs(UnmanagedType.LPUTF8Str)] string path, int flags);
    [DllImport("libc", SetLastError = true)] private static extern int close(int fd);
    [DllImport("libc", SetLastError = true)] private static extern nint write(int fd, byte[] data, nuint length);
    [DllImport("libc", SetLastError = true)] private static extern int ioctl(int fd, nuint request, int value);
    [DllImport("libc", SetLastError = true)] private static extern int ioctl(int fd, nuint request, ref UinputSetup setup);
    [DllImport("libc", SetLastError = true)] private static extern int ioctl(int fd, nuint request, ref UinputAbsSetup setup);
}
