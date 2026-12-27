using System.Net;
using System.Net.Sockets;

/// <summary>Distinct loopback ports for the test fixtures of this run, taken from a fixed range rather than the OS's ephemeral pick.</summary>
/// <remarks>
/// Asking the OS for port 0 and closing the probe (#1653) lets Windows hand back a port it already gave out, late in a long
/// run, dozens of times in a row; holding the probes open made it worse on win-arm64. So the ports come from a counter
/// walking 20000-29999, below the default dynamic ranges of Windows and macOS (49152-65535) and Linux (32768-60999),
/// where the OS does not put the client ends of connections. Each port is bind-tested, skipped if something holds it,
/// and never handed out twice.
/// </remarks>
static class TestPorts
{
    private const int First = 20000, Last = 29999;
    // each test process starts somewhere else in the range, so two runs side by side (two test projects, two worktrees)
    // rarely walk the same ports; the bind test covers the times they do
    private static readonly PortRange Shared = new(First, Last, Environment.ProcessId * 7919);


    /// <summary>A free loopback port nobody else in this test run has been given, for a fixture that binds it itself (an MQTT broker).</summary>
    public static int Reserve() => Shared.Reserve();

    /// <summary>A started HTTP listener on a loopback port nobody else in this test run has been given.</summary>
    public static HttpListener Listen() => Shared.Listen();
}

/// <summary>Hands out the ports of one range in turn, from a start offset, skipping those that cannot be bound now.</summary>
sealed class PortRange
{
    private readonly Lock _gate = new();
    private readonly int _first, _size;
    private int _offset, _walked;

    public PortRange(int first, int last, int start)
    {
        _first = first;
        _size = last - first + 1;
        _offset = (int)((uint)start % (uint)_size);
    }

    public int Reserve()
    {
        lock (_gate)
        {
            while (Next() is { } port)
                if (CanBind(port)) return port;
            throw new IOException($"No free local test port left in {_first}-{_first + _size - 1}");
        }
    }

    public HttpListener Listen()
    {
        lock (_gate)
        {
            HttpListenerException? last = null;
            var refused = 0;
            // a listener that can never start (access denied) gives up soon with its reason, instead of using up the range
            while (refused < 32 && Next() is { } port)
            {
                // http.sys on Windows can share a port with other registrations, so a plain socket on it is checked first
                if (!CanBind(port)) continue;
                var listener = new HttpListener();
                listener.Prefixes.Add($"http://127.0.0.1:{port}/");
                try { listener.Start(); return listener; }
                // something took the port after the probe, or the OS reserves it (Windows excluded port ranges): any failure
                // to start tries the next one. macOS's managed listener reports "Address already in use" with a code none of
                // 48, 98, 10048 or 183, so the code is not checked
                catch (HttpListenerException ex)
                {
                    last = ex;
                    refused++;
                    try { listener.Close(); } catch (HttpListenerException) { }
                }
            }
            // the last refusal goes along, so a listener that can never start still says why
            throw new IOException($"Could not start a local HTTP test listener on a port in {_first}-{_first + _size - 1}", last);
        }
    }

    // the next port of the walk; a port once walked past is never offered again, whether it was handed out or skipped
    private int? Next()
    {
        if (_walked >= _size) return null;
        _walked++;
        var port = _first + _offset;
        _offset = (_offset + 1) % _size;
        return port;
    }

    internal static bool CanBind(int port)
    {
        // exclusive, so a socket already bound to the port on any address (also the wildcard) makes this fail on Windows
        var probe = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        try
        {
            if (OperatingSystem.IsWindows()) probe.ExclusiveAddressUse = true;
            probe.Bind(new IPEndPoint(IPAddress.Loopback, port));
            probe.Listen(1);
            return true;
        }
        catch (SocketException) { return false; }
        finally { probe.Dispose(); }
    }
}
