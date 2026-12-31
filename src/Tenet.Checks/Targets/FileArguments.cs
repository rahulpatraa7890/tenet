using Tenet.Core.Results;

namespace Tenet.Checks.Targets;

/// <summary>
/// The <c>--files</c> paths of <c>tenet check</c> made repo-relative (DECISIONS W4-d T4.5 (7); R-SEC-9): each is relative to
/// the working folder; a path with a <c>..</c> segment, one outside the repository root, or one with a link (symbolic
/// link, junction or other reparse point) anywhere below the root is refused with <see cref="ErrorCode.PathOutsideRepository"/>
/// or <see cref="ErrorCode.PathIsLink"/>, a usage error.
/// </summary>
public static class FileArguments
{
    /// <summary>The repo-relative, forward-slash form of each of <paramref name="paths"/>, each once, in their given order.</summary>
    public static Result<IReadOnlyList<string>> Normalize(string workingDirectory, string repositoryRoot, IReadOnlyList<string> paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        var root = Path.GetFullPath(repositoryRoot);
        var normalized = new List<string>();
        foreach (var path in paths)
        {
            if (string.IsNullOrWhiteSpace(path) || path.Split('/', '\\').Contains(".."))
            {
                return Outside(path);
            }

            var relative = Path.GetRelativePath(root, Path.GetFullPath(Path.Combine(workingDirectory, path)));
            if (relative == "." || relative.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(relative))
            {
                return Outside(path);
            }

            if (HasLink(root, relative))
            {
                return Result<IReadOnlyList<string>>.Failure(new Error(
                    ErrorCode.PathIsLink, $"--files {path}: a link; Tenet does not follow links out of the repository."));
            }

            var file = relative.Replace('\\', '/');
            if (!normalized.Contains(file, StringComparer.Ordinal))
            {
                normalized.Add(file);
            }
        }

        return Result<IReadOnlyList<string>>.Success(normalized);
    }

    // True when the path, or a folder on the way to it from the root, is a link.
    private static bool HasLink(string root, string relative)
    {
        var current = root;
        foreach (var segment in relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))
        {
            current = Path.Combine(current, segment);
            var entry = Directory.Exists(current) ? (FileSystemInfo)new DirectoryInfo(current) : new FileInfo(current);
            if (entry.LinkTarget is not null || (entry.Exists && entry.Attributes.HasFlag(FileAttributes.ReparsePoint)))
            {
                return true;
            }
        }

        return false;
    }

    private static Result<IReadOnlyList<string>> Outside(string path) =>
        Result<IReadOnlyList<string>>.Failure(new Error(
            ErrorCode.PathOutsideRepository, $"--files {path}: not a file inside this repository (no '..', no path outside the root)."));
}
