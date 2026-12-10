using System.Diagnostics;
using System.Text;
using static Tenet.Cli.Tests.Capture.SyntheticTranscript;

namespace Tenet.Cli.Tests.Capture;

/// <summary>
/// FR-1 and FR-3 through the real program (owner decision 2026-12-10, Gate 1): <c>tenet hook claude-code &lt;event&gt;</c> runs
/// as a child process, the executable built next to the tests, in a throw-away repository with a synthetic transcript, the
/// way Claude Code calls it. Every call exits 0 with no output (SPEC.md §3.1, §4.2): a corrupt transcript fails open.
/// </summary>
/// <remarks>
/// The real program keeps the real 2 s budget of SPEC.md §3.3, and this is the JIT build, whose start-up varies with the
/// machine's load. So the class runs alone (no other test of this assembly beside it), and a call that the budget stopped
/// (exit 1, "did not finish within", itself a fail-open outcome of §3.3) is made again, as the AI tool's next hook call
/// would; capture is idempotent (FR-1), so the outcome checked is that of a call that finished: exit 0 and its rows.
/// </remarks>
[Trait("Category", "Integration")]
[Collection(HookProcessCollection.Name)]
public sealed class HookProcessTests : IDisposable
{
    private const int MaximumAttempts = 15;

    private static readonly TimeSpan RetryPause = TimeSpan.FromSeconds(2);

    private static readonly TimeSpan ProcessTimeout = TimeSpan.FromSeconds(60);

    private readonly CaptureRepository repository = CaptureRepository.Create();

    private static CancellationToken Token => CaptureRepository.Token;

    public void Dispose() => repository.Dispose();

    // SPEC.md §10 FR-1: the session's transcript is captured through the hook as it grows: session-start reads what is
    // there, post-tool-use the lines added since, stop the rest; nothing is stored twice.
    [Fact]
    public async Task FR01_TenetHookProcess_WithAValidTranscript_ExitsZero_AndCapturesTheExpectedRows()
    {
        await WarmUpAsync();
        var file = Path.Combine(repository.Root, "src", "sum.ts");
        File.WriteAllText(
            repository.TranscriptPath,
            User("Create src/sum.ts with var.", 1) + Write(file, "var total = 0;\n", 2));

        var sessionStart = await HookAsync("session-start", repository.Payload("SessionStart", ",\"source\":\"startup\""));
        File.AppendAllText(repository.TranscriptPath, User("Use let, not var.", 3) + Edit(file, "var total = 0;", "let total = 0;", 4));
        var postToolUse = await HookAsync("post-tool-use", repository.Payload("PostToolUse", ",\"tool_name\":\"Edit\""));
        File.AppendAllText(repository.TranscriptPath, Reply("Done.", 5));
        var stop = await HookAsync("stop", repository.Payload("Stop", ",\"stop_hook_active\":false"));

        Assert.Equal((0, "", ""), sessionStart);
        Assert.Equal((0, "", ""), postToolUse);
        Assert.Equal((0, "", ""), stop);
        Assert.Equal(1L, await repository.ScalarAsync("SELECT COUNT(*) FROM sessions;"));
        Assert.Equal(5L, await repository.ScalarAsync("SELECT COUNT(*) FROM events;"));
        Assert.Equal(2L, await repository.ScalarAsync("SELECT COUNT(*) FROM events WHERE kind = 'user_msg';"));
        Assert.Equal(2L, await repository.ScalarAsync("SELECT COUNT(*) FROM events WHERE kind = 'edit';"));
        Assert.Equal(2L, await repository.ScalarAsync("SELECT COUNT(*) FROM ai_edits;"));
        Assert.Equal("src/sum.ts", await repository.ScalarAsync("SELECT DISTINCT file FROM ai_edits;"));
        Assert.Equal(Model, await repository.ScalarAsync("SELECT model FROM sessions;"));
        Assert.Equal("ended", await repository.ScalarAsync("SELECT status FROM sessions;"));
        Assert.Equal((long)new FileInfo(repository.TranscriptPath).Length, await repository.ScalarAsync("SELECT read_offset FROM sessions;"));
    }

