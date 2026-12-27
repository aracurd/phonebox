using Microsoft.Win32.SafeHandles;
using System.Runtime.InteropServices;

namespace PhoneBox.Agent;

public sealed partial class BatteryMonitor
{
#if !WINDOWS
    private readonly LinuxReceiverReader _linuxReader = new();
    private volatile IReadOnlyList<DeviceBattery> _linuxDevices = [];
    private Task? _linuxTask;
    internal bool LinuxReceiversEnabled() => config?.Get().Batteries.LinuxReceivers == true;

    private readonly Lock _linuxLock = new();
    private int _linuxSession; // one more each time the switch is turned off
    private int _linuxScannedSession;

    /// <summary>The receiver readings as last published, whether or not the switch is on now.</summary>
    internal IReadOnlyList<DeviceBattery> LinuxReceiverReadings => _linuxDevices;

    /// <summary>
    /// Settings were saved or reloaded. Turning the switch off drops the readings at once, so that turning it on again
    /// does not bring back a reading from before (an old level, or a receiver unplugged meanwhile) until a new scan.
    /// </summary>
    internal void OnSettingsReplaced(AgentConfig settings)
    {
        if (settings.Batteries.LinuxReceivers) return;
        lock (_linuxLock)
        {
            _linuxSession++;
            _linuxDevices = [];
        }
    }

    /// <summary>The session a scan that starts now belongs to: it ends when the switch is turned off.</summary>
    internal int LinuxSession() { lock (_linuxLock) return _linuxSession; }

    /// <summary>Publishes a scan's readings, unless the switch is off or was turned off after the scan began.</summary>
    internal void PublishLinuxScan(IReadOnlyList<DeviceBattery> devices, int session)
    {
        // read before the lock: the settings store raises OnSettingsReplaced under its own lock
        var enabled = LinuxReceiversEnabled();
        lock (_linuxLock) _linuxDevices = enabled && session == _linuxSession ? devices : [];
    }
#endif

    internal sealed class LinuxReceiverReader
    {
        internal enum Model { Vxe, Aula, Cyclone }

        private const string VxeId = "0003:0000373B:00001085";
        private const string AulaId = "0003:00003554:0000FA09";
        private const string CycloneId = "0003:00003537:0000100B";

        internal static Model? Identify(string id, ReadOnlySpan<byte> descriptor) => id switch
        {
            VxeId when descriptor.IndexOf(new byte[] { 6, 2, 255, 9, 2, 161, 1, 133, 8 }) >= 0 => Model.Vxe,
            AulaId when descriptor is [6, 2, 255, 9, 2, 161, 1, 133, 19, ..] => Model.Aula,
            CycloneId when descriptor.IndexOf(new byte[] { 0x85, 0x0f, 9, 0x22 }) >= 0 => Model.Cyclone,
            _ => null
        };

        // Only one scan runs at a time. Keyed by the receiver (Instance) and model, not just by vendor.
        private readonly Dictionary<(string Path, Model Model), (long Until, int Misses)> _retry = new();
        internal void Reset() => _retry.Clear();
        internal bool Due(string path, Model model, long now) =>
            !_retry.TryGetValue((path, model), out var state) || state.Until <= now;

        internal void Record(string path, Model model, long now, bool answered)
        {
            var key = (path, model);
            if (answered) { _retry.Remove(key); return; }
            int misses = Math.Min(4, _retry.GetValueOrDefault(key).Misses + 1);
            _retry[key] = (now + Math.Min(300_000, 60_000 << (misses - 1)), misses);
        }

        /// <summary>
        /// Records how a receiver's turn ended. A scan that ran out of time before the receiver could answer does not
        /// count against it, except when its own write stalled: a blocking write runs outside the time budget, and the
        /// receiver would hold up every scan.
        /// </summary>
        internal void Finish(string path, Model model, long now, long deadline, bool answered, bool stalled)
        {
            if (answered || stalled || now < deadline) Record(path, model, now, answered);
        }

        /// <summary>
        /// The receiver behind a hidraw node: its sysfs link names the HID device, whose number grows with each plug
        /// ("../../devices/.../0003:373B:1085.0005/hidraw/hidraw3"). A node that is not a link stands for itself.
        /// </summary>
        internal static string Instance(string path)
        {
            try { return new DirectoryInfo(path).LinkTarget ?? path; }
            catch (IOException) { return path; }
            catch (UnauthorizedAccessException) { return path; }
        }

