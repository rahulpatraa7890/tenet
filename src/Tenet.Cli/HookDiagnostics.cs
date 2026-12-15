using System.Diagnostics;
using System.Text;
#pragma warning disable RS0030 // TEMPORARY diagnostic only; reverted before review

namespace Tenet.Cli;

// TEMPORARY CI diagnostic (fix/hook-timeout-windows): phase timings of one hook call, written only when
// TENET_DIAG_TIMINGS names a file. Reverted before review.
internal static class HookDiagnostics
{
    private static readonly StringBuilder Lines = new();
    private static long start;

    public static void Begin(long startTimestamp)
    {
        start = startTimestamp;
        var sinceProcessStart = DateTime.Now - Process.GetCurrentProcess().StartTime;
        Lines.Append("  os-start->main ").Append((int)sinceProcessStart.TotalMilliseconds).Append(" ms\n");
    }

    public static void Mark(string phase)
    {
        lock (Lines)
        {
            Lines.Append("  ").Append(phase).Append(' ').Append((int)Stopwatch.GetElapsedTime(start).TotalMilliseconds).Append(" ms\n");
        }
    }

    public static void Flush(string label)
    {
        if (Environment.GetEnvironmentVariable("TENET_DIAG_TIMINGS") is { Length: > 0 } path)
        {
            File.AppendAllText(path, DateTime.UtcNow.ToString("HH:mm:ss.fff", System.Globalization.CultureInfo.InvariantCulture) + " pid " + Environment.ProcessId + " " + label + "\n" + Lines);
        }
    }
}
