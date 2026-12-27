using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using PhoneBox.Agent;
using Xunit;

/// <summary>
/// The local port's check of which account's program is on the other end of a connection: the table parsing, the
/// decision with fake lookups, and real loopback connections from this test process and from curl, which run as the
/// same account and must pass.
/// </summary>
public sealed class LocalPeerTests
{
    private static readonly IPEndPoint Client = new(IPAddress.Loopback, 51234);
    private static readonly IPEndPoint Server = new(IPAddress.Loopback, 8765);

    // ---- /proc/net/tcp ----

    private const string Header = "  sl  local_address rem_address   st tx_queue rx_queue tr tm->when retrnsmt   uid  timeout inode\n";

    [Fact]
    public void ProcNetTcp_finds_the_client_row_and_its_uid()
    {
        // 127.0.0.1 is 0100007F (a little-endian word); 51234 = C822, 8765 = 223D
        var text = Header
            + "   0: 0100007F:223D 00000000:0000 0A 00000000:00000000 00:00000000 00000000  1000        0 11111 1 0000000000000000 100 0 0 10 0\n"
            + "   1: 0100007F:223D 0100007F:C822 01 00000000:00000000 00:00000000 00000000  1000        0 22222 1 0000000000000000 20 4 30 10 -1\n"
            + "   2: 0100007F:C822 0100007F:223D 01 00000000:00000000 00:00000000 00000000  1001        0 33333 1 0000000000000000 20 4 30 10 -1\n";
        Assert.Equal(((uint?)1001, true), LocalPeer.FindInProcNetTcp(text, Client, Server));
    }

    [Fact]
    public void ProcNetTcp_without_the_client_row_says_whether_the_agents_end_is_there()
    {
        var serverOnly = Header
            + "   1: 0100007F:223D 0100007F:C822 01 00000000:00000000 00:00000000 00000000  1000        0 22222 1 0000000000000000 20 4 30 10 -1\n";
        Assert.Equal(((uint?)null, true), LocalPeer.FindInProcNetTcp(serverOnly, Client, Server));
        Assert.Equal(((uint?)null, false), LocalPeer.FindInProcNetTcp(Header, Client, Server));
        // another loopback address on the same ports is another connection
        var other = Header
            + "   2: 0200007F:C822 0100007F:223D 01 00000000:00000000 00:00000000 00000000  1001        0 33333 1 0000000000000000 20 4 30 10 -1\n";
        Assert.Equal(((uint?)null, false), LocalPeer.FindInProcNetTcp(other, Client, Server));
    }

    [Fact]
    public void ProcNetTcp_reads_ipv6_and_ipv4_mapped_rows()
    {
        // ::1 is 00000000000000000000000001000000; ::ffff:127.0.0.1 is 0000000000000000FFFF00000100007F
        var v6 = Header
            + "   0: 00000000000000000000000001000000:C822 00000000000000000000000001000000:223D 01 00000000:00000000 00:00000000 00000000  1002        0 44444 1\n";
        Assert.Equal(((uint?)1002, true), LocalPeer.FindInProcNetTcp(v6, new IPEndPoint(IPAddress.IPv6Loopback, 51234),
            new IPEndPoint(IPAddress.IPv6Loopback, 8765)));
        var mapped = Header
            + "   0: 0000000000000000FFFF00000100007F:C822 0000000000000000FFFF00000100007F:223D 01 00000000:00000000 00:00000000 00000000  1003        0 55555 1\n";
        Assert.Equal(((uint?)1003, true), LocalPeer.FindInProcNetTcp(mapped, Client, Server));
        // and the other way round: the connection seen as IPv4-mapped, the row as plain IPv4
        var plain = Header
            + "   2: 0100007F:C822 0100007F:223D 01 00000000:00000000 00:00000000 00000000  1004        0 33333 1\n";
        Assert.Equal(((uint?)1004, true), LocalPeer.FindInProcNetTcp(plain, new IPEndPoint(IPAddress.Loopback.MapToIPv6(), 51234),
            new IPEndPoint(IPAddress.Loopback.MapToIPv6(), 8765)));
    }

    [Fact]
    public void ProcNetTcp_an_orphaned_client_socket_is_not_root()
    {
        // a socket its program closed: TIME_WAIT (06) or FIN_WAIT2 (05) with uid 0 and inode 0
        var text = Header
            + "   2: 0100007F:C822 0100007F:223D 06 00000000:00000000 03:00001770 00000000     0        0 0 3 0000000000000000\n";
        Assert.Equal(((uint?)LocalPeer.Orphan, true), LocalPeer.FindInProcNetTcp(text, Client, Server));
    }

