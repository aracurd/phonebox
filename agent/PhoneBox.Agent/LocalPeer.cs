using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Principal;
using Microsoft.AspNetCore.Connections;

namespace PhoneBox.Agent;

/// <summary>
/// Which account's program opened a connection to the local port. The local port has no password because only programs
/// on this computer reach it, but 127.0.0.1 is shared by every account on the computer: on a computer with several
/// accounts, a program of another one could otherwise change settings or run a command widget. So each connection to the
/// local port is checked once, before Kestrel reads a byte of HTTP, and closed when its other end belongs to another
/// account.
/// <list type="bullet">
/// <item>Windows: the connection's client row in the TCP table (GetExtendedTcpTable, every state) gives the process; its
/// token's user SID must be the agent's. An elevated program of the same user has the same SID and passes. A process
/// that can't be opened, or whose token can't be read, belongs to another account or to the system and is refused.</item>
/// <item>Linux: the client row in <c>/proc/net/tcp</c> or <c>tcp6</c> carries the uid that made the socket; it must be
/// the agent's, or root's (root can read the agent's files and key anyway, and <c>sudo curl</c> keeps working).</item>
/// <item>macOS: allowed as before. The only ways to ask are lsof (a process start per connection, too slow and itself
/// blind to other accounts' sockets without root) or private libproc calls; SECURITY.md says so.</item>
/// </list>
/// WSL2 with mirrored networking: a program in the distro reaches 127.0.0.1 here through the Hyper-V network, so the
/// client end of its connection is a socket in the Linux kernel and has no row in the Windows table, while the agent's
/// own end has one. Such a connection is let through only when the user's own <c>%USERPROFILE%\.wslconfig</c> turns
/// mirrored networking on; otherwise a connection without an owner is refused. With it on, a Windows program that opens a
/// connection, writes and resets it at once may also leave no client row behind by the time the check runs, so that
/// setting widens the door a little beyond WSL.
/// A table that can't be read at all lets the connection through with a Warning, so the user is never locked out.
/// </summary>
internal static class LocalPeer
{
    /// <summary>Who owns the client end of a connection, as far as one look at the system's tables tells.</summary>
    internal enum Owner
    {
        /// <summary>A program of the agent's own account.</summary>
        Same,
        /// <summary>A program of another account, the system, or a process that can't be asked.</summary>
        Other,
        /// <summary>The agent's end is there but the client's is not: on Windows, a WSL2 distro with mirrored networking.</summary>
        NoClient,
        /// <summary>Neither end is in the table: the connection closed already.</summary>
        Gone,
        /// <summary>The system's table could not be read at all; nothing says the program is another account's.</summary>
        Failed,
    }

    /// <summary>The answer for one connection, with what the log line names (a SID, a uid or a process id).</summary>
    internal readonly record struct Verdict(Owner Owner, string? Who = null);

    /// <summary>How long to wait before looking again when the table did not show the connection.</summary>
    internal static readonly TimeSpan Retry = TimeSpan.FromMilliseconds(50);

    /// <summary>
    /// The Kestrel connection middleware for the local port's listener (<c>ListenOptions.Use</c>): a connection from
    /// another account's program is closed before HTTP parsing. <paramref name="lookup"/> replaces the real table lookup
    /// in tests; <paramref name="mirroredWsl"/> says whether a connection without a client row may pass. The logger is
    /// asked for at the first refusal (the listener is set up before the host's services exist).
    /// </summary>
    public static Func<ConnectionDelegate, ConnectionDelegate> Gate(Func<ILogger> log,
        Func<IPEndPoint, IPEndPoint, Verdict>? lookup = null, Func<bool>? mirroredWsl = null)
    {
        lookup ??= Lookup;
        mirroredWsl ??= MirroredWslConfigured;
        var logged = new Logged();
        return next => async connection =>
        {
            if (connection.RemoteEndPoint is IPEndPoint client && connection.LocalEndPoint is IPEndPoint server)
            {
                var verdict = await DecideAsync(() => lookup(client, server), mirroredWsl, Task.Delay);
                if (verdict.Verdict.Owner == Owner.Failed) logged.Failed(log());
                if (!verdict.Allowed)
                {
                    logged.Refused(log(), verdict);
                    connection.Abort(new ConnectionAbortedException("refused a connection from another account's program"));
                    return;
                }
            }
            await next(connection);
        };
    }

    /// <summary>Whether a connection passes, and what decided it.</summary>
    internal readonly record struct Decision(bool Allowed, Verdict Verdict);

