namespace Tenet.Cli.Tests.CrossPlatform;

/// <summary>
/// A copy of the native AOT <c>tenet</c> (<see cref="HookProcessExecutable"/>) and the files published beside it, in a
/// folder whose path has spaces, as in <c>C:\Program Files\Tenet</c> (R-TEST-10). Made on first use, once per test class;
/// without an AOT build the test is skipped there.
/// </summary>
public sealed class SpacedInstall : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "tenet tests install " + Guid.NewGuid().ToString("N"));
    private readonly Lock gate = new();
    private string? folder;

    /// <summary>The folder holding the copied <c>tenet</c>, to put on the PATH.</summary>
    public string Folder()
    {
        var executable = HookProcessExecutable.FullPath();
        lock (gate)
        {
            if (folder is null)
            {
                var target = Path.Combine(root, "Tenet Install");
                Copy(Path.GetDirectoryName(executable)!, target);
                folder = target;
            }

            return folder;
        }
    }

    public void Dispose()
    {
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static void Copy(string source, string target)
    {
        Directory.CreateDirectory(target);
        foreach (var file in Directory.GetFiles(source))
        {
            File.Copy(file, Path.Combine(target, Path.GetFileName(file)));
        }

        foreach (var child in Directory.GetDirectories(source))
        {
            Copy(child, Path.Combine(target, Path.GetFileName(child)));
        }
    }
}
