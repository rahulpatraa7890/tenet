using System.Net;
using System.Net.Sockets;

namespace Tenet.Cli.Tests.Network;

/// <summary>
/// The network test's detector on a real trace (SPEC.md §7.23; Linux only, see <see cref="NetworkProcessCollection"/>): a
/// connect or an unconnected send by a child process is seen, so a run with no network use means none was made, not that
/// none could be seen.
/// </summary>
[Trait("Category", NetworkProcessCollection.Category)]
[Collection(NetworkProcessCollection.Name)]
public sealed class ConnectTraceProcessTests
{
    // The positive control: a grandchild of the traced program (bash, then a second bash) opens a TCP connection to a
    // listener on the loopback interface; the trace must report it.
    [Fact]
    public async Task FR19_TheTrace_SeesATcpConnectOfAChildProcess()
    {
        var strace = ConnectTrace.Strace();
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;

        var run = await ConnectTrace.RunAsync(
            strace, "bash", ["-c", $"true; bash -c 'exec 3<>/dev/tcp/127.0.0.1/{port}'; true"], Path.GetTempPath());

        Assert.True(run.ExitCode == 0, run.ToString());
        var connect = Assert.Single(run.NetworkUses);
        Assert.Contains($"htons({port})", connect, StringComparison.Ordinal);
    }

    // The positive control for a send without a connect (DECISIONS W4-f T4.14-3): a grandchild (bash, then python3, which
    // every Ubuntu runner has) sends one UDP datagram on a socket it never connected, with sendto or sendmsg, to a
    // listener on the loopback interface; the trace must report the send.
    [Theory]
    [InlineData("sendto", "s.sendto(b'x', ('127.0.0.1', {0}))")]
    [InlineData("sendmsg", "s.sendmsg([b'x'], [], 0, ('127.0.0.1', {0}))")]
    public async Task FR19_TheTrace_SeesAnUnconnectedUdpSendOfAChildProcess(string call, string send)
    {
        var strace = ConnectTrace.Strace();
        using var listener = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        listener.Client.ReceiveTimeout = 10_000;
        var port = ((IPEndPoint)listener.Client.LocalEndPoint!).Port;
        var script = "import socket; s = socket.socket(socket.AF_INET, socket.SOCK_DGRAM); "
            + string.Format(System.Globalization.CultureInfo.InvariantCulture, send, port);

        var run = await ConnectTrace.RunAsync(
            strace, "bash", ["-c", $"true; python3 -c \"{script}\" || exit 1; true"], Path.GetTempPath());

        Assert.True(run.ExitCode == 0, run.ToString());
        var sent = Assert.Single(run.NetworkUses);
        Assert.Matches($@"^\d+\s+{call}\(", sent);
        Assert.Contains($"htons({port})", sent, StringComparison.Ordinal);
        IPEndPoint? from = null;
        Assert.Equal([(byte)'x'], listener.Receive(ref from));
    }

    // The negative control: a child process that only reads a file connects nowhere.
    [Fact]
    public async Task FR19_TheTrace_SeesNoConnect_WhenNoneIsMade()
    {
        var strace = ConnectTrace.Strace();

        var run = await ConnectTrace.RunAsync(strace, "bash", ["-c", "true; cat /dev/null; true"], Path.GetTempPath());

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Empty(run.NetworkUses);
    }
}
