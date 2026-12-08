using Tenet.Core.Processes;

namespace Tenet.Core.Git;

/// <summary>
/// The only place a git command line is built (R-SEC-10). It adds every flag of SPEC.md §7.13: a repository's own
/// config, attributes, submodules and remotes are untrusted, so no call may run a program they name or fetch.
/// </summary>
internal static class GitCommandLine
{
    /// <summary>
    /// The config keys <see cref="SafetyQuery"/> lists: every key under <c>filter.</c>, and the object format. The driver
    /// name is matched by nothing: in a UTF-8 locale "." in git's regex does not match a byte that is not UTF-8, so a
    /// driver with such a name would not be listed, not be blanked, and run. <see cref="GitSafetyParser"/> picks the
    /// filter commands out of the raw bytes.
    /// </summary>
    public const string SafetyKeys = @"^(filter\.|extensions\.objectformat$)";

    private const string Executable = "git";
    private static readonly string[] FilterCommands = ["clean", "process", "smudge"];

    // Pinned output: the user's or repository's diff settings must not change what Tenet parses or the patch ids.
    private static readonly string[] DiffOptions =
    [
        "--no-ext-diff", "--no-textconv", "--no-color", "--src-prefix=a/", "--dst-prefix=b/", "--no-renames",
        "--diff-algorithm=myers",
    ];

    /// <summary>
    /// <c>git config -z --get-regexp</c> for <see cref="SafetyKeys"/>. It runs before the filter drivers are known, with
    /// every other safe option; listing config runs no filter.
    /// </summary>
    public static GitInvocation SafetyQuery(string repositoryRoot) =>
        new("config", new ProcessRequest(
            Executable, [.. Global(repositoryRoot), "config", "-z", "--get-regexp", SafetyKeys]));

    /// <summary>
    /// <c>git --version</c> with every safe global option. It needs no repository and reads no filter, so no config
    /// listing comes first. A git older than 2.45 does not know <c>--no-lazy-fetch</c> and stops; that shows it is too old.
    /// </summary>
    public static GitInvocation VersionQuery(string repositoryRoot) =>
        new("--version", new ProcessRequest(Executable, [.. Global(repositoryRoot), "--version"]));

    /// <summary>A command whose output is not a diff (patch-id).</summary>
    public static GitInvocation Plain(GitSafety safety, string subcommand, IEnumerable<string> arguments, byte[]? standardInput = null) =>
        new(subcommand, new ProcessRequest(Executable, [.. Safe(safety), subcommand, .. arguments], standardInput));

    /// <summary><c>git diff</c>: also never looks inside a submodule.</summary>
    public static GitInvocation Diff(GitSafety safety, IEnumerable<string> arguments) =>
        DiffProducing(safety, "diff", ["--ignore-submodules=all", .. arguments]);

    /// <summary><c>git log</c> or <c>git show</c>: submodules as short commit lines, no signature check, UTF-8 text.</summary>
    public static GitInvocation History(GitSafety safety, string subcommand, IEnumerable<string> arguments) =>
        DiffProducing(safety, subcommand, ["--submodule=short", "--no-show-signature", "--encoding=UTF-8", .. arguments]);

    private static GitInvocation DiffProducing(GitSafety safety, string subcommand, IEnumerable<string> arguments) =>
        new(subcommand, new ProcessRequest(
            Executable,
            [.. Safe(safety), "--attr-source=" + safety.EmptyTree, subcommand, .. DiffOptions, .. arguments]));

    private static IEnumerable<string> Safe(GitSafety safety) =>
        Global(safety.RepositoryRoot).Concat(BlankFilters(safety.FilterDrivers));

    // core.attributesFile=/dev/null (owner decision 2026-11-26, SPEC.md §7.13): no file at all, so nothing can be swapped
    // or linked; Git for Windows maps /dev/null to NUL.
    private static string[] Global(string repositoryRoot) =>
    [
        "-C", repositoryRoot, "--no-lazy-fetch", "--work-tree=" + repositoryRoot,
        "-c", "core.fsmonitor=false", "-c", "core.pager=cat", "-c", "core.attributesFile=/dev/null",
    ];

    private static IEnumerable<string> BlankFilters(IEnumerable<string> drivers) =>
        drivers.SelectMany(driver => FilterCommands.SelectMany(command => new[] { "-c", $"filter.{driver}.{command}=" }));
}