    [Fact]
    public void ProcNetTcp_skips_torn_lines()
    {
        var text = Header + "   2: 0100007F:C822 0100007F:223D 01\n   3: garbage\n";
        Assert.Equal(((uint?)null, false), LocalPeer.FindInProcNetTcp(text, Client, Server));
    }

    // ---- the Windows table ----

    private static byte[] V4Table(params (IPEndPoint Local, IPEndPoint Remote, int Pid)[] rows)
    {
        var table = new byte[4 + rows.Length * 24];
        BitConverter.GetBytes((uint)rows.Length).CopyTo(table, 0);
        for (var i = 0; i < rows.Length; i++)
        {
            var at = 4 + i * 24;
            BitConverter.GetBytes(5).CopyTo(table, at); // ESTABLISHED
            rows[i].Local.Address.GetAddressBytes().CopyTo(table, at + 4);
            (table[at + 8], table[at + 9]) = ((byte)(rows[i].Local.Port >> 8), (byte)rows[i].Local.Port);
            rows[i].Remote.Address.GetAddressBytes().CopyTo(table, at + 12);
            (table[at + 16], table[at + 17]) = ((byte)(rows[i].Remote.Port >> 8), (byte)rows[i].Remote.Port);
            BitConverter.GetBytes(rows[i].Pid).CopyTo(table, at + 20);
        }
        return table;
    }

    private static byte[] V6Table(params (IPEndPoint Local, IPEndPoint Remote, int Pid)[] rows)
    {
        var table = new byte[4 + rows.Length * 56];
        BitConverter.GetBytes((uint)rows.Length).CopyTo(table, 0);
        for (var i = 0; i < rows.Length; i++)
        {
            var at = 4 + i * 56;
            rows[i].Local.Address.GetAddressBytes().CopyTo(table, at);
            (table[at + 20], table[at + 21]) = ((byte)(rows[i].Local.Port >> 8), (byte)rows[i].Local.Port);
            rows[i].Remote.Address.GetAddressBytes().CopyTo(table, at + 24);
            (table[at + 44], table[at + 45]) = ((byte)(rows[i].Remote.Port >> 8), (byte)rows[i].Remote.Port);
            BitConverter.GetBytes(5).CopyTo(table, at + 48);
            BitConverter.GetBytes(rows[i].Pid).CopyTo(table, at + 52);
        }
        return table;
    }

    [Fact]
    public void Windows_table_gives_the_client_pid_and_the_agents_own_row()
    {
        var listener = new IPEndPoint(IPAddress.Any, 0);
        var table = V4Table((Server, listener, 100), (Server, Client, 100), (Client, Server, 4242));
        var rows = LocalPeer.ParseOwnerPidAll(table, ipv6: false);
        Assert.Equal(3, rows.Count);
        Assert.Equal(new LocalPeer.TcpRow(Client, Server, 4242), rows[2]);
        Assert.Equal(((int?)4242, true), LocalPeer.FindConnection(rows, Client, Server, ownPid: 100));
        // the agent's end alone: a client with no Windows process (WSL2 mirrored)
        Assert.Equal(((int?)null, true), LocalPeer.FindConnection(LocalPeer.ParseOwnerPidAll(V4Table((Server, Client, 100)), false),
            Client, Server, ownPid: 100));
        // the agent's end must be the agent's: another process's row does not count
        Assert.Equal(((int?)null, false), LocalPeer.FindConnection(LocalPeer.ParseOwnerPidAll(V4Table((Server, Client, 7)), false),
            Client, Server, ownPid: 100));
        // a truncated table stops at the last whole row
        Assert.Equal(2, LocalPeer.ParseOwnerPidAll(table.AsSpan(0, table.Length - 1), false).Count);
    }

    [Fact]
    public void Windows_ipv6_table_is_read_at_its_own_offsets()
    {
        var client = new IPEndPoint(IPAddress.IPv6Loopback, 50001);
        var server = new IPEndPoint(IPAddress.IPv6Loopback, 8765);
        var rows = LocalPeer.ParseOwnerPidAll(V6Table((server, client, 100), (client, server, 31337)), ipv6: true);
        Assert.Equal(new LocalPeer.TcpRow(client, server, 31337), rows[1]);
        Assert.Equal(((int?)31337, true), LocalPeer.FindConnection(rows, client, server, ownPid: 100));
    }

