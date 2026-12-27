using System.Runtime.InteropServices;
using System.Text;

namespace PhoneBox.Agent;

/// <summary>
/// Which filesystem a mount point belongs to, so the System widgets list each once (#2193). Linux: the device number
/// (major:minor) /proc/self/mountinfo gives the mount, the superblock's, which a duplicate mount, a bind mount and btrfs
/// subvolumes of one filesystem share. macOS: statfs's f_fsid. Read without starting a process; null where it can't be
/// read, and the caller then compares sizes.
/// </summary>
internal static class VolumeIdentity
{
    /// <summary>A reader for one disk poll: Linux reads mountinfo once for every volume of the poll.</summary>
    internal static Func<string, string?> Reader()
    {
        if (OperatingSystem.IsLinux())
        {
            Dictionary<string, string> devices;
            try { devices = MountDevices(File.ReadAllText("/proc/self/mountinfo")); }
            catch { return _ => null; }
            return mount => devices.TryGetValue(mount.Length > 1 ? mount.TrimEnd('/') : mount, out var dev) ? dev : null;
        }
        if (OperatingSystem.IsMacOS()) return MacFsid;
        return _ => null;
    }

    /// <summary>
    /// Each mount point in /proc/self/mountinfo and its device (major:minor, the 3rd field; the mount point is the 5th,
    /// with space, tab, newline and backslash escaped in octal). A point mounted over again lists every mount there; the
    /// visible one is the mount no other mount at the same point sits on (the 2nd field, the parent, says which). The
    /// records' order doesn't tell: a mount moved over a newer one comes first. A point where that names no single mount
    /// is left out, so its size decides.
    /// </summary>
    internal static Dictionary<string, string> MountDevices(string mountinfo)
    {
        var byPoint = new Dictionary<string, List<(string Id, string Parent, string Dev)>>(StringComparer.Ordinal);
        foreach (var line in mountinfo.Split('\n'))
        {
            var f = line.Split(' ');
            if (f.Length < 5 || !f[2].Contains(':')) continue;
            var point = Unescape(f[4]);
            if (!byPoint.TryGetValue(point, out var mounts)) byPoint[point] = mounts = [];
            mounts.Add((f[0], f[1], f[2]));
        }
        var devices = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (point, mounts) in byPoint)
        {
            // a namespace's root may name itself as its parent: that is not a mount on top of it
            var top = mounts.Where(m => !mounts.Any(o => o.Id != m.Id && o.Parent == m.Id)).ToList();
            if (top.Count == 1) devices[point] = top[0].Dev;
        }
        return devices;
    }

    internal static string Unescape(string field)
    {
        if (!field.Contains('\\')) return field;
        var sb = new StringBuilder(field.Length);
        for (var i = 0; i < field.Length; i++)
        {
            if (field[i] == '\\' && i + 3 < field.Length
                && IsOctal(field[i + 1]) && IsOctal(field[i + 2]) && IsOctal(field[i + 3]))
            {
                sb.Append((char)((field[i + 1] - '0') * 64 + (field[i + 2] - '0') * 8 + (field[i + 3] - '0')));
                i += 3;
            }
            else sb.Append(field[i]);
        }
        return sb.ToString();
    }

    private static bool IsOctal(char c) => c is >= '0' and <= '7';

    // struct statfs with 64-bit inodes, the only layout on arm64 and statfs$INODE64's on x86_64: f_fsid is two int32s at
    // offset 48 of 2168 bytes
    private const int StatfsSize = 2168, FsidOffset = 48;

    [DllImport("libc", EntryPoint = "statfs", SetLastError = true)]
    private static extern int StatfsArm(string path, byte[] buf);

    [DllImport("libc", EntryPoint = "statfs$INODE64", SetLastError = true)]
    private static extern int StatfsX64(string path, byte[] buf);

    private static string? MacFsid(string mount)
    {
        try
        {
            var buf = new byte[StatfsSize];
            var rc = RuntimeInformation.ProcessArchitecture == Architecture.X64 ? StatfsX64(mount, buf) : StatfsArm(mount, buf);
            if (rc != 0) return null;
            var a = BitConverter.ToInt32(buf, FsidOffset);
            var b = BitConverter.ToInt32(buf, FsidOffset + 4);
            return a == 0 && b == 0 ? null : $"{a}:{b}";
        }
        catch { return null; }
    }
}
