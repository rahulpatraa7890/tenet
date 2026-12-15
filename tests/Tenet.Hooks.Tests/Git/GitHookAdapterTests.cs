using Tenet.Core.Hooks;
using Tenet.Hooks.Git;

namespace Tenet.Hooks.Tests.Git;

public sealed class GitHookAdapterTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("pre-commit", HookEvent.PreCommit)]
    [InlineData("post-commit", HookEvent.PostCommit)]
    public async Task Request_IsTheEventInTheFolderGitRanTheHookIn(string hookEvent, HookEvent expected)
    {
        using var payload = new MemoryStream();
        var folder = Path.GetTempPath();

        var result = await new GitHookAdapter().ReadRequestAsync(hookEvent, payload, folder, Token);

        Assert.Equal(new GitHookRequest(expected, folder), result.Value);
    }

    // git gives these hooks no payload. When a person runs the hook by hand, stdin is the terminal, and reading it
    // would wait for input until the time budget ran out, so the adapter must never touch it.
    [Fact]
    public async Task Stdin_IsNeverRead()
    {
        using var payload = new UnreadableStream();

        var result = await new GitHookAdapter().ReadRequestAsync("pre-commit", payload, Path.GetTempPath(), Token);

        Assert.True(result.IsSuccess);
    }

    // SPEC.md §4.2 (DECISIONS W4-f T4.6-4): pre-commit prints the developer's notes after the message; notes alone never
    // stop the commit.
    [Theory]
    [InlineData(true, 1, "tenet: 1 rule broken\nmsg\ntenet: a note\n")]
    [InlineData(false, 0, "tenet: 1 rule broken\nmsg\ntenet: a note\n")]
    public void FR11_PreCommit_PrintsTheMessage_ThenTheNotes(bool block, int exitCode, string stderr)
    {
        var response = HookResponse.Violations("tenet: 1 rule broken\nmsg\n", block).WithDeveloperNotes("tenet: a note\n");

        var output = new GitHookAdapter().WriteResponse(new GitHookRequest(HookEvent.PreCommit, Path.GetTempPath()), response);

        Assert.Equal(new HookOutput(exitCode, "", stderr), output);
    }

    [Fact]
    public void FR11_PreCommit_NotesAlone_ArePrinted_AndExitZero()
    {
        var response = HookResponse.Nothing.WithDeveloperNotes("tenet: a note\n");

        var output = new GitHookAdapter().WriteResponse(new GitHookRequest(HookEvent.PreCommit, Path.GetTempPath()), response);

        Assert.Equal(new HookOutput(0, "", "tenet: a note\n"), output);
    }

    [Fact]
    public void FR11_PostCommit_PrintsNoNotes()
    {
        var response = HookResponse.Nothing.WithDeveloperNotes("tenet: a note\n");

        var output = new GitHookAdapter().WriteResponse(new GitHookRequest(HookEvent.PostCommit, Path.GetTempPath()), response);

        Assert.Equal(new HookOutput(0, "", ""), output);
    }

    private sealed class UnreadableStream : MemoryStream
    {
        public override int Read(byte[] buffer, int offset, int count) => throw new InvalidOperationException("stdin was read");

        public override int Read(Span<byte> buffer) => throw new InvalidOperationException("stdin was read");

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("stdin was read");

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("stdin was read");
    }
}
