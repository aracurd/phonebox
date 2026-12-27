#if WINDOWS
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace PhoneBox.Agent;

/// <summary>
/// Windows: the volume's physical drive (its disk extents) and that drive's model (its storage device descriptor), both
/// asked without opening it for reading or writing, then LibreHardwareMonitor's device with that number and model
/// (<see cref="DiskTemps.Match"/>). A volume over several drives has none. The drive of each volume is asked again every
/// 15 s, with the sizes, and at once when the volume's size changes (its letter now names another drive).
/// </summary>
internal sealed class WindowsDiskTemps : DiskTempReader
{
    private const uint VolumeDiskExtents = 0x00560000, StorageQueryProperty = 0x002D1400;
    private const long AskEveryMs = 15_000;
    private readonly Dictionary<string, ((int Number, string[] Models)? Drive, double TotalGb, long At)> _drives = new(StringComparer.OrdinalIgnoreCase);

    public override IReadOnlyDictionary<string, double> Read(IReadOnlyList<DiskInfo> picked, IReadOnlyList<LhmDrive>? lhm)
    {
        var temps = new Dictionary<string, double>(StringComparer.Ordinal);
        if (lhm is not { Count: > 0 }) return temps;
        var now = Environment.TickCount64;
        foreach (var d in picked)
        {
            var key = DiskTemps.Key(d);
            if (!_drives.TryGetValue(key, out var known) || known.TotalGb != d.TotalGb || now - known.At >= AskEveryMs)
                _drives[key] = known = (Drive(key), d.TotalGb, now);
            if (known.Drive is { } dr && DiskTemps.Match(dr.Number, dr.Models, lhm) is { } t) temps[key] = t;
        }
        return temps;
    }

    /// <summary>The physical drive under a volume ("C:") and the names its model may go by: the product id, and the
    /// vendor with it.</summary>
    internal static (int Number, string[] Models)? Drive(string volume)
    {
        if (volume.Length != 2 || volume[1] != ':' || !char.IsAsciiLetter(volume[0])) return null;
        int number;
        using (var v = CreateFileW(@"\\.\" + volume, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero))
        {
            if (v.IsInvalid) return null;
            // VOLUME_DISK_EXTENTS: the count, padding, then 24-byte extents (disk number, start, length)
            var buf = new byte[8 + 24 * 8];
            if (!DeviceIoControl(v, VolumeDiskExtents, IntPtr.Zero, 0, buf, buf.Length, out _, IntPtr.Zero)) return null;
            var count = BitConverter.ToInt32(buf, 0);
            if (count < 1 || count > 8) return null;
            number = BitConverter.ToInt32(buf, 8);
            for (var i = 1; i < count; i++)
                if (BitConverter.ToInt32(buf, 8 + 24 * i) != number) return null;
        }
        using var disk = CreateFileW(@"\\.\PhysicalDrive" + number, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
        if (disk.IsInvalid) return null;
        // STORAGE_PROPERTY_QUERY for StorageDeviceProperty, the standard query
        var query = new byte[12];
        var desc = new byte[1024];
        var handle = GCHandle.Alloc(query, GCHandleType.Pinned);
        try
        {
            if (!DeviceIoControl(disk, StorageQueryProperty, handle.AddrOfPinnedObject(), query.Length, desc, desc.Length, out var got, IntPtr.Zero) || got < 28)
                return null;
            var vendor = Ascii(desc, BitConverter.ToInt32(desc, 12), got);
            var product = Ascii(desc, BitConverter.ToInt32(desc, 16), got);
            if (product.Length == 0) return null;
            return (number, vendor.Length > 0 && !vendor.Equals("ATA", StringComparison.OrdinalIgnoreCase) ? [product, vendor + " " + product] : [product]);
        }
        finally { handle.Free(); }
    }

    private static string Ascii(byte[] buf, int offset, int length)
    {
        if (offset <= 0 || offset >= length) return "";
        var end = Array.IndexOf(buf, (byte)0, offset, length - offset);
        return Encoding.ASCII.GetString(buf, offset, (end < 0 ? length : end) - offset).Trim();
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeviceIoControl(SafeFileHandle device, uint code, IntPtr inBuffer, int inSize, [Out] byte[] outBuffer, int outSize, out int returned, IntPtr overlapped);
}
#endif
