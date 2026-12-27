using System.Runtime.InteropServices;
using System.Text;

namespace PhoneBox.Agent;

/// <summary>macOS internal battery reading via IOKit power-source APIs, without spawning pmset.</summary>
internal static class MacPowerSource
{
    private const string IOKit = "/System/Library/Frameworks/IOKit.framework/IOKit";
    private const string CoreFoundation = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
    private const uint Utf8 = 0x08000100; // kCFStringEncodingUTF8
    private const nint SInt64 = 4, Float64 = 13; // kCFNumberSInt64Type, kCFNumberFloat64Type

    internal static PcBatteryReading? Read()
    {
        if (!OperatingSystem.IsMacOS()) return null;
        try
        {
            IntPtr kType = IntPtr.Zero, kIsPresent = IntPtr.Zero, kCurrent = IntPtr.Zero,
                kMax = IntPtr.Zero, kIsCharging = IntPtr.Zero, kState = IntPtr.Zero, kTimeToEmpty = IntPtr.Zero;
            IntPtr info = IntPtr.Zero, list = IntPtr.Zero;
            try
            {
                kType = Key("Type");
                kIsPresent = Key("Is Present");
                kCurrent = Key("Current Capacity");
                kMax = Key("Max Capacity");
                kIsCharging = Key("Is Charging");
                kState = Key("Power Source State");
                kTimeToEmpty = Key("Time to Empty");
                if (kType == IntPtr.Zero || kIsPresent == IntPtr.Zero || kCurrent == IntPtr.Zero
                    || kMax == IntPtr.Zero || kIsCharging == IntPtr.Zero || kState == IntPtr.Zero
                    || kTimeToEmpty == IntPtr.Zero) return null;

                info = IOPSCopyPowerSourcesInfo();
                if (info == IntPtr.Zero) return null;
                list = IOPSCopyPowerSourcesList(info);
                if (list == IntPtr.Zero || CFGetTypeID(list) != CFArrayGetTypeID()) return null;

                var count = CFArrayGetCount(list);
                for (nint i = 0; i < count; i++)
                {
                    var ps = CFArrayGetValueAtIndex(list, i);
                    if (ps == IntPtr.Zero) continue;
                    var desc = IOPSGetPowerSourceDescription(info, ps); // borrowed; do not release
                    if (desc == IntPtr.Zero || CFGetTypeID(desc) != CFDictionaryGetTypeID()) continue;
                    if (!string.Equals(ReadString(desc, kType), "InternalBattery", StringComparison.Ordinal)) continue;
                    if (ReadBool(desc, kIsPresent) == false) continue;

                    return ParseMac(
                        ReadInt(desc, kCurrent),
                        ReadInt(desc, kMax),
                        ReadBool(desc, kIsCharging),
                        ReadString(desc, kState),
                        ReadInt(desc, kTimeToEmpty));
                }
                return null;
            }
            finally
            {
                if (list != IntPtr.Zero) CFRelease(list);
                if (info != IntPtr.Zero) CFRelease(info);
                Release(kType);
                Release(kIsPresent);
                Release(kCurrent);
                Release(kMax);
                Release(kIsCharging);
                Release(kState);
                Release(kTimeToEmpty);
            }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return null;
        }
    }

    internal static PcBatteryReading? ParseMac(int? current, int? max, bool? isCharging, string? state, int? timeToEmptyMinutes)
    {
        if (current is null || max is null || max <= 0) return null;
        var percent = Math.Clamp((int)Math.Round(current.Value * 100.0 / max.Value), 0, 100);
        var status = isCharging == true ? "charging"
            : state == "AC Power" ? "plugged"
            : state == "Battery Power" ? "battery"
            : null;
        uint? seconds = state == "Battery Power" && timeToEmptyMinutes is > 0
            ? (uint)Math.Min((long)timeToEmptyMinutes.Value * 60, uint.MaxValue)
            : null;
        return new PcBatteryReading(percent, status, seconds);
    }

    private static IntPtr Key(string value) => CFStringCreateWithCString(IntPtr.Zero, value, Utf8);

    private static void Release(IntPtr value)
    {
        if (value != IntPtr.Zero) CFRelease(value);
    }

