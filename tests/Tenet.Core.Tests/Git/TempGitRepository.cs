using Tenet.Core.Processes;

namespace Tenet.Core.Tests.Git;

/// <summary>A throw-away git repository under the system temp folder (R-TEST-4), deleted on dispose.</summary>
internal sealed class TempGitRepository : IDisposable
{
    private readonly SystemProcessRunner runner = new();

    private TempGitRepository(string root) => Root = root;

    /// <summary>The repository's working tree; a sibling folder outside it holds marker scripts (<see cref="Outside"/>).</summary>
    public string Root { get; }

    /// <summary>A folder next to the repository, outside its working tree.</summary>
    public string Outside => Root + "-outside";

    public static async Task<TempGitRepository> CreateAsync()
    {
        var root = Path.Combine(Path.GetTempPath(), "tenet-tests-repo-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        Directory.CreateDirectory(root + "-outside");
        var repository = new TempGitRepository(root);
        await repository.GitAsync("init", "--quiet");
        return repository;
    }

    /// <summary>Writes a file with LF line ends, creating its folders.</summary>
    public void Write(string relativePath, string content)
    {
        var fullPath = Path.Combine(Root, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        File.WriteAllText(fullPath, content);
    }

    /// <summary>Stages everything and commits; returns the new commit's sha.</summary>
    public async Task<string> CommitAllAsync(string message)
    {
        await GitAsync("add", "--all");
        await GitAsync("commit", "--quiet", "--allow-empty", "-m", message);
        return (await GitAsync("rev-parse", "HEAD")).Trim();
    }

    /// <summary>Runs git in the repository, unhardened (test set-up only), and returns stdout; a failure fails the test.</summary>
    public Task<string> GitAsync(params string[] arguments) => GitWithInputAsync(null, arguments);

    /// <summary>Like <see cref="GitAsync"/>, with <paramref name="input"/> on git's stdin.</summary>
    public async Task<string> GitWithInputAsync(string? input, params string[] arguments)
    {
        var result = await runner.RunAsync(
            new ProcessRequest("git", ["-C", Root, .. arguments], input), TestContext.Current.CancellationToken);
        Assert.True(result.IsSuccess, result.IsSuccess ? null : result.Error.Message);
        Assert.True(result.Value.ExitCode == 0, $"git {string.Join(' ', arguments)}: {result.Value.StandardError}");
        return result.Value.StandardOutput;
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
