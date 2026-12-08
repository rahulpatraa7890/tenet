using System.Diagnostics;

namespace Tenet.Tests.Shared;

/// <summary>
/// Makes a named pipe (FIFO) with <c>mkfifo</c>, for the tests of SPEC.md §7.1 step 3 and owner decision Q7
/// (2026-12-08): opening a FIFO for reading waits until a writer opens it, so Tenet must never open one. Linux and
/// macOS only.
/// </summary>
internal static class Fifo
{
    /// <summary>Creates a FIFO at <paramref name="path"/>; returns mkfifo's exit code.</summary>
    public static async Task<int> CreateAsync(string path)
    {
        var startInfo = new ProcessStartInfo("mkfifo") { UseShellExecute = false };
        startInfo.ArgumentList.Add(path);
        using var process = Process.Start(startInfo) ?? throw new InvalidOperationException("mkfifo did not start.");
        await process.WaitForExitAsync(TestContext.Current.CancellationToken);
        return process.ExitCode;
    }
}