    private static string? ReadString(IntPtr dictionary, IntPtr key)
    {
        var value = CFDictionaryGetValue(dictionary, key); // borrowed; do not release
        if (value == IntPtr.Zero || CFGetTypeID(value) != CFStringGetTypeID()) return null;
        var capacity = CFStringGetMaximumSizeForEncoding(CFStringGetLength(value), Utf8);
        if (capacity < 0 || capacity >= int.MaxValue) return null;
        var bytes = new byte[(int)capacity + 1];
        if (!CFStringGetCString(value, bytes, bytes.Length, Utf8)) return null;
        var length = Array.IndexOf(bytes, (byte)0);
        return Encoding.UTF8.GetString(bytes, 0, length < 0 ? bytes.Length : length);
    }

    private static bool? ReadBool(IntPtr dictionary, IntPtr key)
    {
        var value = CFDictionaryGetValue(dictionary, key); // borrowed; do not release
        if (value == IntPtr.Zero || CFGetTypeID(value) != CFBooleanGetTypeID()) return null;
        return CFBooleanGetValue(value);
    }

    private static int? ReadInt(IntPtr dictionary, IntPtr key)
    {
        var value = CFDictionaryGetValue(dictionary, key); // borrowed; do not release
        if (value == IntPtr.Zero || CFGetTypeID(value) != CFNumberGetTypeID()) return null;
        if (CFNumberGetInt64(value, SInt64, out var integer))
            return (int)Math.Clamp(integer, int.MinValue, int.MaxValue);
        if (CFNumberGetDouble(value, Float64, out var d) && double.IsFinite(d))
            return (int)Math.Clamp(Math.Round(d), int.MinValue, int.MaxValue);
        return null;
    }

    [DllImport(IOKit)] private static extern IntPtr IOPSCopyPowerSourcesInfo();
    [DllImport(IOKit)] private static extern IntPtr IOPSCopyPowerSourcesList(IntPtr blob);
    [DllImport(IOKit)] private static extern IntPtr IOPSGetPowerSourceDescription(IntPtr blob, IntPtr ps);

    [DllImport(CoreFoundation)] private static extern IntPtr CFStringCreateWithCString(IntPtr allocator,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string value, uint encoding);
    [DllImport(CoreFoundation)] private static extern nint CFArrayGetCount(IntPtr array);
    [DllImport(CoreFoundation)] private static extern IntPtr CFArrayGetValueAtIndex(IntPtr array, nint index);
    [DllImport(CoreFoundation)] private static extern nuint CFGetTypeID(IntPtr value);
    [DllImport(CoreFoundation)] private static extern nuint CFArrayGetTypeID();
    [DllImport(CoreFoundation)] private static extern nuint CFDictionaryGetTypeID();
    [DllImport(CoreFoundation)] private static extern nuint CFStringGetTypeID();
    [DllImport(CoreFoundation)] private static extern nuint CFNumberGetTypeID();
    [DllImport(CoreFoundation)] private static extern nuint CFBooleanGetTypeID();
    [DllImport(CoreFoundation)] private static extern IntPtr CFDictionaryGetValue(IntPtr dictionary, IntPtr key);
    [DllImport(CoreFoundation)]
    [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool CFBooleanGetValue(IntPtr boolean);
    [DllImport(CoreFoundation, EntryPoint = "CFNumberGetValue")]
    [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool CFNumberGetInt64(IntPtr number, nint type, out long value);
    [DllImport(CoreFoundation, EntryPoint = "CFNumberGetValue")]
    [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool CFNumberGetDouble(IntPtr number, nint type, out double value);
    [DllImport(CoreFoundation)]
    [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool CFStringGetCString(IntPtr value, [Out] byte[] buffer, nint bufferSize, uint encoding);
    [DllImport(CoreFoundation)] private static extern nint CFStringGetLength(IntPtr value);
    [DllImport(CoreFoundation)] private static extern nint CFStringGetMaximumSizeForEncoding(nint length, uint encoding);
    [DllImport(CoreFoundation)] private static extern void CFRelease(IntPtr value);
}
