using System.Globalization;
using System.Runtime.InteropServices;

namespace PhoneBox.Agent;

/// <summary>
/// VGN wireless mice (Windows): the Dragonfly 3, F1 V5 and 3 MINI families, and the 3 RT+.
/// <para>
/// A VGN mouse on its 2.4 GHz dongle answers questions about its battery on a vendor HID collection (usage page
/// 0xFFC1, usage 0x0001) with 64-byte reports: a request asks for the device info (0xB3 0x06), and the answer
/// (0xB4 0x06) carries the battery level in its 20th byte. The protocol is read-only, the mouse answers only while
/// it is switched on, and the level comes with no charging state.
/// </para>
/// </summary>
public sealed partial class BatteryMonitor
{
    internal const int VgnVendorId = 0x391D;
    internal const ushort VgnUsagePage = 0xFFC1;
    internal const ushort VgnUsage = 0x0001;
    internal const int VgnReportLength = 64;
    internal const byte VgnRequestReportId = 0xB3;
    internal const byte VgnReplyReportId = 0xB4;
    internal const byte VgnGetDeviceInfo = 0x06;
    /// <summary>The battery level is the 20th byte of the answer, in its low seven bits.</summary>
    internal const int VgnBatteryIndex = 20;
    internal const byte VgnBatteryMask = 0x7F;

    /// <summary>The one mouse of the family that keeps its vendor collection on the second USB interface.</summary>
    internal const int VgnPidDragonfly3RtPlus = 0x1A3E;

    /// <summary>
    /// The mice that speak this protocol: the name to show, and the USB interface that carries their vendor collection.
    /// The names are VGN's own retail ones, shorter than the English product string the dongle carries
    /// ("Dragonfly 3 Turbo+"). Only the Turbo+ (0x1A21) has been tried on a real device.
    /// </summary>
    internal static readonly IReadOnlyDictionary<int, (string Name, int Interface)> VgnDevices =
        new Dictionary<int, (string Name, int Interface)>
    {
        [0x1A20] = ("VGN Dragonfly 3 Turbo", 1),
        [0x1A21] = ("VGN Dragonfly 3 Turbo+", 1),
        [0x1A22] = ("VGN Dragonfly F1 V5 Turbo", 1),
        [0x1A23] = ("VGN Dragonfly F1 V5 Turbo+", 1),
        [0x1A35] = ("VGN Dragonfly 3 MINI Turbo", 1),
        [0x1A36] = ("VGN Dragonfly 3 MINI Turbo+", 1),
        [0x1A3B] = ("VGN Dragonfly F1 V5 Air Turbo", 1),
        [0x1A3C] = ("VGN Dragonfly F1 V5 Air Turbo+", 1),
        [VgnPidDragonfly3RtPlus] = ("VGN Dragonfly 3 RT+", 2),
    };

    // A mouse answers in a few milliseconds: this is how long one answer may take.
    internal const int VgnReplyTimeoutMs = 500;
    // Overall budget for one scan of the VGN collections.
    internal const long VgnTotalBudgetMs = 3000;
    // How often a mouse that did not answer is asked again, with a pause in between.
    internal const int VgnAttempts = 2;
    internal const int VgnRetryPauseMs = 250;
    // A mouse that is off or asleep is not asked on every 20-second scan: the wait starts at a minute and doubles up
    // to five minutes, and resets as soon as the mouse answers.
    internal const long VgnOffBackoffMs = 60_000;
    internal const long VgnOffBackoffMaxMs = 300_000;
    private static readonly Lock VgnOffLock = new();
    private static readonly Dictionary<string, (long Until, int Misses)> VgnOff = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Builds the request for the device info. It is the only kind of frame ever sent.</summary>
    internal static byte[] BuildVgnRequest()
    {
        var frame = new byte[VgnReportLength];
        frame[0] = VgnRequestReportId;
        frame[1] = VgnGetDeviceInfo;
        return frame;
    }

    /// <summary>
    /// The battery level in an answer, or null for anything else. The first byte is the report id, the second one
    /// the request it answers.
    /// </summary>
    internal static int? ParseVgnReply(ReadOnlySpan<byte> frame)
    {
        if (frame.Length < VgnReportLength) return null;
        if (frame[0] != VgnReplyReportId || frame[1] != VgnGetDeviceInfo) return null;
        var level = frame[VgnBatteryIndex] & VgnBatteryMask;
        return level is > 0 and <= 100 ? level : null;
    }

