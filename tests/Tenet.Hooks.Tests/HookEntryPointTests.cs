using Tenet.Core.Hooks;
using Tenet.Core.Results;
using Tenet.Core.Storage;
using Tenet.Hooks.ClaudeCode;

namespace Tenet.Hooks.Tests;

/// <summary>
/// The top-level hook handler: Tenet's own time budget (SPEC.md §3.3, R-PERF-1) and fail open on any failure
/// (SPEC.md §4.2, AGENTS.md rule 11). Tenet must never break the user's AI tool.
/// </summary>
public sealed class HookEntryPointTests
{
    private const string Folder = "/work/demo";
    private const int TestTimeoutMs = 15_000;
    private static readonly TimeSpan ShortBudget = TimeSpan.FromMilliseconds(100);
    private static readonly TimeSpan FullBudget = TimeSpan.FromSeconds(2);
    private static readonly HookRequest Request = new GitHookRequest(HookEvent.PostCommit, Folder);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task WorkFinishes_ItsResponseIsWrittenByTheAdapter()
    {
        var adapter = new FakeAdapter();
        var response = HookResponse.Violations("tenet: 1 rule broken\n", hasBlockModeViolation: false);
        HookRequest? seen = null;
        var entry = new HookEntryPoint(adapter, (request, _) => { seen = request; return Done(response); }, FullBudget);

        var output = await RunAsync(entry);

        Assert.Same(Request, seen);
        Assert.Equal(FakeAdapter.Written(response), output);
        Assert.Same(Request, adapter.LastWrittenFor);
        Assert.Equal(("post-commit", Folder), adapter.LastRead);
    }

    [Fact]
    public async Task WorkThrows_FailsOpen_WithAOneLineWarningThatNamesOnlyTheErrorKind()
    {
        var entry = new HookEntryPoint(
            new FakeAdapter(),
            (_, _) => throw new InvalidOperationException("SECRET-MARKER\nsecond line"),
            FullBudget);

        var output = await RunAsync(entry);

        var warning = FakeAdapter.FailOpenWarningOf(output);
        Assert.StartsWith("tenet: ", warning, StringComparison.Ordinal);
        Assert.Contains("InvalidOperationException", warning, StringComparison.Ordinal);
        // R-ERR-5: an exception message may hold payload or transcript text, so it is never shown.
        Assert.DoesNotContain("SECRET-MARKER", warning, StringComparison.Ordinal);
        Assert.DoesNotContain('\n', warning);
    }

    [Fact]
    public async Task WorkFaultsAsynchronously_FailsOpen()
    {
        var entry = new HookEntryPoint(new FakeAdapter(), FaultLaterAsync, FullBudget);

        var output = await RunAsync(entry);

        Assert.Contains("IOException", FakeAdapter.FailOpenWarningOf(output), StringComparison.Ordinal);

        static async Task<Result<HookResponse>> FaultLaterAsync(HookRequest request, CancellationToken cancellationToken)
        {
            await Task.Yield();
            throw new IOException("database is locked");
        }
    }

    [Fact(Timeout = TestTimeoutMs)]
    public async Task WorkHonoursTheBudget_IsToldToStop_AndFailsOpen()
    {
        var stopped = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var entry = new HookEntryPoint(
            new FakeAdapter(),
            async (_, cancellationToken) =>
            {
                try
                {
                    await Task.Delay(Timeout.Infinite, cancellationToken);
                }
                finally
                {
                    stopped.TrySetResult(cancellationToken.IsCancellationRequested);
                }

                return Result<HookResponse>.Success(HookResponse.Nothing);
            },
            ShortBudget);

        var output = await RunAsync(entry);

        Assert.Equal("tenet: hook stopped: it did not finish within 100 ms; nothing more was done.", FakeAdapter.FailOpenWarningOf(output));
        // The work's own stop may run just after the entry point returns, so it is awaited (bounded by the test timeout).
        Assert.True(await stopped.Task.WaitAsync(Token), "The work must be told to stop when the budget runs out (SPEC.md §3.3).");
    }

    // Work that ignores its cancellation token (a stuck read, a blocked lock) must still not hold up the AI tool.
    [Fact(Timeout = TestTimeoutMs)]
    public async Task WorkIgnoresTheBudget_FailsOpenOnTimeAnyway()
    {
        var never = new TaskCompletionSource<Result<HookResponse>>();
        var entry = new HookEntryPoint(new FakeAdapter(), (_, _) => never.Task, ShortBudget);

        var output = await RunAsync(entry);

        Assert.Contains("did not finish within 100 ms", FakeAdapter.FailOpenWarningOf(output), StringComparison.Ordinal);
    }

