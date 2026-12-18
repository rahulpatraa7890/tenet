using Tenet.Cli.Handoff;
using Tenet.Cli.Tests.Capture;
using Tenet.Cli.Tests.Learn;
using Tenet.Core.Capture;
using Tenet.Core.Config;
using Tenet.Core.Handoff;
using Tenet.Core.Results;

namespace Tenet.Cli.Tests.Handoff;

/// <summary>
/// <c>tenet handoff</c> (SPEC.md §2, §4, §7.10; FR-14; DECISIONS W4-f T5.4-5): prints the handoff rendered from the
/// database with the hooks' renderer and writes nothing. One test per exit code.
/// </summary>
[Trait("Category", "Integration")]
public sealed class HandoffVerbTests : IDisposable
{
    private const string NoSession = "# Handoff\nNo session in the last 7 days.\n";

    private readonly CaptureRepository repository = CaptureRepository.Create();
    private readonly string configFolder = Directory.CreateTempSubdirectory("tenet-tests-user-config-").FullName;

    private static CancellationToken Token => CaptureRepository.Token;

    private string HandoffPath => Path.Combine(repository.Root, ".tenet", "HANDOFF.md");

    public void Dispose()
    {
        repository.Dispose();
        Directory.Delete(configFolder, recursive: true);
    }

    [Fact]
    public void FR14_PrintsWhatTheHookWrote_AndWritesNothing()
    {
        repository.WriteFixtureTranscript("todo-write.jsonl");
        Assert.Equal(0, repository.Hook("claude-code", "post-tool-use", repository.Payload("PostToolUse")).ExitCode);
        var written = File.ReadAllText(HandoffPath);
        File.Delete(HandoffPath);

        var (exitCode, stdout, stderr) = Run(repository.Root);

        Assert.Equal((0, written, ""), (exitCode, stdout, stderr));
        Assert.False(File.Exists(HandoffPath));
    }

    // No database yet is no data; the database is not created.
    [Fact]
    public void FR14_NoSession_SaysSo_ExitZero()
    {
        Assert.Equal((0, NoSession, ""), Run(repository.Root));
        Assert.False(File.Exists(repository.DatabasePath));
        Assert.False(File.Exists(HandoffPath));
    }

