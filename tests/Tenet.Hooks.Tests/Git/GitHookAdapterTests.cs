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