    /// <summary>
    /// The USB interface number in a HID device path ("\\?\hid#vid_391d&amp;pid_1a21&amp;mi_01&amp;col02#..."), or
    /// null when the device has one collection only and its path carries no number.
    /// </summary>
    internal static int? VgnInterfaceNumber(string path)
    {
        var at = path.IndexOf("&mi_", StringComparison.OrdinalIgnoreCase);
        if (at < 0 || at + 7 > path.Length) return null;
        return int.TryParse(path.AsSpan(at + 4, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var number)
            ? number
            : null;
    }

    /// <summary>
    /// The mice of one scan, with two of the same model told apart by their place in path order: "VGN F1" and
    /// "VGN F1 (2)". Numbered from every mouse found, not only from those that answer, so a mouse keeps its name while
    /// the other one is switched off. The list keeps its order.
    /// </summary>
    internal static List<(string Path, string Name)> NumberVgnMice(IReadOnlyList<(string Path, string Name)> mice)
    {
        var numbers = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var model in mice.OrderBy(m => m.Path, StringComparer.OrdinalIgnoreCase)
            .GroupBy(m => m.Name, StringComparer.OrdinalIgnoreCase))
        {
            var number = 0;
            foreach (var mouse in model) numbers[mouse.Path] = ++number;
        }
        return mice.Select(m => numbers[m.Path] > 1 ? (m.Path, $"{m.Name} ({numbers[m.Path]})") : m).ToList();
    }

    /// <summary>
    /// Whether a scan must stop, because the setting was turned off while it ran: reading the mice sends requests
    /// over USB, and a setting that is off asks for none.
    /// </summary>
    internal static bool VgnStopped(Func<bool>? stillEnabled) => stillEnabled?.Invoke() == false;

    /// <summary>Whether a mouse is in the back-off after it did not answer.</summary>
    internal static bool VgnBackedOff(string path, long now)
    {
        lock (VgnOffLock) return VgnOff.TryGetValue(path, out var state) && now < state.Until;
    }

    /// <summary>
    /// Records that the mouse did not answer: the next ask waits a minute, then two, four, up to five minutes.
    /// Returns when the mouse may be asked again.
    /// </summary>
    internal static long VgnMissed(string path, long now)
    {
        lock (VgnOffLock)
        {
            var misses = VgnOff.TryGetValue(path, out var state) ? Math.Min(state.Misses + 1, 8) : 1;
            var wait = Math.Min(VgnOffBackoffMaxMs, VgnOffBackoffMs << Math.Min(misses - 1, 4));
            VgnOff[path] = (now + wait, misses);
            return now + wait;
        }
    }

    /// <summary>The mouse answered: the next scan asks it again without a back-off.</summary>
    internal static void VgnAnswered(string path)
    {
        lock (VgnOffLock) VgnOff.Remove(path);
    }