    // SPEC.md §10 FR-3: a transcript with unknown fields, an unknown event kind and corrupt lines is ingested with
    // warnings and exit 0: the good lines are stored, the bad ones skipped and logged.
    [Fact]
    public async Task FR03_TenetHookProcess_WithCorruptLinesInTheTranscript_ExitsZero_StoresTheGoodLines_AndLogsTheRest()
    {
        await WarmUpAsync();
        var file = Path.Combine(repository.Root, "src", "sum.ts");
        using var transcript = new MemoryStream();
        Append(transcript, User("First message.", 1));
        Append(transcript, "{\"type\":\"user\",\"message\":{\"role\":\"user\",\"content\":\"cut off\n");
        transcript.Write([0xFF, 0xFE, 0x00, 0x7B, 0xC3, 0x28, 0x0A]);
        Append(transcript, "{\"type\":\"a-kind-from-the-future\",\"data\":{\"x\":[1,2,3]}}\n");
        Append(transcript, "{\"type\":\"user\",\"newField\":{\"nested\":true},\"message\":{\"role\":\"user\",\"content\":\"Second message.\",\"extra\":1},\"timestamp\":\"" + Time(2) + "\"}\n");
        Append(transcript, "not json at all\n");
        Append(transcript, Write(file, "let total = 0;\n", 3));
        File.WriteAllBytes(repository.TranscriptPath, transcript.ToArray());

        var result = await HookAsync("post-tool-use", repository.Payload("PostToolUse", ",\"tool_name\":\"Write\""));

        Assert.Equal((0, "", ""), result);
        Assert.Equal(3L, await repository.ScalarAsync("SELECT COUNT(*) FROM events;"));
        Assert.Equal(2L, await repository.ScalarAsync("SELECT COUNT(*) FROM events WHERE kind = 'user_msg';"));
        Assert.Equal(1L, await repository.ScalarAsync("SELECT COUNT(*) FROM ai_edits;"));
        Assert.Contains("was skipped", ReadLogs(), StringComparison.Ordinal);
    }

    // SPEC.md §4.2 fail open: a transcript of nothing but garbage is no crash; the hook exits 0 with no output, stores
    // nothing from it, and the next call still captures a good line appended after it.
    [Fact]
    public async Task FR03_TenetHookProcess_WithAnEntirelyCorruptTranscript_ExitsZero_AndKeepsWorking()
    {
        await WarmUpAsync();
        var garbage = new byte[4096];
        for (var i = 0; i < garbage.Length; i++)
        {
            garbage[i] = (byte)((i * 151 + 7) % 256);
        }

        File.WriteAllBytes(repository.TranscriptPath, garbage);

        var first = await HookAsync("post-tool-use", repository.Payload("PostToolUse"));
        File.AppendAllText(repository.TranscriptPath, "\n" + User("After the garbage.", 1));
        var second = await HookAsync("post-tool-use", repository.Payload("PostToolUse"));

        Assert.Equal((0, "", ""), first);
        Assert.Equal((0, "", ""), second);
        Assert.Equal(1L, await repository.ScalarAsync("SELECT COUNT(*) FROM sessions;"));
        Assert.Equal(1L, await repository.ScalarAsync("SELECT COUNT(*) FROM events;"));
        Assert.Equal("user_msg", await repository.ScalarAsync("SELECT kind FROM events;"));
    }

    private static void Append(MemoryStream stream, string text) => stream.Write(Encoding.UTF8.GetBytes(text));

    // The first start of a fresh build loads and scans the binaries; one call outside any repository (it does nothing)
    // pays that cost, so the measured calls run within the hook budget of SPEC.md §3.3.
    private static async Task WarmUpAsync() => await RunTenetAsync(["hook", "git", "post-commit"], [], Path.GetTempPath());

    /// <summary>
    /// Runs the hook; a call the 2 s budget stopped is made again (see the class remarks), at most
    /// <see cref="MaximumAttempts"/> times, after a pause that lets a burst of load from other test processes pass. Any
    /// other outcome, and every attempt's, must fail open: never exit 2.
    /// </summary>
    private async Task<(int ExitCode, string Stdout, string Stderr)> HookAsync(string hookEvent, byte[] payload)
    {
        for (var attempt = 1; ; attempt++)
        {
            var result = await RunTenetAsync(["hook", "claude-code", hookEvent], payload, repository.Root);
            Assert.NotEqual(2, result.ExitCode);
            var stoppedByTheBudget = result.ExitCode == 1 && result.Stderr.Contains("did not finish within", StringComparison.Ordinal);
            if (!stoppedByTheBudget || attempt == MaximumAttempts)
            {
                return result;
            }

            await Task.Delay(RetryPause, Token);
        }
    }

    private static async Task<(int ExitCode, string Stdout, string Stderr)> RunTenetAsync(string[] args, byte[] payload, string workingDirectory)
    {
        var startInfo = new ProcessStartInfo(TenetExecutable())
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            WorkingDirectory = workingDirectory,
        };
        foreach (var arg in args)
        {
            startInfo.ArgumentList.Add(arg);
        }

        using var process = Process.Start(startInfo) ?? throw new InvalidOperationException("tenet did not start.");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Token);
        timeout.CancelAfter(ProcessTimeout);
        var output = process.StandardOutput.ReadToEndAsync(timeout.Token);
        var error = process.StandardError.ReadToEndAsync(timeout.Token);
        await process.StandardInput.BaseStream.WriteAsync(payload, timeout.Token);
        process.StandardInput.Close();
        await process.WaitForExitAsync(timeout.Token);
        return (process.ExitCode, await output, await error);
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
