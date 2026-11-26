using Tenet.Core.Results;

namespace Tenet.Core.Repository;

/// <summary>
/// Where Tenet works in a repository: its root, found from a working directory (SPEC.md §7.1 step 2), and the files
/// Tenet owns inside <c>.tenet/</c>. A repository is untrusted, so a link at <c>.tenet</c> or at one of those files is
/// refused rather than written through (R-SEC-6, R-SEC-9).
/// </summary>
public static class TenetFolder
{
    /// <summary>The folder Tenet owns at the repository root.</summary>
    public const string Name = ".tenet";

    private const string DatabaseFile = "tenet.db";
    private const string AttributesFile = "empty-attributes";

    // SQLite writes these next to the database; any of them as a link would redirect a write.
    private static readonly string[] DatabaseCompanions = ["", "-wal", "-shm", "-journal"];

    /// <summary>
    /// The database and its journal files, repository-relative with forward slashes, for the check that git tracks none
    /// of them (SPEC.md §5.7: a repository could commit its own database).
    /// </summary>
    public static IReadOnlyList<string> DatabaseFiles { get; } = [.. DatabaseCompanions.Select(suffix => $"{Name}/{DatabaseFile}{suffix}")];

    /// <summary>
    /// The root of the nearest git repository at or above <paramref name="workingDirectory"/> (the folder holding
    /// <c>.git</c>, a folder or a worktree's file), or null when there is none or that repository has no <c>.tenet</c>.
    /// </summary>
    public static string? FindRepositoryRoot(string workingDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(workingDirectory);
        for (var folder = new DirectoryInfo(Path.GetFullPath(workingDirectory)); folder is not null; folder = folder.Parent)
        {
            var git = Path.Combine(folder.FullName, ".git");
            if (Directory.Exists(git) || File.Exists(git))
            {
                return Directory.Exists(Path.Combine(folder.FullName, Name)) ? folder.FullName : null;
            }
        }

        return null;
    }

    /// <summary>
    /// The database file <c>.tenet/tenet.db</c> of <paramref name="repoRoot"/>; ConfigInvalid when <c>.tenet</c>, the
    /// database or one of its journal files is a link.
    /// </summary>
    public static Result<string> DatabasePath(string repoRoot)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repoRoot);
        var folder = Path.Combine(repoRoot, Name);
        var path = Path.Combine(folder, DatabaseFile);
        var linked = IsLink(new DirectoryInfo(folder)) || DatabaseCompanions.Any(suffix => IsLink(new FileInfo(path + suffix)));
        return linked
            ? Result<string>.Failure(new Error(
                ErrorCode.ConfigInvalid,
                "the Tenet database or the .tenet folder is a link. A repository is untrusted, so Tenet does not write through it."))
            : Result<string>.Success(path);
    }

    /// <summary>
    /// The empty file <c>.tenet/empty-attributes</c> that git calls use as <c>core.attributesFile</c> (SPEC.md §7.13),
    /// created (with <c>.tenet/</c> when missing) or emptied now, so neither the user's global attributes nor content a
    /// repository committed there name a filter. A link there, or a file that cannot be written, is GitFailed: git is not
    /// run (fail closed).
    /// </summary>
    public static Result<string> EnsureEmptyAttributesFile(string repoRoot)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repoRoot);
        var folder = Path.Combine(repoRoot, Name);
        var path = Path.Combine(folder, AttributesFile);
        if (IsLink(new DirectoryInfo(folder)) || IsLink(new FileInfo(path)))
        {
            return AttributesFailure("it is a link. A repository is untrusted, so Tenet does not write through it.");
        }

        try
        {
            // tenet init runs git before it has created .tenet/; a folder that is not there yet is no link.
            Directory.CreateDirectory(folder);
            var file = new FileInfo(path);
            if (!file.Exists || file.Length != 0)
            {
                // CreateNew refuses a file created meanwhile (it could be a link); the next call checks again.
                using var stream = new FileStream(path, file.Exists ? FileMode.Truncate : FileMode.CreateNew, FileAccess.Write, FileShare.None);
            }

            return Result<string>.Success(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return AttributesFailure("it cannot be written.");
        }
    }

    // LinkTarget also catches a dangling link; a path that does not exist reports every attribute bit, so the
    // attribute is read only for one that exists.
    private static bool IsLink(FileSystemInfo entry) =>
        entry.LinkTarget is not null || (entry.Exists && entry.Attributes.HasFlag(FileAttributes.ReparsePoint));

    private static Result<string> AttributesFailure(string reason) =>
        Result<string>.Failure(new Error(ErrorCode.GitFailed, $"git was not run: Tenet's empty attributes file .tenet/{AttributesFile} is unusable: {reason}"));
}
