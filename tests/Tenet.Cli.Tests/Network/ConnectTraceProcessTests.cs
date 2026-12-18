using System.Net;
using System.Net.Sockets;

namespace Tenet.Cli.Tests.Network;

/// <summary>
/// The network test's detector on a real trace (SPEC.md §7.23; Linux only, see <see cref="NetworkProcessCollection"/>): a
/// connect by a child process is seen, so a run with no connect means none was made, not that none could be seen.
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
        var connect = Assert.Single(run.InternetConnects);
        Assert.Contains($"htons({port})", connect, StringComparison.Ordinal);
    }

    // The negative control: a child process that only reads a file connects nowhere.
    [Fact]
    public async Task FR19_TheTrace_SeesNoConnect_WhenNoneIsMade()
    {
        var strace = ConnectTrace.Strace();

        var run = await ConnectTrace.RunAsync(strace, "bash", ["-c", "true; cat /dev/null; true"], Path.GetTempPath());

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Empty(run.InternetConnects);
    }
}
