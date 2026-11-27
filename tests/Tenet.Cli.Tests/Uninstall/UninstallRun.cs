using Tenet.Cli.Tests.Init;
using Tenet.Cli.Uninstall;
using Tenet.Core.Repository;

namespace Tenet.Cli.Tests.Uninstall;

/// <summary>Runs <c>tenet uninstall</c> on a <see cref="TempRepository"/> through the real object graph.</summary>
internal sealed record UninstallRun(int ExitCode, string Output, string Error)
{
    public static async Task<UninstallRun> RunAsync(TempRepository repository, bool purge = false, IShortNames? shortNames = null)
    {
        var service = shortNames is null
            ? CompositionRoot.CreateUninstallService(repository.Root, purge)
            : CompositionRoot.CreateUninstallService(repository.Root, purge, shortNames);
        using var output = new StringWriter();
        using var error = new StringWriter();
        var exitCode = await new UninstallHandler(service, output, error).RunAsync(TestContext.Current.CancellationToken);
        return new UninstallRun(exitCode, output.ToString(), error.ToString());
    }

    public override string ToString() => $"exit {ExitCode}\nstdout:\n{Output}\nstderr:\n{Error}";
}

/// <summary>The exact state of a repository's files and folders, to compare before init and after uninstall.</summary>
internal static class RepositoryState
{
    // Kept by uninstall on purpose (SPEC.md §7.15): Tenet's own folder, the .gitignore entries and the CLAUDE.md line.
    // AGENTS.md is compared by the tests that are about it.
    private static readonly string[] KeptByUninstall = [".tenet", ".gitignore", "CLAUDE.md", "AGENTS.md"];

    /// <summary>Every file (as base64 of its bytes) and every folder below the working tree, git's own files aside except its hooks.</summary>
    public static SortedDictionary<string, string> Capture(TempRepository repository)
    {
        var state = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var entry in new DirectoryInfo(repository.Root).EnumerateFileSystemInfos("*", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(repository.Root, entry.FullName).Replace('\\', '/');
            if (Skipped(relative))
            {
                continue;
            }

            state[relative] = entry is DirectoryInfo ? "<folder>" : Convert.ToBase64String(File.ReadAllBytes(entry.FullName));
        }

        return state;
    }

    private static bool Skipped(string relative)
    {
        var top = relative.Split('/')[0];
        return KeptByUninstall.Contains(top, StringComparer.Ordinal)
               || (top == ".git" && relative != ".git/hooks" && !relative.StartsWith(".git/hooks/", StringComparison.Ordinal));
    }
}
