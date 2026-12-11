using System.Diagnostics;
using Tenet.Cli.Tests.Capture;

namespace Tenet.Cli.Tests.Learn;

/// <summary>
/// DECISIONS P2-32 (a), the spike of T2.8 as a test: <c>tenet learn --detach</c> runs as a child process with piped
/// output, the way an AI tool or git runs a hook, and starts a background <c>tenet learn</c> that outlives it. The reader
/// of the parent's output must see end of file as soon as the parent exits, not when the background run ends: on
/// Windows a child inherits every inheritable handle, so without clearing the inherit flag of the standard handles the
/// background run would hold the pipe open. The background run is kept alive by a write lock the test holds on the
/// database (it waits the busy timeout for its lease), and its end is seen in the log. Runs on every system.
/// </summary>
[Trait("Category", "Integration")]
[Collection(HookProcessCollection.Name)]
public sealed class DetachedLearnProcessTests : IDisposable
{
    private const string OllamaConfig =
        "version: 1\nllm:\n  provider: ollama\n  small_model: small-model\n  strong_model: strong-model\n";

    private static readonly TimeSpan Generous = TimeSpan.FromSeconds(60);

    private readonly CaptureRepository repository = CaptureRepository.Create("version: 1\nlearning:\n  auto: false\n");
    private readonly string configFolder = Directory.CreateTempSubdirectory("tenet-tests-user-config-").FullName;

    public DetachedLearnProcessTests()
    {
        var folder = Directory.CreateDirectory(Path.Combine(configFolder, "tenet")).FullName;
        File.WriteAllText(Path.Combine(folder, "config.yml"), OllamaConfig);
    }

    public void Dispose()
    {
        repository.Dispose();
        Directory.Delete(configFolder, recursive: true);
    }

    [Fact]
    public async Task LearnDetach_TheParentsOutputEnds_WhileTheBackgroundRunIsStillRunning()
    {
        // A first, foreground run creates the database (nothing to learn, no LLM request).
        var first = await RunTenetAsync("learn");
        Assert.Equal(0, first.ExitCode);

        var clock = Stopwatch.StartNew();
        TimeSpan endOfOutput;
        TimeSpan backgroundEnded;
        await using (var holder = await repository.Connections.OpenAsync(CaptureRepository.Token))
        await using (var writeLock = holder.BeginTransaction(deferred: false))
        {
            var detached = await RunTenetAsync("learn", "--detach");
            endOfOutput = clock.Elapsed;

            Assert.Equal(0, detached.ExitCode);
            Assert.Contains("learn started in the background", detached.Stdout, StringComparison.Ordinal);

            // The background run cannot take its lease while the lock is held; it gives up after the busy timeout and logs it.
            while (!ReadLogs().Contains("tenet learn stopped", StringComparison.Ordinal))
            {
                Assert.True(clock.Elapsed < Generous, "the background tenet learn did not run.");
                await Task.Delay(50, CaptureRepository.Token);
            }

            backgroundEnded = clock.Elapsed;
        }

        await WaitUntilTheBackgroundRunExitedAsync();

        Assert.True(
            backgroundEnded - endOfOutput > TimeSpan.FromSeconds(1),
            $"the parent's output ended at {endOfOutput.TotalMilliseconds:F0} ms, the background run at {backgroundEnded.TotalMilliseconds:F0} ms: the background run held the output open.");
    }

    // Runs the built tenet with piped stdin, stdout and stderr, the user config folders pointed at the test's folder
    // (never the real one, R-TEST-4), and returns once both output pipes reached end of file and the process exited.
    private async Task<(int ExitCode, string Stdout, string Stderr)> RunTenetAsync(params string[] args)
    {
        var startInfo = new ProcessStartInfo(TenetExecutable())
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            WorkingDirectory = repository.Root,
        };
        startInfo.Environment["APPDATA"] = configFolder;
        startInfo.Environment["XDG_CONFIG_HOME"] = configFolder;
        startInfo.Environment["HOME"] = configFolder;
        foreach (var arg in args)
        {
            startInfo.ArgumentList.Add(arg);
        }

        using var process = Process.Start(startInfo) ?? throw new InvalidOperationException("tenet did not start.");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(CaptureRepository.Token);
        timeout.CancelAfter(Generous);
        try
        {
            process.StandardInput.Close();
            var output = process.StandardOutput.ReadToEndAsync(timeout.Token);
            var error = process.StandardError.ReadToEndAsync(timeout.Token);
            var texts = await Task.WhenAll(output, error);
            await process.WaitForExitAsync(timeout.Token);
            return (process.ExitCode, texts[0], texts[1]);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw;
        }
    }

    // The background run keeps its log file open until it exits; the repository is deleted only after that.
    private async Task WaitUntilTheBackgroundRunExitedAsync()
    {
        var deadline = DateTime.UtcNow + Generous;
        foreach (var path in Directory.GetFiles(Path.Combine(repository.Root, ".tenet", "logs")))
        {
            while (true)
            {
                try
                {
                    using var exclusive = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None);
                    break;
                }
                catch (IOException) when (DateTime.UtcNow < deadline)
                {
                    await Task.Delay(50, CaptureRepository.Token);
                }
            }
        }
    }

    private string ReadLogs()
    {
        var folder = Path.Combine(repository.Root, ".tenet", "logs");
        return Directory.Exists(folder)
            ? string.Concat(Directory.GetFiles(folder).Select(path =>
            {
                using var reader = new StreamReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
                return reader.ReadToEnd();
            }))
            : "";
    }

    private static string TenetExecutable()
    {
        var name = OperatingSystem.IsWindows() ? "tenet.exe" : "tenet";
        var path = Path.Combine(AppContext.BaseDirectory, name);
        Assert.True(File.Exists(path), $"{name} not found next to the tests in {AppContext.BaseDirectory}.");
        return path;
    }
}
