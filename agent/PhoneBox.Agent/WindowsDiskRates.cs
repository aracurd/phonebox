#if WINDOWS
using System.Runtime.InteropServices;

namespace PhoneBox.Agent;

/// <summary>
/// Windows: the LogicalDisk counters "Disk Read Bytes/sec" and "Disk Write Bytes/sec", one instance per drive letter
/// ("C:"), by their English names (a German Windows has other localized ones). PDH works the rate out between two
/// collections, so the first sample only primes it.
/// </summary>
internal sealed class WindowsDiskRates : DiskRates
{
    private const uint PdhMoreData = 0x800007D2, PdhFmtDouble = 0x200;
    private IntPtr _query, _read, _write;
    private bool _primed;

    public WindowsDiskRates()
    {
        if (PdhOpenQueryW(null, IntPtr.Zero, out _query) != 0) { _query = IntPtr.Zero; return; }
        if (PdhAddEnglishCounterW(_query, @"\LogicalDisk(*)\Disk Read Bytes/sec", IntPtr.Zero, out _read) != 0) _read = IntPtr.Zero;
        if (PdhAddEnglishCounterW(_query, @"\LogicalDisk(*)\Disk Write Bytes/sec", IntPtr.Zero, out _write) != 0) _write = IntPtr.Zero;
    }

    public override IReadOnlyDictionary<string, (double Read, double Write)>? Sample(IReadOnlyList<DiskInfo> disks)
    {
        if (_query == IntPtr.Zero || PdhCollectQueryData(_query) != 0) return null;
        if (!_primed) { _primed = true; return null; }
        var read = Read(_read);
        var write = Read(_write);
        var rates = new Dictionary<string, (double, double)>(StringComparer.OrdinalIgnoreCase);
        foreach (var d in disks)
        {
            var id = d.Id ?? SystemMonitor.DiskId(d.Name, true); // "C:"
            if (read.TryGetValue(id, out var r) && write.TryGetValue(id, out var w)) rates[id] = (Math.Max(0, r), Math.Max(0, w));
        }
        return rates;
    }

    private static Dictionary<string, double> Read(IntPtr counter)
    {
        var values = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        if (counter == IntPtr.Zero) return values;
        uint size = 0, count = 0;
        if (PdhGetFormattedCounterArrayW(counter, PdhFmtDouble, ref size, ref count, IntPtr.Zero) != PdhMoreData || size == 0) return values;
        var buf = Marshal.AllocHGlobal((int)size);
        try
        {
            if (PdhGetFormattedCounterArrayW(counter, PdhFmtDouble, ref size, ref count, buf) != 0) return values;
            var stride = Marshal.SizeOf<FmtItem>();
            for (var i = 0; i < count; i++)
            {
                var item = Marshal.PtrToStructure<FmtItem>(buf + i * stride);
                if (item.CStatus is not (0 or 1) || item.Name == IntPtr.Zero) continue;
                values[Marshal.PtrToStringUni(item.Name) ?? ""] = item.Value;
            }
        }
        finally { Marshal.FreeHGlobal(buf); }
        return values;
    }

    public override void Dispose()
    {
        if (_query != IntPtr.Zero) { PdhCloseQuery(_query); _query = IntPtr.Zero; }
    }

    [StructLayout(LayoutKind.Sequential)] private struct FmtItem { public IntPtr Name; public uint CStatus; public double Value; }
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] private static extern uint PdhOpenQueryW(string? source, IntPtr user, out IntPtr query);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] private static extern uint PdhAddEnglishCounterW(IntPtr query, string path, IntPtr user, out IntPtr counter);
    [DllImport("pdh.dll")] private static extern uint PdhCollectQueryData(IntPtr query);
    [DllImport("pdh.dll")] private static extern uint PdhCloseQuery(IntPtr query);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] private static extern uint PdhGetFormattedCounterArrayW(IntPtr counter, uint format, ref uint size, ref uint count, IntPtr buffer);
}
#endif
