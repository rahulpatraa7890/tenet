using System.Xml.Linq;

namespace Tenet.Core.Tests.Architecture;

/// <summary>Reads every <c>.csproj</c> under <c>src/</c> and <c>tests/</c> into <see cref="ProjectFile"/> records.</summary>
internal static class ProjectFileReader
{
    private static readonly string[] SourceFolders = ["src", "tests"];

    public static IReadOnlyList<ProjectFile> ReadAll(string repositoryRoot) =>
        SourceFolders
            .Select(folder => Path.Combine(repositoryRoot, folder))
            .Where(Directory.Exists)
            .SelectMany(folder => Directory.EnumerateFiles(folder, "*.csproj", SearchOption.AllDirectories))
            .Where(path => !IsBuildOutput(path))
            .Select(Read)
            .ToList();

    public static ProjectFile Read(string path)
    {
        var document = XDocument.Load(path);

        return new ProjectFile(
            Path.GetFileNameWithoutExtension(path),
            IncludesOf(document, "ProjectReference").Select(ProjectNameOf).ToList(),
            IncludesOf(document, "PackageReference").ToList());
    }

    private static IEnumerable<string> IncludesOf(XDocument document, string elementName) =>
        document.Descendants(elementName)
            .Select(element => (string?)element.Attribute("Include"))
            .OfType<string>();

    // Reference paths may use either separator, whatever OS the test runs on.
    private static string ProjectNameOf(string includePath) =>
        Path.GetFileNameWithoutExtension(includePath.Replace('\\', '/').Split('/')[^1]);

    private static bool IsBuildOutput(string path)
    {
        var parts = path.Replace('\\', '/').Split('/');
        return parts.Contains("bin") || parts.Contains("obj");
    }
}
