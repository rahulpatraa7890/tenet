using System.Text;
using Tenet.Core.Git;
using Tenet.Core.Processes;

namespace Tenet.Cli.Tests.Init;

/// <summary>
/// A throw-away git repository under the system temp folder with a fake home and user config folder beside it
/// (R-TEST-4: never the real home or the real Claude folder), deleted on dispose.
/// </summary>
internal sealed class TempRepository : IDisposable
{
    private readonly SystemProcessRunner runner = new();

    private TempRepository(string root) => Root = root;

    /// <summary>The working tree.</summary>
    public string Root { get; }

    /// <summary>A folder outside the working tree: the fake user config folder and link targets.</summary>
    public string Outside => Root + "-outside";

    /// <summary>The fake <c>APPDATA</c> / <c>XDG_CONFIG_HOME</c> folder.</summary>
    public string ConfigHome => Path.Combine(Outside, "config-home");

    /// <summary>The user config file Tenet would create under <see cref="ConfigHome"/>.</summary>
    public string UserConfigFile => Path.Combine(ConfigHome, "tenet", "config.yml");

    /// <summary>The empty attributes file the composition root gives GitClient.</summary>
    public string EmptyAttributesFile => Path.Combine(Outside, "empty-attributes");

    public static async Task<TempRepository> CreateAsync()
    {
        var root = Path.Combine(Path.GetTempPath(), "tenet-tests-init-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        Directory.CreateDirectory(root + "-outside");
        File.WriteAllBytes(Path.Combine(root + "-outside", "empty-attributes"), []);
        var repository = new TempRepository(root);
        await repository.GitAsync("init", "--quiet");
        return repository;
    }

    /// <summary>A hardened GitClient on this repository with a generous time limit.</summary>
    public GitClient Client() =>
        new(new TimeoutProcessRunner(new SystemProcessRunner(), TimeSpan.FromSeconds(60)), Root, EmptyAttributesFile);

    public string PathOf(string relativePath) => Path.Combine(Root, relativePath);

    /// <summary>Writes the exact text (UTF-8, no byte order mark), creating folders.</summary>
    public void Write(string relativePath, string content)
    {
        var fullPath = PathOf(relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        File.WriteAllBytes(fullPath, Encoding.UTF8.GetBytes(content));
    }

    public string Read(string relativePath) => Encoding.UTF8.GetString(File.ReadAllBytes(PathOf(relativePath)));

    public bool Exists(string relativePath) => File.Exists(PathOf(relativePath));

    /// <summary>Every file below the working tree (except .git) with its exact bytes, to prove a second run changes nothing.</summary>
    public Dictionary<string, string> Snapshot() =>
        Directory.EnumerateFiles(Root, "*", SearchOption.AllDirectories)
            .Where(file => !Path.GetRelativePath(Root, file).StartsWith(".git" + Path.DirectorySeparatorChar, StringComparison.Ordinal)
                           || Path.GetRelativePath(Root, file).StartsWith(Path.Combine(".git", "hooks"), StringComparison.Ordinal))
            .ToDictionary(file => Path.GetRelativePath(Root, file), file => Convert.ToBase64String(File.ReadAllBytes(file)));

    /// <summary>Runs unhardened git in the repository (test set-up only) and returns stdout; a failure fails the test.</summary>
    public async Task<string> GitAsync(params string[] arguments)
    {
        var result = await runner.RunAsync(new ProcessRequest("git", ["-C", Root, .. arguments]), TestContext.Current.CancellationToken);
        Assert.True(result.IsSuccess, result.IsSuccess ? null : result.Error.Message);
        Assert.True(result.Value.ExitCode == 0, $"git {string.Join(' ', arguments)}: {result.Value.StandardError}");
        return result.Value.StandardOutput;
    }

    public void Dispose()
    {
        DeleteFolder(Root);
        DeleteFolder(Outside);
    }

    // git marks its object files read-only, which Directory.Delete refuses on Windows. Links are removed, never followed.
    private static void DeleteFolder(string path)
    {
        if (!Directory.Exists(path))
        {
            return;
        }

        foreach (var entry in new DirectoryInfo(path).EnumerateFileSystemInfos("*", SearchOption.TopDirectoryOnly))
        {
            if (entry.LinkTarget is not null)
            {
                entry.Delete();
            }
            else if (entry is DirectoryInfo folder)
            {
                DeleteFolder(folder.FullName);
            }
            else
            {
                File.SetAttributes(entry.FullName, FileAttributes.Normal);
                entry.Delete();
            }
        }

        Directory.Delete(path);
    }
}