    // ---- .wslconfig ----

    [Theory]
    [InlineData("[wsl2]\nnetworkingMode=mirrored\n", true)]
    [InlineData("[WSL2]\r\n  NetworkingMode = Mirrored # the new one\r\n", true)]
    [InlineData("[wsl2]\nnetworkingMode=\"mirrored\"\n", true)]
    [InlineData("[wsl2]\nnetworkingMode=nat\n", false)]
    [InlineData("[wsl2]\n# networkingMode=mirrored\n", false)]
    [InlineData("[experimental]\nnetworkingMode=mirrored\n", false)]
    [InlineData("[wsl2]\nnetworkingMode=mirrored\nnetworkingMode=nat\n", false)]
    [InlineData("[wsl2]\nmemory=8GB\nprocessors=4\n\n[experimental]\nautoMemoryReclaim=gradual\n", false)]
    [InlineData("", false)]
    public void Wslconfig_mirrored_networking_is_read(string text, bool mirrored) =>
        Assert.Equal(mirrored, LocalPeer.MirroredIn(text));

    // ---- the decision ----

    private static async Task<(bool Allowed, int Calls, int Waits)> Decide(bool mirrored, params LocalPeer.Owner[] answers)
    {
        var calls = 0;
        var waits = 0;
        var decision = await LocalPeer.DecideAsync(() => new LocalPeer.Verdict(answers[Math.Min(calls++, answers.Length - 1)]),
            () => mirrored, _ => { waits++; return Task.CompletedTask; });
        return (decision.Allowed, calls, waits);
    }

    [Fact]
    public async Task Decision_same_account_passes_and_another_is_refused_at_once()
    {
        Assert.Equal((true, 1, 0), await Decide(false, LocalPeer.Owner.Same));
        Assert.Equal((false, 1, 0), await Decide(true, LocalPeer.Owner.Other));
    }

    [Fact]
    public async Task Decision_looks_again_once_when_the_connection_was_not_found()
    {
        Assert.Equal((true, 2, 1), await Decide(false, LocalPeer.Owner.Gone, LocalPeer.Owner.Same));
        Assert.Equal((true, 2, 1), await Decide(false, LocalPeer.Owner.NoClient, LocalPeer.Owner.Same));
        Assert.Equal((false, 2, 1), await Decide(true, LocalPeer.Owner.Gone, LocalPeer.Owner.Gone));
        Assert.Equal((false, 2, 1), await Decide(false, LocalPeer.Owner.NoClient, LocalPeer.Owner.Other));
    }

    [Fact]
    public async Task Decision_a_connection_without_a_client_passes_only_with_mirrored_wsl()
    {
        Assert.Equal((true, 2, 1), await Decide(true, LocalPeer.Owner.NoClient, LocalPeer.Owner.NoClient));
        Assert.Equal((false, 2, 1), await Decide(false, LocalPeer.Owner.NoClient, LocalPeer.Owner.NoClient));
    }

    [Fact]
    public async Task Decision_a_table_that_cannot_be_read_lets_the_connection_through()
    {
        // nothing says the program is another account's, and refusing would lock the user out of the settings page
        Assert.Equal((true, 2, 1), await Decide(false, LocalPeer.Owner.Failed));
        var decision = await LocalPeer.DecideAsync(() => throw new InvalidOperationException(), () => false, _ => Task.CompletedTask);
        Assert.True(decision.Allowed);
        Assert.Equal(LocalPeer.Owner.Failed, decision.Verdict.Owner);
        // a second look that finds another account still refuses
        Assert.Equal((false, 2, 1), await Decide(false, LocalPeer.Owner.Failed, LocalPeer.Owner.Other));
    }

    [Fact]
    public async Task Decision_a_failing_wsl_check_refuses()
    {
        var decision = await LocalPeer.DecideAsync(() => new LocalPeer.Verdict(LocalPeer.Owner.NoClient), () => throw new IOException(),
            _ => Task.CompletedTask);
        Assert.False(decision.Allowed);
    }

    // ---- real connections ----

