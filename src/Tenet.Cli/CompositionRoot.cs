using System.CommandLine;
using Microsoft.Extensions.Logging;
using Tenet.Cli.Init;
using Tenet.Cli.Logging;
using Tenet.Cli.Uninstall;
using Tenet.Core.Config;
using Tenet.Core.Git;
using Tenet.Core.Init;
using Tenet.Core.Logging;
using Tenet.Core.Processes;
using Tenet.Core.Redaction;
using Tenet.Core.Time;

namespace Tenet.Cli;

/// <summary>Builds the <c>tenet</c> command tree and its object graph (R-PAT-11); the only place that wires objects together.</summary>
internal static class CompositionRoot
{
    private const string Description =
        "Tenet learns a project's rules from AI coding sessions and git history and enforces them on every AI model's edits.";

    // SPEC.md §4: a usage error is 2, and a failure inside Tenet is 3.
    private const int NotInRepositoryExitCode = 1;
    private const int UsageErrorExitCode = 2;
    private const int InternalFailureExitCode = 3;

    private static readonly TimeSpan GitTimeout = TimeSpan.FromSeconds(30);

    /// <summary>Parses <paramref name="args"/>, runs the verb and returns the exit code; a failure inside Tenet is exit 3.</summary>
    public static int Run(IReadOnlyList<string> args, CliEnvironment environment)
    {
        try
        {
            var configuration = new InvocationConfiguration
            {
                Output = environment.Output,
                Error = environment.Error,
                EnableDefaultExceptionHandler = false,
            };
            var parsed = CreateRootCommand(environment).Parse(args);
            var exitCode = parsed.Invoke(configuration);

            // The parser prints the problem and help, but exits 1; SPEC.md §4 makes a usage error 2.
            return parsed.Errors.Count > 0 ? UsageErrorExitCode : exitCode;
        }
        catch (Exception exception)
        {
            // R-CODE-6: the top-level catch of the CLI. The exception text is not printed: it could hold file content.
            environment.Error.WriteLine($"tenet: internal error ({exception.GetType().Name}).");
            return InternalFailureExitCode;
        }
    }

    /// <summary>The command tree, with each verb's graph built when it runs.</summary>
    public static RootCommand CreateRootCommand(CliEnvironment environment)
    {
        var root = new RootCommand(Description);
        root.Subcommands.Add(InitCommand.Create((noHooks, cancellationToken) => RunInitAsync(environment, noHooks, cancellationToken)));
        root.Subcommands.Add(UninstallCommand.Create((purge, cancellationToken) => RunUninstallAsync(environment, purge, cancellationToken)));
        return root;
    }

    /// <summary>The loggers of the CLI and every hook: redacted lines into <c>.tenet/logs/</c> (SPEC.md §5.9, R-ERR-4).</summary>
    public static ILoggerFactory CreateLoggerFactory(string repoRoot, IRedactor redactor, IClock clock)
    {
        var factory = new LoggerFactory([], new LoggerFilterOptions { MinLevel = LogLevel.Information });

        // Added after construction, so disposing the factory disposes the provider and closes the log file.
        factory.AddProvider(new RedactingLoggerProvider(redactor, clock, new LinkRefusingLogSink(repoRoot, new SerilogLogSink(repoRoot))));
        return factory;
    }

    /// <summary>The object graph of <c>tenet init</c> for the repository at <paramref name="repositoryRoot"/>.</summary>
    internal static InitService CreateInitService(string repositoryRoot, ConfigFolders configFolders, string emptyAttributesFile)
    {
        var files = new GuardedFiles();
        IInitStep[] steps =
        [
            new UserConfigStep(files, UserConfigPath.Resolve(configFolders)),
            new GitignoreStep(files),
            new AgentsBlockStep(files),
            new ClaudeIncludeStep(files),
            new ClaudeCodeHooksStep(files, ClaudeCodeHookEntry.All),
            new GitHooksStep(CreateGitClient(repositoryRoot, emptyAttributesFile), CreateGitHookSetups(files, new GuardedDeletions())),
        ];
        return new InitService(
            repositoryRoot, new RepoConfigFile(files), new YamlRepoConfig(repositoryRoot), steps, new InstalledRecord(files), new TrustNoticeStep());
    }

    /// <summary>The object graph of <c>tenet uninstall</c> for the repository at <paramref name="repositoryRoot"/>.</summary>
    internal static UninstallService CreateUninstallService(string repositoryRoot, string emptyAttributesFile, bool purge)
    {
        var files = new GuardedFiles();
        var deletions = new GuardedDeletions();
        var git = CreateGitClient(repositoryRoot, emptyAttributesFile);
        IUninstallStep[] steps =
        [
            new ClaudeCodeHooksRemovalStep(files, deletions, ClaudeCodeHookEntry.All),
            new GitHooksRemovalStep(git, CreateGitHookSetups(files, deletions)),
            new AgentsBlockRemovalStep(files),
            .. purge ? [new PurgeStep(deletions)] : Array.Empty<IUninstallStep>(),
        ];
        return new UninstallService(repositoryRoot, git, new InstalledRecord(files), steps);
    }

    private static GitClient CreateGitClient(string repositoryRoot, string emptyAttributesFile) =>
        new(new TimeoutProcessRunner(new SystemProcessRunner(), GitTimeout), repositoryRoot, emptyAttributesFile);

    // The first setup that applies is used: the managers first, plain .git/hooks last (SPEC.md §7.11).
    private static IGitHookSetup[] CreateGitHookSetups(GuardedFiles files, GuardedDeletions deletions)
    {
        var scripts = new HookScripts(files, deletions);
        return
        [
            new HuskySetup(scripts),
            new LefthookSetup(files),
            new PreCommitFrameworkSetup(files),
            new HooksPathSetup(scripts),
            new GitHooksFolderSetup(scripts),
        ];
    }

    private static Task<int> RunInitAsync(CliEnvironment environment, bool noHooks, CancellationToken cancellationToken) =>
        RunInRepositoryAsync(environment, "init", (repositoryRoot, emptyAttributesFile) =>
            new InitHandler(CreateInitService(repositoryRoot, environment.ConfigFolders, emptyAttributesFile), environment.Output, environment.Error)
                .RunAsync(noHooks, cancellationToken));

    private static Task<int> RunUninstallAsync(CliEnvironment environment, bool purge, CancellationToken cancellationToken) =>
        RunInRepositoryAsync(environment, "uninstall", (repositoryRoot, emptyAttributesFile) =>
            new UninstallHandler(CreateUninstallService(repositoryRoot, emptyAttributesFile, purge), environment.Output, environment.Error)
                .RunAsync(cancellationToken));

    // Finds the repository and gives the verb an empty attributes file for GitClient; outside a repository it is exit 1.
    private static async Task<int> RunInRepositoryAsync(CliEnvironment environment, string verb, Func<string, string, Task<int>> run)
    {
        if (RepositoryRootFinder.Find(environment.WorkingDirectory) is not { } repositoryRoot)
        {
            await environment.Error.WriteLineAsync($"tenet {verb}: refused: this folder is not inside a git repository; run it in your project's folder.")
                .ConfigureAwait(false);
            return NotInRepositoryExitCode;
        }

        // GitClient needs an empty attributes file Tenet owns (SPEC.md §7.13); a new temp file is empty and Tenet's.
        var emptyAttributesFile = Path.GetTempFileName();
        try
        {
            return await run(repositoryRoot, emptyAttributesFile).ConfigureAwait(false);
        }
        finally
        {
            File.Delete(emptyAttributesFile);
        }
    }
}