    [Fact(Timeout = TestTimeoutMs)]
    public async Task WorkBlocksItsThread_FailsOpenOnTimeAnyway()
    {
        using var release = new ManualResetEventSlim();
        var entry = new HookEntryPoint(
            new FakeAdapter(),
            (_, _) =>
            {
                release.Wait(TimeSpan.FromSeconds(30));
                return Done(HookResponse.Nothing);
            },
            ShortBudget);

        try
        {
            var output = await RunAsync(entry);

            Assert.Contains("did not finish within 100 ms", FakeAdapter.FailOpenWarningOf(output), StringComparison.Ordinal);
        }
        finally
        {
            release.Set();
        }
    }

    [Fact]
    public async Task PayloadUnusable_FailsOpen_WithTheAdaptersReason_AndNoWorkIsDone()
    {
        var adapter = new FakeAdapter
        {
            Read = (_, _) => Task.FromResult(Result<HookRequest>.Failure(new Error(ErrorCode.HookPayloadInvalid, "the payload is not JSON."))),
        };
        var worked = false;
        var entry = new HookEntryPoint(adapter, (_, _) => { worked = true; return Done(HookResponse.Nothing); }, FullBudget);

        var output = await RunAsync(entry);

        Assert.Equal("tenet: hook skipped: the payload is not JSON.", FakeAdapter.FailOpenWarningOf(output));
        Assert.False(worked);
    }

    [Fact]
    public async Task ReadingThePayloadThrows_FailsOpen()
    {
        var adapter = new FakeAdapter { Read = (_, _) => throw new FormatException("SECRET-MARKER") };
        var entry = new HookEntryPoint(adapter, (_, _) => Done(HookResponse.Nothing), FullBudget);

        var output = await RunAsync(entry);

        Assert.Contains("FormatException", FakeAdapter.FailOpenWarningOf(output), StringComparison.Ordinal);
    }

    // The AI tool may never close stdin; reading the payload is inside the budget too.
    [Fact(Timeout = TestTimeoutMs)]
    public async Task StdinNeverEnds_FailsOpenOnTime()
    {
        var adapter = new ClaudeCodeHookAdapter();
        var entry = new HookEntryPoint(adapter, (_, _) => Done(HookResponse.Nothing), ShortBudget);
        using var stdin = new NeverEndingStream();

        var output = await entry.RunAsync("stop", stdin, Folder, Token);

        Assert.Equal(adapter.FailOpen("tenet: hook stopped: it did not finish within 100 ms; nothing more was done."), output);
    }

    [Fact]
    public async Task WritingTheResponseThrows_FailsOpen()
    {
        var adapter = new FakeAdapter { Write = _ => throw new InvalidOperationException() };
        var entry = new HookEntryPoint(adapter, (_, _) => Done(HookResponse.Nothing), FullBudget);

        var output = await RunAsync(entry);

        Assert.Contains("InvalidOperationException", FakeAdapter.FailOpenWarningOf(output), StringComparison.Ordinal);
    }

    // Even a stop from outside (the process being shut down) ends in the fail-open output, never an exception.
    [Fact(Timeout = TestTimeoutMs)]
    public async Task CallerCancels_FailsOpen()
    {
        var entry = new HookEntryPoint(
            new FakeAdapter(),
            async (_, cancellationToken) =>
            {
                await Task.Delay(Timeout.Infinite, cancellationToken);
                return Result<HookResponse>.Success(HookResponse.Nothing);
            },
            FullBudget);
        using var caller = CancellationTokenSource.CreateLinkedTokenSource(Token);
        caller.CancelAfter(ShortBudget);

        var output = await entry.RunAsync("post-commit", new MemoryStream(), Folder, caller.Token);

        // Only a real overrun says "did not finish within"; a stop from outside says what happened.
        Assert.Equal("tenet: hook stopped: it was cancelled; nothing more was done.", FakeAdapter.FailOpenWarningOf(output));
    }

