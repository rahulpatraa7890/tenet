using System.Globalization;
using System.Security.Cryptography;
using Tenet.Cli.Init;
using Tenet.Core.Processes;
using Tenet.Core.Repository;
using Tenet.Core.Results;

namespace Tenet.Cli.Editing;

/// <summary>
/// Lets the developer edit a text in <c>$EDITOR</c> (SPEC.md §6, §7.7; DECISIONS P3-9 (b), (j), (k)); its own class so
/// the <c>--rule</c> confirmation of SPEC.md §7.17 can reuse it. <c>EDITOR</c> is read from the environment only, never
/// from the repository (R-SEC-9), and is run as one executable path, never parsed by a shell (R-AOT-5). A full path is
/// started as given; a bare name is found by <see cref="IExecutableLocator"/> in the <c>PATH</c> folders only, never the
/// current folder, which is the repository (§7.13; DECISIONS G4-b), and nothing is written when it is not found. The only
/// argument is the path of a temporary file <c>.tenet/logs/edit-&lt;32 random hex&gt;.yml</c>, which <c>tenet init</c> git-ignores.
/// The file is written as a whole-file write with the link checks of §5.7, read back with a 64 KiB limit and deleted
/// afterwards, also when the editor fails or the edit is cancelled. The system temporary folder is not used: on Unix it is
/// shared, and the file could be read by other users.
/// </summary>
internal sealed class ExternalTextEditor : ITextEditor
{
    private const string EditorVariable = "EDITOR";
    private const int MaxEditedBytes = 64 * 1024;

    private readonly string repositoryRoot;
    private readonly IEnvironmentVariables environment;
    private readonly IExecutableLocator executables;
    private readonly IInteractiveProcessRunner runner;
    private readonly IGuardedFiles files;
    private readonly GuardedDeletions deletions;

    public ExternalTextEditor(
        string repositoryRoot,
        IEnvironmentVariables environment,
        IExecutableLocator executables,
        IInteractiveProcessRunner runner,
        IGuardedFiles files,
        GuardedDeletions deletions)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repositoryRoot);
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentNullException.ThrowIfNull(executables);
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(deletions);
        this.repositoryRoot = Path.GetFullPath(repositoryRoot);
        this.environment = environment;
        this.executables = executables;
        this.runner = runner;
        this.files = files;
        this.deletions = deletions;
    }

    /// <inheritdoc />
    public async Task<Result<string>> EditAsync(string text, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (environment.Get(EditorVariable) is not { } editor || string.IsNullOrWhiteSpace(editor))
        {
            return Result<string>.Failure(new Error(
                ErrorCode.EditorUnavailable,
                "Edit is not available: set the EDITOR environment variable to your editor's program (one executable path, no arguments)."));
        }

        var program = Program(editor);
        if (!program.IsSuccess)
        {
            return Result<string>.Failure(new Error(
                ErrorCode.EditorFailed,
                $"The editor in EDITOR could not be started: {program.Error.Message} Set EDITOR to the name of a program in PATH or to its full path."));
        }

        var path = Path.Combine(repositoryRoot, TenetFolder.Name, "logs", "edit-" + RandomNumberGenerator.GetHexString(32, lowercase: true) + ".yml");
        var written = files.WriteText(repositoryRoot, path, text, executable: false);
        if (!written.IsSuccess)
        {
            return Result<string>.Failure(written.Error);
        }

        try
        {
            return await RunAsync(program.Value, path, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            // A file that cannot be deleted stays in the git-ignored logs folder; the edit's outcome is what is reported.
            deletions.DeleteFile(repositoryRoot, path);
        }
    }

    // A full path is the developer's own choice and is started as given; anything else is looked for in PATH only.
    private Result<string> Program(string editor) =>
        Path.IsPathFullyQualified(editor) ? Result<string>.Success(editor) : executables.Locate(editor);

    private async Task<Result<string>> RunAsync(string program, string path, CancellationToken cancellationToken)
    {
        var run = await runner.RunInteractiveAsync(program, [path], cancellationToken).ConfigureAwait(false);
        if (!run.IsSuccess)
        {
            return Result<string>.Failure(new Error(ErrorCode.EditorFailed, "The editor in EDITOR could not be started: " + run.Error.Message));
        }

        if (run.Value != 0)
        {
            return Result<string>.Failure(new Error(
                ErrorCode.EditorFailed, string.Create(CultureInfo.InvariantCulture, $"The editor exited with code {run.Value}; nothing was changed.")));
        }

        var read = files.ReadText(repositoryRoot, path, MaxEditedBytes);
        return read.IsSuccess ? Result<string>.Success(read.Value ?? string.Empty) : Result<string>.Failure(read.Error);
    }
}
