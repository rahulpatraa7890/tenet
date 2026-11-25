using Tenet.Core.Processes;

namespace Tenet.Core.Git;

/// <summary>
/// The only place a git command line is built (R-SEC-10). Every command runs in the repository root and starts with
/// the safe config of SPEC.md §7.13; every diff-producing command also turns off external diff and textconv.
/// </summary>
internal static class GitCommandLine
{
    private const string Executable = "git";

    /// <summary>A command whose output is not a diff (patch-id).</summary>
    public static ProcessRequest Plain(string repositoryRoot, string subcommand, IEnumerable<string> arguments, string? standardInput = null) =>
        new(Executable, [.. Prefix(repositoryRoot, subcommand), .. arguments], standardInput);

    /// <summary>A command that can produce a diff (log, show, diff).</summary>
    public static ProcessRequest DiffProducing(string repositoryRoot, string subcommand, IEnumerable<string> arguments) =>
        new(Executable, [.. Prefix(repositoryRoot, subcommand), "--no-ext-diff", "--no-textconv", .. arguments]);

    /// <summary>The git subcommand of a request built here, for error messages.</summary>
    public static string SubcommandOf(ProcessRequest request) => request.Arguments[SubcommandIndex];

    private const int SubcommandIndex = 6;

    private static string[] Prefix(string repositoryRoot, string subcommand) =>
        ["-C", repositoryRoot, "-c", "core.fsmonitor=false", "-c", "core.pager=cat", subcommand];
}
