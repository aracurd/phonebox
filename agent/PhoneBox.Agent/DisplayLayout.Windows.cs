#if WINDOWS
using System.Runtime.InteropServices;

namespace PhoneBox.Agent;

public static partial class DisplayLayout
{
    private const uint MonitorInfoPrimary = 1;
    private static readonly nint PerMonitorAware = -4; // DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2

    [StructLayout(LayoutKind.Sequential)] private struct Rect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct MonitorInfo { public int Size; public Rect Monitor, Work; public uint Flags; }
    private delegate bool MonitorEnum(nint monitor, nint dc, ref Rect rect, nint data);

    [DllImport("user32.dll")] private static extern bool EnumDisplayMonitors(nint dc, nint clip, MonitorEnum callback, nint data);
    [DllImport("user32.dll")] private static extern bool GetMonitorInfoW(nint monitor, ref MonitorInfo info);
    [DllImport("user32.dll")] private static extern nint SetThreadDpiAwarenessContext(nint context);

    // in physical pixels whatever the scaling: what ffmpeg captures and what SendInput's absolute moves cover
    private static IReadOnlyList<DisplayRect> Native()
    {
        var found = new List<(DisplayRect, bool)>();
        InPhysicalPixels(() =>
        {
            EnumDisplayMonitors(0, 0, (nint monitor, nint _, ref Rect _, nint _) =>
            {
                var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
                if (GetMonitorInfoW(monitor, ref info))
                {
                    var r = info.Monitor;
                    found.Add((new DisplayRect(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top), (info.Flags & MonitorInfoPrimary) != 0));
                }
                return true;
            }, 0);
        });
        return Order(found);
    }

    // ddagrab numbers the outputs of the first graphics card; a display on another card has none
    internal static int? CaptureOutput(DisplayRect area)
    {
        int? found = null;
        try
        {
            InPhysicalPixels(() =>
            {
                var iid = typeof(IDXGIFactory1).GUID;
                if (CreateDXGIFactory1(ref iid, out var factory) != 0) return;
                try
                {
                    if (factory.EnumAdapters(0, out var adapter) != 0) return;
                    try
                    {
                        for (uint i = 0; i < 16 && found is null; i++)
                        {
                            if (adapter.EnumOutputs(i, out var output) != 0) break;
                            try
                            {
                                if (output.GetDesc(out var d) == 0 && d.Desktop.Left == area.X && d.Desktop.Top == area.Y
                                    && d.Desktop.Right - d.Desktop.Left == area.Width && d.Desktop.Bottom - d.Desktop.Top == area.Height)
                                    found = (int)i;
                            }
                            finally { Marshal.ReleaseComObject(output); }
                        }
                    }
                    finally { Marshal.ReleaseComObject(adapter); }
                }
                finally { Marshal.ReleaseComObject(factory); }
            });
        }
        catch { }
        return found;
    }

    [DllImport("dxgi.dll")] private static extern int CreateDXGIFactory1(ref Guid iid, out IDXGIFactory1 factory);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct OutputDesc
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
        public Rect Desktop;
        public int Attached, Rotation;
        public nint Monitor;
    }

    // only the slots used are typed: the four before them are IDXGIObject's
    [ComImport, Guid("770aae78-f26f-4dba-a829-253c83d1b387"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDXGIFactory1
    {
        void SetPrivateData(); void SetPrivateDataInterface(); void GetPrivateData(); void GetParent();
        [PreserveSig] int EnumAdapters(uint index, out IDXGIAdapter adapter);
    }

    [ComImport, Guid("2411e7e1-12ac-4ccf-bd14-9798e8534dc0"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDXGIAdapter
    {
        void SetPrivateData(); void SetPrivateDataInterface(); void GetPrivateData(); void GetParent();
        [PreserveSig] int EnumOutputs(uint index, out IDXGIOutput output);
    }

    [ComImport, Guid("ae02eedb-c735-4690-8d52-5a8dc20213aa"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDXGIOutput
    {
        void SetPrivateData(); void SetPrivateDataInterface(); void GetPrivateData(); void GetParent();
        [PreserveSig] int GetDesc(out OutputDesc desc);
    }

    // a thread without it sees a desktop scaled by its DPI, and SendInput maps absolute moves onto that one
    internal static void InPhysicalPixels(Action action)
    {
        var previous = SetThreadDpiAwarenessContext(PerMonitorAware);
        try { action(); }
        finally { if (previous != 0) SetThreadDpiAwarenessContext(previous); }
    }
}
#endif
