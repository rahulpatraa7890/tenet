using Tenet.Core.Processes;

namespace Tenet.Core.Git;

/// <summary>
/// The only place a git command line is built (R-SEC-10, SPEC.md §7.13). Every command runs in the repository root
/// and starts with <c>-c core.fsmonitor=false -c core.pager=cat</c>. Every diff-producing command also reads
/// attributes from the empty tree (so no clean filter or other driver chosen by <c>.gitattributes</c> runs) and turns
/// off external diff and textconv; log and show also never verify signatures (no <c>gpg.program</c>).
/// </summary>
internal static class GitCommandLine
{
    private const string Executable = "git";

    // The well-known id of git's empty tree: it has no .gitattributes, so the repository's attributes are ignored.
    private const string EmptyTreeAttributes = "--attr-source=4b825dc642cb6eb9a060e54bf8d69288fbee4904";

    private const int SafeConfigLength = 6;

    /// <summary>A command whose output is not a diff (patch-id).</summary>
    public static ProcessRequest Plain(string repositoryRoot, string subcommand, IEnumerable<string> arguments, string? standardInput = null) =>
        new(Executable, [.. SafeConfig(repositoryRoot), subcommand, .. arguments], standardInput);

    /// <summary>A diff command (diff).</summary>
    public static ProcessRequest DiffProducing(string repositoryRoot, string subcommand, IEnumerable<string> arguments) =>
        new(Executable, [.. SafeConfig(repositoryRoot), EmptyTreeAttributes, subcommand, "--no-ext-diff", "--no-textconv", .. arguments]);

    /// <summary>A command that shows commits and can produce a diff (log, show).</summary>
    public static ProcessRequest History(string repositoryRoot, string subcommand, IEnumerable<string> arguments) =>
        DiffProducing(repositoryRoot, subcommand, ["--no-show-signature", .. arguments]);

    /// <summary>The git subcommand of a request built here, for error messages.</summary>
    public static string SubcommandOf(ProcessRequest request) =>
        request.Arguments[SafeConfigLength] == EmptyTreeAttributes
            ? request.Arguments[SafeConfigLength + 1]
            : request.Arguments[SafeConfigLength];

    private static string[] SafeConfig(string repositoryRoot) =>
        ["-C", repositoryRoot, "-c", "core.fsmonitor=false", "-c", "core.pager=cat"];
}
