using Tenet.Core.Git;
using Tenet.Core.Processes;

namespace Tenet.Core.Tests.Git;

/// <summary>A throw-away git repository under the system temp folder (R-TEST-4), deleted on dispose.</summary>
internal sealed class TempGitRepository : IDisposable
{
    private readonly SystemProcessRunner runner = new();

    private TempGitRepository(string root) => Root = root;

    /// <summary>The repository's working tree.</summary>
    public string Root { get; }

    /// <summary>A folder next to the repository, outside its working tree (marker scripts, the empty attributes file).</summary>
    public string Outside => Root + "-outside";

    /// <summary>The empty attributes file the composition root would give GitClient.</summary>
    public string EmptyAttributesFile => Path.Combine(Outside, "empty-attributes");

    /// <summary>Creates and initialises a repository; <paramref name="initArguments"/> go to <c>git init</c>.</summary>
    public static async Task<TempGitRepository> CreateAsync(params string[] initArguments)
    {
        var repository = Empty();
        await repository.GitAsync(["init", "--quiet", .. initArguments]);
        return repository;
    }

    /// <summary>Creates the folders only; the caller fills <see cref="Root"/> (for example with a clone).</summary>
    public static TempGitRepository Empty()
    {
        var root = Path.Combine(Path.GetTempPath(), "tenet-tests-repo-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        Directory.CreateDirectory(root + "-outside");
        File.WriteAllBytes(Path.Combine(root + "-outside", "empty-attributes"), []);
        return new TempGitRepository(root);
    }

    /// <summary>A GitClient on this repository with a generous time limit.</summary>
    public GitClient Client() =>
        new(new TimeoutProcessRunner(new SystemProcessRunner(), TimeSpan.FromSeconds(60)), Root, EmptyAttributesFile);

    /// <summary>Writes a file with LF line ends, creating its folders.</summary>
    public void Write(string relativePath, string content)
    {
        var fullPath = Path.Combine(Root, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        File.WriteAllText(fullPath, content);
    }

    /// <summary>Writes a file's exact bytes.</summary>
    public void WriteBytes(string relativePath, byte[] content) => File.WriteAllBytes(Path.Combine(Root, relativePath), content);

    /// <summary>Stages everything and commits; returns the new commit's sha.</summary>
    public async Task<string> CommitAllAsync(string message)
    {
        await GitAsync("add", "--all");
        await GitAsync("commit", "--quiet", "--allow-empty", "-m", message);
        return (await GitAsync("rev-parse", "HEAD")).Trim();
    }

    /// <summary>Runs git in the repository, unhardened (test set-up only), and returns stdout; a failure fails the test.</summary>
    public async Task<string> GitAsync(params string[] arguments) => (await GitOutputAsync(null, arguments)).StandardOutput;

    /// <summary>Like <see cref="GitAsync"/>, with <paramref name="input"/> on git's stdin; returns the whole output.</summary>
    public async Task<ProcessOutput> GitOutputAsync(byte[]? input, params string[] arguments)
    {
        var output = await TryGitAsync(input, arguments);
        Assert.True(output.ExitCode == 0, $"git {string.Join(' ', arguments)}: {output.StandardError}");
        return output;
    }

    /// <summary>Runs unhardened git and returns its output whatever the exit code (the "fixture is live" tests).</summary>
    public async Task<ProcessOutput> TryGitAsync(byte[]? input, params string[] arguments)
    {
        var result = await runner.RunAsync(
            new ProcessRequest("git", ["-C", Root, .. arguments], input), TestContext.Current.CancellationToken);
        Assert.True(result.IsSuccess, result.IsSuccess ? null : result.Error.Message);
        return result.Value;
    }

    public void Dispose()
    {
        DeleteFolder(Root);
        DeleteFolder(Outside);
    }

    // git marks its object files read-only, which Directory.Delete refuses on Windows.
    private static void DeleteFolder(string path)
    {
        if (!Directory.Exists(path))
        {
            return;
        }

        foreach (var file in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
        {
            File.SetAttributes(file, FileAttributes.Normal);
        }

        Directory.Delete(path, recursive: true);
    }
}