    // Work that throws OperationCanceledException on its own, with no budget overrun and no cancellation, is an error.
    [Fact]
    public async Task WorkThrowsCancellationByItself_FailsOpen_AsAnErrorNotATimeout()
    {
        var entry = new HookEntryPoint(new FakeAdapter(), (_, _) => throw new OperationCanceledException(), FullBudget);

        var output = await RunAsync(entry);

        Assert.Equal(
            "tenet: hook stopped: internal error (OperationCanceledException); nothing more was done.",
            FakeAdapter.FailOpenWarningOf(output));
    }

    // A published tenet without its native SQLite library still fails open (SPEC.md §4.2), and the warning names the
    // missing library instead of a bare "internal error (TypeInitializationException)".
    [Fact]
    public async Task SqliteLibraryUnavailable_FailsOpen_NamingTheLibrary()
    {
        var missing = new SqliteLibraryUnavailableException(new DllNotFoundException("e_sqlite3"));
        var entry = new HookEntryPoint(new FakeAdapter(), (_, _) => throw missing, FullBudget);

        var output = await RunAsync(entry);

        Assert.Equal($"tenet: hook stopped: {missing.Message}; nothing more was done.", FakeAdapter.FailOpenWarningOf(output));
        Assert.StartsWith("the native SQLite library e_sqlite3 could not be loaded", missing.Message, StringComparison.Ordinal);
    }

    // R-PERF-1: a hook finishes within 2 s, so a longer or missing budget is a wiring bug.
    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(2_001)]
    public void BudgetOutsideZeroToTwoSeconds_IsRejected(int milliseconds)
    {
        Assert.Throws<ArgumentOutOfRangeException>(
            () => new HookEntryPoint(new FakeAdapter(), (_, _) => Done(HookResponse.Nothing), TimeSpan.FromMilliseconds(milliseconds)));
    }

    [Fact]
    public void InfiniteBudget_IsRejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(
            () => new HookEntryPoint(new FakeAdapter(), (_, _) => Done(HookResponse.Nothing), Timeout.InfiniteTimeSpan));
    }

    // An expected failure of the work (a locked database, a config error) fails open with its own message (SPEC.md §4.2).
    [Fact]
    public async Task WorkFails_FailsOpen_WithItsMessage()
    {
        var entry = new HookEntryPoint(
            new FakeAdapter(),
            (_, _) => Task.FromResult(Result<HookResponse>.Failure(new Error(ErrorCode.DatabaseBusy, "the database is locked."))),
            FullBudget);

        var output = await RunAsync(entry);

        Assert.Equal("tenet: hook stopped: the database is locked.", FakeAdapter.FailOpenWarningOf(output));
    }

    private static Task<HookOutput> RunAsync(HookEntryPoint entry) => entry.RunAsync("post-commit", new MemoryStream(), Folder, Token);

    private static Task<Result<HookResponse>> Done(HookResponse response) => Task.FromResult(Result<HookResponse>.Success(response));

    /// <summary>An adapter whose outputs say which of its members made them.</summary>
    private sealed class FakeAdapter : IHookAdapter
    {
        private const int FailOpenCode = 77;

        public Func<string, string, Task<Result<HookRequest>>> Read { get; init; } =
            (_, _) => Task.FromResult(Result<HookRequest>.Success(Request));

        public Func<HookResponse, HookOutput> Write { get; init; } = Written;

        public (string Event, string Folder)? LastRead { get; private set; }

        public HookRequest? LastWrittenFor { get; private set; }

        public string Tool => "fake";

        public static HookOutput Written(HookResponse response) => new(10, "written", response.ViolationMessage ?? "");

        public static string FailOpenWarningOf(HookOutput output)
        {
            Assert.Equal(FailOpenCode, output.ExitCode);
            return output.StandardError;
        }

        public Task<Result<HookRequest>> ReadRequestAsync(string hookEvent, Stream payload, string workingDirectory, CancellationToken cancellationToken)
        {
            LastRead = (hookEvent, workingDirectory);
            return Read(hookEvent, workingDirectory);
        }

        public HookOutput WriteResponse(HookRequest request, HookResponse response)
        {
            LastWrittenFor = request;
            return Write(response);
        }

        public HookOutput FailOpen(string warning) => new(FailOpenCode, "", warning);
    }

    /// <summary>stdin that the AI tool never closes, and whose reads ignore cancellation (as a console read can).</summary>
    private sealed class NeverEndingStream : Stream
    {
        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            new TaskCompletionSource<int>().Task;

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            new(new TaskCompletionSource<int>().Task);

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
