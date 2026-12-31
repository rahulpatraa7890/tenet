using System.Diagnostics;

namespace Tenet.Agent.Tests.Llm;

/// <summary>The test server itself: a test that ends before the server's accept loop is waiting must not fail.</summary>
public sealed class LocalHttpServerTests
{
    // The loop could be between its stop check and its next accept when the listener stopped ("Not listening").
    [Fact]
    public async Task Dispose_WhileTheAcceptLoopIsStarting_DoesNotThrow()
    {
        for (var i = 0; i < 3000; i++)
        {
            var server = new LocalHttpServer(_ => null);
            var start = Stopwatch.GetTimestamp();
            while (Stopwatch.GetElapsedTime(start).TotalMicroseconds < i % 60)
            {
                // Moves the dispose across the few microseconds in which the loop starts.
            }

            await server.DisposeAsync();
        }
    }
}
