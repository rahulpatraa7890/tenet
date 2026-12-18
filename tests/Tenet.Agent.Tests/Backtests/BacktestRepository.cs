using System.Runtime.InteropServices;
using System.Text.Json;
using Tenet.Checks.AstGrep;
using Tenet.Core.Checks;
using Tenet.Core.Git;
using Tenet.Core.Processes;

namespace Tenet.Agent.Tests.Backtests;

/// <summary>
/// A throw-away git repository for backtests (R-TEST-4), with the hardened git clients and the pinned ast-grep that
/// tools/ast-grep/AstGrep.targets fetched and checked before this project built. Deleted on dispose.
/// </summary>
internal sealed class BacktestRepository : IDisposable
{
    private readonly SystemProcessRunner runner = new();

    private BacktestRepository(string root) => Root = root;

    public string Root { get; }

    public static AstGrepPaths AstGrep { get; } = FindAstGrep();

    public static async Task<BacktestRepository> CreateAsync()
    {
        var root = Path.Combine(Path.GetTempPath(), "tenet-tests-backtest-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var repository = new BacktestRepository(root);
        await repository.GitAsync("init", "--quiet");
        return repository;
    }

    /// <summary>A TypeScript rule from its rule object written as JSON.</summary>
    public static RuleCheck Rule(string ruleJson, params string[] files)
    {
        using var document = JsonDocument.Parse(ruleJson);
        return new RuleCheck("no-console", "typescript", files, document.RootElement.Clone());
    }

    public GitClient Client() => new(Runner(), GitLocators.OnPath(), Root);

    public GitIndex Index() => new(Runner(), GitLocators.OnPath(), Root);

    public AstGrepCheckEngine Engine() => new(Runner(), AstGrep);

    public void Write(string relativePath, string content)
    {
        var fullPath = Path.Combine(Root, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        File.WriteAllText(fullPath, content);
    }

    public void Delete(string relativePath) => File.Delete(Path.Combine(Root, relativePath));

    /// <summary>Stages everything and commits; returns the new commit's sha.</summary>
    public async Task<string> CommitAllAsync(string message)
    {
        await GitAsync("add", "--all");
        await GitAsync("commit", "--quiet", "--allow-empty", "-m", message);
        return (await GitAsync("rev-parse", "HEAD")).Trim();
    }

    /// <summary>Runs unhardened git (test set-up only) and returns stdout; a failure fails the test.</summary>
    public async Task<string> GitAsync(params string[] arguments)
    {
        var result = await runner.RunAsync(
            new ProcessRequest("git", ["-C", Root, .. arguments], int.MaxValue), TestContext.Current.CancellationToken);
        Assert.True(result.IsSuccess, result.IsSuccess ? null : result.Error.Message);
        Assert.True(result.Value.ExitCode == 0, $"git {string.Join(' ', arguments)}: {result.Value.StandardError}");
        return result.Value.StandardOutput;
    }

    public void Dispose()
    {
        foreach (var file in Directory.EnumerateFiles(Root, "*", SearchOption.AllDirectories))
        {
            File.SetAttributes(file, FileAttributes.Normal);
        }

        Directory.Delete(Root, recursive: true);
    }

    private static TimeoutProcessRunner Runner() => new(new SystemProcessRunner(), TimeSpan.FromSeconds(60));

    private static AstGrepPaths FindAstGrep()
    {
        var tools = Path.Combine(RepositoryRoot.Find(), "tools", "ast-grep");
        var binary = Path.Combine(tools, RuntimeInformation.RuntimeIdentifier, OperatingSystem.IsWindows() ? "ast-grep.exe" : "ast-grep");
        if (!File.Exists(binary))
        {
            throw new InvalidOperationException($"The pinned ast-grep is missing at {binary}; build the solution first.");
        }

        return new AstGrepPaths(binary, Path.Combine(tools, "sgconfig.yml"));
    }
}
