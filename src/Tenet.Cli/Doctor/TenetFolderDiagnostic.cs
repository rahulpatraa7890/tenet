using Tenet.Cli.Init;
using Tenet.Core.Doctor;

namespace Tenet.Cli.Doctor;

/// <summary>
/// <c>.tenet/</c> is present in the repository and is a real folder (SPEC.md §7.14). A <c>.tenet</c> that is a link is
/// refused, as everywhere else in Tenet: a repository could point it outside itself (SPEC.md §5.2, §5.9).
/// </summary>
internal sealed class TenetFolderDiagnostic(string repositoryRoot) : IDiagnostic
{
    /// <inheritdoc />
    public string Name => "tenet-folder";

    /// <inheritdoc />
    public Task<DiagnosticResult> RunAsync(CancellationToken cancellationToken)
    {
        var folder = new DirectoryInfo(Path.Combine(repositoryRoot, ".tenet"));
        DiagnosticResult result;
        try
        {
            result = GuardedFiles.IsLink(folder)
                ? DiagnosticResult.Fail(
                    ".tenet is a symbolic link, junction or other reparse point, which Tenet does not use.",
                    "Replace it with a real folder, then run `tenet init`.")
                : folder.Exists
                    ? DiagnosticResult.Ok(".tenet/ is present.")
                    : DiagnosticResult.Fail(".tenet/ is missing, so Tenet is not set up in this repository.", "Run `tenet init`.");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            result = DiagnosticResult.Fail(".tenet cannot be checked: " + exception.Message, "Check the folder's permissions.");
        }

        return Task.FromResult(result);
    }
}
