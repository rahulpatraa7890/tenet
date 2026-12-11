namespace Tenet.Checks.Tests;

/// <summary>A throw-away folder that stands for a repository root; deleted with everything in it on dispose.</summary>
internal sealed class ScratchFolder : IDisposable
{
    public ScratchFolder() => Root = Directory.CreateTempSubdirectory("tenet-checks-").FullName;

    /// <summary>The folder's fully qualified path.</summary>
    public string Root { get; }

    /// <summary>Writes a file at a repo-relative path (forward slashes), creating its folders.</summary>
    public void Write(string relativePath, string content)
    {
        var path = Path.Combine(Root, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }

    public void Dispose() => Directory.Delete(Root, recursive: true);
}
