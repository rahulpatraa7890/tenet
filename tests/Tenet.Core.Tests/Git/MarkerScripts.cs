namespace Tenet.Core.Tests.Git;

/// <summary>
/// Scripts that only leave a marker file when they run, in a folder outside the repository. A hostile repository
/// points its git config at them; a test then checks which markers exist.
/// </summary>
internal sealed class MarkerScripts
{
    private readonly string folder;

    public MarkerScripts(string folder)
    {
        this.folder = folder;
        Directory.CreateDirectory(Markers);
    }

    private string Markers => Path.Combine(folder, "markers");

    /// <summary>Writes the script for <paramref name="name"/> and returns its path in the form git's sh accepts.</summary>
    public string Create(string name)
    {
        var script = Path.Combine(folder, name + ".sh");
        var marker = Path.Combine(Markers, name).Replace('\\', '/');
        File.WriteAllText(script, $"#!/bin/sh\necho ran >> '{marker}'\nexit 1\n");
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(script, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        // git runs the script through its own sh, which takes forward slashes on Windows too.
        return script.Replace('\\', '/');
    }

    /// <summary>The names of the scripts that have run, sorted.</summary>
    public string[] Written() =>
        Directory.EnumerateFiles(Markers).Select(path => Path.GetFileName(path)).Order(StringComparer.Ordinal).ToArray();
}