        internal List<DeviceBattery> Scan(Func<bool> enabled, string root = "/sys/class/hidraw")
        {
            var devices = new List<DeviceBattery>();
            if (!enabled()) return devices;
            var deadline = Environment.TickCount64 + 3000;
            string[] paths;
            try { paths = Directory.GetDirectories(root, "hidraw*"); }
            catch (IOException) { return devices; }
            catch (UnauthorizedAccessException) { return devices; }

            // The back-off belongs to the receiver, not to its hidraw name: Linux can give one plugged in later the
            // same name, and it must not wait for the back-off the earlier one earned.
            var receivers = paths.ToDictionary(p => p, Instance);
            foreach (var key in _retry.Keys.Where(k => !receivers.ContainsValue(k.Path)).ToArray())
                _retry.Remove(key);

            // Give untried receivers priority over retries if the previous scan ran out of time.
            foreach (var path in paths.OrderBy(p => _retry.Keys.Any(k => k.Path == receivers[p])))
            {
                if (!enabled() || Environment.TickCount64 >= deadline) break;
                try
                {
                    var id = File.ReadLines(path + "/device/uevent").FirstOrDefault(s => s.StartsWith("HID_ID="));
                    if (id == null || id[7..] is not (VxeId or AulaId or CycloneId)) continue;
                    // sysfs advertises a 4096-byte file even when the descriptor is shorter.
                    using var descriptor = File.OpenRead(path + "/device/report_descriptor");
                    var bytes = new byte[4096];
                    int length = descriptor.ReadAtLeast(bytes, bytes.Length, throwOnEndOfStream: false);
                    if (Identify(id[7..], bytes.AsSpan(0, length)) is not Model model) continue;
                    // resolved again here, not taken from the start of the scan: the name can change hands meanwhile
                    var receiver = Instance(path);
                    if (!Due(receiver, model, Environment.TickCount64) || !enabled()) continue;
                    using var handle = File.OpenHandle("/dev/" + Path.GetFileName(path), FileMode.Open,
                        FileAccess.ReadWrite, FileShare.ReadWrite);
                    DeviceBattery? battery = null;
                    var stalled = false;
                    if (model == Model.Cyclone || Query(handle, model, true, deadline, enabled, ref stalled)?.Level > 0)
                        battery = Query(handle, model, false, deadline, enabled, ref stalled);
                    if (!enabled()) return [];
                    if (battery != null) devices.Add(battery);
                    Finish(receiver, model, Environment.TickCount64, deadline, battery != null, stalled);
                }
                catch (IOException) { } // Receiver unplugged during enumeration.
                catch (UnauthorizedAccessException) { } // No local hidraw permission.
            }
            return devices;
        }

        // Status requests only. See Device batteries in docs/GUIDE.md for byte layouts and sources.
        internal static byte[] Request(Model model, bool online)
        {
            var frame = new byte[model switch { Model.Vxe => 17, Model.Aula => 20, _ => 64 }];
            switch (model)
            {
                case Model.Vxe:
                    frame[0] = 8;
                    frame[1] = online ? (byte)3 : (byte)4;
                    frame[^1] = (byte)(0x55 - frame[0] - frame[1]);
                    break;
                case Model.Aula:
                    frame[0] = 0x13;
                    frame[1] = online ? (byte)7 : (byte)0x4a;
                    frame[2] = 1;
                    frame[^1] = (byte)(frame[0] + frame[1] + 1);
                    break;
                case Model.Cyclone when !online:
                    frame[0] = 0x0f;
                    frame[1] = 3;
                    break;
                default: throw new ArgumentOutOfRangeException(nameof(model));
            }
            return frame;
        }

        internal static DeviceBattery? Decode(Model model, bool online, ReadOnlySpan<byte> data)
        {
            int sum = 0;
            foreach (byte b in data) sum += b;
            int level = model switch
            {
                Model.Vxe when data.Length == 17 && data[0] == 8 && data[1] == (online ? 3 : 4)
                    && (sum & 255) == 0x55 => data[6],
                Model.Aula when data.Length == 20 && data[0] == 0x13 && data[1] == (online ? 7 : 0x4a)
                    && data[2] is > 0 and < 128 && data[3] == 0 && (data[4] & 15) is > 0 and <= 14
                    && ((sum - data[^1]) & 255) == data[^1] => data[5],
                Model.Cyclone when !online && data.Length == 64 && data[0] == 0x12
                    && data[35] <= 1 && data[37] == 0 => data[36],
                _ => -1
            };
            if (level < 0 || level > (online ? 1 : 100)) return null;
            return model switch
            {
                Model.Vxe => new("VXE R1", level, "mouse", !online && data[7] != 0 && level < 100),
                Model.Aula => new("AULA F75", level, "keyboard", null),
                _ => new("GameSir Cyclone 2", level, "controller", data[35] == 1)
            };
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct PollFd { public int Descriptor; public short Events, Returned; }

        [DllImport("libc")]
        private static extern int poll(ref PollFd fd, nuint count, int timeout);

        [DllImport("libc")]
        private static extern nint read(SafeFileHandle fd, [Out] byte[] data, nuint length);

        [DllImport("libc")]
        private static extern nint write(SafeFileHandle fd, byte[] data, nuint length);

        private const int ReplyMs = 500;

        private static DeviceBattery? Query(SafeFileHandle handle, Model model, bool online, long stop,
            Func<bool> enabled, ref bool stalled)
        {
            if (!enabled() || Environment.TickCount64 >= stop) return null;
            var request = Request(model, online);
            var started = Environment.TickCount64;
            var written = write(handle, request, (nuint)request.Length);
            // A hidraw write blocks, and the scan's time budget cannot cut it short: a write that takes longer than a
            // reply may take is a stall, and the receiver is backed off for it.
            if (Environment.TickCount64 - started > ReplyMs) stalled = true;
            if (written != request.Length) return null;
            var fd = new PollFd { Descriptor = handle.DangerousGetHandle().ToInt32(), Events = 1 };
            var buffer = new byte[128];
            var deadline = Math.Min(stop, Environment.TickCount64 + ReplyMs);
            while (true)
            {
                var remaining = deadline - Environment.TickCount64;
                if (remaining <= 0) break;
                if (poll(ref fd, 1, (int)remaining) <= 0 || (fd.Returned & 1) == 0) break;
                int count = (int)read(handle, buffer, (nuint)buffer.Length);
                if (count <= 0) break;
                if (Decode(model, online, buffer.AsSpan(0, count)) is { } reply) return reply;
            }
            return null;
        }
    }
}