    /// <summary>
    /// Looks once, and once more after <see cref="Retry"/> when the table did not show the client's end (the table and
    /// the accept can race). <see cref="Owner.Same"/> passes, <see cref="Owner.NoClient"/> passes only with mirrored WSL,
    /// and so does <see cref="Owner.Failed"/>: a table that can't be read says nothing about the other end, and refusing
    /// then would lock the user out of their own settings page. Everything else is refused.
    /// </summary>
    internal static async Task<Decision> DecideAsync(Func<Verdict> lookup, Func<bool> mirroredWsl, Func<TimeSpan, Task> wait)
    {
        var verdict = Safe(lookup);
        if (verdict.Owner is Owner.NoClient or Owner.Gone or Owner.Failed)
        {
            await wait(Retry);
            verdict = Safe(lookup);
        }
        var allowed = verdict.Owner is Owner.Same or Owner.Failed || (verdict.Owner == Owner.NoClient && SafeBool(mirroredWsl));
        return new Decision(allowed, verdict);
    }

    private static Verdict Safe(Func<Verdict> lookup)
    {
        try { return lookup(); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { return new Verdict(Owner.Failed); }
    }

    private static bool SafeBool(Func<bool> check)
    {
        try { return check(); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { return false; }
    }

    /// <summary>One Warning per account (or process when the account can't be read), and one a minute for the rest.</summary>
    private sealed class Logged
    {
        private const int MaxKeys = 256;
        private readonly ConcurrentDictionary<string, byte> _seen = new(StringComparer.Ordinal);
        private long _lastOther, _lastFailed;

        public void Failed(ILogger log)
        {
            if (Once(ref _lastFailed))
                log.LogWarning("Local port: the system's connection table could not be read; a connection was let through unchecked");
        }

        /// <summary>True at most once a minute per field.</summary>
        private static bool Once(ref long last)
        {
            var now = Environment.TickCount64;
            var seen = Interlocked.Read(ref last);
            if (seen != 0 && now - seen < 60_000) return false;
            return Interlocked.CompareExchange(ref last, now, seen) == seen;
        }

        public void Refused(ILogger log, Decision decision)
        {
            var verdict = decision.Verdict;
            if (verdict.Owner == Owner.Other && verdict.Who is { } who)
            {
                if (_seen.Count >= MaxKeys) _seen.Clear(); // bounded: process ids never run out
                if (_seen.TryAdd(who, 0))
                    log.LogWarning("Local port: refused a connection to the local port from another account's program ({Who})", who);
                return;
            }
            if (!Once(ref _lastOther)) return;
            if (verdict.Owner == Owner.Gone)
                // closed before it could be looked at
                log.LogWarning("Local port: refused a connection that was not found in the system's connection table");
            else if (verdict.Owner == Owner.NoClient)
                log.LogWarning("Local port: refused a connection to the local port from another account's program (no program on this computer owns its other end{Hint})",
                    OperatingSystem.IsWindows() ? "; a program in WSL2 reaches the local port only with networkingMode=mirrored in .wslconfig" : "");
            else
                log.LogWarning("Local port: refused a connection to the local port from another account's program");
        }
    }

    /// <summary>The real lookup for this system; macOS and others: always <see cref="Owner.Same"/> (see the class).</summary>
    internal static Verdict Lookup(IPEndPoint client, IPEndPoint server) =>
        OperatingSystem.IsWindows() ? WindowsLookup(client, server)
        : OperatingSystem.IsLinux() ? LinuxLookup(client, server)
        : new Verdict(Owner.Same);

    // ---- Windows: the TCP table with owners, every state, and the owner's token ----

    private const int TcpTableOwnerPidAll = 5;

    /// <summary>One row of a <c>MIB_TCPTABLE_OWNER_PID</c> / <c>MIB_TCP6TABLE_OWNER_PID</c> of any state.</summary>
    internal readonly record struct TcpRow(IPEndPoint Local, IPEndPoint Remote, int Pid);

    private static Verdict WindowsLookup(IPEndPoint client, IPEndPoint server)
    {
        var ipv6 = ListeningPorts.Plain(client.Address).AddressFamily == AddressFamily.InterNetworkV6;
        var table = ListeningPorts.ReadTcpTable(ipv6 ? ListeningPorts.AfInet6 : ListeningPorts.AfInet, TcpTableOwnerPidAll);
        if (table.Length < 4) return new Verdict(Owner.Failed); // even an empty table has its row count
        var (clientPid, serverSeen) = FindConnection(ParseOwnerPidAll(table, ipv6), client, server, Environment.ProcessId);
        if (clientPid is not { } pid) return new Verdict(serverSeen ? Owner.NoClient : Owner.Gone);
        if (pid == Environment.ProcessId) return new Verdict(Owner.Same); // the agent itself (a self-check, a test)
        return WindowsUserOf(pid) is { } sid
            ? new Verdict(sid == OwnSid.Value ? Owner.Same : Owner.Other, sid)
            : new Verdict(Owner.Other, "PID " + pid.ToString(CultureInfo.InvariantCulture));
    }

    /// <summary>
    /// The client's row (its local end is the connection's remote end, its remote end the agent's) and whether the agent's
    /// own row of the same connection is there. Addresses compare as plain IPv4 when IPv4-mapped.
    /// </summary>
    internal static (int? ClientPid, bool ServerSeen) FindConnection(IEnumerable<TcpRow> rows, IPEndPoint client, IPEndPoint server, int ownPid)
    {
        int? clientPid = null;
        var serverSeen = false;
        foreach (var row in rows)
        {
            if (Same(row.Local, client) && Same(row.Remote, server)) clientPid ??= row.Pid;
            else if (Same(row.Local, server) && Same(row.Remote, client) && row.Pid == ownPid) serverSeen = true;
        }
        return (clientPid, serverSeen);
    }

    private static bool Same(IPEndPoint a, IPEndPoint b) =>
        a.Port == b.Port && ListeningPorts.Plain(a.Address).Equals(ListeningPorts.Plain(b.Address));

    /// <summary>
    /// Decodes a <c>TCP_TABLE_OWNER_PID_ALL</c> table: a 4-byte row count, then fixed-size rows. Ports are in network
    /// byte order in the low 16 bits of their DWORD. Offsets: IPv4 local address 4, local port 8, remote address 12,
    /// remote port 16, pid 20; IPv6 local address 0, local port 20, remote address 24, remote port 44, pid 52.
    /// </summary>
    internal static List<TcpRow> ParseOwnerPidAll(ReadOnlySpan<byte> table, bool ipv6)
    {
        var rows = new List<TcpRow>();
        if (table.Length < 4) return rows;
        var count = BitConverter.ToUInt32(table[..4]);
        var rowSize = ipv6 ? ListeningPorts.Ipv6RowSize : ListeningPorts.Ipv4RowSize;
        var (localAt, localPortAt, remoteAt, remotePortAt, pidAt, length) = ipv6 ? (0, 20, 24, 44, 52, 16) : (4, 8, 12, 16, 20, 4);
        for (long i = 0; i < count; i++)
        {
            var start = 4 + i * rowSize;
            if (start + rowSize > table.Length) break;
            var row = table.Slice((int)start, rowSize);
            var local = new IPEndPoint(new IPAddress(row.Slice(localAt, length)), (row[localPortAt] << 8) | row[localPortAt + 1]);
            var remote = new IPEndPoint(new IPAddress(row.Slice(remoteAt, length)), (row[remotePortAt] << 8) | row[remotePortAt + 1]);
            rows.Add(new TcpRow(local, remote, BitConverter.ToInt32(row[pidAt..])));
        }
        return rows;
    }

    /// <summary>The agent's own user SID (Windows), read once.</summary>
    private static readonly Lazy<string?> OwnSid = new(() =>
    {
        if (!OperatingSystem.IsWindows()) return null;
        using var identity = WindowsIdentity.GetCurrent();
        return identity.User?.Value;
    });

    private const uint ProcessQueryLimitedInformation = 0x1000, TokenQuery = 0x0008;
    private const int TokenUserClass = 1;

    /// <summary>
    /// The user SID of a process's token, or null when the process or its token can't be opened (another account's or a
    /// system process; a same-user elevated process can be read from a non-elevated agent).
    /// </summary>
    private static string? WindowsUserOf(int pid)
    {
        if (!OperatingSystem.IsWindows() || pid <= 0) return null;
        var process = OpenProcess(ProcessQueryLimitedInformation, false, (uint)pid);
        if (process == 0) return null;
        try
        {
            if (!OpenProcessToken(process, TokenQuery, out var token)) return null;
            try
            {
                // TOKEN_USER: a SID_AND_ATTRIBUTES whose SID points into the same buffer
                GetTokenInformation(token, TokenUserClass, 0, 0, out var needed);
                if (needed <= 0 || needed > 4096) return null;
                var buffer = Marshal.AllocHGlobal(needed);
                try
                {
                    if (!GetTokenInformation(token, TokenUserClass, buffer, needed, out _)) return null;
                    return new SecurityIdentifier(Marshal.ReadIntPtr(buffer)).Value;
                }
                finally { Marshal.FreeHGlobal(buffer); }
            }
            finally { CloseHandle(token); }
        }
        finally { CloseHandle(process); }
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern nint OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint pid);
    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool OpenProcessToken(nint process, uint access, out nint token);
    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetTokenInformation(nint token, int infoClass, nint info, int length, out int returned);
    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(nint handle);

    /// <summary>
    /// Whether the user's <c>%USERPROFILE%\.wslconfig</c> sets <c>networkingMode=mirrored</c> under <c>[wsl2]</c>, the
    /// one setup in which a WSL2 program reaches the local port (see the class). Windows only; read at each use, which is
    /// only for a connection without a client row.
    /// </summary>
    internal static bool MirroredWslConfigured()
    {
        if (!OperatingSystem.IsWindows()) return false;
        var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".wslconfig");
        try { return File.Exists(path) && MirroredIn(File.ReadAllText(path)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>Reads <c>.wslconfig</c> text: <c>networkingMode</c> in the <c>[wsl2]</c> section, names case-insensitive.</summary>
    internal static bool MirroredIn(string text)
    {
        var section = "";
        var mirrored = false;
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line[0] is '#' or ';') continue;
            if (line[0] == '[')
            {
                section = line.TrimStart('[').Split(']')[0].Trim();
                continue;
            }
            var eq = line.IndexOf('=');
            if (eq <= 0 || !section.Equals("wsl2", StringComparison.OrdinalIgnoreCase)) continue;
            if (!line[..eq].Trim().Equals("networkingMode", StringComparison.OrdinalIgnoreCase)) continue;
            var value = line[(eq + 1)..].Split('#', ';')[0].Trim().Trim('"');
            mirrored = value.Equals("mirrored", StringComparison.OrdinalIgnoreCase); // the last one counts
        }
        return mirrored;
    }

    // ---- Linux: /proc/net/tcp and tcp6, whose rows carry the uid that made the socket ----

    [DllImport("libc", EntryPoint = "geteuid")]
    private static extern uint GetEuid();

    private static readonly Lazy<uint> OwnUid = new(GetEuid);

    /// <summary>What <see cref="FindInProcNetTcp"/> gives for a client socket that no program holds any more.</summary>
    internal const uint Orphan = uint.MaxValue;

    private static Verdict LinuxLookup(IPEndPoint client, IPEndPoint server)
    {
        var seen = false;
        foreach (var file in new[] { "/proc/net/tcp", "/proc/net/tcp6" })
        {
            string text;
            try { text = File.ReadAllText(file); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (file == "/proc/net/tcp") return new Verdict(Owner.Failed); // a kernel without IPv6 has no tcp6, which is fine
                continue;
            }
            var (uid, serverSeen) = FindInProcNetTcp(text, client, server);
            seen |= serverSeen;
            if (uid == Orphan) return new Verdict(Owner.Other);
            if (uid is { } found)
                return new Verdict(found == OwnUid.Value || found == 0 ? Owner.Same : Owner.Other,
                    "uid " + found.ToString(CultureInfo.InvariantCulture));
        }
        return new Verdict(seen ? Owner.NoClient : Owner.Gone);
    }

    /// <summary>
    /// Reads <c>/proc/net/tcp</c> or <c>tcp6</c> text: the uid of the client's row (its local end is the connection's
    /// remote end, its remote end the agent's) and whether the agent's own row is there. An IPv4 client of a dual-stack
    /// socket shows in <c>tcp6</c> as IPv4-mapped, so addresses compare as plain IPv4.
    /// </summary>
    internal static (uint? Uid, bool ServerSeen) FindInProcNetTcp(string text, IPEndPoint client, IPEndPoint server)
    {
        var serverSeen = false;
        foreach (var line in text.Split('\n'))
        {
            var cols = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (cols.Length < 10 || !cols[0].EndsWith(':')) continue; // the header row and torn lines
            if (ProcEndPoint(cols[1]) is not { } local || ProcEndPoint(cols[2]) is not { } remote) continue;
            if (Same(local, client) && Same(remote, server))
            {
                // a socket its program already closed (inode 0, a FIN_WAIT2 or TIME_WAIT leftover) shows uid 0, which is
                // no one's: it must not pass for root
                if (cols[9] != "0" && uint.TryParse(cols[7], NumberStyles.None, CultureInfo.InvariantCulture, out var uid))
                    return (uid, true);
                return (Orphan, true);
            }
            if (Same(local, server) && Same(remote, client)) serverSeen = true;
        }
        return (null, serverSeen);
    }

    private static IPEndPoint? ProcEndPoint(string text)
    {
        var parts = text.Split(':');
        if (parts.Length != 2 || ListeningPorts.ProcAddress(parts[0]) is not { } address) return null;
        return int.TryParse(parts[1], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var port) && port is >= 0 and <= 65535
            ? new IPEndPoint(address, port) : null;
    }
}
