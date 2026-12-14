using System.Text.RegularExpressions;
using Tenet.Cli.Editing;
using Tenet.Cli.Init;
using Tenet.Core.Processes;
using Tenet.Core.Results;

namespace Tenet.Cli.Tests.Editing;

// SPEC.md §6 (ITextEditor), §7.7 "Edit"; DECISIONS P3-9 (b), (j), (k): $EDITOR comes from the environment only and is run
// as one executable with the temporary file as its only argument, never through a shell; the file lives in .tenet/logs,
// is read back bounded and is always deleted. A fake runner stands in for the editor (R-TEST-4).
public sealed partial class ExternalTextEditorTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "tenet-tests", Guid.NewGuid().ToString("N"));
    private readonly FakeEnvironment environment = new();
    private readonly FakeRunner runner = new();

    public ExternalTextEditorTests() => Directory.CreateDirectory(Path.Combine(root, ".tenet"));

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private string LogsFolder => Path.Combine(root, ".tenet", "logs");

    public void Dispose() => Directory.Delete(root, recursive: true);

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task FR09_NoEditor_IsEditorUnavailable_AndNothingRuns(string? editor)
    {
        environment.Editor = editor;

        var edited = await Editor().EditAsync("text", Token);

        Assert.Equal(ErrorCode.EditorUnavailable, edited.Error.Code);
        Assert.Contains("EDITOR", edited.Error.Message, StringComparison.Ordinal);
        Assert.Empty(runner.Runs);
        Assert.False(Directory.Exists(LogsFolder));
    }

    // R-SEC-9, R-AOT-5: the value is the program, whole and unparsed; the only argument is the temporary file's path.
    [Fact]
    public async Task FR09_TheEditor_IsRunAsOneExecutable_WithTheTemporaryFileAsItsOnlyArgument()
    {
        environment.Editor = "my editor --wait; rm -rf /";
        runner.During = path => File.WriteAllText(path, "edited");

        var edited = await Editor().EditAsync("original", Token);

        Assert.Equal("edited", edited.Value);
        var (fileName, arguments, contentSeen) = Assert.Single(runner.Runs);
        Assert.Equal("my editor --wait; rm -rf /", fileName);
        var path = Assert.Single(arguments);
        Assert.Equal(LogsFolder, Path.GetDirectoryName(path));
        Assert.Matches(TemporaryName(), Path.GetFileName(path));
        Assert.Equal("original", contentSeen);
        Assert.False(File.Exists(path));
    }

    // Each edit gets a new random name.
    [Fact]
    public async Task FR09_EachEdit_UsesANewTemporaryFile()
    {
        environment.Editor = "vim";

        await Editor().EditAsync("a", Token);
        await Editor().EditAsync("b", Token);

        Assert.NotEqual(runner.Runs[0].Arguments[0], runner.Runs[1].Arguments[0]);
    }

    // A non-zero exit, or an editor that cannot start, is EditorFailed; the file is deleted either way.
    [Fact]
    public async Task FR09_ANonZeroExit_IsEditorFailed_AndTheFileIsDeleted()
    {
        environment.Editor = "vim";
        runner.Answer = Result<int>.Success(1);

        var edited = await Editor().EditAsync("text", Token);

        Assert.Equal(ErrorCode.EditorFailed, edited.Error.Code);
        Assert.False(File.Exists(runner.Runs[0].Arguments[0]));
    }

    [Fact]
    public async Task FR09_AnEditorThatCannotStart_IsEditorFailed_AndTheFileIsDeleted()
    {
        environment.Editor = "no-such-editor";
        runner.Answer = Result<int>.Failure(new Error(ErrorCode.ProcessStartFailed, "Could not start 'no-such-editor'."));

        var edited = await Editor().EditAsync("text", Token);

        Assert.Equal(ErrorCode.EditorFailed, edited.Error.Code);
        Assert.False(File.Exists(runner.Runs[0].Arguments[0]));
    }

    // R-SEC-16: the file is read back with a 64 KiB limit.
    [Fact]
    public async Task FR09_AnEditedFileOver64KiB_IsAFailure_AndTheFileIsDeleted()
    {
        environment.Editor = "vim";
        runner.During = path => File.WriteAllText(path, new string('x', (64 * 1024) + 1));

        var edited = await Editor().EditAsync("text", Token);

        Assert.False(edited.IsSuccess);
        Assert.False(File.Exists(runner.Runs[0].Arguments[0]));
    }

    // Cancelling while the editor runs deletes the file too.
    [Fact]
    public async Task FR09_Cancellation_DeletesTheFile()
    {
        environment.Editor = "vim";
        runner.During = _ => throw new OperationCanceledException();

        await Assert.ThrowsAsync<OperationCanceledException>(() => Editor().EditAsync("text", Token));

        Assert.False(File.Exists(runner.Runs[0].Arguments[0]));
    }

    private ExternalTextEditor Editor() => new(root, environment, runner, new GuardedFiles(), new GuardedDeletions());

    [GeneratedRegex("^edit-[0-9a-f]{32}\\.yml$")]
    private static partial Regex TemporaryName();

    private sealed class FakeEnvironment : IEnvironmentVariables
    {
        public string? Editor { get; set; }

        public string? Get(string name) => name == "EDITOR" ? Editor : null;
    }

    private sealed class FakeRunner : IInteractiveProcessRunner
    {
        public Result<int> Answer { get; set; } = Result<int>.Success(0);

        public Action<string> During { get; set; } = _ => { };

        public List<(string FileName, IReadOnlyList<string> Arguments, string ContentSeen)> Runs { get; } = [];

        public Task<Result<int>> RunInteractiveAsync(string fileName, IReadOnlyList<string> arguments, CancellationToken cancellationToken)
        {
            Runs.Add((fileName, [.. arguments], File.ReadAllText(arguments[0])));
            During(arguments[0]);
            return Task.FromResult(Answer);
        }
    }
}
