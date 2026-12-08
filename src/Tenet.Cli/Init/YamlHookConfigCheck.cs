using Tenet.Core.Doctor;
using Tenet.Core.Hooks;
using Tenet.Core.Init;

namespace Tenet.Cli.Init;

/// <summary>
/// Checks, reading only, a YAML hook manager config that <c>tenet init</c> adds marked lines to (lefthook, the
/// pre-commit framework; SPEC.md §7.13, §7.14): every line carrying Tenet's marker is one Tenet writes, each hook has
/// Tenet's command, and the manager's script is installed in git's hooks folder. No line of the file is repeated in
/// the result: it comes from the repository.
/// </summary>
internal sealed class YamlHookConfigCheck(GuardedFiles files)
{
    /// <summary>
    /// Checks <paramref name="fileName"/> in the repository root. <paramref name="commandLine"/> is the line that runs
    /// Tenet for a hook, <paramref name="tenetLines"/> every line Tenet may write into the file, and
    /// <paramref name="installCommand"/> what installs the manager's scripts.
    /// </summary>
    public DiagnosticResult Inspect(
        GitHookSite site,
        string fileName,
        IReadOnlyList<string> hookNames,
        Func<string, string> commandLine,
        IEnumerable<string> tenetLines,
        Func<string, string> installCommand)
    {
        var read = files.ReadText(site.RepositoryRoot, Path.Combine(site.RepositoryRoot, fileName));
        if (!read.IsSuccess || read.Value is not { } text)
        {
            return DiagnosticResult.Fail(
                read.IsSuccess ? $"{fileName} does not exist." : read.Error.Message,
                $"Make {fileName} a regular UTF-8 file, then run `tenet init`.");
        }

        var allowed = tenetLines.Select(MarkedLines.ContentOf).ToHashSet(StringComparer.Ordinal);
        var present = MarkedLines.MarkedLinesOf(text).Select(MarkedLines.ContentOf).ToList();
        if (present.Any(content => !allowed.Contains(content)))
        {
            return DiagnosticResult.Fail(
                $"{fileName} has a line marked `{HookCommand.Marker}` that is not one Tenet writes.",
                "Change it back, or remove Tenet's lines and run `tenet init`.");
        }

        return DiagnosticResult.Combine([.. hookNames.Select(hook =>
        {
            var command = HookCommand.For(HookToolName.Git, hook);
            if (!present.Contains(MarkedLines.ContentOf(commandLine(hook)), StringComparer.Ordinal))
            {
                return DiagnosticResult.Fail($"{fileName} does not run `{command}`.", "Run `tenet init`.");
            }

            return File.Exists(Path.Combine(site.Location.Directory, hook))
                ? DiagnosticResult.Ok($"{fileName} runs `{command}`.")
                : DiagnosticResult.Warn(
                    $"{fileName} runs `{command}`, but git's {hook} hook is not installed, so git does not run it.",
                    $"Run `{installCommand(hook)}`.");
        })]);
    }
}
