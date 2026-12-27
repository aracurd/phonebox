using System.Runtime.InteropServices;
using System.Text;

namespace PhoneBox.Agent;

/// <summary>
/// The Core Audio property calls the macOS audio code shares (<see cref="MacAudioProbe"/> for the selected output,
/// <see cref="MacDeckAudio"/> for every device): the selectors and scopes it uses, and typed reads and writes that
/// return null or false instead of an OSStatus.
/// </summary>
internal static class MacCoreAudio
{
    private const string CoreAudio = "/System/Library/Frameworks/CoreAudio.framework/CoreAudio";
    private const string CoreFoundation = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";

    public const uint SystemObject = 1;
    public const uint Global = 0x676c6f62; // 'glob'
    public const uint Output = 0x6f757470; // 'outp'
    public const uint Input = 0x696e7074; // 'inpt'
    public const uint Devices = 0x64657623; // 'dev#'
    public const uint DefaultOutput = 0x644f7574; // 'dOut'
    public const uint DefaultInput = 0x64496e20; // 'dIn '
    public const uint Uid = 0x75696420; // 'uid '
    public const uint Name = 0x6c6e616d; // 'lnam'
    public const uint Streams = 0x73746d23; // 'stm#'
    public const uint Hidden = 0x6869646e; // 'hidn'
    public const uint Volume = 0x766f6c6d; // 'volm'
    public const uint Mute = 0x6d757465; // 'mute'
    public const uint VirtualMain = 0x766d7663; // 'vmvc': the volume System Settings and AppleScript's "output volume" show

    [StructLayout(LayoutKind.Sequential)]
    private struct Address(uint selector, uint scope, uint element)
    {
        public uint Selector = selector;
        public uint Scope = scope;
        public uint Element = element;
    }

    [DllImport(CoreAudio, EntryPoint = "AudioObjectGetPropertyDataSize")]
    private static extern int GetSize(uint id, ref Address address, uint qualifierSize, nint qualifier, out uint size);
    [DllImport(CoreAudio, EntryPoint = "AudioObjectGetPropertyData")]
    private static extern int GetArray(uint id, ref Address address, uint qualifierSize, nint qualifier, ref uint size, [Out] uint[] values);
    [DllImport(CoreAudio, EntryPoint = "AudioObjectGetPropertyData")]
    private static extern int GetUInt(uint id, ref Address address, uint qualifierSize, nint qualifier, ref uint size, out uint value);
    [DllImport(CoreAudio, EntryPoint = "AudioObjectGetPropertyData")]
    private static extern int GetFloat(uint id, ref Address address, uint qualifierSize, nint qualifier, ref uint size, out float value);
    [DllImport(CoreAudio, EntryPoint = "AudioObjectGetPropertyData")]
    private static extern int GetPointer(uint id, ref Address address, uint qualifierSize, nint qualifier, ref uint size, out nint value);
    [DllImport(CoreAudio, EntryPoint = "AudioObjectSetPropertyData")]
    private static extern int SetFloat(uint id, ref Address address, uint qualifierSize, nint qualifier, uint size, ref float value);
    [DllImport(CoreAudio, EntryPoint = "AudioObjectSetPropertyData")]
    private static extern int SetUInt(uint id, ref Address address, uint qualifierSize, nint qualifier, uint size, ref uint value);
    [DllImport(CoreAudio, EntryPoint = "AudioObjectIsPropertySettable")]
    private static extern int IsSettable(uint id, ref Address address, out byte settable);
    [DllImport(CoreAudio, EntryPoint = "AudioObjectHasProperty")]
    private static extern byte HasProperty(uint id, ref Address address);
    [DllImport(CoreFoundation)] [return: MarshalAs(UnmanagedType.I1)] private static extern bool CFStringGetCString(nint value, byte[] buffer, nint bufferSize, uint encoding);
    [DllImport(CoreFoundation)] private static extern void CFRelease(nint value);

    public static uint? ReadUInt(uint id, uint selector, uint scope, uint element = 0)
    {
        var address = new Address(selector, scope, element);
        uint size = sizeof(uint);
        return GetUInt(id, ref address, 0, 0, ref size, out var value) == 0 ? value : null;
    }

    /// <summary>A finite float, or null when the property cannot be read.</summary>
    public static float? ReadFloat(uint id, uint selector, uint scope, uint element)
    {
        var address = new Address(selector, scope, element);
        uint size = sizeof(float);
        return GetFloat(id, ref address, 0, 0, ref size, out var value) == 0 && float.IsFinite(value) ? value : null;
    }

    /// <summary>A CFString property (a name, a UID) as text; null when it cannot be read.</summary>
    public static string? ReadString(uint id, uint selector)
    {
        var address = new Address(selector, Global, 0);
        uint size = (uint)IntPtr.Size;
        if (GetPointer(id, ref address, 0, 0, ref size, out var cfString) != 0 || cfString == 0) return null;
        try
        {
            var buffer = new byte[1024];
            if (!CFStringGetCString(cfString, buffer, buffer.Length, 0x08000100)) return null; // kCFStringEncodingUTF8
            var length = Array.IndexOf(buffer, (byte)0);
            return length >= 0 ? Encoding.UTF8.GetString(buffer, 0, length) : null;
        }
        finally { CFRelease(cfString); }
    }

    /// <summary>An array of object ids (devices, streams); null when it cannot be read.</summary>
    public static uint[]? ReadIds(uint id, uint selector, uint scope)
    {
        var address = new Address(selector, scope, 0);
        if (GetSize(id, ref address, 0, 0, out var size) != 0) return null;
        var ids = new uint[size / sizeof(uint)];
        if (ids.Length == 0) return ids;
        if (GetArray(id, ref address, 0, 0, ref size, ids) != 0) return null;
        return ids.Length == size / sizeof(uint) ? ids : ids[..(int)(size / sizeof(uint))];
    }

    /// <summary>How many ids an array property holds, without reading it; null when its size could not be read (an
    /// object that has gone away). A scope the object has nothing in answers 0, not null.</summary>
    public static int? Count(uint id, uint selector, uint scope)
    {
        var address = new Address(selector, scope, 0);
        return GetSize(id, ref address, 0, 0, out var size) == 0 ? (int)(size / sizeof(uint)) : null;
    }

    /// <summary>Whether the object has the property at all (it can exist and still be read-only or unreadable).</summary>
    public static bool Exists(uint id, uint selector, uint scope, uint element)
    {
        var address = new Address(selector, scope, element);
        return HasProperty(id, ref address) != 0;
    }

    public static bool Settable(uint id, uint selector, uint scope, uint element)
    {
        var address = new Address(selector, scope, element);
        return IsSettable(id, ref address, out var settable) == 0 && settable != 0;
    }

    public static bool WriteFloat(uint id, uint selector, uint scope, uint element, float value)
    {
        var address = new Address(selector, scope, element);
        return SetFloat(id, ref address, 0, 0, sizeof(float), ref value) == 0;
    }

    public static bool WriteUInt(uint id, uint selector, uint scope, uint element, uint value)
    {
        var address = new Address(selector, scope, element);
        return SetUInt(id, ref address, 0, 0, sizeof(uint), ref value) == 0;
    }
}