    [Fact]
    public void FR14_NoTenetFolder_IsExitTwo()
    {
        var outside = Directory.CreateTempSubdirectory("tenet-tests-no-tenet-").FullName;
        try
        {
            var (exitCode, stdout, stderr) = Run(outside);

            Assert.Equal(2, exitCode);
            Assert.Equal("", stdout);
            Assert.StartsWith("tenet: no Tenet repository here", stderr, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(outside, recursive: true);
        }
    }

    [Fact]
    public void FR14_AnInvalidConfig_IsExitTwo()
    {
        File.WriteAllText(Path.Combine(repository.Root, ".tenet", "config.yml"), "version: 1\nunknown_key: 1\n");

        var (exitCode, stdout, stderr) = Run(repository.Root);

        Assert.Equal(2, exitCode);
        Assert.Equal("", stdout);
        Assert.StartsWith("tenet handoff: ", stderr, StringComparison.Ordinal);
    }

    [Fact]
    public async Task FR14_ABusyDatabase_IsExitOne()
    {
        var busy = new Error(ErrorCode.DatabaseBusy, "the database is locked \u001b[2J");

        var (exitCode, stdout, stderr) = await RunHandlerAsync(Result<IHandoffWriter?>.Success(new FailingWriter(busy)));
        var (openExitCode, _, _) = await RunHandlerAsync(Result<IHandoffWriter?>.Failure(busy));

        Assert.Equal((1, "", "tenet handoff: the database is locked \\x1B[2J\n"), (exitCode, stdout, stderr));
        Assert.Equal(1, openExitCode);
    }

    [Fact]
    public async Task FR14_AnInternalFailure_IsExitThree()
    {
        var failure = new Error(ErrorCode.DatabaseInvalid, "not a database");

        var (exitCode, stdout, stderr) = await RunHandlerAsync(Result<IHandoffWriter?>.Success(new FailingWriter(failure)));

        Assert.Equal((3, "", "tenet handoff: not a database\n"), (exitCode, stdout, stderr));
    }

    // DECISIONS T4.9-a3, T5.4-a7: a database Tenet refuses to open (a link, tracked by git, or newer than Tenet) is a setup error.
    [Theory]
    [InlineData(ErrorCode.ConfigInvalid)]
    [InlineData(ErrorCode.DatabaseNewerThanTenet)]
    public async Task FR14_ARefusedDatabase_IsExitTwo(ErrorCode code)
    {
        var (exitCode, stdout, _) = await RunHandlerAsync(Result<IHandoffWriter?>.Failure(new Error(code, "refused")));

        Assert.Equal((2, ""), (exitCode, stdout));
    }

    // SPEC.md §5.7, §7.10, DECISIONS T4.9-a3, T5.4-a7, end to end with the real guards: a database git tracks is refused,
    // exit 2, and nothing is printed or written.
    [Fact]
    public void FR14_ATrackedDatabase_IsExitTwo()
    {
        repository.WriteFixtureTranscript("todo-write.jsonl");
        Assert.Equal(0, repository.Hook("claude-code", "post-tool-use", repository.Payload("PostToolUse")).ExitCode);
        File.Delete(HandoffPath);
        repository.Git("add", "--force", "--", ".tenet/tenet.db");
        repository.Git("commit", "--quiet", "-m", "plant a database");

        var (exitCode, stdout, stderr) = Run(repository.Root);

        Assert.Equal((2, ""), (exitCode, stdout));
        Assert.StartsWith("tenet handoff: ", stderr, StringComparison.Ordinal);
        Assert.Contains("tracked by git", stderr, StringComparison.Ordinal);
        Assert.False(File.Exists(HandoffPath));
    }

    // SPEC.md §5.7, end to end: a database file that is a link is refused, exit 2; nothing is read or written through it.
    [Fact]
    public void FR14_ALinkedDatabase_IsExitTwo()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(repository.DatabasePath)!);
        var outside = Path.Combine(configFolder, "outside.db");
        File.WriteAllText(outside, "");
        DatabaseLinks.CreateOrSkip(repository.DatabasePath, outside);

        var (exitCode, stdout, stderr) = Run(repository.Root);

        Assert.Equal((2, ""), (exitCode, stdout));
        Assert.StartsWith("tenet handoff: ", stderr, StringComparison.Ordinal);
        Assert.Contains("link", stderr, StringComparison.Ordinal);
        Assert.Equal("", File.ReadAllText(outside));
        Assert.False(File.Exists(HandoffPath));
    }

    private (int ExitCode, string Stdout, string Stderr) Run(string workingDirectory)
    {
        using var stdout = new StringWriter { NewLine = "\n" };
        using var stderr = new StringWriter { NewLine = "\n" };
        var folders = new ConfigFolders(OperatingSystem.IsWindows(), configFolder, configFolder, configFolder);
        var environment = new CliEnvironment(stdout, stderr, workingDirectory, folders, new ClaudeHome(repository.ClaudeFolder, null));
        var exitCode = CompositionRoot.Run(["handoff"], environment, new ScriptedLearnLlm(), new RecordingStarter());
        return (exitCode, stdout.ToString(), stderr.ToString());
    }

    private async Task<(int ExitCode, string Stdout, string Stderr)> RunHandlerAsync(Result<IHandoffWriter?> opened)
    {
        using var stdout = new StringWriter { NewLine = "\n" };
        using var stderr = new StringWriter { NewLine = "\n" };
        var handler = new HandoffHandler(stdout, stderr, () => repository.Root, (_, _) => Task.FromResult(opened));
        var exitCode = await handler.RunAsync(Token);
        return (exitCode, stdout.ToString(), stderr.ToString());
    }

    private sealed class FailingWriter(Error error) : IHandoffWriter
    {
        public Task<Result<string>> RenderAsync(CancellationToken cancellationToken) => Task.FromResult(Result<string>.Failure(error));

        public Task<Result> WriteAsync(CancellationToken cancellationToken) => throw new InvalidOperationException("tenet handoff writes nothing");
    }
}
