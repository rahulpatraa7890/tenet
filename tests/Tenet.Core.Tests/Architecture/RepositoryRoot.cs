namespace Tenet.Core.Tests.Architecture;

/// <summary>Finds the repository root: the nearest folder above the test binaries that holds <c>Tenet.slnx</c>.</summary>
internal static class RepositoryRoot
{
    private const string SolutionFile = "Tenet.slnx";

    public static string Find()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            if (File.Exists(Path.Combine(folder.FullName, SolutionFile)))
            {
                return folder.FullName;
            }
        }

        throw new InvalidOperationException($"{SolutionFile} not found above {AppContext.BaseDirectory}.");
    }
}
