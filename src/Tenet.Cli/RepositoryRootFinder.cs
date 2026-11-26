namespace Tenet.Cli;

/// <summary>Finds the repository a verb runs in: the nearest folder at or above the working folder that has a <c>.git</c> entry.</summary>
internal static class RepositoryRootFinder
{
    /// <summary>The full path of the repository root, or null when <paramref name="workingDirectory"/> is not inside a git repository.</summary>
    public static string? Find(string workingDirectory)
    {
        // `.git` is a folder in a normal clone and a file in a linked worktree or submodule.
        for (var folder = new DirectoryInfo(Path.GetFullPath(workingDirectory)); folder is not null; folder = folder.Parent)
        {
            var git = Path.Combine(folder.FullName, ".git");
            if (Directory.Exists(git) || File.Exists(git))
            {
                return folder.FullName;
            }
        }

        return null;
    }
}