    /// <summary>Forgets the back-off of mice that are no longer plugged in.</summary>
    internal static void VgnForget(IEnumerable<string> present)
    {
        var keep = new HashSet<string>(present, StringComparer.OrdinalIgnoreCase);
        lock (VgnOffLock)
            foreach (var gone in VgnOff.Keys.Where(k => !keep.Contains(k)).ToList()) VgnOff.Remove(gone);
    }

#if WINDOWS
    private static (List<DeviceBattery> Devices, string? Error) WindowsVgn(Func<bool>? stillEnabled = null)
    {
        var readings = new List<DeviceBattery>();
        var handledDevices = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var deadline = Environment.TickCount64 + VgnTotalBudgetMs;
        string? lastError = null;

        try
        {
            var guid = HidInterfaceGuid;
            var set = SetupDiGetClassDevs(ref guid, IntPtr.Zero, IntPtr.Zero, 0x02 | 0x10); // DIGCF_PRESENT | DIGCF_DEVICEINTERFACE
            if (set == IntPtr.Zero || set == new IntPtr(-1)) return ([], null);

            try
            {
                var mice = new List<(string Path, string Name)>();
                var ifData = new SP_DEVICE_INTERFACE_DATA { cbSize = (uint)Marshal.SizeOf<SP_DEVICE_INTERFACE_DATA>() };
                var devData = new SP_DEVINFO_DATA { cbSize = (uint)Marshal.SizeOf<SP_DEVINFO_DATA>() };
                for (uint i = 0; Environment.TickCount64 < deadline; i++)
                {
                    if (!SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref guid, i, ref ifData))
                    {
                        if (Marshal.GetLastWin32Error() != 259) lastError ??= "the HID devices could not be listed";
                        break;
                    }
                    SetupDiGetDeviceInterfaceDetailW(set, ref ifData, IntPtr.Zero, 0, out var req, IntPtr.Zero);
                    if (req == 0) continue;

                    var mem = Marshal.AllocHGlobal((int)req);
                    try
                    {
                        Marshal.WriteInt32(mem, IntPtr.Size == 8 ? 8 : 6);
                        if (!SetupDiGetDeviceInterfaceDetailW(set, ref ifData, mem, req, out _, ref devData)) continue;
                        var path = Marshal.PtrToStringUni(IntPtr.Add(mem, 4));
                        if (string.IsNullOrEmpty(path)) continue;

                        using var infoHandle = CreateFileW(path, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
                        if (infoHandle.IsInvalid) continue;
                        var attrs = new HIDD_ATTRIBUTES { Size = (uint)Marshal.SizeOf<HIDD_ATTRIBUTES>() };
                        if (!HidD_GetAttributes(infoHandle, ref attrs)) continue;
                        if (attrs.VendorID != VgnVendorId) continue;
                        if (!VgnDevices.TryGetValue(attrs.ProductID, out var model)) continue;
                        if (!TryGetHidCaps(infoHandle, out var caps)) continue;
                        // Only the vendor collection, with its 64-byte reports, on the interface that carries it.
                        if (caps.UsagePage != VgnUsagePage || caps.Usage != VgnUsage) continue;
                        if (caps.InputReportByteLength != VgnReportLength) continue;
                        if (caps.OutputReportByteLength != VgnReportLength) continue;
                        if (VgnInterfaceNumber(path) is { } interfaceNumber && interfaceNumber != model.Interface) continue;

                        // One mouse exposes the collection once: it is asked once.
                        var physicalId = GetPhysicalDeviceId(path, devData.DevInst);
                        if (!handledDevices.Add(physicalId)) continue;
                        mice.Add((path, model.Name));
                    }
                    catch (Exception ex) { lastError ??= ex.Message; }
                    finally { Marshal.FreeHGlobal(mem); }
                }

                // two mice of the same model are told apart here, from the scan, so each keeps its name
                mice = NumberVgnMice(mice);
                // A mouse that did not answer on the last scans is not asked again until its back-off ends; mice that
                // are no longer plugged in are forgotten.
                VgnForget(mice.Select(m => m.Path));
                var now = Environment.TickCount64;
                foreach (var (path, name) in mice)
                {
                    if (Environment.TickCount64 >= deadline) break;
                    // the setting can be turned off while the scan runs: no more requests then
                    if (VgnStopped(stillEnabled)) break;
                    if (VgnBackedOff(path, now)) continue;
                    if (ReadVgnDevice(path, name, deadline, stillEnabled) is { } device)
                    {
                        readings.Add(device);
                        VgnAnswered(path);
                    }
                    // not when the setting stopped the scan: then the mouse was not asked
                    else if (!VgnStopped(stillEnabled)) VgnMissed(path, Environment.TickCount64);
                }
            }
            finally { SetupDiDestroyDeviceInfoList(set); }
        }
        catch (Exception ex) { lastError ??= ex.Message; }

        return (MergeRazerIntoBluetooth([], readings), lastError);
    }

    /// <summary>The battery of the mouse behind one dongle, or null when it does not answer.</summary>
    private static DeviceBattery? ReadVgnDevice(string path, string name, long deadline, Func<bool>? stillEnabled)
    {
        // GENERIC_READ | GENERIC_WRITE, shared so that VGN HUB keeps its handle, overlapped so every call can time out.
        using var handle = CreateFileW(path, 0xC0000000u, 3, IntPtr.Zero, 3, 0x40000000u, IntPtr.Zero);
        if (handle.IsInvalid) return null;

        var request = BuildVgnRequest();
        int? level = null;
        for (var attempt = 0; attempt < VgnAttempts && level is null; attempt++)
        {
            // the setting can be turned off while the mice are read: no more requests then
            if (VgnStopped(stillEnabled)) return null;
            if (attempt > 0)
            {
                if (Environment.TickCount64 >= deadline) return null;
                Thread.Sleep(VgnRetryPauseMs);
                // the setting can be turned off during the pause, and the time can run out in it: the request is not
                // sent then
                if (VgnStopped(stillEnabled) || Environment.TickCount64 >= deadline) return null;
            }

            HidD_FlushQueue(handle);
            if (!WritePaOverlapped(handle, request, 200)) return null;

            var replyDeadline = Math.Min(deadline, Environment.TickCount64 + VgnReplyTimeoutMs);
            while (Environment.TickCount64 < replyDeadline)
            {
                var (report, fatal) = ReadPaOverlapped(handle, VgnReportLength, 100);
                if (fatal) return null;
                if (report is null) continue;
                if (ParseVgnReply(report) is { } value) { level = value; break; }
            }
        }
        if (level is null) return null;

        return new DeviceBattery(name, level.Value, "mouse", null);
    }
#endif
}
