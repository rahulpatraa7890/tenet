using System.Diagnostics;
using System.Text.RegularExpressions;

namespace Tenet.Cli.Tests.Network;

/// <summary>What a program did under <see cref="ConnectTrace"/>: its exit code, its output, and every internet connect.</summary>
internal sealed record TracedRun(int ExitCode, string Stdout, string Stderr, IReadOnlyList<string> InternetConnects)
{
    public override string ToString() =>
        $"exit {ExitCode}\nstdout:\n{Stdout}\nstderr:\n{Stderr}\ninternet connects:\n{string.Join('\n', InternetConnects)}";
}

/// <summary>
/// Runs a program under <c>strace -f -e trace=connect</c> (SPEC.md §7.23; DECISIONS W4-f T4.14-1) and reports every
/// <c>connect</c> to an <c>AF_INET</c> or <c>AF_INET6</c> address made by it or by any process it starts (<c>-f</c> follows
/// git, ast-grep and the editor). A connect is counted whether it succeeded or not: trying is already a network use.
/// <c>AF_UNIX</c> and <c>AF_NETLINK</c> connects stay on the machine and are not counted. Linux only.
/// </summary>
internal static partial class ConnectTrace
{
    private const string StraceName = "strace";
    private static readonly TimeSpan ProcessTimeout = TimeSpan.FromSeconds(120);

    /// <summary>
    /// The full path of strace. Off Linux the test is skipped; on Linux without strace it fails on CI (CI=true), so the
    /// network test never passes there without running, and is skipped elsewhere with how to install it.
    /// </summary>
    public static string Strace()
    {
        if (!OperatingSystem.IsLinux())
        {
            Assert.Skip("The runtime network test runs on Linux only (SPEC.md §7.23): it needs strace.");
        }

        var found = (Environment.GetEnvironmentVariable("PATH") ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Select(folder => Path.Combine(folder, StraceName))
            .FirstOrDefault(File.Exists);
        if (found is not null)
        {
            return found;
        }

        const string Missing = "strace was not found on PATH; install it (for example `sudo apt-get install -y strace`).";
        if (Environment.GetEnvironmentVariable("CI") == "true")
        {
            Assert.Fail(Missing);
        }

        Assert.Skip(Missing);
        return "";
    }

    /// <summary>
    /// Runs <paramref name="program"/> with <paramref name="arguments"/> in <paramref name="workingDirectory"/> under strace,
    /// with <paramref name="input"/> on stdin and <paramref name="environment"/> added to this process's environment.
    /// </summary>
    public static async Task<TracedRun> RunAsync(
        string strace,
        string program,
        IReadOnlyList<string> arguments,
        string workingDirectory,
        string input = "",
        IReadOnlyDictionary<string, string>? environment = null)
    {
        var log = Path.Combine(Path.GetTempPath(), "tenet-tests-strace-" + Guid.NewGuid().ToString("N") + ".log");
        var startInfo = new ProcessStartInfo(strace)
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            WorkingDirectory = workingDirectory,
        };

        // --seccomp-bpf stops only at connect, so the hooks under trace keep close to their real speed.
        foreach (var argument in new[] { "-f", "--seccomp-bpf", "-e", "trace=connect", "-o", log, "--", program }.Concat(arguments))
        {
            startInfo.ArgumentList.Add(argument);
        }

        foreach (var (name, value) in environment ?? new Dictionary<string, string>())
        {
            startInfo.Environment[name] = value;
        }

        try
        {
            using var process = Process.Start(startInfo) ?? throw new InvalidOperationException("strace did not start.");
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
            timeout.CancelAfter(ProcessTimeout);
            try
            {
                var output = process.StandardOutput.ReadToEndAsync(timeout.Token);
                var error = process.StandardError.ReadToEndAsync(timeout.Token);
                await process.StandardInput.WriteAsync(input.AsMemory(), timeout.Token);
                process.StandardInput.Close();
                await process.WaitForExitAsync(timeout.Token);
                return new TracedRun(process.ExitCode, await output, await error, InternetConnects(File.ReadLines(log)).ToList());
            }
            catch (OperationCanceledException)
            {
                process.Kill(entireProcessTree: true);
                throw;
            }
        }
        finally
        {
            File.Delete(log);
        }
    }

    /// <summary>The lines of an strace log that are a connect to an IPv4 or IPv6 address.</summary>
    public static IEnumerable<string> InternetConnects(IEnumerable<string> lines) => lines.Where(line => InternetConnect().IsMatch(line));

    // `connect(<fd>, {sa_family=AF_INET, ...` or AF_INET6; a call split by another process (`<unfinished ...>`) keeps its
    // address on the first line, and the `<... connect resumed>` line has none, so each connect counts once.
    [GeneratedRegex(@"\bconnect\(\d+,\s*\{sa_family=AF_INET6?[,}]")]
    private static partial Regex InternetConnect();
}
