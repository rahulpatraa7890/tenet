using System.Collections;
using System.Diagnostics;
using System.Runtime.Versioning;

namespace Tenet.Cli.Tests.Benchmark;

/// <summary>
/// Runs the native AOT <c>tenet</c> (<see cref="HookProcessExecutable"/>) as a child process, the way a hook or a CI step
/// starts it, and times it from just before the start to its exit with all its output read. The user config folders
/// point at an empty folder, so the real user config is never read (R-TEST-4).
/// </summary>
internal sealed class TimedTenet(string executable, string emptyConfigFolder)
{
    private static readonly TimeSpan ProcessTimeout = TimeSpan.FromSeconds(60);

    /// <summary>One run of <c>tenet <paramref name="args"/></c> in <paramref name="workingDirectory"/>.</summary>
    public async Task<TimedRun> RunAsync(string[] args, byte[] stdin, string workingDirectory, CancellationToken cancellationToken)
    {
        var startInfo = new ProcessStartInfo(executable)
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            WorkingDirectory = workingDirectory,
        };
        foreach (var (name, value) in ConfigFolders())
        {
            startInfo.Environment[name] = value;
        }

        foreach (var arg in args)
        {
            startInfo.ArgumentList.Add(arg);
        }

        var clock = Stopwatch.StartNew();
        using var process = Process.Start(startInfo) ?? throw new InvalidOperationException("tenet did not start.");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(ProcessTimeout);
        try
        {
            var output = process.StandardOutput.ReadToEndAsync(timeout.Token);
            var error = process.StandardError.ReadToEndAsync(timeout.Token);
            await process.StandardInput.BaseStream.WriteAsync(stdin, timeout.Token);
            process.StandardInput.Close();
            await process.WaitForExitAsync(timeout.Token);
            var stdout = await output;
            var stderr = await error;
            clock.Stop();
            return new TimedRun(process.ExitCode, stdout, stderr, clock.Elapsed);
        }
        catch (OperationCanceledException)
        {
            // A hung tenet (and any git or ast-grep it started) must not outlive the test.
            process.Kill(entireProcessTree: true);
            throw;
        }
    }

    /// <summary>The same run started by <see cref="PosixSpawnLauncher"/>, for the hook start on macOS (SPEC.md §7.23).</summary>
    [SupportedOSPlatform("macos")]
    public TimedRun RunSpawned(string[] args, byte[] stdin, string workingDirectory, CancellationToken cancellationToken)
    {
        var environment = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (DictionaryEntry variable in Environment.GetEnvironmentVariables())
        {
            environment[(string)variable.Key] = (string?)variable.Value ?? "";
        }

        foreach (var (name, value) in ConfigFolders())
        {
            environment[name] = value;
        }

        return new PosixSpawnLauncher(ProcessTimeout).Run(executable, args, environment, stdin, workingDirectory, cancellationToken);
    }

    private (string Name, string Value)[] ConfigFolders() => [("APPDATA", emptyConfigFolder), ("XDG_CONFIG_HOME", emptyConfigFolder)];
}

/// <summary>One timed run: exit code, output and wall-clock time.</summary>
internal sealed record TimedRun(int ExitCode, string Stdout, string Stderr, TimeSpan Elapsed);