    private static async Task<(WebApplication App, int Port)> StartAsync(Func<IPEndPoint, IPEndPoint, LocalPeer.Verdict>? lookup = null,
        ILogger? log = null)
    {
        for (var attempt = 0; ; attempt++)
        {
            var port = UsbLink.FreeLoopbackPort();
            var builder = WebApplication.CreateSlimBuilder();
            builder.Logging.ClearProviders();
            builder.WebHost.ConfigureKestrel(k =>
                k.Listen(IPAddress.Loopback, port, l => l.Use(LocalPeer.Gate(() => log ?? NullLogger.Instance, lookup, () => false))));
            var app = builder.Build();
            app.MapGet("/ping", () => Results.Text("pong"));
            try
            {
                await app.StartAsync();
                return (app, port);
            }
            catch (IOException) when (attempt < 5) { await app.DisposeAsync(); /* the port was taken between picking and binding */ }
        }
    }

    [Fact]
    public async Task A_connection_from_this_process_passes_the_real_check()
    {
        var (app, port) = await StartAsync();
        await using var _ = app;
        using var http = new HttpClient(new SocketsHttpHandler { UseProxy = false }) { Timeout = TimeSpan.FromSeconds(20) };
        Assert.Equal("pong", await http.GetStringAsync($"http://127.0.0.1:{port}/ping"));
    }

    [Fact]
    public async Task A_connection_from_another_program_of_this_account_passes_the_real_check()
    {
        // curl is another process of the same account: on Windows its token's SID is read, on Linux its socket's uid
        var curl = OperatingSystem.IsWindows() ? Path.Combine(Environment.SystemDirectory, "curl.exe")
            : File.Exists("/usr/bin/curl") ? "/usr/bin/curl" : null;
        if (curl is null || !File.Exists(curl)) return; // no curl on this runner: the in-process test above still ran
        var (app, port) = await StartAsync();
        await using var _ = app;
        var start = new ProcessStartInfo(curl) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (var arg in new[] { "-s", "--noproxy", "*", "--max-time", "15", $"http://127.0.0.1:{port}/ping" }) start.ArgumentList.Add(arg);
        using var process = Process.Start(start)!;
        var output = await process.StandardOutput.ReadToEndAsync();
        await process.WaitForExitAsync();
        Assert.Equal("pong", output);
    }

    [Fact]
    public async Task The_real_lookup_finds_this_processs_own_connection()
    {
        if (!OperatingSystem.IsWindows() && !OperatingSystem.IsLinux()) return; // macOS is not looked up (see LocalPeer)
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, ((IPEndPoint)listener.LocalEndpoint).Port);
        using var accepted = await listener.AcceptSocketAsync();
        var verdict = LocalPeer.Lookup((IPEndPoint)accepted.RemoteEndPoint!, (IPEndPoint)accepted.LocalEndPoint!);
        Assert.Equal(LocalPeer.Owner.Same, verdict.Owner);
    }

    [Fact]
    public async Task A_connection_from_another_account_is_closed_before_any_http()
    {
        var log = new ListLogger();
        var lookups = 0;
        var (app, port) = await StartAsync((_, _) =>
        {
            Interlocked.Increment(ref lookups);
            return new LocalPeer.Verdict(LocalPeer.Owner.Other, "S-1-5-21-1-2-3-1002");
        }, log);
        await using var _ = app;
        using var http = new HttpClient(new SocketsHttpHandler { UseProxy = false }) { Timeout = TimeSpan.FromSeconds(20) };
        // the request fails: wrapped by HttpClient, or on macOS sometimes the socket's own error (EINVAL) for a socket the
        // agent closed at once
        foreach (var attempt in new[] { 1, 2 })
        {
            var refused = await Record.ExceptionAsync(() => http.GetStringAsync($"http://127.0.0.1:{port}/ping"));
            Assert.True(refused is HttpRequestException or SocketException or IOException, $"attempt {attempt}: {refused}");
            // and it was the owner check that refused it, not some other failure
            Assert.True(Volatile.Read(ref lookups) >= attempt, $"attempt {attempt}: the connection never reached the owner check");
        }
        // one line per account, not per connection
        var line = Assert.Single(log.Lines);
        Assert.Contains("refused a connection to the local port from another account's program", line);
        Assert.Contains("S-1-5-21-1-2-3-1002", line);
    }

    private sealed class ListLogger : ILogger
    {
        public readonly List<string> Lines = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            lock (Lines) Lines.Add(formatter(state, exception));
        }
    }
}
