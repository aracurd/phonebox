using System.Net;
using System.Net.Sockets;
using Xunit;

public sealed class TestPortsTests
{
    [Fact]
    public async Task ConcurrentFixturesKeepDistinctBoundListeners()
    {
        var listeners = await Task.WhenAll(Enumerable.Range(0, 16).Select(_ => Task.Run(TestPorts.Listen)));
        try
        {
            Assert.Equal(16, listeners.Select(l => l.Prefixes.Single()).Distinct().Count());
            Assert.All(listeners, l => Assert.True(l.IsListening));
        }
        finally { foreach (var listener in listeners) listener.Close(); }
    }

    // #1653 (by @mehmetnadir): the OS's ephemeral pick could hand back an issued port many times in a row; the fixed range never does
    [Fact]
    public void ManyReservationsInARowAreDistinct()
    {
        var ports = Enumerable.Range(0, 200).Select(_ => TestPorts.Reserve()).ToList();
        Assert.Equal(ports.Count, ports.Distinct().Count());
        Assert.All(ports, p => Assert.InRange(p, 20000, 29999));
    }

    [Fact]
    public void ATakenPortInTheRangeIsSkipped()
    {
        // a range of its own, starting at a port this test holds, so the shared range of the other tests is not touched
        // (and a few ports after it, in case one of those is taken too)
        using var taken = HeldPort();
        var held = ((IPEndPoint)taken.LocalEndpoint).Port;
        var range = new PortRange(held, held + 7, 0);

        var reserved = range.Reserve();
        Assert.NotEqual(held, reserved);
        Assert.InRange(reserved, held + 1, held + 7);

        using var listener = range.Listen();
        Assert.True(listener.IsListening);
        Assert.DoesNotContain($":{held}/", listener.Prefixes.Single());
        Assert.DoesNotContain($":{reserved}/", listener.Prefixes.Single());
    }

    [Fact]
    public void ARangeThatRunsOutSaysSo()
    {
        using var taken = HeldPort();
        var held = ((IPEndPoint)taken.LocalEndpoint).Port;
        Assert.Throws<IOException>(() => new PortRange(held, held, 0).Reserve());
        Assert.Throws<IOException>(() => new PortRange(held, held, 0).Listen());
    }

    // the first port this test can hold in a block of its own: outside the shared 20000-29999 and below every OS's
    // dynamic range, so neither the other fixtures nor the OS's ephemeral picks walk it
    private static TcpListener HeldPort()
    {
        for (var port = 30100; port < 30190; port++)
        {
            if (!PortRange.CanBind(port)) continue;
            var l = new TcpListener(IPAddress.Loopback, port);
            try { l.Start(); return l; }
            catch (SocketException) { l.Dispose(); }
        }
        throw new IOException("No free port in 30100-30189 to hold");
    }
}
